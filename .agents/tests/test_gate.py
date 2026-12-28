"""Merge gate (verify --profile gate): external tools replaced by a fake executor; git stays real."""

import contextlib
import io
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import types
import unittest
from unittest import mock

from workflow_testing import MAIN_ENV, REPO, TempProjectTestCase, git_worktree, write_files
from workflow_lib import core, gate, host, worktree_env

REAL_EXECUTE = core.Run.execute
EDITOR_ASSEMBLY = "DGame.Tooling.Editor.Tests"
GATE_ENV = ("GameUnity/Tools/", "GameConfig/Tools/LubanTools/")
ONLINE = "Run-UnityOnline.ps1"
RULES = REPO / core.EDITOR_RULES
STAGE_NAMES = ("预检", "编译", "编译后核对", "服务启动", "服务启动后核对", "PlayMode")
COUNTS = {"seconds", "polls", "queryFailures", "expired"}


def ndjson(*records):
    return "\n".join(json.dumps(record) for record in records)


def listed(assembly, *names):
    return ndjson(*({"FullName": name, "Mode": "x", "Assembly": assembly, "Explicit": False} for name in names))


def diagnostics_file(mode, loads=15, outcome="passed"):
    """diagnostics.json as Run-UnityOnline.ps1 writes it for one mode."""
    stages = {name: {"seconds": 0.0, "polls": 0, "queryFailures": 0, "expired": 0} for name in STAGE_NAMES}
    stages["预检"] = {"seconds": 0.4, "polls": 3, "queryFailures": 0, "expired": 0}
    if mode != "PrecheckOnly":
        stages["编译"] = {"seconds": 4.2, "polls": 6, "queryFailures": 1, "expired": 0}
    return {"outcome": outcome, "mode": mode, "scriptRecompileCalls": 1 if mode == "CompileOnly" else 0,
            "codeLoadCount": None if mode == "PrecheckOnly" else loads, "stages": stages, "lastFailure": None}


class FakeTools:
    """Answers dotnet, unittest, Unity CLI and pwsh by command; responses override the passing defaults.

    Run-UnityOnline.ps1 answers by -Mode (key `Run-UnityOnline.ps1 <Mode>`) and writes that mode's diagnostics.json into
    the given -RunDirectory first; `diagnostics={mode: None}` leaves it out."""

    KEYS = ("test list --mode editor", "test list --mode playmode", "test run",
            "Server.sln", "unittest", "GameHeadless", "--check-deployment-config", "MergeAuthority.csproj",
            "GameClientTests")

    def __init__(self, project, diagnostics=None, **responses):
        self.calls, self.invocations = [], []
        self.defaults = {
            "test list --mode editor": (0, listed(EDITOR_ASSEMBLY, "A.One", "A.Two")),
            "test list --mode playmode": (0, listed(gate.PLAYMODE_ASSEMBLY, "P.One")),
            "test run": (0, ndjson({"fullName": "A.One", "status": "Passed"}, {"fullName": "A.Two", "status": "Passed"})),
            f"{ONLINE} CompileOnly": (0, "Unity 编译通过：codeLoadCount=15\n"),
            f"{ONLINE} PrecheckOnly": (0, "Unity 预检通过\n"),
            f"{ONLINE} SkipCompile": (0, "Unity 联机验收通过：36/36\n"),
            "unittest": (0, "test_x (m.T.test_x) ... ok\n\nRan 1 test in 0.1s\n\nOK\n"),
            "GameHeadless": (0, "{}"),
            "--check-deployment-config": (0, "PASS TwoEntrySets\nPASS IllegalPort\n2 passed, 0 failed\n"),
            "GameClientTests": (0, "3 passed, 0 failed\n"),
        }
        self.diagnostics = {mode: diagnostics_file(mode) for mode in ("CompileOnly", "PrecheckOnly", "SkipCompile")}
        self.diagnostics.update(diagnostics or {})
        self.responses = responses

    def __call__(self, run, args, cwd=None, timeout=60, env=None, mutating=False):
        args = [str(arg) for arg in args]
        if args[0] == "git":
            return REAL_EXECUTE(run, args, cwd=cwd, timeout=timeout, env=env, mutating=mutating)
        text = " ".join(args)
        options = {}
        if ONLINE in text:
            options = dict(zip(args[4::2], args[5::2]))  # pwsh.exe -NoProfile -File <脚本> 之后都是 -名 值
            key = f"{ONLINE} {options['-Mode']}"
            data = self.diagnostics[options["-Mode"]]
            if data is not None:
                core.write_json(Path(options["-RunDirectory"]) / "diagnostics.json", data)
        else:
            key = next((key for key in self.KEYS if key in text), text)
        self.calls.append(key)
        self.invocations.append(types.SimpleNamespace(key=key, args=args, options=options, timeout=timeout))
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
        self.write_rules()
        self.git("init", "-q")

    def write_rules(self, root=None, **changes):
        """The script's rules file in the temp checkout: the repo's copy with `changes` applied."""
        rules = json.loads(RULES.read_text(encoding="utf-8"))
        path = (root or self.repo) / core.EDITOR_RULES
        write_files(path.parent, {path.name: json.dumps({**rules, **changes})})
        return path

    def git(self, *args):
        return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@t", *args], cwd=self.repo,
                              check=True, capture_output=True, text=True).stdout.strip()

    def other_worktree(self):
        """A second worktree of the temp repository, outside it so that it does not dirty the first."""
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        path = Path(folder.name).resolve() / "other"
        self.git("worktree", "add", "-q", "--detach", str(path))
        return path

    def gate(self, diagnostics=None, **responses):
        """Runs `workflow.py verify --profile gate`; returns exit code, report.json, step map, tool calls and stdout."""
        import workflow
        tools = FakeTools(self.project_path.resolve(), diagnostics, **responses)
        output = io.StringIO()
        execute = lambda run, *args, **kwargs: tools(run, *args, **kwargs)
        snapshots = mock.Mock(side_effect=[{"cpuPercent": 1}, {"cpuPercent": 2}])
        with mock.patch.object(core.Run, "execute", execute), mock.patch.object(host, "snapshot", snapshots), \
                contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(self.project_path), "verify", "--profile", "gate"])
        first = output.getvalue().splitlines()[0]
        report = core.read_json(Path(first.split("：", 1)[1]) / "report.json")
        steps = {step["name"]: step for step in report["steps"]}
        return types.SimpleNamespace(code=code, report=report, steps=steps, calls=tools.calls,
                                     invocations=tools.invocations, first=first)

    def status(self, result, *names):
        missing = [name for name in names if name not in result.steps]
        if missing:
            messages = {key: step.get("message") for key, step in result.steps.items()}
            self.fail(f"Missing stages {missing}, exit {result.code}, reported stages {messages}")
        return [result.steps[name]["status"] for name in names]

    def scripts(self, result):
        return [call for call in result.invocations if call.key.startswith(ONLINE)]


class GateTests(GateTestCase):
    def test_steps_are_named_in_spec_order_and_first_line_is_the_report_directory(self):
        result = self.gate()
        self.assertEqual(list(result.steps), [
            gate.ENV_STEP, "workflow-structure", "workflow-unit-tests", "shared-gameplay-redlines", "python-unused",
            "headless-replay", "merge-authority-build", "deployment-config-check", "client-logic-tests",
            "server-solution-build", *gate.UNITY_STEPS, gate.WORKSPACE_STEP])
        self.assertTrue(Path(result.first.split("：", 1)[1]).is_dir())
        self.assertEqual(self.status(result, "server-solution-build", *gate.UNITY_STEPS, gate.WORKSPACE_STEP),
                         ["passed"] * 5)
        self.assertEqual(result.steps["unity-editmode"]["result"]["tests"], 2)
        self.assertEqual(result.steps["unity-playmode-online"]["result"]["tests"], 36)
        self.assertEqual(result.steps["unity-compile"]["result"]["codeLoadCount"], 15)
        self.assertEqual(result.report["host"], {"start": {"cpuPercent": 1}, "end": {"cpuPercent": 2}})

    def test_deployment_config_check_needs_a_passing_summary_from_the_built_product(self):
        key = "--check-deployment-config"
        result = self.gate()
        self.assertEqual(self.status(result, "deployment-config-check"), ["passed"])
        self.assertEqual(result.steps["deployment-config-check"]["result"]["passed"], 2)
        self.assertIn("--no-build", next(call.args for call in result.invocations if call.key == key))
        cases = {
            "场景失败": ((1, "PASS TwoEntrySets\nFAIL IllegalPort: 没报端口\n1 passed, 1 failed\n"), "FAIL IllegalPort: 没报端口"),
            "零条": ((0, "0 passed, 0 failed\n"), "no passing summary"),
            "没有汇总行": ((0, "PASS TwoEntrySets\n"), "no passing summary"),
        }
        for name, (response, message) in cases.items():
            with self.subTest(name):
                step = self.gate(**{key: response}).steps["deployment-config-check"]
                self.assertEqual(step["status"], "failed")
                self.assertIn(message, step["message"])

    def test_deployment_config_check_does_not_run_a_stale_product(self):
        result = self.gate(**{"MergeAuthority.csproj": (1, "error CS0246\n")})
        self.assertEqual(self.status(result, "merge-authority-build", "deployment-config-check"), ["failed", "blocked"])
        self.assertNotIn("--check-deployment-config", result.calls)

    def test_report_json_shows_the_running_step(self):
        seen = {}

        def compile_only(run):
            current = core.read_json(run.path / "report.json")["steps"][-1]
            seen.update(name=current["name"], finished=current.get("finishedAt"))
            return 0, "Unity 编译通过：codeLoadCount=15\n"

        self.gate(**{f"{ONLINE} CompileOnly": compile_only})
        self.assertEqual(seen, {"name": "unity-compile", "finished": None})

    def test_compile_errors_fail_compile_and_block_both_test_steps(self):
        result = self.gate(diagnostics={"CompileOnly": diagnostics_file("CompileOnly", outcome="failed")},
                           **{f"{ONLINE} CompileOnly": (1, "运行目录：D:/x\nUnity 编译未通过（1 个错误）：\n"
                                                           "A.cs(1,1): error CS1002\n阶段诊断：预检 0.4 s\n")})
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["failed", "blocked", "blocked"])
        message = result.steps["unity-compile"]["message"]
        self.assertIn("Unity 编译未通过（1 个错误）：\nA.cs(1,1): error CS1002\n输出尾部：", message)
        self.assertEqual(result.steps["unity-compile"]["result"]["stages"]["编译"]["queryFailures"], 1)
        self.assertIn("编译未通过", result.steps["unity-editmode"]["message"])
        self.assertEqual([call.key for call in self.scripts(result)], [f"{ONLINE} CompileOnly"])
        self.assertNotIn("test run", result.calls)

    def test_blocked_compile_blocks_all_three_unity_steps_on_the_first_blocked_line(self):
        cases = {
            "blocked 行": ((2, "运行目录：D:/x\nblocked: [预检] Unity Editor 工程不符：projectPath=D:/Other\n阶段诊断：…\n"),
                          "blocked: [预检] Unity Editor 工程不符"),
            "没有 blocked 行（不取首行的运行目录）": ((2, "运行目录：D:/x\n用法错误：…\n"),
                                            f"{ONLINE} -Mode CompileOnly 以退出码 2 结束，输出里没有 blocked: 行"),
        }
        for name, (response, start) in cases.items():
            with self.subTest(name):
                result = self.gate(**{f"{ONLINE} CompileOnly": response})
                self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["blocked"] * 3)
                self.assertTrue(result.steps["unity-compile"]["message"].startswith(start),
                                result.steps["unity-compile"]["message"])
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
        self.assertNotIn(f"{ONLINE} SkipCompile", result.calls)

    def test_online_exit_codes_map_to_blocked_and_failed(self):
        missing = self.gate(**{f"{ONLINE} SkipCompile": (2, "运行目录：D:/x\nblocked: 找不到 mongod.exe。查找顺序：…\n")})
        self.assertEqual(missing.steps["unity-playmode-online"]["status"], "blocked")
        self.assertTrue(missing.steps["unity-playmode-online"]["message"].startswith("blocked: 找不到 mongod.exe"))
        failed = self.gate(**{f"{ONLINE} SkipCompile": (1, "FAIL OnlineMergeBoardTests.A: expected 1\n"
                                                           "FAIL OnlineMergeBoardTests.B: timeout\n"
                                                           "Unity 联机验收未通过：通过 34/36\n")})
        self.assertEqual(failed.steps["unity-playmode-online"]["status"], "failed")
        message = failed.steps["unity-playmode-online"]["message"]
        self.assertIn("FAIL OnlineMergeBoardTests.A: expected 1", message)
        self.assertIn("FAIL OnlineMergeBoardTests.B: timeout", message)

    def test_colour_escapes_stay_out_of_the_output_tail(self):
        """pwsh 在脚本切到纯文本前报的错（如参数绑定）带颜色转义，门槛消息的输出尾部去掉它们。"""
        coloured = "\x1b[31;1mRun-UnityOnline.ps1: \x1b[31;1m无法处理参数 'ExpectCodeLoadCount' 上的转换。\x1b[0m\n"
        message = self.gate(**{f"{ONLINE} SkipCompile": (1, coloured)}).steps["unity-playmode-online"]["message"]
        self.assertIn("输出尾部：\nRun-UnityOnline.ps1: 无法处理参数 'ExpectCodeLoadCount' 上的转换。", message)
        self.assertNotIn("\x1b", message)

    def test_pre_merge_failure_still_runs_server_and_unity_steps(self):
        result = self.gate(unittest=(1, "FAILED (failures=1)\n"))
        self.assertEqual(result.steps["workflow-unit-tests"]["status"], "failed")
        self.assertEqual(self.status(result, "server-solution-build", *gate.UNITY_STEPS), ["passed"] * 4)
        self.assertIn(f"{ONLINE} SkipCompile", result.calls)

    def test_failed_and_blocked_together_exit_with_failed(self):
        result = self.gate(**{"test run": (1, ndjson({"fullName": "A.One", "status": "Failed"},
                                                     {"fullName": "A.Two", "status": "Passed"})),
                              f"{ONLINE} SkipCompile": (2, "blocked: 已有测试在运行\n")})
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

        result = self.gate(**{f"{ONLINE} SkipCompile": import_deletes})
        self.assertEqual(result.steps[gate.WORKSPACE_STEP]["status"], "failed")
        message = result.steps[gate.WORKSPACE_STEP]["message"]
        self.assertIn("GameUnity/Assets/UIRaw/Atlas/Shop/Img_close.png", message)
        self.assertNotIn("Old.png", message)
        self.assertNotIn("spriteatlasv2", message)
        self.assertEqual(result.code, 1)


class GateDelegatesTests(GateTestCase):
    """GateDelegates：三个 Unity 步骤依次以 CompileOnly、PrecheckOnly、SkipCompile 调联机脚本。"""

    def test_unity_steps_call_the_script_modes_in_order_with_run_directories_and_the_compiled_version(self):
        result = self.gate(diagnostics={"CompileOnly": diagnostics_file("CompileOnly", loads=23)})
        scripts = self.scripts(result)
        self.assertEqual([call.options["-Mode"] for call in scripts], ["CompileOnly", "PrecheckOnly", "SkipCompile"])
        runs = (self.repo / ".agents" / "runs").resolve()
        directories = [Path(call.options["-RunDirectory"]) for call in scripts]
        self.assertEqual(len(set(directories)), 3)
        for directory in directories:
            self.assertEqual(directory.parent.resolve(), runs)
            self.assertRegex(directory.name, r"^merge-authority-[0-9a-f]{32}$")
        self.assertEqual([call.options.get("-ExpectCodeLoadCount") for call in scripts], [None, None, "23"])
        self.assertEqual({Path(call.options["-ProjectPath"]) for call in scripts}, {self.project_path.resolve()})
        # 预检在 EditMode 的 test run 之前；联机步骤不再触发编译
        self.assertLess(result.calls.index(f"{ONLINE} PrecheckOnly"), result.calls.index("test run"))
        self.assertEqual(result.steps["unity-playmode-online"]["result"]["scriptRecompileCalls"], 0)

    def test_every_process_limit_outlives_the_deadline_it_passes(self):
        result = self.gate()
        rules = json.loads(RULES.read_text(encoding="utf-8"))
        margin = rules["processMarginSeconds"]
        deadlines = {"CompileOnly": rules["compileDeadlineSeconds"], "PrecheckOnly": rules["compileDeadlineSeconds"],
                     "SkipCompile": rules["onlineDeadlineSeconds"]}
        for call in self.scripts(result):
            deadline = deadlines[call.options["-Mode"]]
            self.assertEqual(int(call.options["-TimeoutSeconds"]), deadline)
            self.assertEqual(call.timeout, deadline + margin)
        run = next(call for call in result.invocations if call.key == "test run")
        self.assertEqual(run.args[run.args.index("--timeout") + 1], str(rules["editModeDeadlineSeconds"]))
        self.assertEqual(run.timeout, rules["editModeDeadlineSeconds"] + margin)

    def test_online_step_reports_its_deadline_and_warns_above_80_percent(self):
        self.write_rules(onlineDeadlineSeconds=100)
        for seconds, warns in ((80, False), (81, True)):
            with self.subTest(seconds):
                now = [0.0]

                def online(run):
                    now[0] += seconds
                    return 0, "Unity 联机验收通过：36/36\n"
                with mock.patch.object(gate, "time", types.SimpleNamespace(monotonic=lambda: now[0])):
                    result = self.gate(**{f"{ONLINE} SkipCompile": online})
                online_result = result.steps["unity-playmode-online"]["result"]
                self.assertEqual((online_result["seconds"], online_result["deadlineSeconds"]), (seconds, 100))
                self.assertEqual("warning" in online_result, warns)
                self.assertNotIn("deadlineSeconds", result.steps["unity-editmode"]["result"])

    def test_blocked_precheck_skips_the_editmode_run(self):
        result = self.gate(**{f"{ONLINE} PrecheckOnly": (2, "运行目录：D:/x\nblocked: [预检] 已有 Unity 测试在运行\n")})
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["passed", "blocked", "passed"])
        self.assertTrue(result.steps["unity-editmode"]["message"].startswith("blocked: [预检] 已有 Unity 测试在运行"))
        self.assertNotIn("test run", result.calls)
        self.assertNotIn("test list --mode editor", result.calls)


class GateRulesFileTests(GateTestCase):
    """RulesFile（门槛侧）：期限与余量来自脚本的规则文件，缺失或损坏时三个 Unity 步骤都 blocked。"""

    def test_deadlines_follow_the_rules_file(self):
        self.write_rules(compileDeadlineSeconds=30, editModeDeadlineSeconds=40, onlineDeadlineSeconds=50,
                         processMarginSeconds=7)
        result = self.gate()
        self.assertEqual([(call.key, call.options.get("-TimeoutSeconds"), call.timeout)
                          for call in result.invocations if call.key.startswith(ONLINE) or call.key == "test run"],
                         [(f"{ONLINE} CompileOnly", "30", 37), (f"{ONLINE} PrecheckOnly", "30", 37),
                          ("test run", None, 47), (f"{ONLINE} SkipCompile", "50", 57)])

    def test_missing_or_broken_rules_file_blocks_all_three_unity_steps(self):
        path = self.write_rules()
        rules = json.loads(RULES.read_text(encoding="utf-8"))
        cases = {"缺失": None, "损坏": "{not json", "缺项": json.dumps({"compileDeadlineSeconds": 300}),
                 "类型不对": json.dumps({**rules, "processMarginSeconds": "300"}),
                 "期限为 0": json.dumps({**rules, "onlineDeadlineSeconds": 0})}
        for name, text in cases.items():
            with self.subTest(name):
                path.unlink(missing_ok=True)
                if text is not None:
                    path.write_text(text, encoding="utf-8")
                result = self.gate()
                self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["blocked"] * 3)
                self.assertIn(f"规则文件缺失或损坏：{path}", result.steps["unity-compile"]["message"])
                self.assertEqual(self.scripts(result), [])
                self.assertEqual(result.code, 2)


class GateReportStagesTests(GateTestCase):
    """GateReportStages：三个 Unity 步骤的 result 带每阶段四个数、mode 与 scriptRecompileCalls。"""

    def test_unity_steps_carry_stage_counts_mode_and_recompile_calls(self):
        result = self.gate()
        expected = {"unity-compile": ("CompileOnly", 1, list(STAGE_NAMES)),
                    "unity-editmode": ("PrecheckOnly", 0, ["预检", "EditMode 运行"]),
                    "unity-playmode-online": ("SkipCompile", 0, list(STAGE_NAMES))}
        for name, (mode, recompiles, stages) in expected.items():
            with self.subTest(name):
                report = result.steps[name]["result"]
                self.assertEqual((report["mode"], report["scriptRecompileCalls"]), (mode, recompiles))
                self.assertEqual(list(report["stages"]), stages)
                for counts in report["stages"].values():
                    self.assertEqual(set(counts), COUNTS)
                self.assertTrue(Path(report["runDirectory"]).name.startswith("merge-authority-"))
        run = result.steps["unity-editmode"]["result"]["stages"]["EditMode 运行"]
        self.assertEqual({key: run[key] for key in ("polls", "queryFailures", "expired")},
                         {"polls": 0, "queryFailures": 0, "expired": 0})

    def test_missing_diagnostics_are_reported_as_no_data(self):
        result = self.gate(diagnostics={"PrecheckOnly": None, "SkipCompile": None})
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["passed"] * 3)
        editmode, online = (result.steps[name]["result"] for name in gate.UNITY_STEPS[1:])
        self.assertEqual(editmode["stages"]["预检"], gate.NO_DATA)
        self.assertEqual(set(editmode["stages"]["EditMode 运行"]), COUNTS)
        self.assertEqual((online["stages"], online["scriptRecompileCalls"]), (gate.NO_DATA, gate.NO_DATA))
        for report in (editmode, online):
            self.assertEqual(report["mode"], "PrecheckOnly" if report is editmode else "SkipCompile")
            self.assertIn("diagnostics.json", report["noDataReason"])

    def test_script_process_timeout_or_missing_pwsh_still_reports_the_mode_and_counts(self):
        """M1：门槛杀掉超时的脚本进程或找不到 pwsh.exe 时，该步 result 仍带 mode；有诊断文件带 stages，没有写无数据。"""
        timeout = lambda run: core.blocked("Command timed out after 2700s.")
        missing = lambda run: core.blocked("Executable not found: pwsh.exe")
        result = self.gate(diagnostics={"PrecheckOnly": None},
                           **{f"{ONLINE} SkipCompile": timeout, f"{ONLINE} PrecheckOnly": missing})
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["passed", "blocked", "blocked"])
        online = result.steps["unity-playmode-online"]
        self.assertEqual(online["message"], "Command timed out after 2700s.")
        self.assertEqual((online["result"]["mode"], list(online["result"]["stages"])), ("SkipCompile", list(STAGE_NAMES)))
        self.assertTrue(Path(online["result"]["runDirectory"]).name.startswith("merge-authority-"))
        editmode = result.steps["unity-editmode"]
        self.assertEqual(editmode["message"], "Executable not found: pwsh.exe")
        self.assertEqual((editmode["result"]["mode"], editmode["result"]["stages"]), ("PrecheckOnly", gate.NO_DATA))
        self.assertIn("diagnostics.json", editmode["result"]["noDataReason"])

    def test_steps_not_run_after_compile_report_their_mode_without_data(self):
        """M1：编译失败或 blocked 后不执行的两步也带 mode 与无数据说明。"""
        for status, (code, reason) in {"failed": (1, "编译未通过，不执行"), "blocked": (2, "编译未完成，不执行")}.items():
            with self.subTest(status):
                result = self.gate(**{f"{ONLINE} CompileOnly": (code, "运行目录：D:/x\nblocked: [预检] x\n")})
                self.assertEqual(self.status(result, "unity-compile"), [status])
                for name, mode in (("unity-editmode", "PrecheckOnly"), ("unity-playmode-online", "SkipCompile")):
                    self.assertEqual(result.steps[name]["result"],
                                     {"mode": mode, "stages": gate.NO_DATA, "scriptRecompileCalls": gate.NO_DATA,
                                      "codeLoadCount": gate.NO_DATA, "noDataReason": reason})

    def test_compile_without_diagnostics_blocks_because_the_version_is_unknown(self):
        result = self.gate(diagnostics={"CompileOnly": None})
        self.assertEqual(self.status(result, *gate.UNITY_STEPS), ["blocked"] * 3)
        self.assertIn("没有 codeLoadCount", result.steps["unity-compile"]["message"])
        self.assertEqual(result.steps["unity-compile"]["result"]["stages"], gate.NO_DATA)


class GateBlocksOnMissingEnvTests(GateTestCase):
    """In a worktree the gate first runs the read-only worktree-env check; only unity.exe / LubanTools block."""

    def setUp(self):
        super().setUp()
        self.main, worktree = git_worktree(Path(self.tmp.name) / "lines")
        self.project_path = worktree / "GameUnity"
        write_files(worktree, {name: text for name, text in MAIN_ENV.items() if name.startswith(GATE_ENV)})
        self.write_rules(worktree)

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
    """Only reusable paths changed since a gate that passed on a clean tree → server and Unity steps cite that run."""

    OLD_RUN = "20000101T000000Z-old"
    SIGNING_KEY = "Tools/BuildTools/Patch/patch-signing.public.xml"

    def setUp(self):
        super().setUp()
        write_files(self.repo, {".gitignore": "/.agents/runs/\n", "README.md": "v1\n", "Code.cs": "class A {}\n",
                                ".agents/scripts/workflow_lib/gate.py": "v1\n",
                                ".agents/scripts/workflow_lib/core.py": "v1\n", self.SIGNING_KEY: "v1\n"})
        self.git("add", "-A")
        self.git("commit", "-qm", "base")
        self.passed_commit = self.git("rev-parse", "HEAD")
        self.write_report()

    def write_report(self, run_id=OLD_RUN, worktree=None, clean=True, **result):
        """report.json of an earlier passed gate in this checkout or another worktree."""
        worktree = worktree or self.repo
        path = worktree / ".agents/runs" / run_id / "report.json"
        core.write_json(path, {
            "runId": run_id, "project": str(worktree / "GameUnity"), "status": "passed",
            "finishedAt": "2000-01-01T00:00:00+00:00", "steps": [],
            "result": {"profile": "gate", "commit": self.passed_commit, "clean": clean, **result}})
        return path

    def commit(self, *names, text="v2\n"):
        write_files(self.repo, dict.fromkeys(names, text))
        self.git("add", "-A")
        self.git("commit", "-qm", "change")

    def reused(self):
        """What the gate would cite for the current checkout, without running its steps."""
        run = core.Run(core.Context(self.project_path), "verify --profile gate")
        return gate.reusable_report(run, core.workspace_state(run))

    def test_only_reusable_paths_cite_the_passed_gate(self):
        self.commit("README.md", "GameUnity/Assets/说明.MD", "docs/a.png", "Books/a.txt", ".agents/scripts/new.py",
                    ".agents/scripts/workflow_lib/checks.py", ".claude/settings.json", ".codex/config.toml",
                    "Tools/MuMu/a.ps1", "Tools/BuildTools/Patch/b.ps1")
        result = self.gate()
        for name in gate.REUSABLE_STEPS:
            self.assertEqual(result.steps[name]["status"], "passed")
            self.assertEqual(result.steps[name]["result"]["reference"],
                             f"引用 {self.OLD_RUN}（{self.passed_commit}）")
            self.assertEqual(result.steps[name]["result"]["worktree"], str(self.repo))
            # 引用不复制那次的计数
            self.assertFalse({"stages", "mode", "scriptRecompileCalls"} & set(result.steps[name]["result"]))
        self.assertEqual(result.report["result"]["reused"]["runId"], self.OLD_RUN)
        self.assertTrue(result.report["result"]["clean"])
        self.assertIn("unittest", result.calls)  # pre-merge 照跑
        self.assertFalse([call for call in result.calls
                          if call == "Server.sln" or call == "test run" or call.startswith(ONLINE)])

    def test_an_unlisted_path_among_reusable_ones_runs_everything(self):
        self.commit("README.md", "Code.cs")
        result = self.gate()
        self.assertIsNone(result.report["result"]["reused"])
        self.assertIn("Server.sln", result.calls)
        self.assertIn(f"{ONLINE} SkipCompile", result.calls)

    def test_unlisted_paths_and_exceptions_are_not_reusable(self):
        for name in (*gate.REUSE_EXCEPTIONS, "Tools/Other/a.ps1", "GameServer/docs/a.cs", "docs2/a.txt", "a.mdx"):
            with self.subTest(name):
                self.commit(name)
                self.assertIsNone(self.reused())
                self.git("reset", "-q", "--hard", self.passed_commit)
        self.assertIsNotNone(self.reused())

    def test_moving_or_deleting_an_unlisted_file_is_not_reusable(self):
        for args in (("mv", "Code.cs", "docs/Code.cs"), ("rm", "-q", "Code.cs"),
                     ("mv", self.SIGNING_KEY, "docs/key.xml")):
            with self.subTest(args):
                (self.repo / "docs").mkdir(exist_ok=True)
                self.git(*args)
                self.git("commit", "-qm", "move")
                self.assertIsNone(self.reused())
                self.git("reset", "-q", "--hard", self.passed_commit)

    def test_a_gate_passed_in_another_worktree_is_cited_with_that_worktree(self):
        other = self.other_worktree()
        self.commit("Code.cs")
        self.assertIsNone(self.reused())
        head = self.git("rev-parse", "HEAD")
        self.write_report("20000102T000000Z-other", other, commit=head)
        # 更新的一轮属于另一条线、差异不可复用，不挡住更早的那一轮
        self.write_report("20000103T000000Z-far", other)
        self.assertEqual(self.reused(), {"runId": "20000102T000000Z-other", "commit": head, "worktree": str(other)})

    def test_a_gate_that_ran_on_a_dirty_tree_is_not_cited(self):
        self.write_report(clean=False)
        self.assertIsNone(self.reused())

    def test_unusable_reports_are_skipped(self):
        """Commits git cannot find and malformed reports neither crash the gate nor hide an older usable run."""
        for index, commit in enumerate(("0" * 40, "--output=x", None, 5)):
            self.write_report(f"2000020{index + 1}T000000Z-bad", commit=commit)
        broken = self.write_report("20000301T000000Z-broken")
        broken.write_text("{", encoding="utf-8")
        for index, data in enumerate(([], {"result": []}, {"status": "passed", "finishedAt": "x", "result": {
                "profile": "gate", "commit": self.passed_commit, "clean": True}})):
            core.write_json(self.repo / f".agents/runs/2000040{index + 1}T000000Z-odd/report.json", data)
        self.assertEqual(self.reused()["runId"], self.OLD_RUN)

    def test_dirty_worktree_runs_everything(self):
        (self.repo / "README.md").write_text("uncommitted\n", encoding="utf-8")
        result = self.gate()
        self.assertFalse(result.report["result"]["clean"])
        self.assertIsNone(result.report["result"]["reused"])
        self.assertIn(f"{ONLINE} SkipCompile", result.calls)


class UnitTestReuseTests(GateTestCase):
    """任一 worktree 里最近一次输入内容相同的真跑通过、也没有未提交的输入时引用那一次；否则真跑。"""

    LUBAN = "GameConfig/Tools/LubanTools/Luban.dll"  # 被忽略、git 看不到的输入

    def setUp(self):
        super().setUp()
        write_files(self.repo, {".gitignore": "/.agents/runs/\n/GameConfig/Tools/LubanTools/\n",
                                ".agents/tests/test_a.py": "v1\n", "GameUnity/Assets/Board.cs": "v1\n",
                                "docs/a.md": "v1\n", self.LUBAN: "v1\n"})
        self.git("add", "-A")
        self.git("commit", "-qm", "base")
        self.count = 0
        self.first = self.gate()
        self.assertIn("unittest", self.first.calls)

    def gate(self, **responses):
        """报告目录改成递增的名字：真实目录名只到秒，同一秒内的几次分不出先后。"""
        result = super().gate(**responses)
        run = self.repo / ".agents/runs" / result.report["runId"]
        self.count += 1
        run.rename(run.with_name(f"{self.count:04}"))
        return result

    def commit(self, name, text="v2\n"):
        write_files(self.repo, {name: text})
        self.git("add", "-A")
        self.git("commit", "-qm", name)

    def test_unrelated_changes_cite_the_run_that_really_ran(self):
        commit = self.git("rev-parse", "HEAD")
        for name in ("GameUnity/Assets/Board.cs", "GameUnity/Assets/Tests/PlayMode/OnlineMergeBoardTests.cs", "docs/a.md",
                     "GLOSSARY.md", ".agents/skills/alpha/SKILL.md", "GameServer/Tests/MergeAuthority/README.md"):
            # 后几次的引用仍指向真跑的那次
            self.commit(name)
            result = self.gate()
            self.assertNotIn("unittest", result.calls)
            self.assertEqual(self.status(result, "workflow-unit-tests"), ["passed"])
            self.assertEqual(result.steps["workflow-unit-tests"]["result"], {
                "reference": f"引用 {self.first.report['runId']}（{commit}）",
                "runId": self.first.report["runId"], "commit": commit, "worktree": str(self.repo.resolve())})

    def test_changed_or_uncommitted_inputs_run_again(self):
        for name in (".agents/tests/test_a.py", "GameConfig/luban.conf", "Tools/BuildTools/build.bat",
                     "GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1",
                     ".agents/skills/alpha/scripts/a.py", "NewFolder/unknown.txt"):
            with self.subTest(name):
                self.commit(name)
                self.assertIn("unittest", self.gate().calls)
                self.assertNotIn("unittest", self.gate().calls)
        self.git("mv", ".agents/tests/test_a.py", "docs/test_a.py")  # 移出输入范围也算改动
        self.git("commit", "-qm", "move")
        self.assertIn("unittest", self.gate().calls)
        write_files(self.repo, {self.LUBAN: "v2\n"})
        self.assertIn("unittest", self.gate().calls)
        self.assertNotIn("unittest", self.gate().calls)
        write_files(self.repo, {".agents/tests/test_b.py": "uncommitted\n"})
        self.assertIn("unittest", self.gate().calls)
        self.assertIn("unittest", self.gate().calls)  # 未提交的输入那次不能给后面引用

    def test_uncommitted_files_outside_the_inputs_neither_rerun_nor_spoil_the_citation(self):
        self.commit(".agents/tests/test_a.py")
        write_files(self.repo, {"docs/a.md": "uncommitted\n", "GameUnity/Assets/New/临时.cs": "untracked\n"})
        first = self.gate()
        self.assertIn("unittest", first.calls)
        self.assertFalse(first.report["result"]["clean"])  # 整轮引用仍要求全部干净
        self.assertNotIn("unittest", self.gate().calls)
        write_files(self.repo, {"GameServer/Tests/MergeAuthority/New/x.ps1": "untracked\n"})
        self.assertIn("unittest", self.gate().calls)

    def write_report(self, worktree, name, status="passed", **inputs):
        """report.json of a real run in another worktree; inputs default to this checkout's first run."""
        first = self.first.steps["workflow-unit-tests"]["result"]["inputs"]
        core.write_json(worktree / ".agents/runs" / name / "report.json", {
            "runId": name, "project": str(worktree / "GameUnity"),
            "steps": [{"name": "workflow-unit-tests", "status": status, "result": {"inputs": {**first, **inputs}}}]})

    def test_a_run_in_another_worktree_is_cited_only_when_its_inputs_have_the_same_content(self):
        other = self.other_worktree()
        self.commit(".agents/tests/test_a.py")
        head = self.git("rev-parse", "HEAD")
        for name, inputs in (("9001", {}), ("9002", {"commit": head, "local": "x"}), ("9003", {"commit": head, "clean": False}),
                             ("9004", {"commit": "0" * 40}), ("9005", {"commit": None})):
            self.write_report(other, name, **inputs)
        self.assertIn("unittest", self.gate().calls)

        shutil.rmtree(self.repo / ".agents/runs")
        self.write_report(other, "8000", commit=head)  # 比上面几条旧，不被它们挡住
        self.commit("docs/a.md")
        result = self.gate()
        self.assertNotIn("unittest", result.calls)
        cited = result.steps["workflow-unit-tests"]["result"]
        self.assertEqual((cited["runId"], cited["commit"], cited["worktree"]), ("8000", head, str(other)))

    def test_a_later_failed_run_is_not_hidden_by_an_older_pass_with_the_same_inputs(self):
        self.commit(".agents/tests/test_a.py")
        head = self.git("rev-parse", "HEAD")
        failed = self.gate(unittest=(1, "FAILED (failures=1)\n"))
        self.assertEqual(self.status(failed, "workflow-unit-tests"), ["failed"])
        self.write_report(self.other_worktree(), "0000", commit=head)
        self.assertIn("unittest", self.gate(unittest=(1, "FAILED (failures=1)\n")).calls)
        self.git("revert", "--no-edit", "HEAD")  # 内容回到第一次通过时：失败的是另一份内容，不挡
        self.assertNotIn("unittest", self.gate().calls)

    def test_a_worktree_edited_during_the_run_is_not_cited(self):
        self.commit(".agents/tests/test_a.py")

        def edit(run):
            write_files(self.repo, {".agents/tests/test_a.py": "during\n"})
            return 0, "test_x (m.T.test_x) ... ok\n\nRan 1 test in 0.1s\n\nOK\n"
        self.gate(unittest=edit)
        self.git("checkout", ".agents/tests/test_a.py")
        self.assertIn("unittest", self.gate().calls)


if __name__ == "__main__":
    unittest.main()
