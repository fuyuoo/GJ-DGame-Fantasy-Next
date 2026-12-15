"""Gitignored environment files a new worktree lacks: list them, or fill the missing ones with --apply.

The list is fixed here, not discovered. The main checkout is the first entry of `git worktree list --porcelain`.
`--apply` only fills missing items and never overwrites existing files.
"""

from __future__ import annotations

from collections import namedtuple
import os
from pathlib import Path
import shutil

from .core import blocked

APPLY_COMMAND = "python -X utf8 .agents/scripts/workflow.py worktree-env --apply"
LINK_COMMAND = "powershell -NoProfile -ExecutionPolicy Bypass -File .agents/scripts/link_claude_skills.ps1"
LAYOUTS = "GameUnity/UserSettings/Layouts"

# origin：main 从主 checkout 同路径复制；template 由本 checkout 已跟踪的 source 生成；link 只提示运行接入脚本。
# gate：门槛依赖它，缺了 verify --profile gate 首步 blocked；其余只提示。
Item = namedtuple("Item", "path origin source gate note")
ITEMS = (
    Item("GameUnity/Tools/unity.exe", "main", "GameUnity/Tools/unity.exe", True, "项目 Unity CLI，门槛与项目 MCP 依赖它"),
    Item("GameConfig/Tools/LubanTools", "main", "GameConfig/Tools/LubanTools", True, "导表与 workflow-unit-tests 依赖它"),
    Item(LAYOUTS, "main", LAYOUTS, False, "Editor 布局（Game 视图 1220×2656）"),
    Item("GameConfig/GenerateTool_Binary/path_define.bat", "template",
         "GameConfig/GenerateTool_Binary/path_define_tmp.bat", False, "缺了 luban apply 失败，validate、preview 查不出"),
    Item("GameConfig/GenerateTool_Binary/path_define.sh", "template",
         "GameConfig/GenerateTool_Binary/path_define_tmp.sh", False, "缺了 luban apply 失败，validate、preview 查不出"),
    Item(".claude/skills", "link", None, False, "Claude Code 项目技能入口"),
)


def main_checkout(run):
    completed = run.execute(["git", "worktree", "list", "--porcelain"], cwd=run.context.repo)
    worktrees = [line[len("worktree "):] for line in completed.stdout.splitlines() if line.startswith("worktree ")]
    if completed.returncode or not worktrees:
        blocked(f"git worktree list 失败（退出码 {completed.returncode}），无法确定主 checkout：{completed.stderr.strip()[:300]}")
    return Path(worktrees[0])


def same_path(a, b):
    return os.path.normcase(os.path.realpath(a)) == os.path.normcase(os.path.realpath(b))


def present(path):
    return path.is_file() or (path.is_dir() and any(path.iterdir()))


def inspect(run):
    """Main checkout and each item's state (present / missing / source-missing); items is None in the main checkout."""
    repo = run.context.repo
    main = main_checkout(run)
    if same_path(main, repo):
        return main, None
    items = []
    for item in ITEMS:
        source = {"main": main, "template": repo}.get(item.origin)
        source = source / item.source if source else None
        if present(repo / item.path):
            status = "present"
        else:
            status = "missing" if source is None or present(source) else "source-missing"
        items.append({"path": item.path, "status": status, "source": str(source) if source else LINK_COMMAND,
                      "gate": item.gate, "note": item.note})
    return main, items


def hint(entry):
    fix = LINK_COMMAND if entry["path"] == ".claude/skills" else APPLY_COMMAND
    return f"缺 {entry['path']}（{entry['note']}）：运行 {fix}"


def editor_running(run):
    return (run.context.project / "Temp" / "UnityLockfile").exists()


def sync(run, apply):
    """List every item; with `apply`, copy or generate the missing ones. Source missing is blocked."""
    main, items = inspect(run)
    if items is None:
        run.data["summary"] = f"当前就是主 checkout（{main}），无需补齐"
        return {"main": str(main), "mainCheckout": True, "items": []}
    running = editor_running(run)
    if apply:
        for entry in items:
            if entry["status"] != "missing" or entry["path"] == ".claude/skills":
                continue
            if entry["path"] == LAYOUTS and running:
                entry["status"] = "skipped"
                continue
            copy(Path(entry["source"]), run.context.repo / entry["path"])
            entry["status"] = "copied"
    lines = [f"{entry['status']:<14} {entry['path']}  ← {entry['source']}" for entry in items]
    if running and any(entry["path"] == LAYOUTS and entry["status"] in ("missing", "skipped") for entry in items):
        lines.append(f"本线 Editor 运行中（GameUnity/Temp/UnityLockfile 存在）：{'已跳过' if apply else '--apply 会跳过'} "
                     f"{LAYOUTS}，关闭 Editor 后再运行 {APPLY_COMMAND}")
    if not apply and any(entry["status"] == "missing" and entry["path"] != ".claude/skills" for entry in items):
        run.data["next"] = APPLY_COMMAND
    lines += [hint(entry) for entry in items if entry["path"] == ".claude/skills" and entry["status"] == "missing"]
    run.data["summary"] = "\n".join(lines)
    result = {"main": str(main), "mainCheckout": False, "editorRunning": running, "items": items}
    unresolved = [entry for entry in items if entry["status"] == "source-missing"]
    if unresolved:
        run.data["result"] = result
        blocked("来源缺失，无法补齐：\n" + "\n".join(f"{entry['path']} ← {entry['source']}" for entry in unresolved))
    return result


def copy(source, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    if source.is_dir():
        shutil.copytree(source, target, dirs_exist_ok=True)  # 目标不存在或为空目录，不会覆盖
    else:
        shutil.copy2(source, target)


def gate_check(run):
    """Read-only pre-check of the merge gate: blocked only when unity.exe or LubanTools is missing."""
    main, items = inspect(run)
    if items is None:
        return {"main": str(main), "mainCheckout": True}
    missing = [entry for entry in items if entry["status"] != "present"]
    required = [entry["path"] for entry in missing if entry["gate"]]
    if required:
        blocked(f"worktree 缺门槛依赖：{', '.join(required)}；先运行 {APPLY_COMMAND}")
    hints = [hint(entry) for entry in missing]
    if hints:
        run.data["summary"] = "\n".join(hints)
    return {"main": str(main), "mainCheckout": False, "hints": hints}
