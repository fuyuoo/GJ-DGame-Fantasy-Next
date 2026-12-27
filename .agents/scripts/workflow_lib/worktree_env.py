"""Gitignored environment files a new worktree lacks: list them, or fill the missing ones with --apply.

The file list is fixed here; project skill entries follow `.agents/skills/`. The main checkout is the first entry of
`git worktree list --porcelain`. `--apply` only fills missing files and never overwrites them; under `.claude/skills/`
it also replaces old copies and links to another checkout with links to this checkout's skills.
"""

from __future__ import annotations

from collections import namedtuple
import os
from pathlib import Path
import shutil

from .checks import AUXILIARY_SKILLS
from .core import blocked

APPLY_COMMAND = "python -X utf8 .agents/scripts/workflow.py worktree-env --apply"
LAYOUTS = "GameUnity/UserSettings/Layouts"
SKILLS = ".agents/skills"
SKILL_LINKS = ".claude/skills"
SKILL_NOTE = "Claude Code 项目技能入口"
# 技能入口状态 → 门槛提示；present、unrelated 不提示。
LINK_PROBLEMS = {"missing": "缺失", "copy": "是旧副本", "elsewhere": "指向别的 checkout", "manual": "需手动处理"}
RELINKED = {"missing": "linked", "elsewhere": "relinked", "copy": "replaced"}

# origin：main 从主 checkout 同路径复制；template 由本 checkout 已跟踪的 source 生成。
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
)


def list_worktrees(run):
    """Every worktree of this repository, the main checkout first."""
    completed = run.execute(["git", "worktree", "list", "--porcelain"], cwd=run.context.repo)
    worktrees = [line[len("worktree "):] for line in completed.stdout.splitlines() if line.startswith("worktree ")]
    if completed.returncode or not worktrees:
        blocked(f"git worktree list 失败（退出码 {completed.returncode}），无法确定主 checkout：{completed.stderr.strip()[:300]}")
    return [Path(worktree) for worktree in worktrees]


def same_path(a, b):
    return os.path.normcase(os.path.realpath(a)) == os.path.normcase(os.path.realpath(b))


def present(path):
    return path.is_file() or (path.is_dir() and any(path.iterdir()))


def is_link(path):
    """Symlink or Windows junction (os.readlink reads both)."""
    try:
        os.readlink(path)
    except (OSError, ValueError):
        return False
    return True


def skill_names(repo):
    """The skill-entry filter (link_claude_skills.ps1 mirrors it): directories with SKILL.md under .agents/skills,
    except AUXILIARY_SKILLS."""
    root = repo / SKILLS
    return sorted(path.name for path in root.iterdir()
                  if path.is_dir() and path.name not in AUXILIARY_SKILLS and (path / "SKILL.md").is_file())


def skill_items(repo):
    """One entry per skill (present / missing / copy / elsewhere / manual), plus unrelated entries under .claude/skills."""
    links = repo / SKILL_LINKS
    names = skill_names(repo)
    shared = is_link(links)  # 整个 .claude/skills 是链接时，里面的条目属于别处，一概不动
    items = []
    for name in names:
        path, source = links / name, repo / SKILLS / name
        if shared:
            status = "manual"
        elif is_link(path):
            status = "present" if same_path(path, source) else "elsewhere"
        elif path.is_dir():
            status = "copy"
        else:
            status = "manual" if os.path.lexists(path) else "missing"
        entry = {"path": f"{SKILL_LINKS}/{name}", "origin": "link", "status": status, "source": str(source),
                 "gate": False, "note": SKILL_NOTE}
        if status == "elsewhere":
            entry["target"] = os.path.realpath(path)
        items.append(entry)
    if links.is_dir():
        items += [{"path": f"{SKILL_LINKS}/{path.name}", "origin": "unrelated", "status": "unrelated", "source": "",
                   "gate": False, "note": "不对应任何技能，不处理"}
                  for path in sorted(links.iterdir()) if path.name not in names]
    return items


def inspect(run):
    """Main checkout and each item's state; items is None in the main checkout."""
    repo = run.context.repo
    main = list_worktrees(run)[0]
    if same_path(main, repo):
        return main, None
    items = []
    for item in ITEMS:
        source = (main if item.origin == "main" else repo) / item.source
        if present(repo / item.path):
            status = "present"
        else:
            status = "missing" if present(source) else "source-missing"
        items.append({"path": item.path, "origin": item.origin, "status": status,
                      "source": str(source), "gate": item.gate, "note": item.note})
    return main, items + skill_items(repo)


def hint(entry):
    if entry["origin"] != "link":
        return f"缺 {entry['path']}（{entry['note']}）：运行 {APPLY_COMMAND}"
    problem = LINK_PROBLEMS[entry["status"]]
    action = "手动移走后运行" if entry["status"] == "manual" else "运行"
    return f"{entry['path']} {problem}（{entry['note']}）：{action} {APPLY_COMMAND}"


def editor_running(run):
    return (run.context.project / "Temp" / "UnityLockfile").exists()


def relink(path, source, status):
    """missing 建链接；elsewhere 先删链接本身；copy 先确认是普通目录、不是链接，再删副本目录。"""
    if status == "elsewhere":  # 只删链接，不碰它指向的目录
        if os.name == "nt":
            os.rmdir(path)
        else:
            os.unlink(path)
    elif status == "copy":
        if is_link(path) or not path.is_dir():
            return "manual"
        shutil.rmtree(path)
    make_link(source, path)
    return RELINKED[status]


def make_link(source, path):
    """Directory link path → source: a Junction on Windows (no admin rights, same as link_claude_skills.ps1),
    a symlink elsewhere."""
    path.parent.mkdir(parents=True, exist_ok=True)
    if os.name == "nt":
        import _winapi
        _winapi.CreateJunction(str(source), str(path))
    else:
        os.symlink(source, path, target_is_directory=True)


def sync(run, apply):
    """List every item; with `apply`, copy or generate the missing files and fix skill entries. Source missing is blocked."""
    main, items = inspect(run)
    if items is None:
        run.data["summary"] = f"当前就是主 checkout（{main}），无需补齐"
        return {"main": str(main), "mainCheckout": True, "items": []}
    repo = run.context.repo
    running = editor_running(run)
    if apply:
        for entry in items:
            if entry["origin"] == "link" and entry["status"] in RELINKED:
                entry["status"] = relink(repo / entry["path"], Path(entry["source"]), entry["status"])
            elif entry["origin"] in ("main", "template") and entry["status"] == "missing":
                if entry["path"] == LAYOUTS and running:
                    entry["status"] = "skipped"
                    continue
                copy(Path(entry["source"]), repo / entry["path"])
                entry["status"] = "copied"
    lines = []
    for entry in items:
        origin = f"← {entry['source']}" if entry["source"] else f"（{entry['note']}）"
        target = f"（现指向 {entry['target']}）" if entry["status"] == "elsewhere" else ""
        lines.append(f"{entry['status']:<14} {entry['path']}  {origin}{target}")
    if running and any(entry["path"] == LAYOUTS and entry["status"] in ("missing", "skipped") for entry in items):
        lines.append(f"本线 Editor 运行中（GameUnity/Temp/UnityLockfile 存在）：{'已跳过' if apply else '--apply 会跳过'} "
                     f"{LAYOUTS}，关闭 Editor 后再运行 {APPLY_COMMAND}")
    if not apply and any(entry["status"] in RELINKED for entry in items):
        run.data["next"] = APPLY_COMMAND
    lines += [hint(entry) for entry in items if entry["status"] == "manual"]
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
    missing = [entry for entry in items if entry["status"] not in ("present", "unrelated")]
    required = [entry["path"] for entry in missing if entry["gate"]]
    if required:
        blocked(f"worktree 缺门槛依赖：{', '.join(required)}；先运行 {APPLY_COMMAND}")
    hints = [hint(entry) for entry in missing]
    if hints:
        run.data["summary"] = "\n".join(hints)
    return {"main": str(main), "mainCheckout": False, "hints": hints}
