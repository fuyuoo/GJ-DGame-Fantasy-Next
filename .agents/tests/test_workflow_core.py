"""Workflow safety and validation regression tests."""

import json
import contextlib
import importlib.util
import io
import openpyxl
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import types
import unittest
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from workflow_lib.core import Context, Run, WorkflowError
from workflow_lib import core
from workflow_lib import checks
from workflow_lib import luban


class WorkflowCoreTests(unittest.TestCase):
    def project(self):
        root = Path(self.tmp.name)
        project = root / "GameUnity"
        for folder in ("Assets", "Packages", "ProjectSettings"):
            (project / folder).mkdir(parents=True)
        return project

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)

    def luban_helper(self, data_dir, cache_dir):
        path = Path(__file__).resolve().parents[1] / "skills/luban-dev/scripts/luban_helper.py"
        spec = importlib.util.spec_from_file_location("workflow_test_luban_helper", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module.LubanConfigHelper(str(data_dir), str(cache_dir))

    def test_named_sheet_schema_is_detected_and_registered(self):
        data = Path(self.tmp.name) / "Datas"
        (data / "Defines").mkdir(parents=True)
        registry = openpyxl.Workbook()
        sheet = registry.active
        sheet.append(["##var", "full_name", "value_type", "read_schema_from_file", "input"])
        sheet.append(["##", "名称", "类型", "是否读取", "输入"])
        registry.save(data / "Defines/__tables__.xlsx")
        registry.close()

        workbook = openpyxl.Workbook()
        workbook.active.title = "Default"
        named = workbook.create_sheet("Named")
        named.append(["##var", "Id"])
        named.append(["##type", "int"])
        named.append(["##", "ID"])
        workbook.save(data / "named.xlsx")
        workbook.close()

        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.add_table(
                "TbAudit", [{"name": "Id", "type": "int", "group": "c"}],
                input_file="named.xlsx", sheet_name="Named"))
        workbook = openpyxl.load_workbook(data / "Defines/__tables__.xlsx", data_only=True)
        self.assertTrue(workbook.active.cell(workbook.active.max_row, 4).value)
        workbook.close()

    def test_update_field_controls_multiline_type_rows(self):
        data = Path(self.tmp.name) / "Datas"
        data.mkdir()
        workbook_path = data / "multi.xlsx"
        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")
        helper._get_table_excel_path = lambda *_args: (workbook_path, None)

        def write_sheet():
            workbook = openpyxl.Workbook()
            sheet = workbook.active
            sheet.append(["##var", "StepParam", "Other"])
            sheet.append(["##type", "GuideStepParam?", "int"])
            sheet.append(["##type", "int", None])
            sheet.append(["##", "参数", "其他"])
            workbook.save(workbook_path)
            workbook.close()

        write_sheet()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.update_field("TbAudit", "StepParam", new_type="int"))
        workbook = openpyxl.load_workbook(workbook_path, data_only=True)
        self.assertEqual([workbook.active.cell(2, 2).value, workbook.active.cell(3, 2).value], ["int", None])
        workbook.close()

        write_sheet()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.update_field("TbAudit", "StepParam", new_type="int|string"))
        workbook = openpyxl.load_workbook(workbook_path, data_only=True)
        self.assertEqual([workbook.active.cell(2, 2).value, workbook.active.cell(3, 2).value], ["int", "string"])
        workbook.close()

        write_sheet()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertFalse(helper.update_field("TbAudit", "StepParam", new_type="int|string|long"))
        workbook = openpyxl.load_workbook(workbook_path, data_only=True)
        self.assertEqual(workbook.active.cell(2, 2).value, "GuideStepParam?")
        workbook.close()

    def test_manifest_mismatch_is_rejected(self):
        with self.assertRaises(WorkflowError):
            luban.validate_manifest({"output/a.bytes": "new"}, {"output/a.bytes": "old"})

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

    def test_isolated_export_runs_without_current_directory_exe_lookup(self):
        self.isolated_server_script()
        run = Run(Context(self.project()), "luban-test")
        with mock.patch.dict(os.environ, {"NoDefaultCurrentDirectoryInExePath": "1"}):
            result = luban.isolated_export(run, "server", modes=("lazyload",), repeats=1)
        self.assertGreater(result["modes"][0]["files"]["server"], 0)
        exported = run.data["commands"][-1]
        self.assertEqual(exported["exitCode"], 0)
        self.assertTrue(Path(exported["args"][-1]).is_absolute(), exported["args"])

    def test_luban_isolation_requires_project_tool(self):
        run = Run(Context(self.project()), "luban-test")
        with self.assertRaises(WorkflowError) as raised:
            luban.isolated_export(run)
        self.assertEqual(raised.exception.status, "blocked")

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
                                 "shared-gameplay-redlines", "headless-replay"])

    def test_shared_gameplay_redlines_report_code_lines_only(self):
        context = Context(self.project())
        runtime = context.project / "Packages/com.dgame.shared-gameplay/Runtime"
        runtime.mkdir(parents=True)
        (runtime / "Clean.cs").write_text(
            "// float 和 DateTime.Now 只在注释里\n"
            'class Clean { const string Note = "double UnityEngine 1.5"; char Quote = \'"\';\n'
            "    long Scale(long value) => value * 2500 / 10000; }\n", encoding="utf-8")
        self.assertEqual(checks.scan_redlines(context), {"sharedFiles": 1, "testFiles": 0})

        (runtime / "Dirty.cs").write_text(
            "using UnityEngine;\n"
            "class Dirty {\n"
            "    float ratio;\n"
            "    long Now() => System.DateTime.UtcNow.Ticks;\n"
            "    int Roll() => new System.Random().Next();\n"
            "    long Half(long value) => (long)(value * 0.5);\n"
            "}\n", encoding="utf-8")
        with self.assertRaises(WorkflowError) as raised:
            checks.scan_redlines(context)
        message = str(raised.exception)
        for line in (1, 3, 4, 5, 6):
            self.assertIn(f"Dirty.cs:{line}:", message)
        self.assertNotIn("Clean.cs", message)
        self.assertNotIn("Dirty.cs:2:", message)

    def redline_project(self, runtime_code="class Clean { }\n"):
        context = Context(self.project())
        runtime = context.project / "Packages/com.dgame.shared-gameplay/Runtime"
        runtime.mkdir(parents=True)
        (runtime / "Core.cs").write_text(runtime_code, encoding="utf-8")
        tests = context.project / "Assets/Tests/PlayMode"
        tests.mkdir(parents=True)
        (tests / "Board.PlayModeTests.asmdef").write_text(
            '{ "name": "Board.PlayModeTests", "optionalUnityReferences": ["TestAssemblies"] }', encoding="utf-8")
        return context, runtime, tests

    def redline_report(self, context):
        with self.assertRaises(WorkflowError) as raised:
            checks.scan_redlines(context)
        return str(raised.exception)

    def test_redline_test_reflection_flags_non_public_get_field_on_one_line(self):
        context, _, tests = self.redline_project()
        (tests / "BoardTests.cs").write_text(
            "class BoardTests {\n"
            '    static FieldInfo s = typeof(A).GetField("s_x", BindingFlags.Static | BindingFlags.NonPublic);\n'
            '    static MethodInfo m = typeof(A).GetMethod("Run", BindingFlags.Static | BindingFlags.NonPublic);\n'
            '    static FieldInfo p = typeof(A).GetField("Value", BindingFlags.Public | BindingFlags.Instance);\n'
            "    // GetField(name, BindingFlags.NonPublic) 只在注释里\n"
            '    const string Note = "GetField BindingFlags.NonPublic";\n'
            "}\n", encoding="utf-8")
        message = self.redline_report(context)
        self.assertIn("GameUnity/Assets/Tests/PlayMode/BoardTests.cs:2: test reflection reads non-public field", message)
        for line in (3, 4, 5, 6):
            self.assertNotIn(f"BoardTests.cs:{line}:", message)

    def test_redline_rules_fallback_flags_literal_or_enum_constant(self):
        context, _, _ = self.redline_project(
            "class Core {\n"
            "    int A() => Rules.MaxEnergy ?? 100;\n"
            "    CellState B(int i) => Rules.CellStates[i].NextState ?? CellState.DayMask;\n"
            "    CellState C(CellState masked) => Rules.CellStates[masked].NextState ?? masked;\n"
            "    int D(int? cap) => cap ?? 100;\n"
            "    CellState E(Config c) => c.States[0].Next ?? CellState.Locked;\n"
            "    bool F() => Rules.Enabled?.Value ?? true;\n"
            '    string G() => Rules.Title ?? "无";\n'
            "    int H(int? cap) => Foo(Rules.Cap, cap ?? 0);\n"
            "    int I(Game state) => state.Rules.Cap ?? 3;\n"
            "    CellState J() => Rules.Next ?? DGame.CellState.DayMask;\n"
            "    int K() => Rules.Cap ?? Other.Limits.Get();\n"
            "}\n")
        message = self.redline_report(context)
        for line in (2, 3, 7, 8, 11):
            self.assertIn(f"GameUnity/Packages/com.dgame.shared-gameplay/Runtime/Core.cs:{line}: "
                          "rules hardcoded fallback", message)
        for line in (4, 5, 6, 9, 10, 12):
            self.assertNotIn(f"Core.cs:{line}:", message)

    def test_redline_waiver_needs_reason_and_covers_only_the_new_patterns(self):
        context, runtime, tests = self.redline_project(
            "class Core {\n"
            "    int A() => Rules.Cap ?? 100; // redline-ok: 空表示不限\n"
            "    int B() => Rules.Cap ?? 100; // redline-ok:\n"
            "    int C() => Rules.Cap ?? 100; // redline-ok:   \n"
            "    float D; // redline-ok: 只做显示\n"
            "    long E() => System.DateTime.UtcNow.Ticks; // redline-ok: 日志\n"
            "    int F() => new System.Random().Next(); // redline-ok: 测试\n"
            "    object G() => UnityEngine.Time.frameCount; // redline-ok: 调试\n"
            '    int H() => Rules.Cap ?? 100 + Len("// redline-ok: 在字符串里");\n'
            "    int I() => Rules.Cap ?? 100; /* // redline-ok: 在块注释里 */\n"
            "}\n")
        (tests / "BoardTests.cs").write_text(
            "class BoardTests {\n"
            '    static FieldInfo a = typeof(A).GetField("s_x", BindingFlags.Static | BindingFlags.NonPublic); '
            "// redline-ok: 注入替身\n"
            '    static FieldInfo b = typeof(A).GetField("s_x", BindingFlags.Static | BindingFlags.NonPublic); '
            "// redline-ok:\n"
            "}\n", encoding="utf-8")
        message = self.redline_report(context)
        self.assertNotIn("Core.cs:2:", message)
        self.assertNotIn("BoardTests.cs:2:", message)
        for line in range(3, 11):
            self.assertIn(f"Core.cs:{line}:", message)
        self.assertIn("BoardTests.cs:3:", message)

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

    def test_luban_manifest_requires_bridge_files_and_outputs(self):
        root = Path(self.tmp.name)
        bridge = root / "GameUnity/Assets/Scripts/HotFix/GameProto"
        for directory in (bridge, root / "GameUnity/Assets/BundleAssets/Configs/Binary",
                          root / "GameUnity/Configs/Json", bridge / "LubanConfig"):
            directory.mkdir(parents=True)
        (bridge / "ConfigSystem.cs").write_text("class ConfigSystem {}", encoding="utf-8")
        with self.assertRaises(WorkflowError) as raised:
            luban.manifest(root, luban.CLIENT)
        self.assertIn("ExternalTypeUtil.cs", str(raised.exception))

    def server_export(self):
        """临时根下一份完整的服务端导出：两张表，代码、Binary、JSON 与桥接文件齐全。"""
        root = Path(self.tmp.name)
        generate = root / "GameServer/Server/Entity/Generate"
        (generate / "Config").mkdir(parents=True)
        (generate / "ConfigSystem.cs").write_text("class ConfigSystem {}", encoding="utf-8")
        (generate / "Config/Tables.cs").write_text(
            'm_defaultLoader("tbitem"); m_defaultLoader("tbshop");', encoding="utf-8")
        (generate / "Config/TbItem.cs").write_text("class TbItem {}", encoding="utf-8")
        for folder, suffix in (("Binary", ".bytes"), ("Json", ".json")):
            (root / "GameServer/Configs" / folder).mkdir(parents=True)
            for name in ("tbitem", "tbshop"):
                (root / "GameServer/Configs" / folder / (name + suffix)).write_text(name, encoding="utf-8")
        return root

    def server_manifest_error(self, root):
        with self.assertRaises(WorkflowError) as raised:
            luban.manifest(root, luban.SERVER)
        return str(raised.exception)

    def test_server_manifest_lists_server_outputs(self):
        files = luban.manifest(self.server_export(), luban.SERVER)
        self.assertIn("GameServer/Server/Entity/Generate/ConfigSystem.cs", files)
        self.assertIn("GameServer/Configs/Binary/tbshop.bytes", files)
        self.assertIn("GameServer/Configs/Json/tbitem.json", files)

    def test_server_manifest_requires_bridge_file(self):
        root = self.server_export()
        (root / "GameServer/Server/Entity/Generate/ConfigSystem.cs").unlink()
        self.assertIn("ConfigSystem.cs", self.server_manifest_error(root))

    def test_server_manifest_requires_binary_for_every_table(self):
        root = self.server_export()
        (root / "GameServer/Configs/Binary/tbshop.bytes").unlink()
        self.assertIn("tbshop.bytes", self.server_manifest_error(root))

    def test_server_manifest_rejects_json_not_registered_in_tables(self):
        root = self.server_export()
        (root / "GameServer/Configs/Json/tbstale.json").write_text("{}", encoding="utf-8")
        self.assertIn("tbstale.json", self.server_manifest_error(root))

    def test_isolated_export_json_has_no_carriage_returns(self):
        self.isolated_server_script()
        run = Run(Context(self.project()), "luban-test")
        manifest = luban.isolated_export(run, "server", modes=("lazyload",), repeats=1)["modes"][0]["manifest"]["server"]
        root = run.path / "luban-isolated/lazyload-run-1"
        json_files = [root / path for path in manifest if path.endswith(".json")]
        self.assertTrue(json_files)
        self.assertEqual([path.name for path in json_files if b"\r" in path.read_bytes()], [])

    def test_isolated_export_ignores_local_path_define(self):
        root, script = self.isolated_server_script()
        production = root / "production"
        local = script.with_name("path_define" + script.suffix)
        text = local.read_text(encoding="utf-8")
        workspace = (f"set WORKSPACE={production.as_posix()}/" if script.suffix == ".bat"
                     else f'export WORKSPACE="{production.as_posix()}"')
        local.write_text(re.sub(r"^(?:set|export) WORKSPACE=.*$", lambda _: workspace, text, flags=re.M),
                         encoding="utf-8")
        run = Run(Context(self.project()), "luban-test")
        result = luban.isolated_export(run, "server", modes=("lazyload",), repeats=1)
        self.assertGreater(result["modes"][0]["files"]["server"], 0)
        self.assertFalse(production.exists())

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

    def command_preview(self, *target):
        """经命令行跑 luban preview，隔离导出替换为空结果，返回落盘的 plan。"""
        import workflow
        context = self.approval_context()
        validation = lambda run, mode, target: {
            "scripts": {}, "manifestValidation": {"status": "passed", "files": {}}, "_manifest": {}}
        output = io.StringIO()
        with (mock.patch.object(workflow.domains, "luban_validate", validation),
              contextlib.redirect_stdout(output)):
            code = workflow.main(["--project", str(context.project), "luban", "preview", *target])
        self.assertEqual(code, 0, output.getvalue())
        report = Path(output.getvalue().splitlines()[0].split(": ", 1)[1])
        return core.read_json(report.parent / "preview.json")

    def test_preview_defaults_to_both_sides(self):
        plan = self.command_preview()
        self.assertEqual(plan["parameters"]["target"], "all")
        writes = plan["preview"]["writes"]
        for path in ("GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig", "GameUnity/Configs/Json",
                     "GameServer/Server/Entity/Generate/Config", "GameServer/Server/Entity/Generate/ConfigSystem.cs",
                     "GameServer/Configs/Binary", "GameServer/Configs/Json"):
            self.assertIn(path, writes)

    def test_server_target_preview_binds_only_server_outputs(self):
        plan = self.command_preview("--target", "server")
        self.assertEqual(plan["parameters"]["target"], "server")
        self.assertTrue(all(path.startswith("GameServer/") for path in plan["preview"]["writes"]),
                        plan["preview"]["writes"])
        files = plan["fingerprint"]["files"]
        self.assertIn("GameServer/Configs/Json/item.json", files)
        self.assertIn("GameConfig/Datas/item.xlsx", files)
        self.assertNotIn("GameUnity/Configs/Json/item.json", files)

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

    def test_luban_apply_passes_without_build_step_and_prints_next_step(self):
        import workflow
        project = self.project()
        plan = project.parent / "preview.json"
        plan.write_text("{}", encoding="utf-8")
        output = io.StringIO()
        with (mock.patch.object(workflow.domains, "luban_apply", lambda *args: {"verifiedFiles": 1}),
              mock.patch.object(workflow.checks, "build", side_effect=AssertionError("apply must not build")),
              contextlib.redirect_stdout(output)):
            code = workflow.main(["--project", str(project), "luban", "apply",
                                  "--plan", str(plan), "--approval", str(plan)])
        text = output.getvalue()
        self.assertEqual(code, 0, text)
        self.assertTrue(text.startswith("passed:"), text)
        self.assertIn("luban-export: passed", text)
        self.assertNotIn("build", text)
        self.assertIn("verify --profile code", text)

    def isolated_server_script(self):
        """复制 GameConfig 到临时根，路径定义取已跟踪模板，返回服务端 lazyload 脚本。"""
        root = Path(self.tmp.name)
        source = Path(__file__).resolve().parents[2] / "GameConfig"
        config = root / "GameConfig"
        shutil.copytree(source, config, ignore=shutil.ignore_patterns(".git", "__pycache__", ".luban-cache"))
        scripts = config / "GenerateTool_Binary"
        extension = ".bat" if os.name == "nt" else ".sh"
        shutil.copy2(scripts / f"path_define_tmp{extension}", scripts / f"path_define{extension}")
        # xcopy 复制到不存在的文件路径时会询问是文件还是目录；预置桥接文件只为避开交互。
        bridge = root / "GameServer/Server/Entity/Generate"
        bridge.mkdir(parents=True)
        shutil.copy2(config / "CustomTemplate/Server/Bin/ConfigSystem.cs", bridge / "ConfigSystem.cs")
        return root, scripts / f"gen_bin_server_lazyload{extension}"

    def run_export_script(self, script, **extra_env):
        args = ["cmd.exe", "/d", "/c", str(script)] if os.name == "nt" else ["bash", str(script)]
        env = {**os.environ, "AUTO_CONTINUE": "1", **extra_env}
        return subprocess.run(args, cwd=self.tmp.name, env=env, stdin=subprocess.DEVNULL,
                              capture_output=True, timeout=600)

    def test_export_script_fails_when_path_define_is_missing(self):
        root, script = self.isolated_server_script()
        (script.parent / ("path_define.bat" if os.name == "nt" else "path_define.sh")).unlink()
        result = self.run_export_script(script)
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse((root / "GameServer/Server/Entity/Generate/Config").exists())

    def test_export_script_runs_without_current_directory_exe_lookup(self):
        root, script = self.isolated_server_script()
        result = self.run_export_script(script, NoDefaultCurrentDirectoryInExePath="1")
        output = (result.stdout + result.stderr).decode("utf-8", "replace")
        self.assertEqual(result.returncode, 0, output)
        self.assertTrue((root / "GameServer/Server/Entity/Generate/Config/Tables.cs").is_file(), output)
        self.assertTrue(any((root / "GameServer/Configs/Binary").glob("*.bytes")), output)

    def test_isolated_manifest_matches_hand_run_export(self):
        root, script = self.isolated_server_script()
        run = Run(Context(self.project()), "luban-test")
        isolated = luban.isolated_export(run, "server", modes=("lazyload",), repeats=1)["modes"][0]["manifest"]["server"]
        result = self.run_export_script(script)
        self.assertEqual(result.returncode, 0, (result.stdout + result.stderr).decode("utf-8", "replace"))
        self.assertEqual(luban.manifest(root, luban.SERVER, root / "GameConfig"), isolated)

    def apply_failure(self, context, fail_script=(), fail_manifest=(None, None)):
        """经真实 luban_apply 跑一次两端生产导表，脚本与清单替换为可控结果；fail_manifest 为（端, 清单抛出的异常）。
        返回 apply 的异常和实际导出过的端。"""
        from workflow_lib import domains
        names = ["client", "server"]
        plan = {"kind": "luban", "command": "export", "parameters": {"mode": "lazyload", "target": "all"},
                "preview": {"isolatedManifest": {"manifest": {name: {} for name in names}}}}
        exported = []

        def run_script(run, path, description, mutating=False):
            exported.append(path)
            if path in fail_script:
                raise WorkflowError(f"{description} exited with 1.")

        def manifest(root, side, config=None):
            if side.name == fail_manifest[0]:
                raise fail_manifest[1]
            return {}

        with (mock.patch.object(domains, "validate_plan", lambda *args: None),
              mock.patch.object(domains, "consume_approval", lambda *args: None),
              mock.patch.object(domains, "luban_validate", lambda *args: {"_manifest": {n: {} for n in names}}),
              mock.patch.object(luban, "script", lambda context, side, mode: side.name),
              mock.patch.object(luban, "run_script", run_script),
              mock.patch.object(luban, "manifest", manifest)):
            with self.assertRaises(WorkflowError) as raised:
                domains.luban_apply(Run(context, "apply"), plan, None)
        return raised.exception, exported

    def test_luban_apply_names_failed_side_and_what_each_side_wrote(self):
        context = Context(self.project())
        error, exported = self.apply_failure(context, fail_manifest=("server", WorkflowError("mismatch")))
        self.assertEqual(exported, ["client", "server"])
        self.assertEqual(error.status, "failed")
        self.assertTrue(str(error).startswith("服务端导表失败（本端已写入）；客户端已写入。"), str(error))

        error, exported = self.apply_failure(context, fail_script=("client",))
        self.assertEqual(exported, ["client"])
        self.assertTrue(str(error).startswith("客户端导表失败（本端输出可能已被清理或部分写入）；服务端未写入。"),
                        str(error))

        error, _ = self.apply_failure(context, fail_manifest=("server", PermissionError("json locked")))
        self.assertEqual(error.status, "failed")
        self.assertTrue(str(error).startswith("服务端导表失败（本端已写入）；客户端已写入。"), str(error))
        self.assertIn("PermissionError: json locked", str(error))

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


if __name__ == "__main__":
    unittest.main()
