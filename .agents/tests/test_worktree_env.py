"""workflow.py worktree-env: a real `git worktree add` of a fake main checkout; nothing is mocked."""

import contextlib
import io
from pathlib import Path
import types
import unittest

from workflow_testing import MAIN_ENV, TempProjectTestCase, git_worktree, write_files
from workflow_lib import core, worktree_env

BINARY = "GameConfig/GenerateTool_Binary"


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
        self.assertEqual(self.statuses(result), {item.path: "missing" for item in worktree_env.ITEMS})
        sources = {path: item["source"] for path, item in result.items.items()}
        self.assertEqual(Path(sources["GameUnity/Tools/unity.exe"]), self.main / "GameUnity/Tools/unity.exe")
        self.assertEqual(Path(sources[f"{BINARY}/path_define.bat"]), self.worktree / BINARY / "path_define_tmp.bat")
        self.assertEqual(sources[".claude/skills"], worktree_env.LINK_COMMAND)
        self.assertIn("worktree-env --apply", result.out)
        self.assertIn("link_claude_skills.ps1", result.out)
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
            f"{BINARY}/path_define.sh": "present", ".claude/skills": "missing"})
        files = snapshot(self.worktree)
        self.assertEqual(files["GameUnity/Tools/unity.exe"], b"mine\n")
        self.assertEqual(files[f"{BINARY}/path_define.sh"], b"mine sh\n")
        self.assertEqual(files[f"{BINARY}/path_define.bat"], files[f"{BINARY}/path_define_tmp.bat"])
        self.assertIn(b"template bat", files[f"{BINARY}/path_define.bat"])  # 检出可能换成 CRLF，按本 checkout 模板字节比较
        for name in ("GameConfig/Tools/LubanTools/Luban/Luban.dll", "GameUnity/UserSettings/Layouts/default.dwlt"):
            self.assertEqual(files[name], MAIN_ENV[name].encode())
        self.assertFalse((self.worktree / ".claude/skills").exists())
        self.assertIn("link_claude_skills.ps1", result.out)
        again = self.env(apply=True)
        self.assertEqual(set(self.statuses(again).values()), {"present", "missing"})
        self.assertEqual(snapshot(self.worktree), files)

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
