"""workflow.py playmode: compile, run the matching PlayMode tests once and print every result with failure details.

Compiling and the Editor checks (this checkout, no running tests, no unsaved scene) are Run-UnityOnline.ps1's
CompileOnly / PrecheckOnly, as in the gate. One call lasts wait.LIMIT seconds by default, up to MAX_TIMEOUT when it
runs in the background; at the deadline it exits UNFINISHED and leaves a marker, so the same command sent again keeps
waiting instead of starting another run.
"""

from __future__ import annotations

import re
import shutil
import time

from . import editor_wait
from .checks import ONLINE_SKIP
from .core import WorkflowError, blocked, editor_rules, project_lock, read_json, unity_command, write_json
from .gate import UnityEditor, parse_json, parse_records
from .wait import AGAIN, LIMIT

SHOTS = "Library/DGame.MergeBoard.Screenshots"  # PlayMode 测试辅助只在它存在时取图
MARKER = "playmode.json"  # .agents/runs 下，记着上次没等完的一轮
RESUME_SECONDS = 600  # 更早的那轮不接着等，免得把旧结果当成这次的
MAX_TIMEOUT = 3600  # 只供后台运行；前台超过 wait.LIMIT 会被转到后台


def fragments(text):
    return [part.strip() for part in text.split("|") if part.strip()]


def matches(part, cases, explicit):
    return any(part.lower() in str(case.get("FullName")).lower() for case in cases if bool(case.get("Explicit")) == explicit)


def quoted(parts):
    return "、".join(f"'{part}'" for part in parts)


def playmode(run, text, compile_first=True, shots=False, timeout=LIMIT):
    PlayMode(run, text, time.monotonic() + min(timeout, MAX_TIMEOUT)).go(compile_first, shots)


class PlayMode:
    def __init__(self, run, text, deadline):
        self.run, self.text, self.deadline = run, text, deadline
        self.editor = UnityEditor(run)
        self.marker = run.context.runs / MARKER

    def left(self):
        return self.deadline - time.monotonic()

    def expire(self, what):
        self.run.data["unfinished"] = True  # workflow.main 据此返回 UNFINISHED
        blocked(f"{AGAIN}（{what}）")

    def go(self, compile_first, shots):
        with project_lock(self.run):
            resuming = self.resumable()
            if shots:
                self.prepare_shots(self.run.context.project / SHOTS, resuming)
            if resuming:
                print("接着等上次没等完的那一轮，没有重新编译和启动", flush=True)
            else:
                name, mode = ("unity-compile", "CompileOnly") if compile_first else ("unity-precheck", "PrecheckOnly")
                for step, body in ((name, lambda: self.prepare(mode)), ("playmode-start", self.start)):
                    if self.run.step(step, body)["status"] != "passed":
                        return
            self.run.step("playmode", self.collect)

    def prepare_shots(self, folder, resuming):
        if not resuming and folder.is_dir() and any(folder.iterdir()):
            kept = self.run.path / "old-shots"
            shutil.move(folder, kept)
            print(f"取图目录里的旧图已移到 {kept}", flush=True)
        folder.mkdir(parents=True, exist_ok=True)
        print(f"取图目录：{folder}（看完删掉，否则之后每次都取图）", flush=True)

    def resumable(self):
        try:
            last = read_json(self.marker)
        except WorkflowError:
            return False
        return last["filter"] == self.text and time.time() - last["waitedAt"] <= RESUME_SECONDS

    def mark(self):
        write_json(self.marker, {"filter": self.text, "waitedAt": time.time()})

    def prepare(self, mode):
        state = editor_wait.parse(*editor_wait.query(self.editor.cli, self.editor.project, max(1, self.left())))
        if state is None or not editor_wait.settled(state):
            code = editor_wait.editor_wait(self.run.context, max(0, self.left()), limit=MAX_TIMEOUT)
            if code == editor_wait.UNFINISHED:
                self.expire("Editor 还没稳定")
            if code:
                blocked("Editor 不可用，原因见上文")
        try:
            return self.editor.script(mode, max(1, int(self.left())))[0]
        except WorkflowError as exc:
            if exc.status == "blocked" and self.left() <= 0:
                self.expire("编译还没结束")
            raise

    def start(self):
        listed = self.editor.command("test", "list", "--mode", "playmode")  # editor.listed 会滤掉 [Explicit]
        if listed.returncode:
            blocked("test list 失败：" + editor_wait.failure(listed.returncode, listed.stdout))
        cases = parse_records(listed.stdout)
        missing = [part for part in fragments(self.text) if not matches(part, cases, explicit=False)]
        explicit = [part for part in missing if matches(part, cases, explicit=True)]
        unmatched = [part for part in missing if part not in explicit]
        problems = []
        if unmatched:
            problems.append(f"--filter 有 {len(unmatched)} 段未匹配任何 PlayMode 用例：{quoted(unmatched)}")
        if explicit:
            problems += [f"--filter 有 {len(explicit)} 段只匹配到 [Explicit] 用例：{quoted(explicit)}。它们要手动跑，本命令不代跑：",
                         "  " + self.shell("test", "run", "--mode", "playmode", "--filter", "|".join(explicit),
                                           "--filter-type", "testname", "--include-explicit", "true", "--async-tests", "true"),
                         "上一条只启动，结果用这条查：", "  " + self.shell("test", "status")]
        if problems:
            raise WorkflowError("\n".join(problems))
        started = self.editor.command("test", "run", "--mode", "playmode", "--filter", self.text, "--filter-type",
                                      "testname", "--async-tests", "true")
        if started.returncode:
            blocked("test run 未确认启动：" + editor_wait.failure(started.returncode, started.stdout))
        self.mark()

    def shell(self, *args):
        """The Unity CLI call as one line for both Git Bash and pwsh: forward slashes, unquoted program, quoted values."""
        cli, *rest = unity_command(self.editor.cli.as_posix(), self.editor.project.as_posix(), *args)
        return " ".join([cli, *(arg if re.fullmatch(r"[\w-]+", arg) else f'"{arg}"' for arg in rest)])

    def collect(self):
        """`test run` 启动时已删掉上一轮的状态文件，所以读到的结束状态就是这一轮的。"""
        rules = editor_rules(self.run.context.repo, ("pollSeconds", "editorWaitDisconnectSeconds"))
        failing_since = None
        while True:
            completed = self.editor.command("test", "status")
            state = parse_json(completed.stdout)
            status = state.get("status") if isinstance(state, dict) else None
            now = time.monotonic()
            if status and status not in rules["busyTestStatuses"]:
                break
            failing_since = None if status else now if failing_since is None else failing_since
            if failing_since is not None and now - failing_since > rules["editorWaitDisconnectSeconds"]:
                blocked("Editor 已断开：" + editor_wait.failure(completed.returncode, completed.stdout))
            self.mark()  # 每次都记：后台长跑被中断后，再发同一命令也能接上
            if self.left() <= 0:
                self.expire("测试还没结束")
            time.sleep(rules["pollSeconds"])
        self.marker.unlink(missing_ok=True)
        self.leave_play(rules["pollSeconds"])
        if status != "completed":
            blocked(f"测试没有跑完：{status} {state.get('message', '')}".rstrip())
        return report(state)

    def leave_play(self, poll):
        """测试结束后 Editor 还要退出 Play：等它回到 ready，下一条命令才不会撞上 playing；到期不影响结果。"""
        while self.left() > 0:
            state = editor_wait.parse(*editor_wait.query(self.editor.cli, self.editor.project, max(1, self.left())))
            if state and state["status"] == "ready" and editor_wait.settled(state):
                return
            time.sleep(poll)


def report(state):
    """Prints one line per test. Passes when at least one passed and the rest are only online cases without a server,
    listed separately; otherwise raises with each failure's message and Assets frames and each other skip's reason."""
    results, summary = state.get("results") or [], state["summary"]
    for case in results:
        print(f"{case['status']:<8} {case['duration']:5.1f} s  {case['fullName']}")
    counts = f"{summary['passed']}/{summary['total']}"
    skipped = [case for case in results if case["status"] == "Skipped"]
    online = [case["fullName"] for case in skipped if case.get("message") == ONLINE_SKIP]
    not_run = [f"没跑的联机用例 {len(online)} 条：", *(f"  {name}" for name in online), "在仓库根目录补跑：",
               "  pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1 -ProjectPath GameUnity "
               f'-TestFilter "{"|".join(online)}"'] if online else []
    if summary["passed"] and summary["passed"] + len(online) == summary["total"]:
        print("\n".join([f"PlayMode 通过：{counts}", *not_run]), flush=True)
        return summary
    details = [f"SKIP {case['fullName']}: {case.get('message') or ''}" for case in skipped if case.get("message") != ONLINE_SKIP]
    for case in results:
        if case["status"] == "Failed":
            frames = [line.strip() for line in (case.get("stackTrace") or "").splitlines()
                      if "Assets/" in line or "Assets\\" in line]
            details += [f"FAIL {case['fullName']}", *(case.get("message") or "").splitlines(), *frames]
    raise WorkflowError("\n".join([
        f"PlayMode 未通过：通过 {counts}，失败 {summary['failed']}，跳过 {summary['skipped']}，不确定 {summary['inconclusive']}",
        *details, *not_run]), result=summary)
