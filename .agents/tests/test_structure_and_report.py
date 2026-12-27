"""Workflow structure checks, validation profiles, process execution and report redaction."""

import contextlib
import json
import os
from pathlib import Path
import shutil
import sys
import types
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase, windows_replace_error
from workflow_lib.core import Context, Run, WorkflowError, read_json
from workflow_lib import core
from workflow_lib import checks


class StructureAndReportTests(TempProjectTestCase):
    def test_wrong_project_is_blocked(self):
        with self.assertRaises(WorkflowError) as raised:
            Context(Path(self.tmp.name) / "Other")
        self.assertEqual(raised.exception.status, "blocked")

    def test_new_source_missing_from_solution_is_blocked(self):
        project = self.project()
        (project / "Assets/NewSource.cs").write_text("class NewSource {}", encoding="utf-8")
        (project / "Game.csproj").write_text("<Project></Project>", encoding="utf-8")
        (project / "GameUnity.sln").write_text(
            'Project("{FAKE}") = "Game", "Game.csproj", "{GAME}"\nEndProject\n', encoding="utf-8")
        with self.assertRaises(WorkflowError) as raised:
            checks.solution_inputs(Context(project))
        self.assertEqual(raised.exception.status, "blocked")

    def test_sources_unity_does_not_import_are_not_expected_in_solution(self):
        project = self.project()
        for folder in ("Assets/SourceGenerator~/Common", "Assets/.hidden"):
            (project / folder).mkdir(parents=True)
            (project / folder / "Ignored.cs").write_text("class Ignored {}", encoding="utf-8")
        (project / "Assets/Listed.cs").write_text("class Listed {}", encoding="utf-8")
        (project / "Game.csproj").write_text(
            '<Project><ItemGroup><Compile Include="Assets\\Listed.cs" /></ItemGroup></Project>', encoding="utf-8")
        (project / "GameUnity.sln").write_text(
            'Project("{FAKE}") = "Game", "Game.csproj", "{GAME}"\nEndProject\n', encoding="utf-8")
        self.assertEqual(checks.solution_inputs(Context(project)), {"projects": 1, "sources": 1})

    def test_editor_identity_evidence_redacts_raw_process_arguments(self):
        sample = {"processId": 123, "projectPath": "/repo/GameUnity",
                  "CommandLine": 'Unity.exe -projectPath "/repo/GameUnity" -credential example-only'}
        self.assertEqual(core.redact(sample)["CommandLine"], "[REDACTED]")
        records = json.dumps(sample) + "\n" + json.dumps(sample)
        for line in core.redact(records).splitlines():
            result = json.loads(line)
            self.assertEqual(result["projectPath"], sample["projectPath"])
            self.assertNotIn("example-only", result["CommandLine"])

    def test_timeout_is_blocked(self):
        run = Run(Context(self.project()), "timeout-test")
        with self.assertRaises(WorkflowError) as raised:
            run.execute([sys.executable, "-c", "import time; time.sleep(0.2)"], timeout=0.01)
        self.assertEqual(raised.exception.status, "blocked")

    def test_child_process_does_not_wait_for_input(self):
        """父进程的标准输入一直打开（如交互终端），子进程读输入也要立即结束，不卡到超时。"""
        run = Run(Context(self.project()), "stdin-test")
        read_end, write_end = os.pipe()
        saved = os.dup(0)
        os.dup2(read_end, 0)
        try:
            result = run.execute([sys.executable, "-c", "import sys; print(repr(sys.stdin.read()))"], timeout=10)
        finally:
            os.dup2(saved, 0)
            for fd in (saved, read_end, write_end):
                os.close(fd)
        self.assertEqual(result.stdout.strip(), "''")

    def test_code_profile_runs_structure_tests_and_build(self):
        context = Context(self.project())
        calls = []

        class FakeRun:
            def __init__(self):
                self.context = context
                self.steps = []

            def step(self, name, function, required=True):
                calls.append(name)
                self.steps.append(name)
                function()
                return {"name": name, "status": "passed", "required": required}

        run = FakeRun()
        original = checks.structure, checks.unit_tests, checks.build
        try:
            checks.structure = lambda context: {"ok": True}
            checks.unit_tests = lambda run: {"tests": 1}
            checks.build = lambda run: {"built": True}
            checks.verify(run, "code")
        finally:
            checks.structure, checks.unit_tests, checks.build = original
        self.assertEqual(calls, ["workflow-structure", "workflow-unit-tests", "solution-build"])

    def test_pre_merge_profile_scans_redlines_before_headless_replay(self):
        steps = []

        def step(name, function, required=True):
            steps.append(name)
            return {"name": name, "status": "passed"}

        checks.verify(types.SimpleNamespace(step=step), "pre-merge")
        self.assertEqual(steps, ["workflow-structure", "workflow-unit-tests",
                                 "shared-gameplay-redlines", "python-unused", "headless-replay",
                                 "merge-authority-build", "deployment-config-check", "client-logic-tests"])

    def test_commit_profile_runs_only_structure_redlines_and_python_unused(self):
        steps = []
        run = types.SimpleNamespace(step=lambda name, function, required=True: steps.append(name))
        checks.verify(run, "commit")
        self.assertEqual(steps, ["workflow-structure", "shared-gameplay-redlines", "python-unused"])

    def test_project_skills_are_discovered_without_auxiliary_or_nested_skills(self):
        context = Context(self.project())
        skills = context.scripts.parent / "skills"
        for name in ("feature-build", "skill-creator", "mattpocock/tdd", "notes"):
            (skills / name).mkdir(parents=True)
        for name in ("feature-build", "skill-creator", "mattpocock/tdd"):
            (skills / name / "SKILL.md").write_text("---\nname: x\n---\n", encoding="utf-8")
        self.assertEqual(checks.project_skills(context), ("feature-build",))

    def test_client_parity_reports_mcp_rule_and_invocation_drift(self):
        context = Context(self.project())
        repo = context.repo
        (repo / "GameServer").mkdir()
        for folder in ("", "GameUnity", "GameServer"):
            (repo / folder / "AGENTS.md").write_text("# rules\n", encoding="utf-8")
            (repo / folder / "CLAUDE.md").write_text("@AGENTS.md\n", encoding="utf-8")
        (repo / ".mcp.json").write_text('{"mcpServers": {"luban": {}, "rider": {}}}', encoding="utf-8")
        (repo / ".codex").mkdir()
        (repo / ".codex/config.toml").write_text("[mcp_servers.luban]\ncommand = 'python'\n", encoding="utf-8")
        skill = context.scripts.parent / "skills/feature-build"
        (skill / "agents").mkdir(parents=True)
        (skill / "SKILL.md").write_text("---\nname: feature-build\ndisable-model-invocation: true\n---\n",
                                        encoding="utf-8")
        (skill / "agents/openai.yaml").write_text("policy:\n  allow_implicit_invocation: false\n", encoding="utf-8")
        self.assertEqual(len(checks.client_parity(context, ("feature-build",))), 1)  # 只有 rider 不一致

        (repo / "GameServer/CLAUDE.md").write_text("@AGENTS.md\n额外说明\n", encoding="utf-8")
        (skill / "agents/openai.yaml").write_text("policy:\n  allow_implicit_invocation: true\n", encoding="utf-8")
        errors = checks.client_parity(context, ("feature-build",))
        self.assertEqual(len(errors), 3)
        self.assertTrue(any("CLAUDE.md" in error for error in errors))
        self.assertTrue(any("feature-build" in error for error in errors))


class ReportReplaceTests(TempProjectTestCase):
    """Run.save 只对 report.json 的原子替换在 Windows 占用错误码（5/32/33）上有界重试（#264 第 2 项）。"""

    def setUp(self):
        super().setUp()
        self.context = Context(self.project())

    def new_run(self):
        run = Run(self.context, "report-test")
        return run, run.path / "report.json"

    @contextlib.contextmanager
    def faulty_replace(self, report, error=None, failures=0, skip=0):
        """report.json 的替换先真实成功 skip 次，再抛 failures 次 error（每次记下此刻磁盘上的旧报告），之后真实替换。"""
        real = os.replace
        fake = types.SimpleNamespace(attempts=0, seen=[])

        def replace(source, target):
            if Path(target) == report:
                fake.attempts += 1
                if skip < fake.attempts <= skip + failures:
                    fake.seen.append(json.loads(report.read_text(encoding="utf-8")))
                    raise error
            return real(source, target)

        with mock.patch.object(core.os, "replace", side_effect=replace), \
                mock.patch.object(core.time, "sleep") as sleep:
            fake.sleep = sleep
            yield fake

    def delays(self, fake):
        return [call.args[0] for call in fake.sleep.call_args_list]

    def test_busy_replace_recovers_with_complete_redacted_report(self):
        for code in core.REPLACE_BUSY_WINERRORS:
            with self.subTest(winerror=code):
                run, report = self.new_run()
                before = read_json(report)
                running = []

                def work():
                    running.append(read_json(report)["steps"][-1])
                    return {"token": "example-only", "count": 1}

                with self.faulty_replace(report, windows_replace_error(PermissionError, code, report), failures=2) as fake:
                    run.step("work", work)
                self.assertEqual(len(running), 1)  # 业务步骤只执行一次
                self.assertEqual((running[0]["name"], running[0]["status"]), ("work", "blocked"))  # 运行中可见当前步骤
                self.assertEqual(fake.seen, [before, before])  # 失败时旧报告仍是完整 JSON
                self.assertEqual(fake.attempts, 4)  # 步骤开始 3 次（2 次失败），结束 1 次
                self.assertEqual(len(fake.sleep.call_args_list), 2)
                step = read_json(report)["steps"][0]
                self.assertEqual((step["status"], step["result"]), ("passed", {"token": "[REDACTED]", "count": 1}))
                self.assertNotIn("example-only", report.read_text(encoding="utf-8"))
                self.assertFalse(report.with_suffix(".json.tmp").exists())

    def test_persistent_busy_replace_raises_original_error_and_keeps_old_report(self):
        for code in (5, 32):
            with self.subTest(winerror=code):
                run, report = self.new_run()
                before = read_json(report)
                error = windows_replace_error(PermissionError, code, report)
                run.data["status"] = "changed"
                with self.faulty_replace(report, error, failures=100) as fake:
                    with self.assertRaises(PermissionError) as raised:
                        run.save()
                self.assertEqual(fake.attempts, 6)  # 技术常量：最多替换 6 次
                self.assertEqual(len(self.delays(fake)), 5)
                self.assertAlmostEqual(sum(self.delays(fake)), 3.1)  # 技术常量：累计等待 3.1 秒
                exc = raised.exception
                self.assertEqual((exc.winerror, exc.filename, exc.filename2),
                                 (code, str(report) + ".tmp", str(report)))
                self.assertEqual(str(exc), str(error))  # 原样抛出，不改写成“被占用”
                self.assertEqual(read_json(report), before)

    def test_other_errors_raise_at_once(self):
        cases = {  # 名称: (布置故障，返回 os.replace 要抛的错误；故障是否出在 os.replace)
            "unrelated replace error": (lambda run, report: windows_replace_error(FileNotFoundError, 3, report), True),
            "temporary file write": (lambda run, report: report.with_suffix(".json.tmp").mkdir(), False),
            "report directory": (lambda run, report: (shutil.rmtree(run.path), run.path.write_text("x")), False),
        }
        for name, (arrange, at_replace) in cases.items():
            with self.subTest(name):
                run, report = self.new_run()
                error = arrange(run, report)
                with self.faulty_replace(report, error, failures=1 if at_replace else 0) as fake:
                    with self.assertRaises(OSError):
                        run.save()
                self.assertEqual(fake.attempts, 1 if at_replace else 0)
                fake.sleep.assert_not_called()

    def test_failed_save_at_step_end_does_not_rerun_the_step(self):
        run, report = self.new_run()
        calls = []
        with self.faulty_replace(report, windows_replace_error(FileNotFoundError, 3, report), failures=1, skip=1) as fake:
            with self.assertRaises(FileNotFoundError):
                run.step("work", lambda: calls.append(1))
        self.assertEqual((calls, fake.attempts), ([1], 2))
        fake.sleep.assert_not_called()

    def test_report_without_faults_is_replaced_once_per_save(self):
        run, report = self.new_run()
        with self.faulty_replace(report) as fake:
            run.step("work", lambda: None)
            self.assertEqual(run.finish(), 0)
        self.assertEqual(fake.attempts, 3)  # 步骤开始、步骤结束、终态各一次
        fake.sleep.assert_not_called()
        self.assertEqual(read_json(report)["status"], "passed")


if __name__ == "__main__":
    unittest.main()
