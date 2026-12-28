"""workflow.py editor-quit: ask this checkout's Unity Editor to quit and wait until its process is gone.

`editor quit` replies before the Editor exits, so a command chained after it would still meet the old process. The CLI
refuses while an open scene or prefab has unsaved changes; that refusal is printed and nothing is saved here. It does
not check other assets (ScriptableObject, material): save those before quitting.
No report directory, no lock.
"""

from __future__ import annotations

import subprocess
import time

from . import host
from .editor_wait import cli_error, failure, query, running_editor
from .wait import LIMIT, UNFINISHED

POLL_SECONDS = 2
REQUEST_SECONDS = 60


def editor_quit(context, timeout=LIMIT):
    """0 once no Editor has the project open, 2 when the quit is refused or cannot be sent, UNFINISHED when the
    process is still there at the deadline."""
    project = context.project
    try:
        current = running_editor(project)
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        print(f"查不到 Unity 进程，没有发退出：{type(exc).__name__}")
        return 2
    if current is None:
        if host.project_open(project):
            print("工程被一个认不出来的 Unity 进程占用，没有发退出；看 workflow.py host")
            return 2
        print("本线 Editor 没有打开")
        return 0
    if current["batchmode"]:
        print(f"本工程正被 batchmode 的 Unity 占用（pid={current['pid']}），没有发退出，等它自己结束")
        return 2
    cli = project / "Tools" / "unity.exe"
    if not cli.is_file():
        print(f"项目 CLI 不存在：{cli}；先运行 workflow.py worktree-env --apply")
        return 2
    started = time.monotonic()
    deadline = started + min(timeout, LIMIT)
    code, output = query(cli, project, REQUEST_SECONDS, ("editor", "quit"))
    if code:  # None 是命令没返回，退出请求可能已经送到，接着看进程
        print(f"Editor 没有退出（pid={current['pid']}）：{cli_error(output)[1] or failure(code, output)}")
        return 2
    while True:
        try:
            left = running_editor(project)
        except (OSError, ValueError, subprocess.SubprocessError):
            left = current  # 这次没查到，不当作已退出
        now = time.monotonic()
        if left is None and not host.project_open(project):  # 正在退出的进程可能已读不到命令行，但还占着工程
            print(f"Editor 已退出：pid={current['pid']}，用时 {round(now - started)} 秒")
            return 0
        if now >= deadline:
            print(f"Editor 还没退出：pid={current['pid']}，已等 {round(now - started)} 秒。退出可能因为期间又有未保存的改动而取消，"
                  "看 Editor 日志；要接着等就再发一次同一命令")
            return UNFINISHED
        time.sleep(min(POLL_SECONDS, deadline - now))
