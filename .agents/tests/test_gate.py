"""Merge gate (verify --profile gate): external tools replaced by a fake executor; git stays real."""

import contextlib
import io
import json
from pathlib import Path
import shutil
import subprocess
import types
import unittest
from unittest import mock

from workflow_testing import MAIN_ENV, TempProjectTestCase, git_worktree, write_files
from workflow_lib import core, gate, worktree_env

REAL_EXECUTE = core.Run.execute
EDITOR_ASSEMBLY = "DGame.Tooling.Editor.Tests"
GATE_ENV = ("GameUnity/Tools/", "GameConfig/Tools/LubanTools/")


def ndjson(*records):
    return "\n".join(json.dumps(record) for record in records)


def listed(assembly, *names):
    return ndjson(*({"FullName": name, "Mode": "x", "Assembly": assembly, "Explicit": False} for name in names))


class FakeTools:
    """Answers dotnet, unittest, Unity CLI and pwsh by command; responses override the passing defaults."""

    KEYS = ("script recompile_status", "script recompile", "editor status", "test status",
            "test list --mode editor", "test list --mode playmode", "test run", "Run-UnityOnline.ps1",
            "Server.sln", "unittest", "GameHeadless", "MergeAuthority.csproj", "GameClientTests")

    def __init__(self, project, **responses):
        self.calls = []
        self.defaults = {
            "editor status": (0, {"status": "ready", "projectPath": str(project), "domainReloadInProgress": False}),
            "test status": (0, {"status": "completed"}),
            "script recompile": (0, {"status": "compiling"}),
            "script recompile_status": (0, {"status": "completed", "failed": False, "errors": [],
                                            "compilationFailed": False}),
            "test list --mode editor": (0, listed(EDITOR_ASSEMBLY, "A.One", "A.Two")),
            "test list --mode playmode": (0, listed(gate.PLAYMODE_ASSEMBLY, "P.One")),
            "test run": (0, ndjson({"fullName": "A.One", "status": "Passed"}, {"fullName": "A.Two", "status": "Passed"})),
            "Run-UnityOnline.ps1": (0, "Unity 联机验收通过：36/36\n"),
            "unittest": (0, "test_x (m.T.test_x) ... ok\n\nRan 1 test in 0.1s\n\nOK\n"),
            "GameHeadless": (0, "{}"),
            "GameClientTests": (0, "3 passed, 0 failed\n"),
        }
        self.responses = responses

    def __call__(self, run, args, cwd=None, timeout=60, env=None, mutating=False):
        args = [str(arg) for arg in args]
        if args[0] == "git":
            return REAL_EXECUTE(run, args, cwd=cwd, timeout=timeout, env=env, mutating=mutating)
        text = " ".join(args)
        key = next((key for key in self.KEYS if key in text), text)
        self.calls.append(key)
        response = self.responses.get(key, self.defaults.get(key, (0, "")))
        if callable(response):
            response = response(run)
        code, stdout = response
        stdout = stdout if isinstance(stdout, str) else json.dumps(stdout)
        return types.SimpleNamespace(returncode=code, stdout=stdout, stderr="")


class GateTestCase(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.project_path = self.project()
        self.repo = self.project_path.parent
        (self.project_path / "Tools").mkdir()
        (self.project_path / "Tools" / "unity.exe").write_bytes(b"")
        patch = mock.patch.object(gate, "POLL_SECONDS", 0)
        patch.start()
        self.addCleanup(patch.stop)
        self.git("init", "-q")

    def git(self, *args):
        return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@t", *args], cwd=self.repo,
                              check=True, capture_output=True, text=True).stdout.strip()

    def gate(self, **responses):
        """Runs `workflow.py verify --profile gate`; returns exit code, report.json, step map, tool calls and stdout."""
        import workflow
        tools = FakeTools(self.project_path.resolve(), **responses)
        output = io.StringIO()
        execute = lambda run, *args, **kwargs: tools(run, *args, **kwargs)
        with mock.patch.object(core.Run, "execute", execute), contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(self.project_path), "verify", "--profile", "gate"])
        first = output.getvalue().splitlines()[0]
        report = core.read_json(Path(first.split("：", 1)[1]) / "report.json")
        steps = {step["name"]: step for step in report["steps"]}
        return types.SimpleNamespace(code=code, report=report, steps=steps, calls=tools.calls, first=first)

    def status(self, result, *names):
        missing = [name for name in names if name not in result.steps]
        if missing:
            messages = {key: step.get("message") for key, step in result.steps.items()}
            self.fail(f"Missing stages {missing}, exit {result.code}, reported stages {messages}")
        return [result.steps[name]["status"] for name in names]


class GateTests(GateTestCase):
    def test_steps_are_named_in_spec_order_and_first_line_is_the_report_directory(self):
        result = self.gate()
        self.assertEqual(list(result.steps), [
            gate.ENV_STEP, "workflow-structure", "workflow-unit-tests", "shared-gameplay-redlines", "python-unused",
            "headless-replay", "merge-authority-build", "client-logic-tests", "server-solution-build", *gate.UNITY_STEPS,
            gate.WORKSPACE_STEP])
        self.assertTrue(Path(result.first.split("：", 1)[1]).is_dir())
        self.assertEqual(self.status(result, "server-solution-build", *gate.UNITY_STEPS, gate.WORKSPACE_STEP),
                         ["passed"] * 5)
        self.assertEqual(result.steps["unity-editmode"]["result"]["tests"], 2)
        self.assertEqual(result.steps["unity-playmode-online"]["result"]["tests"], 36)
        self.assertEqual(result.steps["unity-compile"]["result"]["status"], "completed")

    def test_report_json_shows_the_running_step(self):
        seen = {}

        def recompile(run):
            current = core.read_json(run.path / "report.json")["steps"][-1]
            seen.update(name=current["name"], finished=current.get("finishedAt"))
            return 0, {"status": "compiling"}

        self.gate(**{"script recompile": recompile})
        self.assertEqual(seen, {"name": "unity-compile", "finished": None})

    def test_compile_errors_fail_compile_and_block_both_test_steps(self):
        result = self.gate(**{"script recompile_status": (0, {"status": "completed", "failed": True,
                                                              "errors": ["A.cs(1,1): error CS1002"]})})
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["failed", "blocked", "blocked"])
        self.assertIn("CS1002", result.steps["unity-compile"]["message"])
        self.assertIn("编译未通过", result.steps["unity-editmode"]["message"])
        self.assertNotIn("test run", result.calls)
        self.assertNotIn("Run-UnityOnline.ps1", result.calls)

    def test_environment_problems_block_all_three_unity_steps(self):
        cases = {
            "editor not connected": {"editor status": (1, "")},
            "another project": {"editor status": (0, {"status": "ready", "projectPath": "D:/Other/GameUnity"})},
            "tests already running": {"test status": (0, {"status": "running"})},
            "compile past deadline": {"script recompile_status": (0, {"status": "compiling"})},
        }
        for name, responses in cases.items():
            with self.subTest(name), mock.patch.object(gate, "UNITY_DEADLINE_SECONDS", 0.05):
                result = self.gate(**responses)
                self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["blocked"] * 3)
                self.assertIn("编译未完成", result.steps["unity-playmode-online"]["message"])
                self.assertEqual(result.code, 2)

    def test_editmode_failure_skip_or_zero_cases_fail(self):
        cases = {
            "failed": {"test run": (1, ndjson({"fullName": "A.One", "status": "Failed", "message": "boom\nstack"},
                                              {"fullName": "A.Two", "status": "Passed"}))},
            "skipped": {"test run": (0, ndjson({"fullName": "A.One", "status": "Skipped"},
                                               {"fullName": "A.Two", "status": "Passed"}))},
            "zero": {"test list --mode editor": (0, ""), "test run": (0, "")},
            "count differs from test list": {"test run": (0, ndjson({"fullName": "A.One", "status": "Passed"}))},
        }
        for name, responses in cases.items():
            with self.subTest(name):
                result = self.gate(**responses)
                self.assertEqual(result.steps["unity-editmode"]["status"], "failed")
                self.assertEqual(result.steps["unity-playmode-online"]["status"], "passed")
        self.assertIn("FAIL A.One: Failed boom", self.gate(**cases["failed"]).steps["unity-editmode"]["message"])

    def test_extra_playmode_assembly_fails_without_running_online(self):
        result = self.gate(**{"test list --mode playmode": (0, listed(gate.PLAYMODE_ASSEMBLY, "P.One")
                                                            + "\n" + listed("Other.PlayModeTests", "O.One"))})
        self.assertEqual(result.steps["unity-playmode-online"]["status"], "failed")
        self.assertIn("Other.PlayModeTests", result.steps["unity-playmode-online"]["message"])
        self.assertNotIn("Run-UnityOnline.ps1", result.calls)

    def test_online_exit_codes_map_to_blocked_and_failed(self):
        missing = self.gate(**{"Run-UnityOnline.ps1": (2, "blocked: 找不到 mongod.exe。查找顺序：…\n")})
        self.assertEqual(missing.steps["unity-playmode-online"]["status"], "blocked")
        self.assertTrue(missing.steps["unity-playmode-online"]["message"].startswith("blocked: 找不到 mongod.exe"))
        failed = self.gate(**{"Run-UnityOnline.ps1": (1, "FAIL OnlineMergeBoardTests.A: expected 1\n"
                                                         "FAIL OnlineMergeBoardTests.B: timeout\n"
                                                         "Unity 联机验收未通过：通过 34/36\n")})
        self.assertEqual(failed.steps["unity-playmode-online"]["status"], "failed")
        message = failed.steps["unity-playmode-online"]["message"]
        self.assertIn("FAIL OnlineMergeBoardTests.A: expected 1", message)
        self.assertIn("FAIL OnlineMergeBoardTests.B: timeout", message)

    def test_pre_merge_failure_still_runs_server_and_unity_steps(self):
        result = self.gate(unittest=(1, "FAILED (failures=1)\n"))
        self.assertEqual(result.steps["workflow-unit-tests"]["status"], "failed")
        self.assertEqual(self.status(result, "server-solution-build", *gate.UNITY_STEPS), ["passed"] * 4)
        self.assertIn("Run-UnityOnline.ps1", result.calls)

    def test_failed_and_blocked_together_exit_with_failed(self):
        result = self.gate(**{"test run": (1, ndjson({"fullName": "A.One", "status": "Failed"},
                                                     {"fullName": "A.Two", "status": "Passed"})),
                              "Run-UnityOnline.ps1": (2, "blocked: 已有测试在运行\n")})
        self.assertEqual(self.status(result, "unity-editmode", "unity-playmode-online"), ["failed", "blocked"])
        self.assertEqual((result.code, result.report["status"]), (1, "failed"))

    def test_tracked_asset_deleted_during_unity_steps_fails_workspace(self):
        assets = self.project_path / "Assets"
        names = ("UIRaw/Atlas/Shop/Img_close.png", "UIRaw/Old.png", "Atlas/A.spriteatlasv2")
        files = {name: assets / name for name in names}
        for path in files.values():
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("x\n", encoding="utf-8")
        self.git("add", "-A")
        self.git("commit", "-qm", "assets")
        files["UIRaw/Old.png"].unlink()  # 门槛开始前就删了的不算

        def import_deletes(run):
            files["UIRaw/Atlas/Shop/Img_close.png"].unlink()
            files["Atlas/A.spriteatlasv2"].write_text("rewritten\n", encoding="utf-8")  # 修改不算
            return 0, "Unity 联机验收通过：1/1\n"

        result = self.gate(**{"Run-UnityOnline.ps1": import_deletes})
        self.assertEqual(result.steps[gate.WORKSPACE_STEP]["status"], "failed")
        message = result.steps[gate.WORKSPACE_STEP]["message"]
        self.assertIn("GameUnity/Assets/UIRaw/Atlas/Shop/Img_close.png", message)
        self.assertNotIn("Old.png", message)
        self.assertNotIn("spriteatlasv2", message)
        self.assertEqual(result.code, 1)


class GateBlocksOnMissingEnvTests(GateTestCase):
    """In a worktree the gate first runs the read-only worktree-env check; only unity.exe / LubanTools block."""

    def setUp(self):
        super().setUp()
        self.main, worktree = git_worktree(Path(self.tmp.name) / "lines")
        self.project_path = worktree / "GameUnity"
        write_files(worktree, {name: text for name, text in MAIN_ENV.items() if name.startswith(GATE_ENV)})

    def test_missing_gate_dependency_blocks_the_first_step_and_runs_nothing_else(self):
        worktree = self.project_path.parent
        for name in ("GameUnity/Tools/unity.exe", "GameConfig/Tools/LubanTools"):
            with self.subTest(name):
                path = worktree / name
                shutil.rmtree(path) if path.is_dir() else path.unlink()
                result = self.gate()
                write_files(worktree, {key: text for key, text in MAIN_ENV.items() if key.startswith(name)})
                self.assertEqual(list(result.steps), [gate.ENV_STEP])
                self.assertEqual((result.steps[gate.ENV_STEP]["status"], result.code), ("blocked", 2))
                self.assertIn(name, result.steps[gate.ENV_STEP]["message"])
                self.assertIn("worktree-env --apply", result.steps[gate.ENV_STEP]["message"])
                self.assertEqual(result.calls, [])

    def test_missing_layouts_skills_or_path_define_only_hint(self):
        result = self.gate()
        self.assertEqual(result.steps[gate.ENV_STEP]["status"], "passed")
        hints = "\n".join(result.steps[gate.ENV_STEP]["result"]["hints"])
        for name in ("UserSettings/Layouts", ".claude/skills", "path_define.bat", "path_define.sh"):
            self.assertIn(name, hints)
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["passed"] * 3)

    def test_skill_entry_copy_missing_or_elsewhere_only_hint(self):
        worktree = self.project_path.parent
        worktree_env.make_link(worktree / ".agents/skills/alpha", worktree / ".claude/skills/alpha")  # present，不提示
        worktree_env.make_link(self.main / ".agents/skills/beta", worktree / ".claude/skills/beta")
        write_files(worktree, {".claude/skills/gamma/SKILL.md": "old copy\n"})
        result = self.gate()
        self.assertEqual(result.steps[gate.ENV_STEP]["status"], "passed")
        hints = result.steps[gate.ENV_STEP]["result"]["hints"]
        for name, problem in (("beta", "指向别的 checkout"), ("delta", "缺失"), ("gamma", "是旧副本")):
            self.assertTrue(any(f".claude/skills/{name} {problem}" in hint and "worktree-env --apply" in hint
                                for hint in hints), (name, hints))
        self.assertFalse(any(".claude/skills/alpha" in hint for hint in hints))
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["passed"] * 3)


class GateReuseTests(GateTestCase):
    """Only *.md changed since the last passed gate on a clean tree → server and Unity steps cite that run."""

    def setUp(self):
        super().setUp()
        (self.repo / ".gitignore").write_text("/.agents/runs/\n", encoding="utf-8")
        (self.repo / "README.md").write_text("v1\n", encoding="utf-8")
        (self.repo / "Code.cs").write_text("class A {}\n", encoding="utf-8")
        self.git("add", "-A")
        self.git("commit", "-qm", "base")
        self.passed_commit = self.git("rev-parse", "HEAD")
        core.write_json(self.repo / ".agents/runs/20000101T000000Z-old/report.json", {
            "runId": "20000101T000000Z-old", "status": "passed", "finishedAt": "2000-01-01T00:00:00+00:00",
            "steps": [], "result": {"profile": "gate", "commit": self.passed_commit, "clean": True}})

    def commit(self, name, text):
        (self.repo / name).write_text(text, encoding="utf-8")
        self.git("add", "-A")
        self.git("commit", "-qm", name)

    def test_only_markdown_changes_reuse_the_passed_gate(self):
        self.commit("README.md", "v2\n")
        result = self.gate()
        for name in gate.REUSABLE_STEPS:
            self.assertEqual(result.steps[name]["status"], "passed")
            self.assertEqual(result.steps[name]["result"]["reference"],
                             f"引用 20000101T000000Z-old（{self.passed_commit}）")
        self.assertEqual(result.report["result"]["reused"]["runId"], "20000101T000000Z-old")
        self.assertTrue(result.report["result"]["clean"])
        self.assertIn("unittest", result.calls)  # pre-merge 照跑
        for tool in ("Server.sln", "script recompile", "test run", "Run-UnityOnline.ps1"):
            self.assertNotIn(tool, result.calls)

    def test_non_markdown_change_runs_everything(self):
        self.commit("Code.cs", "class B {}\n")
        result = self.gate()
        self.assertIsNone(result.report["result"]["reused"])
        self.assertIn("Server.sln", result.calls)
        self.assertIn("Run-UnityOnline.ps1", result.calls)

    def test_dirty_worktree_runs_everything(self):
        (self.repo / "README.md").write_text("uncommitted\n", encoding="utf-8")
        result = self.gate()
        self.assertFalse(result.report["result"]["clean"])
        self.assertIsNone(result.report["result"]["reused"])
        self.assertIn("Run-UnityOnline.ps1", result.calls)


if __name__ == "__main__":
    unittest.main()
