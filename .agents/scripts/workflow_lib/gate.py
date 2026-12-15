"""Merge gate: worktree environment pre-check, pre-merge, Server.sln build, Unity compile, all EditMode, the online PlayMode run and a check
that the Unity steps deleted no tracked asset, in one report."""

from __future__ import annotations

import json
import os
import re
import time

from . import checks, worktree_env
from .core import WorkflowError, blocked, output_tail, read_json

ENV_STEP = "worktree-env"  # 在 worktree 里开跑前的只读环境检查；主 checkout 直接通过
PLAYMODE_ASSEMBLY = "DGame.MergeBoard.PlayModeTests"
UNITY_STEPS = ("unity-compile", "unity-editmode", "unity-playmode-online")
WORKSPACE_STEP = "unity-workspace"
REUSABLE_STEPS = ("server-solution-build", *UNITY_STEPS, WORKSPACE_STEP)
UNITY_DEADLINE_SECONDS = 300  # unity-cli：编译与单轮测试每阶段 300 秒
ONLINE_TIMEOUT_SECONDS = 1800  # Run-UnityOnline.ps1 自带 1200 秒等待期限；这里只防进程挂死
POLL_SECONDS = 2
MAX_QUERY_FAILURES = 5  # 域重载期间查询会连不上，连续失败超过这个数才算断开


def verify_gate(run):
    """Fixed step names; exit status comes from the shared Workflow aggregate."""
    state = workspace_state(run)
    previous = reusable_report(run, state)
    run.data["result"] = {"profile": "gate", **state, "reused": previous}
    if run.step(ENV_STEP, lambda: worktree_env.gate_check(run))["status"] != "passed":
        return
    checks.verify(run, "pre-merge")
    if previous:
        reference = {"reference": f"引用 {previous['runId']}（{previous['commit']}）", **previous}
        for name in REUSABLE_STEPS:
            run.step(name, lambda: reference)
        return
    run.step("server-solution-build", lambda: server_build(run))
    deleted_before = deleted_assets(run)
    editor = UnityEditor(run)
    compiled = run.step("unity-compile", editor.compile)
    if compiled["status"] == "passed":
        steps = {"unity-editmode": editor.editmode, "unity-playmode-online": editor.playmode_online}
    else:
        reason = "编译未通过，不执行" if compiled["status"] == "failed" else "编译未完成，不执行"
        steps = {name: lambda: blocked(reason) for name in UNITY_STEPS[1:]}
    for name, function in steps.items():
        run.step(name, function)
    run.step(WORKSPACE_STEP, lambda: check_deleted_assets(run, deleted_before))


def deleted_assets(run):
    """Tracked files under GameUnity/Assets/ missing from the worktree (` D` / `D `); None when git fails."""
    try:
        status = run.execute(["git", "status", "--porcelain", "-z", "--", run.context.project / "Assets"],
                             cwd=run.context.repo)
    except WorkflowError:
        return None
    if status.returncode:
        return None
    return sorted(entry[3:] for entry in status.stdout.split("\0") if entry[:2] in (" D", "D "))


def check_deleted_assets(run, before):
    """Import post-processors (SpritePostprocessor dedups UIRaw names) can delete tracked assets during the Unity steps."""
    after = deleted_assets(run)
    if before is None or after is None:
        blocked("git status 失败，无法检查 Unity 步骤后 GameUnity/Assets/ 是否有已跟踪文件被删")
    deleted = [path for path in after if path not in before]
    if deleted:
        raise WorkflowError("Unity 步骤后已跟踪资源被删（导入后处理删了已跟踪资源，常见原因是 UIRaw 同名图被 "
                            "SpritePostprocessor 去重删除；恢复它并把本线那张改名）：\n" + "\n".join(deleted))
    return {"deleted": 0}


def workspace_state(run):
    """HEAD and whether the worktree is clean; .agents/runs is ignored, so reports do not dirty it."""
    try:
        head = run.execute(["git", "rev-parse", "HEAD"], cwd=run.context.repo)
        status = run.execute(["git", "status", "--porcelain"], cwd=run.context.repo)
    except WorkflowError:
        return {"commit": None, "clean": False}
    if head.returncode or status.returncode:
        return {"commit": None, "clean": False}
    return {"commit": head.stdout.strip(), "clean": not status.stdout.strip()}


def reusable_report(run, state):
    """The latest passed gate on a clean tree, if everything changed since then is *.md."""
    if not state["clean"]:
        return None
    for path in sorted(run.context.runs.glob("*/report.json"), reverse=True):
        if path.parent == run.path:
            continue
        try:
            data = read_json(path)
        except WorkflowError:
            continue
        result = data.get("result") if isinstance(data, dict) else None
        if (not isinstance(result, dict) or result.get("profile") != "gate" or not data.get("finishedAt")
                or data.get("status") != "passed" or not result.get("clean") or not result.get("commit")):
            continue
        diff = run.execute(["git", "diff", "--name-only", "-z", result["commit"], state["commit"]], cwd=run.context.repo)
        if diff.returncode:
            return None
        changed = [name for name in diff.stdout.split("\0") if name]
        if all(name.lower().endswith(".md") for name in changed):
            return {"runId": data["runId"], "commit": result["commit"]}
        return None
    return None


def server_build(run):
    solution = run.context.repo / "GameServer" / "Server" / "Server.sln"
    started = time.monotonic()
    checks.dotnet_build(run, solution, "Server.sln build", cwd=run.context.repo, timeout=600)
    return {"solution": str(solution), "seconds": elapsed(started)}


def elapsed(started):
    return round(time.monotonic() - started, 1)


def parse_json(text):
    try:
        return json.loads(text)
    except ValueError:
        return None


def parse_records(text):
    """NDJSON records from `test list` / `test run`; non-JSON lines are ignored."""
    records = []
    for line in text.splitlines():
        record = parse_json(line) if line.lstrip().startswith("{") else None
        if isinstance(record, dict):
            records.append(record)
    return records


def first_line(text):
    lines = [line.strip() for line in str(text or "").splitlines() if line.strip()]
    return lines[0] if lines else ""


class UnityEditor:
    """Project CLI calls for the gate; serial, bound to this checkout's GameUnity."""

    def __init__(self, run):
        self.run = run
        self.project = run.context.project
        self.cli = self.project / "Tools" / "unity.exe"

    def command(self, *args, timeout=60):
        return self.run.execute([self.cli, "command", "--project-path", self.project, *args,
                                 "--format", "json", "--no-log-proxy"], cwd=self.run.context.repo, timeout=timeout)

    def wait(self, args, done, deadline, what):
        """Poll a status query until done(state); connection drops during domain reload are tolerated."""
        failures, state = 0, None
        while True:
            completed = self.command(*args)
            parsed = parse_json(completed.stdout)
            if not completed.returncode and isinstance(parsed, dict):
                failures, state = 0, parsed
                if done(state):
                    return state
            else:
                failures += 1
                if failures > MAX_QUERY_FAILURES:
                    blocked(f"{what}：{' '.join(args)} 连续 {failures} 次失败，Editor 可能已断开。"
                            f"输出尾部：\n{output_tail(completed, 5)}")
            if time.monotonic() > deadline:
                blocked(f"{what}超过 {UNITY_DEADLINE_SECONDS} 秒期限，最后状态：{json.dumps(state, ensure_ascii=False)}；"
                        "保留现场，不自动取消")
            time.sleep(POLL_SECONDS)

    def ensure_ready(self):
        """Editor online, bound to this project, ready, and no test run in progress."""
        if not self.cli.is_file():
            blocked(f"缺少项目 Unity CLI：{self.cli}，按 unity-cli 技能的安装与验收准备")
        status = self.command("editor", "status")
        editor = parse_json(status.stdout)
        if status.returncode or not isinstance(editor, dict):
            blocked(f"Unity Editor 未连接（editor status 退出码 {status.returncode}）：{first_line(status.stdout + status.stderr)}")
        if (os.path.normcase(str(editor.get("projectPath", ""))) != os.path.normcase(str(self.project))
                or editor.get("status") != "ready"):
            blocked(f"Unity Editor 工程身份或状态不符：{editor.get('projectPath')} / {editor.get('status')}，应为 {self.project} / ready")
        # test status 在上一轮有失败时以非零退出，但 stdout 仍是完整状态。
        tests = parse_json(self.command("test", "status").stdout)
        if not isinstance(tests, dict) or "status" not in tests:
            blocked("无法确定 Unity 测试状态（test status 无有效输出）")
        if tests["status"] in ("running", "pending", "starting"):
            blocked("已有 Unity 测试在运行，等它结束后再执行门槛")

    def compile(self):
        self.ensure_ready()
        started = time.monotonic()
        deadline = started + UNITY_DEADLINE_SECONDS
        trigger = self.command("script", "recompile")
        # 没有可编译的改动但仍有编译错误时，recompile 以非零退出并回 {"status": "failed"}，错误在 recompile_status 里。
        if trigger.returncode and (parse_json(trigger.stdout) or {}).get("status") != "failed":
            blocked(f"script recompile 退出码 {trigger.returncode}：\n{output_tail(trigger, 5)}")
        state = self.wait(("script", "recompile_status"), lambda s: s.get("status") in ("completed", "up_to_date"),
                          deadline, "等待编译")
        errors = state.get("errors") or []
        if errors or state.get("failed") or state.get("compilationFailed"):
            detail = "\n".join(str(error) for error in errors[:20]) or (
                "errors 为空：调用前由导入触发的那次编译失败了，按 unity-cli 带 since 游标读 console 的 error")
            more = f"\n（另有 {len(errors) - 20} 条）" if len(errors) > 20 else ""
            raise WorkflowError(f"Unity 编译未通过（{len(errors)} 个错误）：\n{detail}{more}")
        self.wait(("editor", "status"),
                  lambda s: s.get("status") == "ready" and not s.get("domainReloadInProgress") and not s.get("compiling"),
                  deadline, "等待编译后的域重载")
        return {"status": state["status"], "seconds": elapsed(started)}

    def listed(self, mode):
        completed = self.command("test", "list", "--mode", mode)
        if completed.returncode:
            blocked(f"test list --mode {mode} 退出码 {completed.returncode}：\n{output_tail(completed, 5)}")
        return [record for record in parse_records(completed.stdout) if not record.get("Explicit")]

    def editmode(self):
        """All EditMode tests, unfiltered; zero, failed, skipped, inconclusive or a count mismatch fail."""
        listed = self.listed("editor")
        started = time.monotonic()
        completed = self.command("test", "run", "--mode", "editor", "--timeout", UNITY_DEADLINE_SECONDS,
                                 timeout=UNITY_DEADLINE_SECONDS + 30)
        results = [record for record in parse_records(completed.stdout) if "fullName" in record]
        if completed.returncode and not results:
            blocked(f"EditMode test run 未返回用例结果（退出码 {completed.returncode}）：\n{output_tail(completed, 5)}")
        if not results:
            raise WorkflowError("EditMode 零用例，不能通过")
        bad = [record for record in results if record.get("status") != "Passed"]
        if bad:
            lines = [f"FAIL {record['fullName']}: {record.get('status')} {first_line(record.get('message'))}".rstrip()
                     for record in bad]
            raise WorkflowError(f"EditMode 未通过：{len(results) - len(bad)}/{len(results)} 通过\n" + "\n".join(lines))
        if len(results) != len(listed):
            raise WorkflowError(f"EditMode 执行 {len(results)} 条，与 test list 的 {len(listed)} 条不符")
        assemblies = sorted({record.get("Assembly") for record in listed})
        return {"tests": len(results), "passed": len(results), "assemblies": assemblies, "seconds": elapsed(started)}

    def playmode_online(self):
        """Run-UnityOnline.ps1 unfiltered; its exit code 2 is blocked, 1 failed with one FAIL line per case."""
        assemblies = sorted({record.get("Assembly") for record in self.listed("playmode")})
        extra = [name for name in assemblies if name != PLAYMODE_ASSEMBLY]
        if extra:
            raise WorkflowError(f"PlayMode 测试程序集超出 {PLAYMODE_ASSEMBLY}：{', '.join(map(str, extra))}；"
                                "门槛只跑联机入口，新程序集须先接入 Run-UnityOnline.ps1")
        repo = self.run.context.repo
        script = repo / "GameServer" / "Tests" / "MergeAuthority" / "Run-UnityOnline.ps1"
        started = time.monotonic()
        completed = self.run.execute(["pwsh.exe", "-NoProfile", "-File", script, "-ProjectPath", self.project],
                                     cwd=repo, timeout=ONLINE_TIMEOUT_SECONDS)
        output = f"{completed.stdout}\n{completed.stderr}"
        if completed.returncode == 2:
            blocked(next((line.strip() for line in output.splitlines() if line.strip().startswith("blocked:")),
                         first_line(output)) or "Run-UnityOnline.ps1 以退出码 2 结束")
        if completed.returncode:
            failures = [line.strip() for line in output.splitlines() if line.strip().startswith("FAIL ")]
            raise WorkflowError("\n".join([f"Run-UnityOnline.ps1 以退出码 {completed.returncode} 结束", *failures,
                                           "输出尾部：", output_tail(completed, 5)]))
        match = re.search(r"Unity 联机验收通过：(\d+)/(\d+)", output)
        if not match or int(match[2]) == 0:
            raise WorkflowError("Run-UnityOnline.ps1 退出码 0 但没有“Unity 联机验收通过：N/N”汇总")
        return {"tests": int(match[2]), "passed": int(match[1]), "seconds": elapsed(started)}
