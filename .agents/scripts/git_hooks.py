#!/usr/bin/env python3
"""Optional Git hooks for this checkout: pre-commit runs `verify --profile commit`, pre-push runs `pre-merge`.

    python -X utf8 .agents/scripts/git_hooks.py install | uninstall | status

Never installed automatically. The hooks directory comes from `git rev-parse --git-path hooks`, so an existing
core.hooksPath is respected and never changed. Hooks without the marker line are never overwritten or removed.
Exit codes: 0 done, 2 refused to overwrite, not a Git repository or unsupported Python.
"""

from __future__ import annotations

import argparse
from pathlib import Path
import re
import subprocess
import sys

REPO = Path(__file__).resolve().parents[2]
MARKER = "# dgame-workflow-hook"
HOOKS = {"pre-commit": "commit", "pre-push": "pre-merge"}
EXEC = re.compile(r'^exec "([^"]+)"', re.M)


def hooks_dir():
    result = subprocess.run(["git", "rev-parse", "--git-path", "hooks"], cwd=REPO,
                            capture_output=True, text=True, encoding="utf-8")
    return REPO / result.stdout.strip() if result.returncode == 0 and result.stdout.strip() else None


def hook_text(profile):
    # 写安装时解释器的绝对路径：GUI 客户端的 PATH 里不一定有 3.11+。钩子的当前目录恒为仓库根。
    python = Path(sys.executable).resolve().as_posix()
    return (f"#!/bin/sh\n{MARKER}：由 .agents/scripts/git_hooks.py 安装，卸载用 "
            f"python -X utf8 .agents/scripts/git_hooks.py uninstall\n"
            f'exec "{python}" -X utf8 .agents/scripts/workflow.py verify --profile {profile}\n')


def ours(path):
    text = path.read_text(encoding="utf-8", errors="replace")
    return any(line.startswith(MARKER) for line in text.splitlines()), text


def state(path):
    if not path.is_file():
        return "未安装"
    marked, text = ours(path)
    if not marked:
        return "其他钩子"
    found = EXEC.search(text)
    return f"本脚本安装（{found[1] if found else '解释器未知'}）"


def install(directory):
    if sys.version_info < (3, 11):
        print(f"Workflow 需要 Python 3.11+，当前解释器 {sys.executable} 是 {sys.version.split()[0]}。", file=sys.stderr)
        return 2
    foreign = [name for name in HOOKS if (directory / name).is_file() and not ours(directory / name)[0]]
    if foreign:
        for name in foreign:
            print(f"拒绝覆盖：{directory / name} 不是本脚本安装的钩子。先自行合并或移走它再安装。", file=sys.stderr)
        return 2
    directory.mkdir(parents=True, exist_ok=True)
    for name, profile in HOOKS.items():
        path = directory / name
        path.write_text(hook_text(profile), encoding="utf-8", newline="\n")
        path.chmod(0o755)
        print(f"已安装 {path}：verify --profile {profile}")
    print("钩子检查的是工作区而非暂存区；未暂存的无关改动也可能让提交被拦，输出里有报告路径。")
    return 0


def uninstall(directory):
    for name in HOOKS:
        path = directory / name
        if not path.is_file():
            print(f"{name}：未安装")
        elif ours(path)[0]:
            path.unlink()
            print(f"已删除 {path}")
        else:
            print(f"{name}：其他钩子，保留 {path}")
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("action", choices=("install", "uninstall", "status"))
    args = parser.parse_args(argv)
    directory = hooks_dir()
    if directory is None:
        print(f"{REPO} 不在 Git 仓库里。", file=sys.stderr)
        return 2
    if args.action == "install":
        return install(directory)
    if args.action == "uninstall":
        return uninstall(directory)
    for name in HOOKS:
        print(f"{name}：{state(directory / name)}")
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(errors="backslashreplace")
    raise SystemExit(main())
