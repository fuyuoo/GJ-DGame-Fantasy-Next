"""Workflow structure checks, validation profiles, process execution and report redaction."""

import json
import os
from pathlib import Path
import sys
import types
import unittest

from workflow_testing import TempProjectTestCase
from workflow_lib.core import Context, Run, WorkflowError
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
        run = types.SimpleNamespace(step=lambda name, function, required=True: steps.append(name))
        checks.verify(run, "pre-merge")
        self.assertEqual(steps, ["workflow-structure", "workflow-unit-tests",
                                 "shared-gameplay-redlines", "headless-replay",
                                 "merge-authority-build", "client-logic-tests"])

    def test_commit_profile_runs_only_structure_and_redlines(self):
        steps = []
        run = types.SimpleNamespace(step=lambda name, function, required=True: steps.append(name))
        checks.verify(run, "commit")
        self.assertEqual(steps, ["workflow-structure", "shared-gameplay-redlines"])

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


if __name__ == "__main__":
    unittest.main()
