"""DGame Luban export: output manifests, isolated export, preview and approved apply."""

import contextlib
import io
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest
from unittest import mock

from workflow_testing import REPO, TempProjectTestCase, write_files
from workflow_lib.core import Context, Run, WorkflowError
from workflow_lib import approval
from workflow_lib import core
from workflow_lib import luban

COPY_IGNORED = shutil.ignore_patterns(".git", "__pycache__", ".luban-cache")
EXTENSION = ".bat" if os.name == "nt" else ".sh"


def unity_project(root):
    project = root / "GameUnity"
    for folder in ("Assets", "Packages", "ProjectSettings"):
        (project / folder).mkdir(parents=True, exist_ok=True)
    return project


def copy_game_config(root):
    shutil.copytree(REPO / "GameConfig", root / "GameConfig", ignore=COPY_IGNORED)
    return root / "GameConfig"


def run_export_script(script, cwd, **extra_env):
    args = ["cmd.exe", "/d", "/c", str(script)] if os.name == "nt" else ["bash", str(script)]
    env = {**os.environ, "AUTO_CONTINUE": "1", **extra_env}
    return subprocess.run(args, cwd=cwd, env=env, stdin=subprocess.DEVNULL, capture_output=True, timeout=600)


def output_text(result):
    return (result.stdout + result.stderr).decode("utf-8", "replace")


def isolated_copy(run, side):
    """生产导出替身：清空该端输出后换成本次 apply 隔离导出的产物，相当于生产脚本照常清理并重建。"""
    source = run.path / "luban-isolated" / "lazyload-run-1"
    for path in side.writes:
        target = run.context.repo / path
        if (source / path).is_dir():
            shutil.rmtree(target, ignore_errors=True)
            shutil.copytree(source / path, target)
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(source / path, target)


class LubanManifestTests(TempProjectTestCase):
    def test_manifest_mismatch_is_rejected(self):
        with self.assertRaises(WorkflowError):
            luban.validate_manifest({"output/a.bytes": "new"}, {"output/a.bytes": "old"})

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


class PreviewFileDiffTests(TempProjectTestCase):
    """preview 的文件差异：生产目录现有文件取审批指纹里该端输出路径下的条目，与隔离清单逐文件比较。"""

    JSON = "GameServer/Configs/Json"

    def production(self, files):
        root = Path(self.tmp.name)
        write_files(root, files)
        return approval.fingerprint(root, luban.approval_scope("server"))

    def isolated(self, files):
        root = Path(self.tmp.name) / "isolated"
        write_files(root, files)
        return {path: core.file_hash(root / path) for path in files}

    def test_diff_lists_added_modified_and_deleted(self):
        current = self.production({f"{self.JSON}/same.json": "same", f"{self.JSON}/changed.json": "old",
                                   f"{self.JSON}/gone.json": "gone", f"{self.JSON}/gone.json.meta": "meta",
                                   "GameConfig/Datas/item.xlsx": "input",
                                   "GameUnity/Configs/Json/client.json": "client"})
        isolated = self.isolated({f"{self.JSON}/same.json": "same", f"{self.JSON}/changed.json": "new",
                                  f"{self.JSON}/new.json": "new"})
        diff = luban.file_diff(current, luban.SERVER, isolated)
        self.assertEqual(diff, {"added": [f"{self.JSON}/new.json"], "modified": [f"{self.JSON}/changed.json"],
                                "deleted": [f"{self.JSON}/gone.json"]})
        summary = luban.diff_summary({"server": diff})
        self.assertIn("服务端：新增 1，修改 1，删除 1", summary)
        self.assertIn(f"删除 {self.JSON}/gone.json", summary)

    def test_missing_or_empty_production_counts_everything_as_added(self):
        isolated = self.isolated({f"{self.JSON}/a.json": "a", "GameServer/Server/Entity/Generate/ConfigSystem.cs": "c"})
        for current in (self.production({}), self.production({f"{self.JSON}/.keep.meta": ""})):
            self.assertEqual(luban.file_diff(current, luban.SERVER, isolated),
                             {"added": sorted(isolated), "modified": [], "deleted": []})

    def test_summary_lists_at_most_twenty_paths_per_side(self):
        diff = {"client": {"added": [f"a{i}" for i in range(25)], "modified": [], "deleted": ["d"]}}
        lines = luban.diff_summary(diff).splitlines()
        self.assertEqual(lines[1], "  客户端：新增 25，修改 0，删除 1")
        self.assertEqual(lines[2], "    删除 d")
        self.assertEqual(len(lines), 2 + 20 + 1)
        self.assertEqual(lines[-1], "    还有 6 条未列出")


class LubanIsolatedExportTests(TempProjectTestCase):
    """一份 GameConfig 副本上只导三次服务端 lazyload：缺路径定义的手工导出、本机路径定义指向别处时的隔离导出、
    按已跟踪模板的手工导出；三次都不允许在当前目录查找可执行文件。各用例只检查其中一项结果。"""

    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        root = cls.root = Path(tmp.name)
        config = copy_game_config(root)
        scripts = config / "GenerateTool_Binary"
        script = scripts / f"gen_bin_server_lazyload{EXTENSION}"
        local, template = scripts / f"path_define{EXTENSION}", scripts / f"path_define_tmp{EXTENSION}"
        no_lookup = {"NoDefaultCurrentDirectoryInExePath": "1"}
        bridge = root / "GameServer/Server/Entity/Generate"

        local.unlink(missing_ok=True)
        cls.missing_define = run_export_script(script, root, **no_lookup)
        cls.missing_define_wrote_code = (bridge / "Config").exists()

        cls.production = root / "production"
        workspace = (f"set WORKSPACE={cls.production.as_posix()}/" if EXTENSION == ".bat"
                     else f'export WORKSPACE="{cls.production.as_posix()}"')
        local.write_text(re.sub(r"^(?:set|export) WORKSPACE=.*$", lambda _: workspace,
                                template.read_text(encoding="utf-8"), flags=re.M), encoding="utf-8")
        cls.isolated_run = Run(Context(unity_project(root)), "luban-test")
        # 只给隔离导表的子进程传入开关。Windows 上清空再还原 os.environ 会丢失空值，
        # 例如 Git 注入的空 GIT_CONFIG_VALUE，导致后续 worktree 用例无法执行 git init。
        with mock.patch.object(os, "environ", {**os.environ, **no_lookup}):
            cls.isolated = luban.isolated_export(cls.isolated_run, "server", modes=("lazyload",), repeats=1)
        cls.isolated_manifest = cls.isolated["modes"][0]["manifest"]["server"]

        shutil.copy2(template, local)
        cls.hand = run_export_script(script, root, **no_lookup)

    def test_isolated_export_runs_without_current_directory_exe_lookup(self):
        self.assertGreater(self.isolated["modes"][0]["files"]["server"], 0)
        exported = self.isolated_run.data["commands"][-1]
        self.assertEqual(exported["exitCode"], 0)
        self.assertEqual(exported["args"][-2:], ["server", "lazyload"])
        self.assertTrue(Path(exported["args"][-3]).is_absolute(), exported["args"])

    def test_isolated_export_runs_the_repository_script_text(self):
        name = f"GameConfig/GenerateTool_Binary/gen_bin{EXTENSION}"
        isolated = self.isolated_run.path / "luban-isolated/lazyload-run-1" / name
        self.assertEqual(isolated.read_bytes(), (REPO / name).read_bytes())

    def test_luban_isolation_requires_project_tool(self):
        run = Run(Context(self.project()), "luban-test")
        with self.assertRaises(WorkflowError) as raised:
            luban.isolated_export(run)
        self.assertEqual(raised.exception.status, "blocked")

    def test_isolated_export_json_has_no_carriage_returns(self):
        root = self.isolated_run.path / "luban-isolated/lazyload-run-1"
        json_files = [root / path for path in self.isolated_manifest if path.endswith(".json")]
        self.assertTrue(json_files)
        self.assertEqual([path.name for path in json_files if b"\r" in path.read_bytes()], [])

    def test_isolated_export_ignores_local_path_define(self):
        self.assertGreater(self.isolated["modes"][0]["files"]["server"], 0)
        self.assertFalse(self.production.exists())

    def test_export_script_fails_when_path_define_is_missing(self):
        self.assertNotEqual(self.missing_define.returncode, 0)
        self.assertFalse(self.missing_define_wrote_code)

    def test_export_script_runs_without_current_directory_exe_lookup(self):
        output = output_text(self.hand)
        self.assertEqual(self.hand.returncode, 0, output)
        self.assertTrue((self.root / "GameServer/Server/Entity/Generate/Config/Tables.cs").is_file(), output)
        self.assertTrue(any((self.root / "GameServer/Configs/Binary").glob("*.bytes")), output)

    def test_isolated_manifest_matches_hand_run_export(self):
        self.assertEqual(self.hand.returncode, 0, output_text(self.hand))
        self.assertEqual(luban.manifest(self.root, luban.SERVER, self.root / "GameConfig"), self.isolated_manifest)


class ExportScriptArgumentTests(TempProjectTestCase):
    def test_export_script_rejects_unknown_side_or_mode_with_usage(self):
        script = REPO / f"GameConfig/GenerateTool_Binary/gen_bin{EXTENSION}"
        for arguments in (["both", "lazyload"], ["server", "fast"], ["client"]):
            with self.subTest(arguments=arguments):
                args = (["cmd.exe", "/d", "/c", str(script)] if os.name == "nt" else ["bash", str(script)]) + arguments
                result = subprocess.run(args, cwd=self.tmp.name, env={**os.environ, "AUTO_CONTINUE": "1"},
                                        stdin=subprocess.DEVNULL, capture_output=True, timeout=60)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("client|server|all", output_text(result))

    def test_failed_export_lists_luban_errors_before_the_output_tail(self):
        info = [f"12/27/2026 10:00:00|INFO|generate file:{index}" for index in range(40)]
        cases = ((["12/27/2026 10:00:00|ERROR|字段 TipMin 越界"], 0), ([f"t|ERROR|第 {index} 条" for index in range(25)], 5), ([], 0))
        for errors, omitted in cases:
            with self.subTest(errors=len(errors)):
                run = mock.Mock()
                run.execute.return_value = subprocess.CompletedProcess([], 1, "\n".join([*errors, *info]), "")
                with self.assertRaises(WorkflowError) as raised:
                    luban.run_script(run, (Path(self.tmp.name) / "gen.bat",), "export")
                lines = str(raised.exception).splitlines()
                self.assertEqual(lines[:len(errors) - omitted], errors[:len(errors) - omitted])
                self.assertEqual(sum("条 ERROR" in line for line in lines), bool(omitted))
                self.assertIn("export exited with 1", str(raised.exception))
                self.assertEqual(lines[-1], info[-1])


class LubanIsolationStubScriptTests(TempProjectTestCase):
    """桩导表脚本替代真实脚本运行：检查隔离副本的脚本原文、没有预放桥接文件，以及桥接文件路径漂移时隔离导出失败。"""

    BRIDGE = "GameServer/Server/Entity/Generate/ConfigSystem.cs"

    def setUp(self):
        super().setUp()
        root = Path(self.tmp.name)
        config = root / "GameConfig"
        scripts = config / "GenerateTool_Binary"
        scripts.mkdir(parents=True)
        for name in (f"gen_bin{EXTENSION}", f"path_define_tmp{EXTENSION}"):
            shutil.copy2(REPO / "GameConfig/GenerateTool_Binary" / name, scripts / name)
        dll = config / "Tools/LubanTools/Luban/Luban.dll"
        dll.parent.mkdir(parents=True)
        dll.write_bytes(b"stub")
        template = config / "CustomTemplate/Server/Bin/ConfigSystem.cs"
        template.parent.mkdir(parents=True)
        template.write_text("class ConfigSystem {}", encoding="utf-8")
        self.isolation_run = Run(Context(unity_project(root)), "luban-test")
        self.calls = []

    def export(self, bridge):
        """桩脚本：记录被调用时隔离副本的状态，再把服务端产物写进隔离根，桥接文件写到 bridge。"""
        def stub(run, command, description, mutating=False):
            path, *arguments = command
            root = path.parents[2]
            self.calls.append({"arguments": arguments, "script": path.read_bytes(),
                               "preplaced": (root / self.BRIDGE).exists()})
            generate = root / "GameServer/Server/Entity/Generate"
            (generate / "Config").mkdir(parents=True)
            (generate / "Config/Tables.cs").write_text('m_defaultLoader("tbitem");', encoding="utf-8")
            for folder, suffix in (("Binary", ".bytes"), ("Json", ".json")):
                (root / "GameServer/Configs" / folder).mkdir(parents=True)
                (root / "GameServer/Configs" / folder / ("tbitem" + suffix)).write_text("x", encoding="utf-8")
            (root / bridge).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(root / "GameConfig/CustomTemplate/Server/Bin/ConfigSystem.cs", root / bridge)
        with mock.patch.object(luban, "run_script", stub):
            return luban.isolated_export(self.isolation_run, "server", modes=("lazyload",), repeats=1)

    def test_isolated_copy_runs_repository_script_without_preplaced_bridge(self):
        result = self.export(self.BRIDGE)
        self.assertIn(self.BRIDGE, result["modes"][0]["manifest"]["server"])
        repository = (REPO / f"GameConfig/GenerateTool_Binary/gen_bin{EXTENSION}").read_bytes()
        self.assertEqual(self.calls, [{"arguments": ["server", "lazyload"], "script": repository, "preplaced": False}])

    def test_isolated_export_fails_when_bridge_lands_outside_side_path(self):
        with self.assertRaises(WorkflowError) as raised:
            self.export("GameServer/Server/Entity/ConfigSystem.cs")
        self.assertIn(f"missing required files: {self.BRIDGE}", str(raised.exception))


class BuildScriptPathDefineTests(TempProjectTestCase):
    """真实 build_window 复制到临时目录，同目录放桩 path_define 与桩 Unity，旁边放会失败的桩导表；
    不允许在当前目录查找可执行文件，且当前目录不是脚本目录。"""

    def build(self, with_define):
        root = Path(self.tmp.name)
        tools, unity, workspace = root / "Tools/BuildTools", root / "UnityEditor", root / "GameUnity"
        generator = root / "GameConfig/GenerateTool_Binary"
        for folder in (tools, unity, workspace, generator, root / "elsewhere"):
            folder.mkdir(parents=True)
        shutil.copy2(REPO / f"Tools/BuildTools/build_window{EXTENSION}", tools)
        self.table_marker, self.unity_marker = root / "table-started.txt", unity / "unity-started.txt"
        if os.name == "nt":
            define = (f'set "WORKSPACE={workspace}"\r\nset "UNITYEDITOR_PATH={unity}"\r\n'
                      f'set "BUILD_LOGFILE={root / "build.log"}"\r\n')
            stub_table = f'@echo table> "{self.table_marker}"\r\n@exit /b 3\r\n'
            # Windows 批处理经 run_unity_with_log.ps1 启动 Unity；桩在 UNITYEDITOR_PATH 下写标记。
            (tools / "run_unity_with_log.ps1").write_text(
                "param($UnityEditorPath, $ProjectPath, $LogFile, $ExecuteMethod, $Version)\n"
                "Set-Content -LiteralPath (Join-Path $UnityEditorPath 'unity-started.txt') -Value started\n",
                encoding="utf-8")
        else:
            define = (f'export WORKSPACE="{workspace}"\nexport UNITYEDITOR_PATH="{unity}"\n'
                      f'export BUILD_LOGFILE="{root / "build.log"}"\n')
            stub_table = f'echo table > "{self.table_marker}"\nexit 3\n'
            (unity / "Unity").write_text(f'#!/bin/bash\necho started > "{self.unity_marker}"\n', encoding="utf-8")
            (unity / "Unity").chmod(0o755)
        if with_define:
            (tools / f"path_define{EXTENSION}").write_text(define, encoding="utf-8")
        (generator / f"gen_bin_client_lazyload{EXTENSION}").write_text(stub_table, encoding="utf-8")
        script = tools / f"build_window{EXTENSION}"
        args = ["cmd.exe", "/d", "/c", str(script)] if os.name == "nt" else ["bash", str(script)]
        env = {**os.environ, "NoDefaultCurrentDirectoryInExePath": "1"}
        return subprocess.run(args, cwd=root / "elsewhere", env=env, stdin=subprocess.DEVNULL,
                              capture_output=True, timeout=120)

    def test_build_script_reads_path_define_and_stops_when_table_export_fails(self):
        result = self.build(with_define=True)
        output = output_text(result)
        self.assertNotEqual(result.returncode, 0, output)
        self.assertTrue(self.table_marker.is_file(), output)
        self.assertFalse(self.unity_marker.exists(), output)

    def test_build_script_exits_before_export_when_path_define_is_missing(self):
        result = self.build(with_define=False)
        output = output_text(result)
        self.assertNotEqual(result.returncode, 0, output)
        self.assertFalse(self.table_marker.exists(), output)
        self.assertFalse(self.unity_marker.exists(), output)
        self.assertIn("path_define", output)


class LubanPreviewApplyTests(TempProjectTestCase):
    """一个夹具仓库（真实 GameConfig，两端各预置一个 JSON 产物）只做一次两端 preview、一次服务端 preview 和一次审批。
    plan 绑定仓库路径，所以每条用例不复制仓库，而是把生产输出与审批回执原地恢复到 preview 时的状态再 apply。"""

    OUTPUTS = ("GameUnity/Configs/Json/item.json", "GameServer/Configs/Json/item.json")

    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        root = Path(tmp.name)
        copy_game_config(root)
        cls.context = Context(unity_project(root))
        cls.reset_outputs()
        cls.plan_file, cls.preview_output = cls.command_preview()
        cls.server_plan_file, _ = cls.command_preview("--target", "server")
        cls.approval = approval.approve(Run(cls.context, "approve"), cls.plan_file, "feature-build #1", "unit test")["approval"]

    @classmethod
    def reset_outputs(cls):
        """生产输出与审批回执回到 preview 时的状态：两端各一个 JSON 产物，没有用过的审批。"""
        repo = cls.context.repo
        for path in luban.writes("all"):
            target = repo / path
            if target.is_dir():
                shutil.rmtree(target)
            else:
                target.unlink(missing_ok=True)
        shutil.rmtree(cls.context.runs / "approvals", ignore_errors=True)
        for name in cls.OUTPUTS:
            (repo / name).parent.mkdir(parents=True, exist_ok=True)
            (repo / name).write_text(name, encoding="utf-8")

    @classmethod
    def command_preview(cls, *target):
        """经命令行跑 luban preview，返回落盘的 plan 文件和终端输出。"""
        import workflow
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(cls.context.project), "luban", "preview", *target])
        text = output.getvalue()
        if code:
            raise AssertionError(text)
        return Path(text.splitlines()[0].split("：", 1)[1]) / "preview.json", text

    def setUp(self):
        super().setUp()
        self.reset_outputs()

    def test_preview_defaults_to_both_sides(self):
        plan = core.read_json(self.plan_file)
        self.assertEqual(plan["parameters"]["target"], "all")
        writes = plan["preview"]["writes"]
        for path in ("GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig", "GameUnity/Configs/Json",
                     "GameServer/Server/Entity/Generate/Config", "GameServer/Server/Entity/Generate/ConfigSystem.cs",
                     "GameServer/Configs/Binary", "GameServer/Configs/Json"):
            self.assertIn(path, writes)
        self.assertEqual(set(plan["preview"]["isolatedManifest"]["manifest"]), {"client", "server"})

    def test_preview_reports_file_diff_without_changing_the_plan(self):
        plan = core.read_json(self.plan_file)
        self.assertEqual(plan["fingerprint"]["scope"], list(luban.approval_scope("all")))
        self.assertNotIn("fileDiff", plan["preview"])
        step = core.read_json(self.plan_file.parent / "report.json")["steps"][0]
        diff = step["result"]["fileDiff"]
        manifest = plan["preview"]["isolatedManifest"]["manifest"]
        for side, stale in (("client", self.OUTPUTS[0]), ("server", self.OUTPUTS[1])):
            # 夹具生产目录只有一个不属于导出的 JSON：它记删除，隔离清单全部记新增。
            self.assertEqual(diff[side], {"added": sorted(manifest[side]), "modified": [], "deleted": [stale]})
        self.assertIn(f"客户端：新增 {len(manifest['client'])}，修改 0，删除 1", self.preview_output)
        self.assertIn(f"删除 {self.OUTPUTS[1]}", self.preview_output)

    def test_server_target_preview_binds_only_server_outputs(self):
        plan = core.read_json(self.server_plan_file)
        self.assertEqual(plan["parameters"]["target"], "server")
        self.assertTrue(all(path.startswith("GameServer/") for path in plan["preview"]["writes"]),
                        plan["preview"]["writes"])
        files = plan["fingerprint"]["files"]
        self.assertIn("GameServer/Configs/Json/item.json", files)
        self.assertIn("GameConfig/Datas/Defines/__tables__.xlsx", files)
        self.assertNotIn("GameUnity/Configs/Json/item.json", files)

    def export_double(self, failures=None):
        """生产导出替身，记录导出过的端；failures 按端给出替身行为：抛出的异常，或 None 表示不写产物。"""
        exported = []
        failures = failures or {}

        def export(run, side, path):
            exported.append(side.name)
            if side.name not in failures:
                isolated_copy(run, side)
            elif failures[side.name] is not None:
                raise failures[side.name]
        return export, exported

    def apply(self, export):
        return luban.apply(Run(self.context, "apply"), core.read_json(self.plan_file), self.approval, export)

    def apply_error(self, failures):
        export, exported = self.export_double(failures)
        with self.assertRaises(WorkflowError) as raised:
            self.apply(export)
        return raised.exception, exported

    def test_luban_apply_writes_outputs_matching_the_preview(self):
        export, exported = self.export_double()
        result = self.apply(export)
        previewed = core.read_json(self.plan_file)["preview"]["isolatedManifest"]["manifest"]
        self.assertEqual(exported, ["client", "server"])
        self.assertEqual(result["verifiedFiles"], {name: len(files) for name, files in previewed.items()})
        repo = self.context.repo
        for side in (luban.CLIENT, luban.SERVER):
            self.assertEqual(luban.manifest(repo, side, repo / "GameConfig"), previewed[side.name])

    def test_luban_apply_names_failed_side_when_its_outputs_do_not_verify(self):
        error, exported = self.apply_error({"server": None})
        self.assertEqual(exported, ["client", "server"])
        self.assertEqual(error.status, "failed")
        self.assertTrue(str(error).startswith("服务端导表失败（本端已写入）；客户端已写入。"), str(error))

    def test_luban_apply_stops_after_the_first_failed_script(self):
        error, exported = self.apply_error({"client": WorkflowError("DGame Luban client export exited with 1.")})
        self.assertEqual(exported, ["client"])
        self.assertTrue(str(error).startswith("客户端导表失败（本端输出可能已被清理或部分写入）；服务端未写入。"),
                        str(error))

    def test_luban_apply_reports_unexpected_errors_as_failed(self):
        error, _ = self.apply_error({"server": PermissionError("json locked")})
        self.assertEqual(error.status, "failed")
        self.assertTrue(str(error).startswith("服务端导表失败（本端输出可能已被清理或部分写入）；客户端已写入。"),
                        str(error))
        self.assertIn("PermissionError: json locked", str(error))

    def test_luban_apply_blocks_second_attempt_on_the_same_plan(self):
        self.apply_error({"client": None})
        error, exported = self.apply_error({})
        self.assertEqual(exported, [])
        self.assertEqual(error.status, "blocked")
        self.assertIn("already consumed", str(error))

    def test_luban_apply_passes_without_build_step_and_prints_next_step(self):
        import workflow
        project = self.project()
        plan = project.parent / "preview.json"
        plan.write_text("{}", encoding="utf-8")
        output = io.StringIO()
        with (mock.patch.object(workflow.luban, "apply", lambda *args: {"verifiedFiles": 1}),
              mock.patch.object(workflow.checks, "build", side_effect=AssertionError("apply must not build")),
              contextlib.redirect_stdout(output)):
            code = workflow.main(["--project", str(project), "luban", "apply",
                                  "--plan", str(plan), "--approval", str(plan)])
        text = output.getvalue()
        self.assertEqual(code, 0, text)
        self.assertTrue(text.splitlines()[1].startswith("passed:"), text)
        self.assertIn("luban-export: passed", text)
        self.assertNotIn("build", text)
        self.assertIn("workflow.py editor-wait", text)  # 导表后的刷新会重载域，先等 Editor 稳定
        self.assertIn("verify --profile code", text)

    def test_approve_prints_the_whole_apply_command(self):
        import workflow
        project = self.project()
        plan = project.parent / "preview.json"
        output = io.StringIO()
        with (mock.patch.object(workflow, "approve", lambda *args: {"approval": r"D:\runs\a b\approval.json"}),
              contextlib.redirect_stdout(output)):
            code = workflow.main(["--project", str(project), "approve", "--plan", str(plan),
                                  "--by", "feature-build #1", "--reason", "unit test"])
        self.assertEqual(code, 0, output.getvalue())
        # 正斜杠加引号：Git Bash 与 PowerShell 里都能原样执行。
        self.assertEqual(output.getvalue().splitlines()[-1],
                         f'下一步：python .agents/scripts/workflow.py luban apply --plan "{plan.resolve().as_posix()}"'
                         ' --approval "D:/runs/a b/approval.json"')

    def test_empty_approval_path_is_named(self):
        import workflow
        for empty in ("", " "):
            error = io.StringIO()
            with contextlib.redirect_stderr(error), self.assertRaises(SystemExit) as raised:
                workflow.main(["luban", "apply", "--plan", "preview.json", "--approval", empty])
            self.assertEqual(raised.exception.code, 2)
            self.assertIn("审批路径为空", error.getvalue())


if __name__ == "__main__":
    unittest.main()
