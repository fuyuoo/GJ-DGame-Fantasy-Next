"""Shared test support: puts workflow_lib on sys.path and gives each test a temporary Unity project."""

import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / ".agents" / "scripts"))

TEMPLATES = {"path_define_tmp.bat": "template bat\n", "path_define_tmp.sh": "template sh\n"}
# 主 checkout 里被 gitignore 的环境文件；path_define.bat 故意与模板不同，证明 worktree 用的是本 checkout 模板。
MAIN_ENV = {
    "GameUnity/Tools/unity.exe": "exe\n",
    "GameConfig/Tools/LubanTools/Luban/Luban.dll": "dll\n",
    "GameUnity/UserSettings/Layouts/default.dwlt": "layout\n",
    "GameConfig/GenerateTool_Binary/path_define.bat": "stale main bat\n",
    "GameConfig/GenerateTool_Binary/path_define.sh": "stale main sh\n",
}
# 已跟踪的项目技能；skill-creator 与没有顶层 SKILL.md 的 mattpocock 不算技能入口（与 link_claude_skills.ps1 相同筛选）。
SKILLS = ("alpha", "beta", "delta", "gamma")
TRACKED_SKILLS = {**{f".agents/skills/{name}/SKILL.md": f"{name} skill\n" for name in SKILLS},
                  ".agents/skills/alpha/references/guide.md": "alpha guide\n",
                  ".agents/skills/skill-creator/SKILL.md": "creator\n",
                  ".agents/skills/mattpocock/grill/SKILL.md": "grill\n"}


def write_files(root, files):
    for name, text in files.items():
        path = Path(root) / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")


def link_dir(link, target):
    """Directory link made the way link_claude_skills.ps1 does: Junction on Windows, symlink elsewhere."""
    link.parent.mkdir(parents=True, exist_ok=True)
    if os.name == "nt":
        import _winapi
        _winapi.CreateJunction(str(target), str(link))
    else:
        os.symlink(target, link, target_is_directory=True)


def git_worktree(root):
    """A fake main checkout (committed Unity skeleton, path_define templates and project skills, plus its ignored
    environment files) and a fresh `git worktree add` of it; returns (main, worktree)."""
    main, worktree = Path(root) / "main", Path(root) / "worktree"
    tracked = {f"GameUnity/{folder}/.keep": "" for folder in ("Assets", "Packages", "ProjectSettings")}
    tracked.update({f"GameConfig/GenerateTool_Binary/{name}": text for name, text in TEMPLATES.items()})
    tracked.update(TRACKED_SKILLS)
    write_files(main, tracked)
    git = ["git", "-c", "user.name=t", "-c", "user.email=t@t"]
    for args in (["init", "-q"], ["add", "-A"], ["commit", "-qm", "base"], ["worktree", "add", "-q", "--detach", worktree]):
        subprocess.run([*git, *map(str, args)], cwd=main, check=True, capture_output=True)
    write_files(main, MAIN_ENV)
    return main, worktree


class TempProjectTestCase(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)

    def project(self):
        root = Path(self.tmp.name)
        project = root / "GameUnity"
        for folder in ("Assets", "Packages", "ProjectSettings"):
            (project / folder).mkdir(parents=True)
        return project
