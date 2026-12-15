"""workflow.py worktree-env: a real `git worktree add` of a fake main checkout; nothing is mocked."""

import contextlib
import io
import os
from pathlib import Path
import types
import unittest

from workflow_testing import MAIN_ENV, SKILLS, TempProjectTestCase, git_worktree, write_files
from workflow_lib import core, worktree_env

BINARY = "GameConfig/GenerateTool_Binary"
LINKS = worktree_env.SKILL_LINKS


def snapshot(root):
    """Every file outside .agents/runs and .git with its content."""
    root = Path(root)
    return {path.relative_to(root).as_posix(): path.read_bytes() for path in root.rglob("*")
            if path.is_file() and ".git" not in path.relative_to(root).parts[:1]
            and path.relative_to(root).parts[:2] != (".agents", "runs")}


class WorktreeEnvTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.main, self.worktree = git_worktree(self.tmp.name)

    def env(self, checkout=None, apply=False):
        """Runs `workflow.py worktree-env [--apply]`; returns exit code, report, item map and stdout."""
        import workflow
        output = io.StringIO()
        args = ["--project", str((checkout or self.worktree) / "GameUnity"), "worktree-env", *(["--apply"] if apply else [])]
        with contextlib.redirect_stdout(output):
            code = workflow.main(args)
        text = output.getvalue()
        report = core.read_json(Path(text.splitlines()[0].split("：", 1)[1]) / "report.json")
        step = report["steps"][0]
        result = step.get("result") or report.get("result") or {}
        items = {item["path"]: item for item in result.get("items", [])}
        return types.SimpleNamespace(code=code, report=report, step=step, result=result, items=items, out=text)

    def statuses(self, result):
        return {path: item["status"] for path, item in result.items.items()}

    def test_list_reports_every_missing_item_with_its_source_and_writes_nothing(self):
        before = snapshot(self.worktree)
        result = self.env()
        self.assertEqual(result.code, 0)
        self.assertEqual(self.statuses(result), {**{item.path: "missing" for item in worktree_env.ITEMS},
                                                 **{f"{LINKS}/{name}": "missing" for name in SKILLS}})
        sources = {path: item["source"] for path, item in result.items.items()}
        self.assertEqual(Path(sources["GameUnity/Tools/unity.exe"]), self.main / "GameUnity/Tools/unity.exe")
        self.assertEqual(Path(sources[f"{BINARY}/path_define.bat"]), self.worktree / BINARY / "path_define_tmp.bat")
        self.assertEqual(Path(sources[f"{LINKS}/alpha"]), self.worktree / ".agents/skills/alpha")
        self.assertIn("worktree-env --apply", result.out)
        self.assertNotIn("link_claude_skills.ps1", result.out)
        self.assertEqual(snapshot(self.worktree), before)

    def test_main_checkout_needs_nothing_and_writes_nothing(self):
        before = snapshot(self.main)
        for apply in (False, True):
            with self.subTest(apply=apply):
                result = self.env(self.main, apply)
                self.assertEqual(result.code, 0)
                self.assertTrue(result.result["mainCheckout"])
                self.assertIn("无需补齐", result.out)
                self.assertEqual(snapshot(self.main), before)

    def test_apply_fills_missing_keeps_existing_and_generates_path_define_from_template(self):
        write_files(self.worktree, {"GameUnity/Tools/unity.exe": "mine\n", f"{BINARY}/path_define.sh": "mine sh\n"})
        result = self.env(apply=True)
        self.assertEqual(result.code, 0)
        self.assertEqual(self.statuses(result), {
            "GameUnity/Tools/unity.exe": "present", "GameConfig/Tools/LubanTools": "copied",
            worktree_env.LAYOUTS: "copied", f"{BINARY}/path_define.bat": "copied",
            f"{BINARY}/path_define.sh": "present", **{f"{LINKS}/{name}": "linked" for name in SKILLS}})
        files = snapshot(self.worktree)
        self.assertEqual(files["GameUnity/Tools/unity.exe"], b"mine\n")
        self.assertEqual(files[f"{BINARY}/path_define.sh"], b"mine sh\n")
        self.assertEqual(files[f"{BINARY}/path_define.bat"], files[f"{BINARY}/path_define_tmp.bat"])
        self.assertIn(b"template bat", files[f"{BINARY}/path_define.bat"])  # 检出可能换成 CRLF，按本 checkout 模板字节比较
        for name in ("GameConfig/Tools/LubanTools/Luban/Luban.dll", "GameUnity/UserSettings/Layouts/default.dwlt"):
            self.assertEqual(files[name], MAIN_ENV[name].encode())
        for name in SKILLS:
            self.assertLinksHere(name)
        self.assertFalse(os.path.lexists(self.worktree / LINKS / "skill-creator"))
        self.assertFalse(os.path.lexists(self.worktree / LINKS / "mattpocock"))
        again = self.env(apply=True)
        self.assertEqual(set(self.statuses(again).values()), {"present"})
        self.assertEqual(snapshot(self.worktree), files)

    def assertLinksHere(self, name):
        """`.claude/skills/<name>` is a link that resolves to this worktree's `.agents/skills/<name>`."""
        entry = self.worktree / LINKS / name
        self.assertTrue(worktree_env.is_link(entry), entry)
        self.assertTrue(worktree_env.same_path(entry / "SKILL.md", self.worktree / ".agents/skills" / name / "SKILL.md"))

    def test_skill_entries_four_states_apply_fixes_each_and_leaves_the_rest(self):
        links = self.worktree / LINKS
        worktree_env.make_link(self.worktree / ".agents/skills/alpha", links / "alpha")  # present
        worktree_env.make_link(self.main / ".agents/skills/beta", links / "beta")  # elsewhere：指向主 checkout
        write_files(links, {"gamma/SKILL.md": "old copy\n", "gamma/stale.md": "stale\n",  # copy：脚本生成的旧副本
                            "notes.txt": "mine\n", "retired/SKILL.md": "retired\n"})  # 不对应任何技能
        sources = {root: snapshot(root / ".agents/skills") for root in (self.main, self.worktree)}
        before = snapshot(self.worktree)
        listed = self.env()
        self.assertEqual(listed.code, 0)
        skill_states = {f"{LINKS}/{name}": state for name, state in
                        (("alpha", "present"), ("beta", "elsewhere"), ("delta", "missing"), ("gamma", "copy"))}
        unrelated = {f"{LINKS}/notes.txt": "unrelated", f"{LINKS}/retired": "unrelated"}
        self.assertLessEqual({**skill_states, **unrelated}.items(), self.statuses(listed).items())
        self.assertNotIn(f"{LINKS}/skill-creator", listed.items)
        self.assertTrue(worktree_env.same_path(listed.items[f"{LINKS}/beta"]["target"], self.main / ".agents/skills/beta"))
        self.assertIn("worktree-env --apply", listed.out)
        self.assertEqual(snapshot(self.worktree), before)
        self.assertFalse(worktree_env.is_link(links / "gamma"))

        result = self.env(apply=True)
        self.assertEqual(result.code, 0)
        self.assertLessEqual({f"{LINKS}/alpha": "present", f"{LINKS}/beta": "relinked", f"{LINKS}/delta": "linked",
                              f"{LINKS}/gamma": "replaced", **unrelated}.items(), self.statuses(result).items())
        for name in SKILLS:
            self.assertLinksHere(name)
        self.assertFalse((links / "gamma/stale.md").exists())
        self.assertEqual({root: snapshot(root / ".agents/skills") for root in sources}, sources)  # 源技能目录不变
        self.assertEqual((links / "notes.txt").read_text(encoding="utf-8"), "mine\n")
        self.assertEqual((links / "retired/SKILL.md").read_text(encoding="utf-8"), "retired\n")
        again = self.env()
        self.assertEqual({path: state for path, state in self.statuses(again).items() if path.startswith(LINKS)},
                         {**{f"{LINKS}/{name}": "present" for name in SKILLS}, **unrelated})

    def test_skill_entry_that_is_a_file_is_left_for_manual_handling(self):
        write_files(self.worktree, {f"{LINKS}/alpha": "not a directory\n"})
        result = self.env(apply=True)
        self.assertEqual(result.code, 0)
        self.assertEqual(result.items[f"{LINKS}/alpha"]["status"], "manual")
        self.assertIn("手动移走后运行", result.out)
        self.assertEqual((self.worktree / LINKS / "alpha").read_text(encoding="utf-8"), "not a directory\n")

    def test_linked_skills_folder_is_not_written_through(self):
        write_files(self.main, {f"{LINKS}/alpha/SKILL.md": "main copy\n"})
        worktree_env.make_link(self.main / LINKS, self.worktree / LINKS)  # 整个 .claude/skills 指向主 checkout
        result = self.env(apply=True)
        self.assertEqual(result.code, 0)
        self.assertEqual({result.items[f"{LINKS}/{name}"]["status"] for name in SKILLS}, {"manual"})
        self.assertEqual([path.name for path in (self.main / LINKS).iterdir()], ["alpha"])
        self.assertEqual((self.main / LINKS / "alpha/SKILL.md").read_text(encoding="utf-8"), "main copy\n")

    def test_missing_source_is_blocked_and_the_rest_is_still_filled(self):
        (self.main / "GameUnity/Tools/unity.exe").unlink()
        listed = self.env()
        self.assertEqual(listed.items["GameUnity/Tools/unity.exe"]["status"], "source-missing")
        self.assertEqual((listed.code, listed.step["status"]), (2, "blocked"))
        result = self.env(apply=True)
        self.assertEqual((result.code, result.step["status"]), (2, "blocked"))
        self.assertIn("GameUnity/Tools/unity.exe", result.step["message"])
        self.assertEqual(result.items["GameConfig/Tools/LubanTools"]["status"], "copied")
        self.assertFalse((self.worktree / "GameUnity/Tools/unity.exe").exists())

    def test_running_editor_skips_layouts_with_a_hint(self):
        write_files(self.worktree, {"GameUnity/Temp/UnityLockfile": ""})
        result = self.env(apply=True)
        self.assertEqual(result.code, 0)
        self.assertEqual(result.items[worktree_env.LAYOUTS]["status"], "skipped")
        self.assertEqual(result.items["GameUnity/Tools/unity.exe"]["status"], "copied")
        self.assertFalse((self.worktree / worktree_env.LAYOUTS).exists())
        self.assertIn("关闭 Editor 后再运行", result.out)


if __name__ == "__main__":
    unittest.main()
