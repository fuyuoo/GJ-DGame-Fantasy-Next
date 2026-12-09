"""DGame Luban export: output manifests, isolated export, preview and approved apply."""

import contextlib
import io
import os
from pathlib import Path
import re
import shutil
import subprocess
import unittest
from unittest import mock

from workflow_testing import REPO, TempProjectTestCase
from workflow_lib.core import Context, Run, WorkflowError
from workflow_lib import core
from workflow_lib import luban

COPY_IGNORED = shutil.ignore_patterns(".git", "__pycache__", ".luban-cache")


def isolated_copy(run, side):
    """生产导出替身：把本次 apply 隔离导出的该端产物复制到生产位置，相当于生产脚本照常导出。"""
    source = run.path / "luban-isolated" / "lazyload-run-1"
    for path in side.writes:
        target = run.context.repo / path
        if (source / path).is_dir():
            shutil.copytree(source / path, target, dirs_exist_ok=True)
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


class LubanIsolatedExportTests(TempProjectTestCase):
    def isolated_server_script(self):
        """复制 GameConfig 到临时根，路径定义取已跟踪模板，返回服务端 lazyload 脚本。"""
        root = Path(self.tmp.name)
        config = root / "GameConfig"
        shutil.copytree(REPO / "GameConfig", config, ignore=COPY_IGNORED)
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


class LubanPreviewApplyTests(TempProjectTestCase):
    def luban_repo(self):
        """临时仓库：真实 GameConfig 与导表 helper 的副本，生产输出为空；生产脚本只由替身代跑。"""
        context = Context(self.project())
        shutil.copytree(REPO / "GameConfig", context.repo / "GameConfig", ignore=COPY_IGNORED)
        helper = Path(".agents/skills/luban-dev/scripts/luban_helper.py")
        (context.repo / helper).parent.mkdir(parents=True)
        shutil.copy2(REPO / helper, context.repo / helper)
        return context

    def command_preview(self, *target):
        """经命令行跑 luban preview，返回落盘的 plan；两端各预置一个 JSON 产物，检查审批指纹的范围。"""
        import workflow
        context = self.luban_repo()
        for name in ("GameUnity/Configs/Json/item.json", "GameServer/Configs/Json/item.json"):
            path = context.repo / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(name, encoding="utf-8")
        # luban_helper 导入时会按 stdout 的编码重开 stdout.buffer，所以用带 buffer 的 UTF-8 流接输出。
        output = io.TextIOWrapper(io.BytesIO(), encoding="utf-8")
        with contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(context.project), "luban", "preview", *target])
        output.flush()
        text = output.buffer.getvalue().decode("utf-8")
        self.assertEqual(code, 0, text)
        report = Path(text.splitlines()[0].split(": ", 1)[1])
        return core.read_json(report.parent / "preview.json")

    def test_preview_defaults_to_both_sides(self):
        plan = self.command_preview()
        self.assertEqual(plan["parameters"]["target"], "all")
        writes = plan["preview"]["writes"]
        for path in ("GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig", "GameUnity/Configs/Json",
                     "GameServer/Server/Entity/Generate/Config", "GameServer/Server/Entity/Generate/ConfigSystem.cs",
                     "GameServer/Configs/Binary", "GameServer/Configs/Json"):
            self.assertIn(path, writes)
        self.assertEqual(set(plan["preview"]["isolatedManifest"]["manifest"]), {"client", "server"})

    def test_server_target_preview_binds_only_server_outputs(self):
        plan = self.command_preview("--target", "server")
        self.assertEqual(plan["parameters"]["target"], "server")
        self.assertTrue(all(path.startswith("GameServer/") for path in plan["preview"]["writes"]),
                        plan["preview"]["writes"])
        files = plan["fingerprint"]["files"]
        self.assertIn("GameServer/Configs/Json/item.json", files)
        self.assertIn("GameConfig/Datas/Defines/__tables__.xlsx", files)
        self.assertNotIn("GameUnity/Configs/Json/item.json", files)

    def approved_plan(self, context, target):
        """真实 preview 与 approve，返回 plan 与审批文件。"""
        plan = luban.preview(Run(context, "preview"), "lazyload", target)["plan"]
        approval = core.approve(Run(context, "approve"), plan, "test", "unit test")["approval"]
        return core.read_json(plan), approval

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

    def apply_error(self, failures):
        context = self.luban_repo()
        plan, approval = self.approved_plan(context, "all")
        export, exported = self.export_double(failures)
        with self.assertRaises(WorkflowError) as raised:
            luban.apply(Run(context, "apply"), plan, approval, export)
        return raised.exception, exported

    def test_luban_apply_writes_outputs_matching_the_preview(self):
        context = self.luban_repo()
        plan, approval = self.approved_plan(context, "server")
        export, exported = self.export_double()
        result = luban.apply(Run(context, "apply"), plan, approval, export)
        previewed = plan["preview"]["isolatedManifest"]["manifest"]["server"]
        self.assertEqual(exported, ["server"])
        self.assertEqual(result["verifiedFiles"], {"server": len(previewed)})
        self.assertEqual(luban.manifest(context.repo, luban.SERVER, context.repo / "GameConfig"), previewed)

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
        self.assertTrue(text.startswith("passed:"), text)
        self.assertIn("luban-export: passed", text)
        self.assertNotIn("build", text)
        self.assertIn("verify --profile code", text)


if __name__ == "__main__":
    unittest.main()
