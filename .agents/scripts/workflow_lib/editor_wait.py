"""workflow.py editor-wait: poll this checkout's `editor status` until the Editor has settled after a domain reload.

Stable means status ready (playing in Play mode), not compiling, no domain reload in progress and an unchanged
codeLoadCount, held for the rules file's stable window. A missing CLI, rules file or a different project exits 2;
query failures lasting longer than the disconnect window exit 2; the deadline (at most wait.LIMIT, so the wait itself
is never moved to the background) exits 124. Read-only: no report directory, no lock; `time` and `query` are the
injection points for tests.
"""

from __future__ import annotations

import json
import os
import subprocess
import time

from .core import WorkflowError, editor_rules
from .wait import LIMIT, UNFINISHED

RULE_KEYS = ("pollSeconds", "editorWaitStableSeconds", "editorWaitDisconnectSeconds")
SETTLED = ("ready", "playing")  # Pipeline 的 status 在编译、重载时为 compiling、reloading，Play 模式（含暂停）为 playing


def query(cli, project, timeout):
    """One read-only `editor status`: (exit code, stdout or else stderr); a CLI that cannot start or hangs is exit
    code None."""
    try:
        completed = subprocess.run([str(cli), "command", "--project-path", str(project), "editor", "status",
                                    "--format", "json", "--no-log-proxy"], capture_output=True, text=True,
                                   encoding="utf-8", errors="replace", timeout=timeout)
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


def failure(code, output):
    """A failed query as its exit code plus the CLI error's code and first message line (the CLI pretty-prints JSON,
    so the output's last line is just `}`); other output keeps its last line."""
    try:
        error = json.loads(output)["errors"][0]
        text = f"{error.get('code', '')} {error.get('message', '')}".strip()
    except (ValueError, TypeError, KeyError, IndexError, AttributeError):
        text = ""
    text = text or (output.splitlines() or [""])[-1]
    return f"退出码 {code}：{(text.splitlines() or [''])[0][:200]}"


def same_path(left, right):
    return os.path.normcase(os.path.normpath(str(left)).rstrip("\\/")) == \
        os.path.normcase(os.path.normpath(str(right)).rstrip("\\/"))


def settled(state):
    return state["status"] in SETTLED and not state.get("compiling") and not state.get("domainReloadInProgress")


def describe(state):
    return (f"status={state['status']} playMode={state.get('playMode')} compiling={state.get('compiling')} "
            f"domainReloadInProgress={state.get('domainReloadInProgress')} codeLoadCount={state.get('codeLoadCount')}")


def editor_wait(context, timeout=LIMIT):
    """0 once settled for the stable window, UNFINISHED at the deadline, 2 for a missing CLI or rules file, another
    project or a disconnect."""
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
    deadline = started + min(timeout, LIMIT)
    polls = failures = 0
    state = failing_since = stable_since = last_failure = None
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
            if now - failing_since > disconnect:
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
        if remaining <= 0:
            last = describe(state) if state else f"还没有成功的查询，最后一次{last_failure}"
            print(f"未稳定，再发一次同一命令（{last}；查询 {polls} 次，失败 {failures} 次）")
            return UNFINISHED
        time.sleep(min(poll, remaining))
