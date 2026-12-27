"""workflow.py editor-open: start this checkout's Unity Editor (or adopt the running one) and wait until it has settled.

The Editor is the exact version in ProjectVersion.txt, so opening never upgrades the project. A first import can take
longer than one wait: exit 124 means send the same command again, which finds the running Editor and keeps waiting.
"""

from __future__ import annotations

from datetime import datetime
import os
from pathlib import Path
import re
import subprocess

from . import host
from .editor_wait import editor_wait, running_editor
from .wait import LIMIT

DETACHED = 0x00000008 | 0x00000200  # DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP
BREAKAWAY = 0x01000000  # CREATE_BREAKAWAY_FROM_JOB：调用方的作业对象结束时不带走 Editor；作业不允许时报拒绝访问


def editor_candidates(project):
    """Where this project's Editor version may be installed: standalone first, then the Hub directory."""
    text = (project / "ProjectSettings" / "ProjectVersion.txt").read_text(encoding="utf-8")
    version = re.search(r"^m_EditorVersion:\s*(\S+)", text, re.M)[1]
    programs = Path(os.environ.get("ProgramFiles", "C:/Program Files"))
    return [programs / f"Unity {version}" / "Editor" / "Unity.exe",
            programs / "Unity" / "Hub" / "Editor" / version / "Editor" / "Unity.exe"]


def launch(editor, project, log):
    """Start the Editor without inheriting this process's console or pipes; returns (process, outlives the caller's job)."""
    command = [str(editor), "-projectPath", str(project), "-logFile", str(log)]
    options = {"cwd": project, "stdin": subprocess.DEVNULL, "stdout": subprocess.DEVNULL, "stderr": subprocess.DEVNULL}
    try:
        return subprocess.Popen(command, creationflags=DETACHED | BREAKAWAY, **options), True
    except PermissionError:
        return subprocess.Popen(command, creationflags=DETACHED, **options), False


def editor_open(context, timeout=LIMIT):
    """editor-wait's exit codes; also 2 when the Editor is not installed, exits, or a batchmode Unity holds the project.
    The Editor count and free memory printed before a start are only a hint."""
    project = context.project
    cli = project / "Tools" / "unity.exe"
    if not cli.is_file():
        print(f"项目 CLI 不存在：{cli}；先运行 workflow.py worktree-env --apply")
        return 2
    try:
        processes = host.unity_processes()
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        print(f"查不到 Unity 进程，不启动：{type(exc).__name__}")
        return 2
    current = running_editor(project, processes)
    if current and current["batchmode"]:
        print(f"本工程正被 batchmode 的 Unity 占用（pid={current['pid']}），等它结束再打开")
        return 2
    if current:
        print(f"本线 Editor 已在运行：pid={current['pid']}", flush=True)
        return editor_wait(context, timeout, lambda: host.project_open(project) or running_editor(project) is not None)
    try:
        candidates = editor_candidates(project)
    except (OSError, TypeError):
        print(f"读不到 Unity 版本：{project / 'ProjectSettings' / 'ProjectVersion.txt'}")
        return 2
    editor = next((path for path in candidates if path.is_file()), None)
    if editor is None:
        print("没有安装本工程版本的 Unity，找过：" + "、".join(map(str, candidates)))
        return 2
    space = host.memory()
    print(f"启动前：全机 Unity {len(processes)} 个，空闲内存 {space['freeGB']} GB，提交余量 {space['commitGB']} GB", flush=True)
    log = project / "Logs" / f"editor-{datetime.now():%Y%m%d-%H%M%S}.log"
    log.parent.mkdir(exist_ok=True)
    try:
        process, independent = launch(editor, project, log)
    except OSError as exc:
        print(f"启动 Unity 失败：{exc}")
        return 2
    print(f"已启动 Editor：pid={process.pid}\n日志：{log}", flush=True)
    if not independent:
        print("当前环境不允许 Editor 脱离会话的作业对象：在主会话里运行本命令，子代理或会话结束时 Editor 可能被一起关掉",
              flush=True)
    return editor_wait(context, timeout, lambda: process.poll() is None or host.project_open(project), log=log)
