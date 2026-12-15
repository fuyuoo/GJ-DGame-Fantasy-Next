"""Approval plans: per-file fingerprints bind the export inputs and the production outputs."""

import os
from pathlib import Path
import subprocess
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase, windows_replace_error
from workflow_lib.core import Context, Run, WorkflowError, read_json, write_json
from workflow_lib import approval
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

    def plan_file(self, context):
        return approval.make_plan(Run(context, "preview"), {}, luban.approval_scope("all"), preview=None)["plan"]

    def preview_plan(self, context):
        return read_json(self.plan_file(context))

    def blocked_message(self, action):
        with self.assertRaises(WorkflowError) as raised:
            action()
        self.assertEqual(raised.exception.status, "blocked")
        return str(raised.exception)

    def validate_message(self, context, plan):
        return self.blocked_message(lambda: approval.validate_plan(context, plan))

    def test_fingerprint_ignores_unrelated_files(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        (context.repo / "docs").mkdir()
        (context.repo / "docs/screenshot.png").write_bytes(b"png")
        approval.validate_plan(context, plan)

    def test_fingerprint_ignores_office_lock_files(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        (context.repo / "GameConfig/Datas/~$item.xlsx").write_bytes(b"lock")
        approval.validate_plan(context, plan)

    def test_fingerprint_ignores_new_commits(self):
        context = self.approval_context()
        git = lambda *args: subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@t", *args],
                                           cwd=context.repo, check=True, capture_output=True)
        git("init", "-q")
        git("add", "-A")
        git("commit", "-qm", "base")
        plan = self.preview_plan(context)
        git("commit", "-q", "--allow-empty", "-m", "next")
        approval.validate_plan(context, plan)

    def test_fingerprint_blocks_changed_input(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        (context.repo / "GameConfig/Datas/item.xlsx").write_text("edited", encoding="utf-8")
        self.assertIn("修改 GameConfig/Datas/item.xlsx", self.validate_message(context, plan))

    def test_fingerprint_blocks_added_and_deleted_outputs(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        json_dir = context.repo / "GameUnity/Configs/Json"
        (json_dir / "item.json").unlink()
        (json_dir / "extra.json").write_text("{}", encoding="utf-8")
        message = self.validate_message(context, plan)
        self.assertIn("新增 GameUnity/Configs/Json/extra.json", message)
        self.assertIn("删除 GameUnity/Configs/Json/item.json", message)

    def test_fingerprint_lists_first_ten_changes(self):
        context = self.approval_context()
        plan = self.preview_plan(context)
        for index in range(12):
            (context.repo / f"GameConfig/Datas/new{index:02}.xlsx").write_text("x", encoding="utf-8")
        message = self.validate_message(context, plan)
        self.assertEqual(message.count("新增 GameConfig/Datas/new"), 10)
        self.assertIn("new09.xlsx", message)
        self.assertNotIn("new10.xlsx", message)
        self.assertIn("还有 2 条", message)

    def test_version_2_plan_is_blocked_and_asks_for_a_new_preview(self):
        context = self.approval_context()
        path = self.plan_file(context)
        old = read_json(path)
        old.update(schemaVersion=2, kind="luban", command="export", risk="normal")
        write_json(path, old)
        message = self.blocked_message(
            lambda: approval.approve(Run(context, "approve"), path, "feature-build #1", "unit test"))
        self.assertIn("luban preview", message)

    def test_approval_requires_approver_and_reason(self):
        context = self.approval_context()
        path = self.plan_file(context)
        for by, reason in (("", "unit test"), ("feature-build #1", " ")):
            with self.subTest(by=by, reason=reason):
                message = self.blocked_message(lambda: approval.approve(Run(context, "approve"), path, by, reason))
                self.assertIn("--by", message)
                self.assertIn("--reason", message)

    def test_drive_path_rewritten_by_git_bash_is_blocked(self):
        context = self.approval_context()
        path = self.plan_file(context)
        for by, reason in (("feature-build #1", "C:/Program Files/Git/feature-build #1"),
                           ("C:/Program Files/Git/feature-build #1", "feature-build #1"),
                           ("D:\\x", "feature-build #1")):
            with self.subTest(by=by, reason=reason):
                message = self.blocked_message(lambda: approval.approve(Run(context, "approve"), path, by, reason))
                self.assertIn("Git Bash", message)
                self.assertIn("去掉开头的 /", message)

    def test_entry_name_approver_is_recorded(self):
        context = self.approval_context()
        for by in ("feature-build #156", "对话 #59", "feature-build"):
            with self.subTest(by=by):
                result = approval.approve(Run(context, "approve"), self.plan_file(context), by, "feature-build #1")
                recorded = read_json(result["approval"])
                self.assertEqual((recorded["approvedBy"], recorded["reason"]), (by, "feature-build #1"))

    def test_approver_other_than_entry_name_is_blocked(self):
        context = self.approval_context()
        path = self.plan_file(context)
        for by in ("fuyuoo", "someone #1", "repo-maintain #156"):
            with self.subTest(by=by):
                message = self.blocked_message(
                    lambda: approval.approve(Run(context, "approve"), path, by, "feature-build #1"))
                self.assertIn("入口名", message)
                self.assertIn('--by "feature-build #156"', message)
                self.assertIn("repo-maintain 中经用户在对话里确认的导表写 对话 #<号>", message)

    def test_plan_and_approval_writes_are_not_retried(self):
        """报告替换的占用重试不扩到计划与审批：同样的 WinError 32 只尝试一次、不等待，直接抛出。"""
        context = self.approval_context()
        path = self.plan_file(context)
        actions = {
            "preview.json": lambda run: approval.make_plan(run, {}, luban.approval_scope("all"), preview=None),
            "approval.json": lambda run: approval.approve(run, path, "feature-build #1", "unit test"),
        }
        real = os.replace
        for name, action in actions.items():
            with self.subTest(name):
                run = Run(context, "approval-replace")
                attempts = []

                def replace(source, target):
                    if Path(target).name == name:
                        attempts.append(target)
                        raise windows_replace_error(PermissionError, 32, target, source)
                    return real(source, target)

                with mock.patch.object(core.os, "replace", side_effect=replace), \
                        mock.patch.object(core.time, "sleep") as sleep:
                    with self.assertRaises(PermissionError):
                        action(run)
                self.assertEqual(len(attempts), 1)
                sleep.assert_not_called()
                self.assertFalse((run.path / name).exists())


if __name__ == "__main__":
    unittest.main()
