"""Approval plans: per-file fingerprints bind the export inputs and the production outputs."""

import subprocess
import unittest

from workflow_testing import TempProjectTestCase
from workflow_lib.core import Context, Run, WorkflowError
from workflow_lib import core
from workflow_lib import luban


class ApprovalFingerprintTests(TempProjectTestCase):
    def approval_context(self):
        """临时仓库：一个配置源文件、两端各一个 JSON 产物，供审批指纹用例使用。"""
        context = Context(self.project())
        for name in ("GameConfig/Datas/item.xlsx", "GameUnity/Configs/Json/item.json",
                     "GameServer/Configs/Json/item.json"):
            path = context.repo / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(name, encoding="utf-8")
        return context

    def preview_plan(self, context):
        result = core.make_plan(Run(context, "preview"), "luban", "export", {}, scope=luban.approval_scope("all"))
        return core.read_json(result["plan"])

    def blocked_message(self, context, plan):
        with self.assertRaises(WorkflowError) as raised:
            core.validate_plan(context, plan)
        self.assertEqual(raised.exception.status, "blocked")
        return str(raised.exception)

    def test_fingerprint_ignores_unrelated_files(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        (context.repo / "docs").mkdir()
        (context.repo / "docs/screenshot.png").write_bytes(b"png")
        core.validate_plan(context, plan)

    def test_fingerprint_ignores_office_lock_files(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        (context.repo / "GameConfig/Datas/~$item.xlsx").write_bytes(b"lock")
        core.validate_plan(context, plan)

    def test_fingerprint_ignores_new_commits(self):
        context = self.approval_context()
        git = lambda *args: subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@t", *args],
                                           cwd=context.repo, check=True, capture_output=True)
        git("init", "-q")
        git("add", "-A")
        git("commit", "-qm", "base")
        plan = self.preview_plan(context)
        git("commit", "-q", "--allow-empty", "-m", "next")
        core.validate_plan(context, plan)

    def test_fingerprint_blocks_changed_input(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        (context.repo / "GameConfig/Datas/item.xlsx").write_text("edited", encoding="utf-8")
        self.assertIn("修改 GameConfig/Datas/item.xlsx", self.blocked_message(context, plan))

    def test_fingerprint_blocks_added_and_deleted_outputs(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        json_dir = context.repo / "GameUnity/Configs/Json"
        (json_dir / "item.json").unlink()
        (json_dir / "extra.json").write_text("{}", encoding="utf-8")
        message = self.blocked_message(context, plan)
        self.assertIn("新增 GameUnity/Configs/Json/extra.json", message)
        self.assertIn("删除 GameUnity/Configs/Json/item.json", message)

    def test_fingerprint_lists_first_ten_changes(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        for index in range(12):
            (context.repo / f"GameConfig/Datas/new{index:02}.xlsx").write_text("x", encoding="utf-8")
        message = self.blocked_message(context, plan)
        self.assertEqual(message.count("新增 GameConfig/Datas/new"), 10)
        self.assertIn("new09.xlsx", message)
        self.assertNotIn("new10.xlsx", message)
        self.assertIn("还有 2 条", message)

    def test_plan_without_per_file_fingerprint_is_unsupported(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        old = {key: value for key, value in plan.items() if key != "fingerprint"}
        old.update(schemaVersion=1, worktree="0" * 64, inputs={})
        self.assertIn("Unsupported plan schema", self.blocked_message(context, old))


if __name__ == "__main__":
    unittest.main()
