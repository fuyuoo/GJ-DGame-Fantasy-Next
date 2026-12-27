"""workflow.py editor-wait: poll this checkout's `editor status` until the Editor has settled after a domain reload.

Stable means status ready (playing in Play mode), not compiling, no domain reload in progress and an unchanged
codeLoadCount, held for the rules file's stable window. A missing CLI, rules file, a different project or no open Editor
exits 2;
query failures lasting longer than the disconnect window exit 2; so does an Editor held up by compile errors, which are
printed from its log. The deadline (at most wait.LIMIT, so the wait itself is never moved to the background) exits 124.
Read-only: no report directory, no lock; `time` and `query` are the
injection points for tests.
"""

from __future__ import annotations

import json
import os
from pathlib import Path
import re
import subprocess
import time

from . import host
from .core import WorkflowError, editor_rules, unity_command
from .host import project_open
from .wait import AGAIN, LIMIT, UNFINISHED

RULE_KEYS = ("pollSeconds", "editorWaitStableSeconds", "editorWaitDisconnectSeconds")
SETTLED = ("ready", "playing")  # Pipeline 的 status 在编译、重载时为 compiling、reloading，Play 模式（含暂停）为 playing
COMPILE_START = re.compile(r"Starting: .*bee_backend")
COMPILE_ERROR = re.compile(r"(?:.+\(\d+,\d+\): )?error CS\d+: ")
STALLED_SECONDS = 20  # 编译失败后日志停这么久，就当 Editor 停在错误上（实测失败后立即不再写日志）
ERRORS_SHOWN = 5


def query(cli, project, timeout):
    """One read-only `editor status`: (exit code, stdout or else stderr); a CLI that cannot start or hangs is exit
    code None."""
    try:
        completed = subprocess.run([str(arg) for arg in unity_command(cli, project, "editor", "status")],
                                   capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as exc:
        return None, f"{type(exc).__name__}: {exc}"
    return completed.returncode, completed.stdout.strip() or completed.stderr.strip()


def parse(code, output):
    """The status object, or None for a failed query (non-zero exit, unparsable output, no status or projectPath)."""
    if code != 0:
        return None
    try:
        state = json.loads(output)
    except ValueError:
        return None
    if not isinstance(state, dict) or not isinstance(state.get("status"), str) or not state.get("projectPath"):
        return None
    return state


def cli_error(output):
    """(code, message) of the CLI's first error, empty strings when the output has none."""
    try:
        error = json.loads(output)["errors"][0]
        return error.get("code", ""), error.get("message", "")
    except (ValueError, TypeError, KeyError, IndexError, AttributeError):
        return "", ""


def failure(code, output):
    """A failed query as its exit code plus the CLI error's code and first message line (the CLI pretty-prints JSON,
    so the output's last line is just `}`); other output keeps its last line."""
    text = " ".join(cli_error(output)).strip() or (output.splitlines() or [""])[-1]
    return f"退出码 {code}：{(text.splitlines() or [''])[0][:200]}"


def instance_status(cli, project, timeout):
    """Output of `unity status` for this project. Unlike `editor status` it tells a closed Editor
    (STATUS_NO_INSTANCES) from one that is loading or reloading (STATUS_PIPELINE_LOAD_PENDING)."""
    try:
        completed = subprocess.run([str(cli), "status", "--project-path", str(project), "--format", "json",
                                    "--no-log-proxy"], capture_output=True, text=True, encoding="utf-8",
                                   errors="replace", timeout=timeout)
    except (OSError, subprocess.TimeoutExpired):
        return ""
    return completed.stdout


def not_running(cli, project, output, timeout):
    """Whether this failed `editor status` means that no Editor has the project open, rather than a reload."""
    return (cli_error(output)[0] == "EDITOR_NOT_RUNNING" and not project_open(project)
            and cli_error(instance_status(cli, project, timeout))[0] == "STATUS_NO_INSTANCES")


def same_path(left, right):
    return os.path.normcase(os.path.normpath(str(left)).rstrip("\\/")) == \
        os.path.normcase(os.path.normpath(str(right)).rstrip("\\/"))


def settled(state):
    return state["status"] in SETTLED and not state.get("compiling") and not state.get("domainReloadInProgress")


def describe(state):
    return (f"status={state['status']} playMode={state.get('playMode')} compiling={state.get('compiling')} "
            f"domainReloadInProgress={state.get('domainReloadInProgress')} codeLoadCount={state.get('codeLoadCount')}")


def running_editor(project, processes=None):
    """The Unity process already using this project, None when there is none; `processes` is an earlier query's result."""
    processes = host.unity_processes() if processes is None else processes
    return next((item for item in processes if item["project"] and same_path(item["project"], project)), None)


def compile_errors(text):
    """Distinct compiler errors of the log's last compile; none when it succeeded or is still running."""
    found, failed = [], False
    for line in text.splitlines():
        if COMPILE_START.match(line):
            found, failed = [], False
        elif line.startswith("*** Tundra build failed"):
            failed = True  # 之后的错误行是同一批的重复，或 script eval 自己的编译错误
        elif not failed and COMPILE_ERROR.match(line):
            found.append(line.strip())
    return list(dict.fromkeys(found)) if failed else []


class EditorLog:
    """The log of the running Editor's own launch: the path editor-open started it with, else its -logFile argument."""

    def __init__(self, project, path):
        self.project, self.path, self.known = project, path, path is not None
        self.size = self.quiet_since = None

    def find(self):
        self.known = True
        try:
            self.path = (running_editor(self.project) or {}).get("log")
        except (OSError, ValueError, subprocess.SubprocessError):
            pass

    def errors(self):
        if not self.known:
            self.find()
        try:
            return compile_errors(Path(self.path).read_text(encoding="utf-8", errors="replace")) if self.path else []
        except OSError:
            return []

    def stalled(self, now):
        """Compile errors once the log has not grown for STALLED_SECONDS, so the Editor is not working on a fix."""
        size = os.path.getsize(self.path) if self.path and os.path.isfile(self.path) else None
        if size != self.size or self.quiet_since is None:
            self.size, self.quiet_since = size, now
        if now - self.quiet_since < STALLED_SECONDS:
            return []
        if not self.known:
            self.find()  # 查进程要一两秒，等了一阵才查；找到日志后从下一次起重新计静止时间
            return []
        return self.errors()


def editor_wait(context, timeout=LIMIT, alive=None, limit=LIMIT, log=None):
    """0 once settled for the stable window, UNFINISHED at the deadline, 2 for a missing CLI or rules file, another
    project, no Editor, a disconnect or compile errors that keep the Editor from settling. editor-open passes `alive`
    (while it returns true a starting Editor that does not answer yet is no disconnect) and the `log` it started the
    Editor with. playmode raises `limit`, the longest single wait, for its background runs."""
    try:
        rules = editor_rules(context.repo, RULE_KEYS)
    except WorkflowError as exc:
        print(str(exc))
        return 2
    cli = context.project / "Tools" / "unity.exe"
    if not cli.is_file():
        print(f"项目 CLI 不存在：{cli}；worktree 里先运行 workflow.py worktree-env --apply")
        return 2
    stable, disconnect, poll = (rules["editorWaitStableSeconds"], rules["editorWaitDisconnectSeconds"],
                                rules["pollSeconds"])
    started = time.monotonic()
    deadline = started + min(timeout, limit)
    editor_log = EditorLog(context.project, log)
    polls = failures = 0
    state =failing_since = stable_since = last_failure = None
    while True:
        polls += 1
        code, output = query(cli, context.project, max(1, deadline - time.monotonic()))
        now = time.monotonic()
        current = parse(code, output)
        if current is None:
            failures += 1
            failing_since = now if failing_since is None else failing_since
            stable_since = None
            last_failure = failure(code, output)
            if alive is not None:
                if not alive():
                    print(f"Editor 进程已退出，看 {context.project / 'Logs'} 里最新的 editor-*.log")
                    return 2
            elif not_running(cli, context.project, output, max(1, deadline - now)):
                print(f"本线 Editor 没有打开（{last_failure}）；用 workflow.py editor-open 打开")
                return 2
            elif now - failing_since > disconnect:
                print(f"Editor 已断开：editor status 连续失败 {round(now - failing_since)} 秒，超过 {disconnect} 秒"
                      f"（最后一次{last_failure}）")
                return 2
        else:
            failing_since = None
            if not same_path(current["projectPath"], context.project):
                print(f"Unity Editor 工程不符：projectPath={current['projectPath']}，应为 {context.project}")
                return 2
            if not settled(current):
                stable_since = None
            elif stable_since is None or current.get("codeLoadCount") != state.get("codeLoadCount"):
                stable_since = now  # 窗口从这次起算：之前不稳定、查询失败或 codeLoadCount 刚变
            state = current
            if stable_since is not None and now - stable_since >= stable:
                print(json.dumps(state, ensure_ascii=False))
                print(f"已稳定：{describe(state)}（等待 {round(now - started)} 秒，查询 {polls} 次，失败 {failures} 次）")
                return 0
        remaining = deadline - now
        if stable_since is None:
            errors = editor_log.errors() if remaining <= 0 else editor_log.stalled(now)
            if errors:
                print("\n".join([f"最近一次编译有 {len(errors)} 个错误，Editor 不会自己稳定（可能停在 Safe Mode 弹窗）；"
                                 f"改好再重新编译或重开 Editor，不要重发本命令：", *errors[:ERRORS_SHOWN],
                                 f"日志：{editor_log.path}"]))
                return 2
        if remaining <= 0:
            last = describe(state) if state else f"还没有成功的查询，最后一次{last_failure}"
            print(f"{AGAIN}（{last}；查询 {polls} 次，失败 {failures} 次）")
            return UNFINISHED
        time.sleep(min(poll, remaining))
