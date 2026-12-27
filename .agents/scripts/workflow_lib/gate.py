"""Merge gate: worktree environment pre-check, pre-merge, Server.sln build, Unity compile, all EditMode, the online PlayMode run and a check
that the Unity steps deleted no tracked asset, in one report."""

from __future__ import annotations

import json
from pathlib import Path
import re
import time
import uuid

from . import checks, host, worktree_env
from .core import (EDITOR_RULES, WorkflowError, blocked, editor_rules, output_tail, previous_reports, read_json,
                   reference, unity_command, workspace_state)

ENV_STEP = "worktree-env"  # 在 worktree 里开跑前的只读环境检查；主 checkout 直接通过
PLAYMODE_ASSEMBLY = "DGame.MergeBoard.PlayModeTests"
UNITY_STEPS = ("unity-compile", "unity-editmode", "unity-playmode-online")
SCRIPT_MODES = dict(zip(UNITY_STEPS, ("CompileOnly", "PrecheckOnly", "SkipCompile")))  # 各步调联机脚本的 -Mode
WORKSPACE_STEP = "unity-workspace"
REUSABLE_STEPS = ("server-solution-build", *UNITY_STEPS, WORKSPACE_STEP)
# 相对一次通过的门槛只改了 REUSE_PATHS、没碰 REUSE_EXCEPTIONS 时，REUSABLE_STEPS 引用那一次；没列出的路径一律真跑。
# 都是 git pathspec，`*.md` 匹配任意目录。Unity 用例新读放行目录里的文件时要加进例外。
REUSE_PATHS = ("*.md", "docs/", "Books/", ".agents/", ".claude/", ".codex/", "Tools/MuMu/", "Tools/BuildTools/")
REUSE_EXCEPTIONS = (".agents/scripts/workflow_lib/gate.py", ".agents/scripts/workflow_lib/core.py",  # 门槛自己
                    "Tools/BuildTools/Patch/patch-signing.public.xml")  # AndroidPatchDownloadTests 会读
# 门槛从联机脚本的规则文件里读的期限与进程余量（秒）；其余规则只有脚本用。
RULE_KEYS = ("compileDeadlineSeconds", "editModeDeadlineSeconds", "onlineDeadlineSeconds", "processMarginSeconds")
DEADLINE_WARNING_RATIO = 0.8  # 联机步骤用时超过期限的这个比例就在结果里提醒
NO_DATA = "无数据"


def verify_gate(run):
    """The gate's steps between two machine snapshots, so an occasional failure can be traced to memory or CPU load."""
    run.data["host"] = {"start": host.snapshot(run.context.repo)}
    try:
        run_steps(run)
    finally:
        run.data["host"]["end"] = host.snapshot(run.context.repo)


def run_steps(run):
    """Fixed step names; exit status comes from the shared Workflow aggregate."""
    state = workspace_state(run)
    previous = reusable_report(run, state)
    run.data["result"] = {"profile": "gate", **state, "reused": previous}
    if run.step(ENV_STEP, lambda: worktree_env.gate_check(run))["status"] != "passed":
        return
    checks.verify(run, "pre-merge")
    if previous:
        for name in REUSABLE_STEPS:
            run.step(name, lambda: {**reference(previous["runId"], previous["commit"]), "worktree": previous["worktree"]})
        return
    run.step("server-solution-build", lambda: server_build(run))
    deleted_before = deleted_assets(run)
    editor = UnityEditor(run)
    compiled = run.step("unity-compile", editor.compile)
    if compiled["status"] == "passed":
        steps = {"unity-editmode": editor.editmode, "unity-playmode-online": editor.playmode_online}
    else:
        reason = "编译未通过，不执行" if compiled["status"] == "failed" else "编译未完成，不执行"
        steps = {name: lambda mode=SCRIPT_MODES[name]: blocked(reason, {"mode": mode, **no_data(reason)})
                 for name in UNITY_STEPS[1:]}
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


def reusable_report(run, state):
    """The newest gate in any worktree that passed on a clean tree and differs from HEAD only in reusable paths."""
    if not state["clean"]:
        return None
    try:
        worktrees = worktree_env.list_worktrees(run)
    except WorkflowError:
        worktrees = ()  # 列不出来就只查本 worktree
    compared = set()
    for data in previous_reports(run, worktrees):
        result = data.get("result")
        if (not isinstance(result, dict) or result.get("profile") != "gate" or not data.get("finishedAt")
                or data.get("status") != "passed" or not result.get("clean")):
            continue
        cited = {"runId": data.get("runId"), "commit": result.get("commit"), "project": data.get("project")}
        if not all(isinstance(value, str) for value in cited.values()) or cited["commit"] in compared:
            continue
        compared.add(cited["commit"])
        # 别的线的报告可能和本线差很多，对不上就接着看更早的。
        if only_reusable_changes(run, cited["commit"], state["commit"]):
            return {"runId": cited["runId"], "commit": cited["commit"], "worktree": str(Path(cited["project"]).parent)}
    return None


def only_reusable_changes(run, old, new):
    """Whether every path that differs is in REUSE_PATHS and none in REUSE_EXCEPTIONS; False when git cannot compare
    (e.g. the commit is gone or damaged).

    --quiet instead of a file list: up to a hundred candidates would put megabytes of names into report.json. Without
    rename detection a move out of a path that is not listed still counts as a deletion there."""
    if not re.fullmatch(r"[0-9a-f]{40,64}", old):
        return False
    try:
        return all(run.execute(["git", "diff", "--quiet", "--no-renames", old, new, "--", *paths],
                               cwd=run.context.repo).returncode == 0
                   for paths in ((".", *(f":(exclude,icase){path}" for path in REUSE_PATHS)), REUSE_EXCEPTIONS))
    except WorkflowError:
        return False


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


def no_data(reason):
    return {"stages": NO_DATA, "scriptRecompileCalls": NO_DATA, "codeLoadCount": NO_DATA, "noDataReason": reason}


def script_diagnostics(directory):
    """The script's diagnostics.json as report fields; every field is 无数据 with the reason when it cannot be read."""
    path = directory / "diagnostics.json"
    try:
        data = read_json(path)
    except WorkflowError as exc:
        data, reason = None, str(exc)
    else:
        reason = f"{path} 缺少 stages"
    if not isinstance(data, dict) or not isinstance(data.get("stages"), dict):
        return no_data(reason)
    return {key: data.get(key, NO_DATA) for key in ("stages", "scriptRecompileCalls", "codeLoadCount")}


def output_section(output, start):
    """Script lines from the first one starting with `start` up to the stage diagnostics line."""
    lines = [line.rstrip() for line in output.splitlines()]
    begin = next((index for index, line in enumerate(lines) if line.startswith(start)), len(lines))
    section = []
    for line in lines[begin:]:
        if line.startswith("阶段诊断："):
            break
        section.append(line)
    return section


class UnityEditor:
    """The gate's Unity steps: Run-UnityOnline.ps1 modes drive the Editor; only EditMode's test list / run use the CLI directly."""

    def __init__(self, run):
        self.run = run
        self.project = run.context.project
        self.cli = self.project / "Tools" / "unity.exe"
        self.script_dir = run.context.repo / EDITOR_RULES.parent  # 联机脚本与规则文件同目录
        self.code_load_count = None  # unity-compile 编译出的版本，交给联机步骤只读核对
        self._rules = None

    def command(self, *args, timeout=60):
        return self.run.execute(unity_command(self.cli, self.project, *args), cwd=self.run.context.repo, timeout=timeout)

    def rules(self):
        """Deadlines and the process margin from the script's rules file, read once per gate; missing or broken blocks
        (inside the step, so the next step reads it again)."""
        if self._rules is None:
            self._rules = editor_rules(self.run.context.repo, RULE_KEYS)
        return self._rules

    def script(self, mode, deadline, *extra):
        """One Run-UnityOnline.ps1 call in a new run directory; the process limit is its deadline plus the rules margin.

        Returns (report fields, output); exit 2 is blocked on the script's first `blocked:` line, 1 is failed. Every
        outcome keeps the mode and stage diagnostics in the step's result, including a process that timed out or could
        not start (无数据 with the reason when the script wrote no diagnostics)."""
        margin = self.rules()["processMarginSeconds"]
        directory = self.run.context.runs / f"merge-authority-{uuid.uuid4().hex}"
        started = time.monotonic()
        def fields():
            seconds = elapsed(started)
            data = {"mode": mode, **script_diagnostics(directory), "runDirectory": str(directory), "seconds": seconds}
            if mode == SCRIPT_MODES["unity-playmode-online"]:
                data["deadlineSeconds"] = deadline
                if seconds > deadline * DEADLINE_WARNING_RATIO:
                    data["warning"] = (f"用时 {seconds} 秒，超过期限 {deadline} 秒的 {DEADLINE_WARNING_RATIO:.0%}；"
                                       f"调大 {EDITOR_RULES.as_posix()} 的 onlineDeadlineSeconds 或缩短用例")
            return data

        try:
            completed = self.run.execute(
                ["pwsh.exe", "-NoProfile", "-File", self.script_dir / "Run-UnityOnline.ps1", "-ProjectPath", self.project,
                 "-Mode", mode, *extra, "-RunDirectory", directory, "-TimeoutSeconds", deadline],
                cwd=self.run.context.repo, timeout=deadline + margin)
        except WorkflowError as exc:
            raise WorkflowError(str(exc), exc.status, fields()) from exc
        result = fields()
        output = f"{completed.stdout}\n{completed.stderr}"
        if completed.returncode == 2:
            line = next((line.strip() for line in output.splitlines() if line.strip().startswith("blocked:")), None)
            blocked(line or f"Run-UnityOnline.ps1 -Mode {mode} 以退出码 2 结束，输出里没有 blocked: 行：\n"
                    f"{output_tail(completed, 5)}", result)
        if completed.returncode:
            details = [line.strip() for line in output.splitlines() if line.strip().startswith("FAIL ")]
            details += output_section(completed.stdout, "Unity 编译未通过")
            raise WorkflowError("\n".join([f"Run-UnityOnline.ps1 -Mode {mode} 以退出码 {completed.returncode} 结束",
                                           *details, "输出尾部：", output_tail(completed, 5)]), result=result)
        return result, output

    def compile(self):
        """CompileOnly: the script compiles and waits for the reload; its codeLoadCount is handed to the online step."""
        result, _ = self.script("CompileOnly", self.rules()["compileDeadlineSeconds"])
        if type(result["codeLoadCount"]) is not int:
            blocked(f"编译通过但诊断文件没有 codeLoadCount（{result.get('noDataReason', result['codeLoadCount'])}），"
                    "联机步骤无法核对代码版本", result)
        self.code_load_count = result["codeLoadCount"]
        return result

    def listed(self, mode):
        completed = self.command("test", "list", "--mode", mode)
        if completed.returncode:
            blocked(f"test list --mode {mode} 退出码 {completed.returncode}：\n{output_tail(completed, 5)}")
        return [record for record in parse_records(completed.stdout) if not record.get("Explicit")]

    def editmode(self):
        """PrecheckOnly, then all EditMode tests unfiltered; zero, failed, skipped, inconclusive or a count mismatch fail.

        Stages: 预检 from the script's diagnostics, EditMode 运行 timed here as one synchronous call."""
        rules = self.rules()
        precheck, _ = self.script("PrecheckOnly", rules["compileDeadlineSeconds"])
        stages = precheck["stages"]
        result = {**precheck, "stages": {"预检": stages["预检"] if isinstance(stages, dict) else NO_DATA}}
        listed = self.listed("editor")
        started = time.monotonic()
        deadline = rules["editModeDeadlineSeconds"]
        completed = self.command("test", "run", "--mode", "editor", "--timeout", deadline,
                                 timeout=deadline + rules["processMarginSeconds"])
        result["stages"]["EditMode 运行"] = {"seconds": elapsed(started), "polls": 0, "queryFailures": 0, "expired": 0}
        result["seconds"] = round(precheck["seconds"] + result["stages"]["EditMode 运行"]["seconds"], 1)
        results = [record for record in parse_records(completed.stdout) if "fullName" in record]
        if completed.returncode and not results:
            blocked(f"EditMode test run 未返回用例结果（退出码 {completed.returncode}）：\n{output_tail(completed, 5)}",
                    result)
        if not results:
            raise WorkflowError("EditMode 零用例，不能通过", result=result)
        bad = [record for record in results if record.get("status") != "Passed"]
        if bad:
            lines = [f"FAIL {record['fullName']}: {record.get('status')} {first_line(record.get('message'))}".rstrip()
                     for record in bad]
            raise WorkflowError(f"EditMode 未通过：{len(results) - len(bad)}/{len(results)} 通过\n" + "\n".join(lines),
                                result=result)
        if len(results) != len(listed):
            raise WorkflowError(f"EditMode 执行 {len(results)} 条，与 test list 的 {len(listed)} 条不符", result=result)
        assemblies = sorted({record.get("Assembly") for record in listed})
        return {**result, "tests": len(results), "passed": len(results), "assemblies": assemblies}

    def playmode_online(self):
        """SkipCompile on the compiled codeLoadCount, unfiltered; exit 2 is blocked, 1 failed with one FAIL line per case."""
        assemblies = sorted({record.get("Assembly") for record in self.listed("playmode")})
        extra = [name for name in assemblies if name != PLAYMODE_ASSEMBLY]
        if extra:
            raise WorkflowError(f"PlayMode 测试程序集超出 {PLAYMODE_ASSEMBLY}：{', '.join(map(str, extra))}；"
                                "门槛只跑联机入口，新程序集须先接入 Run-UnityOnline.ps1")
        result, output = self.script("SkipCompile", self.rules()["onlineDeadlineSeconds"],
                                     "-ExpectCodeLoadCount", self.code_load_count)
        match = re.search(r"Unity 联机验收通过：(\d+)/(\d+)", output)
        if not match or int(match[2]) == 0:
            raise WorkflowError("Run-UnityOnline.ps1 退出码 0 但没有“Unity 联机验收通过：N/N”汇总", result=result)
        return {**result, "tests": int(match[2]), "passed": int(match[1])}
