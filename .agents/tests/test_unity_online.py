"""Run-UnityOnline.ps1 预检与诊断：在临时检出里用 pwsh.exe 跑真实脚本，Unity CLI、dotnet、mongod 换成命令替身。

替身是一个编译出来的小程序，按文件名扮演三种命令：unity 按规则表回答并记下每次调用，dotnet build 与备好换规则候选直接成功，
dotnet 启服与 mongod 打印就绪后常驻，由脚本原有的收尾流程结束。测试只看脚本调用过什么、输出和退出码。
"""

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import threading
import time
import types
import unittest
from unittest import mock

from workflow_testing import REPO

SCRIPTS = REPO / "GameServer" / "Tests" / "MergeAuthority"
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"
SECRET = "stub-secret-token"
ASSEMBLY = "DGame.MergeBoard.PlayModeTests"
STUB_SOURCE = r"""
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

static class Stub
{
    static int Main(string[] args)
    {
        string name = Path.GetFileNameWithoutExtension(Process.GetCurrentProcess().MainModule.FileName).ToLowerInvariant();
        string dir = Environment.GetEnvironmentVariable("DGAME_STUB_DIR");
        if (name == "unity") return Unity(args, dir);
        string kind = name == "mongod" ? "start" : args.Contains("build") ? "build" : args.Contains("--prepare-unity-switch") ? "prepare"
            : args.Contains("--groups") ? "groups" : args.Contains("exercise") ? "exercise" : "run";
        File.AppendAllText(Path.Combine(dir, name + ".log"), name + "\t" + kind + "\t" + (kind == "build" ? Path.GetFileName(args[1]) : args.LastOrDefault()) + "\n");
        if (kind == "groups")
        {
            byte[] names = File.ReadAllBytes(Path.Combine(dir, "groups.txt"));
            using (Stream stdout = Console.OpenStandardOutput()) stdout.Write(names, 0, names.Length);
        }
        if (kind != "run" && kind != "start") return 0;
        if (name == "mongod")
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--logpath") File.AppendAllText(args[i + 1], "{\"msg\":\"Waiting for connections\"}\n");
        }
        else Console.WriteLine("Startup Complete");
        Thread.Sleep(120000);  // 由脚本的 Stop-Process 结束；测试中途失败时两分钟后自行退出
        return 0;
    }

    static int Unity(string[] args, string dir)
    {
        int at = Array.IndexOf(args, "--project-path");
        string project = args[at + 1];
        var positional = new List<string>();
        var options = new Dictionary<string, string>();
        for (int i = at + 2; i < args.Length; i++)
        {
            if (args[i] == "--no-log-proxy") continue;
            if (args[i].StartsWith("--")) { options[args[i].Substring(2)] = args[i + 1]; i++; }
            else positional.Add(args[i]);
        }
        string key = string.Join(" ", positional.Take(2).ToArray());
        string detail, filter;
        options.TryGetValue("detail", out detail);
        options.TryGetValue("filter", out filter);

        string log = Path.Combine(dir, "unity.log");
        var calls = File.Exists(log) ? File.ReadAllLines(log).Select(l => l.Split('\t')[1]).ToList() : new List<string>();
        var counts = new Dictionary<string, int>();
        foreach (string file in Directory.GetFiles(dir, "*.log"))
            foreach (string line in File.ReadAllLines(file))
            {
                string[] parts = line.Split('\t');
                string evt = parts[0] + ":" + parts[1];
                int count;
                counts.TryGetValue(evt, out count);
                counts[evt] = count + 1;
            }
        string shots = Path.Combine(project, "Library", "DGame.MergeBoard.Screenshots");
        File.AppendAllText(log, "unity\t" + key + "\t" + (detail ?? "") + "\t" + (filter ?? "") + "\t" + (Directory.Exists(shots) ? "shots" : "") + "\n");
        if (key == "test run" && File.Exists(Path.Combine(dir, "shots-reappear"))) Directory.CreateDirectory(shots);

        // 规则表每行：命令、detail、after（事件=次数,…）、since（事件=次数）、退出码、是否写测试状态文件、输出文件；取最后一条满足的。
        string[] chosen = null;
        foreach (string line in File.ReadAllLines(Path.Combine(dir, "rules.tsv")))
        {
            string[] rule = line.Split('\t');
            if (rule[0] != key || (rule[1] != "" && rule[1] != (detail ?? ""))) continue;
            bool ok = true;
            foreach (string cond in rule[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] pair = cond.Split('=');
                int count;
                counts.TryGetValue(pair[0], out count);
                ok &= count >= int.Parse(pair[1]);
            }
            if (rule[3] != "")
            {
                string[] pair = rule[3].Split('=');
                int last = calls.LastIndexOf(pair[0]);
                ok &= last >= 0 && calls.Skip(last + 1).Count(c => c == key) >= int.Parse(pair[1]);
            }
            if (ok) chosen = rule;
        }
        Console.Error.WriteLine("Authorization: Bearer stub-secret-token");
        if (chosen == null) return 99;
        if (chosen[5] == "1")
        {
            Directory.CreateDirectory(Path.Combine(project, "Temp"));
            File.WriteAllText(Path.Combine(project, "Temp", "pipeline_test_status.json"), "{}");
        }
        byte[] bytes = File.ReadAllBytes(Path.Combine(dir, chosen[6]));
        using (Stream stdout = Console.OpenStandardOutput()) stdout.Write(bytes, 0, bytes.Length);
        return int.Parse(chosen[4]);
    }
}
"""
FANTASY = {
    "worlds": [{"id": 1, "databases": [{"connection": "unused"}]}],
    "machines": [{"id": 1, "outerIP": "", "outerBindIP": "", "innerBindIP": "", "processes": [{"id": 1, "scenes": [
        {"type": "Authentication", "innerPort": 0, "outer": {"port": 0, "protocol": "KCP"}},
        {"type": "Gate", "innerPort": 0, "outer": {"port": 0, "protocol": "KCP"}},
    ]}]}],
}
BIN = None


def setUpModule():
    global BIN
    if not CSC.is_file():
        raise unittest.SkipTest(f"缺少 {CSC}，无法编译命令替身")
    BIN = tempfile.TemporaryDirectory()
    folder = Path(BIN.name)
    (folder / "stub.cs").write_text(STUB_SOURCE, encoding="utf-8")
    subprocess.run([str(CSC), "/nologo", f"/out:{folder / 'unity.exe'}", str(folder / "stub.cs")],
                   check=True, capture_output=True)
    (folder / "path").mkdir()
    shutil.copy(folder / "unity.exe", folder / "path" / "dotnet.exe")
    shutil.copy(folder / "unity.exe", folder / "mongod.exe")


def tearDownModule():
    if BIN:
        BIN.cleanup()


def rule(stdout="", exit=0, detail="", after=None, since=None, touch=False):
    return {"stdout": stdout, "exit": exit, "detail": detail, "after": after or {}, "since": since, "touch": touch}


def scene(path="Assets/Scenes/GameStart/GameStart.unity", dirty=False, name=None):
    return {"name": Path(path).stem if name is None else name, "path": path, "isLoaded": True,
            "isDirty": dirty, "isActive": True, "rootCount": 2}


def editor(project="{project}", status="ready", loads=7):
    return {"status": status, "projectPath": project, "playMode": "stopped", "compiling": False,
            "domainReloadInProgress": False, "codeLoadCount": loads, "role": "main"}


def finished(*results, total=None):
    """test status 的结束轮次；results 是 (全名, Passed/Failed/Skipped)。"""
    count = lambda status: sum(1 for _, s in results if s == status)
    summary = {"total": len(results) if total is None else total, "passed": count("Passed"), "failed": count("Failed"),
               "skipped": count("Skipped"), "inconclusive": 0}
    return {"status": "completed", "summary": summary,
            "results": [{"fullName": name, "status": status, "duration": 1.5,
                         "message": "expected 1\n  but was 2" if status == "Failed" else None,
                         "stackTrace": "at Case () [0x0] in Assets/Tests/Case.cs:12" if status == "Failed" else None}
                        for name, status in results]}


PASSED = finished(("OnlineMergeBoardTests.LoginOpensOneBoard", "Passed"))
CLEAN = {"status": "completed", "failed": False, "errors": [], "compilationFailed": False}
STALE = dict(CLEAN, compilationFailed=True)
BROKEN_BUILD = dict(STALE, failed=True, errors=["Assets/A.cs(1,1): error CS1002: ; expected"])
DEFAULTS = {
    "editor status": [rule(editor())],
    "test status": [rule({"status": "no_tests"}), rule(PASSED, after={"unity:test run": 1})],
    "scene list_open": [rule(scene())],
    "build get_settings": [rule({"active-build-target": "StandaloneWindows64"})],
    "script recompile": [rule({"status": "compiling"})],
    "script recompile_status": [rule(CLEAN)],
    "test run": [rule(touch=True)],
    "test list": [rule([{"FullName": f"OnlineMergeBoardTests.{name}", "Mode": "PlayMode", "Assembly": ASSEMBLY,
                         "Explicit": name == "HandRun"}
                        for name in ("LoginOpensOneBoard", "ReconnectResends", "AlphaBroken", "Bravo", "Case1", "HandRun")])],
}
READS = {"editor status", "test status", "scene list_open", "build get_settings", "script recompile_status",
         "test list"}
TRIGGERS = {"script recompile", "test run"}
LOST = {"errors": [{"code": "EDITOR_CONNECTION_LOST", "message": "Editor 连接中断"}], "token": SECRET}
# 替身跑到 PlayMode 约 3 秒；总期限留足余量，替身一直回 running 时到期落在 PlayMode 的等待里。
PLAYMODE_DEADLINE = "10"
# 受控规则：可调的数值在测试里定，测试状态清单仍取仓库规则文件；预期从这里推导，调仓库规则不影响用例。
RECHECKS = 3
TUNED = {"maxQueryFailures": 5, "pollSeconds": 1, "compileFailedRechecks": RECHECKS, "compileFailedRecheckSeconds": 1,
         "compileDeadlineSeconds": 300, "onlineDeadlineSeconds": 2400, "editModeDeadlineSeconds": 300,
         "processMarginSeconds": 300}


class OnlineScriptTestCase(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        base = Path(tmp.name).resolve()
        self.repo = base / "repo"
        scripts = self.repo / "GameServer" / "Tests" / "MergeAuthority"
        scripts.mkdir(parents=True)
        for name in ("Run-UnityOnline.ps1", "Run-Isolated.ps1", "MergeAuthority.Common.ps1", "EditorRules.json"):
            shutil.copy(SCRIPTS / name, scripts / name)
        self.script = scripts / "Run-UnityOnline.ps1"
        self.rules_file = scripts / "EditorRules.json"
        self.edit_rules(**TUNED)
        self.project = self.repo / "GameUnity"
        for folder in ("Tools", "Library", "Temp"):
            (self.project / folder).mkdir(parents=True)
        shutil.copy(Path(BIN.name) / "unity.exe", self.project / "Tools" / "unity.exe")
        main = self.repo / "GameServer" / "Server" / "Main" / "bin" / "Debug" / "net10.0"
        main.mkdir(parents=True)
        (main / "Fantasy.jsonc").write_text(json.dumps(FANTASY), encoding="utf-8")
        self.fixture = self.project / "Library" / "DGame.MergeBoard.OnlineFixture"
        self.stub = base / "stub"
        self.stub.mkdir()
        self.env = dict(os.environ, DGAME_STUB_DIR=str(self.stub), DGAME_MONGOD=str(Path(BIN.name) / "mongod.exe"),
                        PATH=str(Path(BIN.name) / "path") + os.pathsep + os.environ.get("PATH", ""))

    def edit_rules(self, **changes):
        rules = json.loads(self.rules_file.read_text(encoding="utf-8"))
        self.rules_file.write_text(json.dumps({**rules, **changes}), encoding="utf-8")

    def render_stub_responses(self, overrides):
        project = json.dumps(str(self.project))[1:-1]
        lines = []
        for index, (key, rules) in enumerate({**DEFAULTS, **overrides}.items()):
            for number, item in enumerate(rules):
                out = item["stdout"]
                text = out if isinstance(out, str) else (
                    "\n".join(json.dumps(r, ensure_ascii=False) for r in out) if isinstance(out, list)
                    else json.dumps(out, ensure_ascii=False))
                name = f"out-{index}-{number}.txt"
                (self.stub / name).write_text(text.replace("{project}", project) + ("\n" if text else ""), encoding="utf-8")
                after = ",".join(f"{event}={count}" for event, count in item["after"].items())
                since = "=".join(map(str, item["since"])) if item["since"] else ""
                lines.append("\t".join([key, item["detail"], after, since, str(item["exit"]),
                                        "1" if item["touch"] else "0", name]))
        (self.stub / "rules.tsv").write_text("\n".join(lines) + "\n", encoding="utf-8")

    def write_stub_responses(self, overrides):
        """每次运行前清空调用记录和上一轮的运行目录，再写替身 CLI 的响应表（不是 EditorRules.json，那个用 edit_rules）。"""
        for log in self.stub.glob("*.log"):
            log.unlink()
        shutil.rmtree(self.repo / ".agents", ignore_errors=True)
        self.render_stub_responses(overrides)

    def online(self, overrides=None, *args, project="GameUnity"):
        self.write_stub_responses(overrides or {})
        completed = subprocess.run(["pwsh.exe", "-NoProfile", "-File", str(self.script), "-ProjectPath", project, *args],
                                   cwd=self.repo, env=self.env, capture_output=True, stdin=subprocess.DEVNULL, timeout=180)
        output = (completed.stdout.decode("utf-8", "replace") + "\n" + completed.stderr.decode("utf-8", "replace"))
        log = lambda name: [line.split("\t") for line in (self.stub / f"{name}.log").read_text(encoding="utf-8").splitlines()] \
            if (self.stub / f"{name}.log").exists() else []
        unity = log("unity")
        databases = list((self.repo / ".agents" / "runs").glob("merge-authority-*/database"))
        lines = output.splitlines()
        run_dir = Path(lines[0].removeprefix("运行目录：")) if lines and lines[0].startswith("运行目录：") else None
        diagnostics = run_dir / "diagnostics.json" if run_dir else None
        return types.SimpleNamespace(code=completed.returncode, output=output, lines=lines,
                                     calls=[entry[1] for entry in unity], unity=unity,
                                     started=[f"{entry[0]} {entry[1]}" for entry in log("dotnet") + log("mongod")],
                                     databases=databases, run_dir=run_dir,
                                     diagnostics=json.loads(diagnostics.read_text(encoding="utf-8"))
                                     if diagnostics and diagnostics.is_file() else None)

    def first_blocked(self, result):
        return next((line for line in result.lines if line.startswith("blocked:")), None)

    def assertBlocked(self, result, stage):
        line = self.first_blocked(result)
        self.assertEqual(result.code, 2, result.output)
        self.assertIsNotNone(line, result.output)
        self.assertTrue(line.startswith(f"blocked: [{stage}] "), line)
        for part in ("已知状态：", "下一步：", "projectPath", "test status", "isDirty", "联机夹具"):
            self.assertIn(part, line)
        self.assertIn("阶段诊断：", result.output)
        self.assertNoLeak(result)
        self.assertNoReplay(result)
        return line

    def assertNoLeak(self, result):
        for raw in (SECRET, "--project-path", "--no-log-proxy", "Authorization"):
            self.assertNotIn(raw, result.output)

    def assertNoReplay(self, result):
        """只读查询加每个触发至多一次：没有重发、取消、保存场景或重启 Editor。"""
        self.assertLessEqual(set(result.calls), READS | TRIGGERS, result.calls)
        self.assertLessEqual(result.calls.count("script recompile"), 1)

    def assertNotIsolated(self, result):
        self.assertNotIn("script recompile", result.calls)
        self.assertEqual(result.started, [])
        self.assertEqual(result.databases, [])
        self.assertIn("下一步：本轮未启动隔离库、服务和 PlayMode", self.first_blocked(result))

    def assertIsolationKept(self, result):
        """自建夹具与服务进程已收尾，失败轮数据库保留，blocked 行指向上方的保留位置。"""
        self.assertFalse(self.fixture.exists())
        self.assertIn("mongod start", result.started)
        self.assertEqual(len(result.databases), 1)
        self.assertTrue(result.databases[0].is_dir())
        self.assertIn("保留 MongoDB 数据目录", result.output)
        self.assertIn("失败轮 MongoDB 数据目录保留在上方", self.first_blocked(result))

    def assertPassed(self, result, passed, total):
        self.assertEqual(result.code, 0, result.output)
        self.assertIn(f"Unity 联机验收通过：{passed}/{total}", result.output)
        self.assertFalse(self.fixture.exists())
        self.assertEqual(result.databases, [])


class DirtySceneTests(OnlineScriptTestCase):
    def test_dirty_scenes_block_before_compile_and_list_every_one(self):
        cases = {
            "单条": (scene(dirty=True), ["Assets/Scenes/GameStart/GameStart.unity"], []),
            "逐行多场景仅末项脏": ([scene("Assets/A.unity"), scene("Assets/B.unity"), scene("Assets/C.unity", dirty=True)],
                           ["Assets/C.unity"], ["Assets/A.unity", "Assets/B.unity"]),
            "数组含未命名场景": (json.dumps([scene("Assets/A.unity", dirty=True), scene("", dirty=True, name="")]),
                         ["Assets/A.unity", "未命名场景"], []),
            "path 为 null 或缺失": ([dict(scene("", dirty=True, name=""), path=None),
                                 {"name": "B", "isLoaded": True, "isDirty": True}], ["未命名场景", "B"], []),
        }
        for label, (stdout, listed, clean) in cases.items():
            with self.subTest(label):
                result = self.online({"scene list_open": [rule(stdout)]})
                line = self.assertBlocked(result, "预检")
                for name in listed:
                    self.assertIn(name, line)
                for name in clean:
                    self.assertNotIn(name, line)
                self.assertNotIsolated(result)
                self.assertIn("编译 0.0 s，轮询 0，查询失败 0，到期 0", result.output)

    def test_clean_scenes_pass_as_one_record_an_array_or_lines(self):
        two = [scene("Assets/A.unity"), scene("", name="")]
        cases = {"单条": scene(), "数组": json.dumps(two), "逐行": two, "path 为 null": dict(scene("", name=""), path=None)}
        for label, stdout in cases.items():
            with self.subTest(label):
                self.assertPassed(self.online({"scene list_open": [rule(stdout)]}), 1, 1)


class UnknownStateTests(OnlineScriptTestCase):
    def test_unknown_editor_test_or_fixture_state_blocks_before_compile(self):
        cases = {
            "工程不符": ({"editor status": [rule(editor(project=r"D:\Other\GameUnity"))]}, "工程不符"),
            "测试忙": ({"test status": [rule({"status": "running"})]}, "已有 Unity 测试在运行"),
            "缺状态": ({"test status": [rule({"summary": {}})]}, "无法确定 Unity 测试状态"),
            "未知状态": ({"test status": [rule({"status": "paused"})]}, "测试状态未知"),
        }
        for label, (overrides, reason) in cases.items():
            with self.subTest(label):
                result = self.online(overrides)
                self.assertIn(reason, self.assertBlocked(result, "预检"))
                self.assertNotIsolated(result)

    def test_fixture_is_cleared_only_when_nobody_holds_it_and_no_test_runs(self):
        leave = lambda: self.fixture.write_text("1\n2\n", encoding="utf-8")
        leave()
        with open(self.fixture, encoding="utf-8") as holder:  # Python 打开的文件在 Windows 上同样删不掉
            result = self.online()
            self.assertIn("联机夹具正被占用", self.assertBlocked(result, "预检"))
            self.assertNotIsolated(result)
            self.assertEqual(holder.read(), "1\n2\n")

        result = self.online({"test status": [rule({"status": "running"})]})  # 脚本没了，Editor 里的测试还在跑
        self.assertIn("已有 Unity 测试在运行", self.assertBlocked(result, "预检"))
        self.assertEqual(self.fixture.read_text(encoding="utf-8"), "1\n2\n")

        result = self.online()
        self.assertPassed(result, 1, 1)
        self.assertIn("已清掉上次中断留下的联机夹具", result.output)

    def test_fixture_is_held_and_readable_while_the_script_runs(self):
        seen = []

        def probe():
            deadline = time.monotonic() + 60
            while time.monotonic() < deadline and not seen:
                try:
                    lines = self.fixture.read_text(encoding="utf-8").splitlines()
                except OSError:
                    lines = []
                if len(lines) == 3:
                    try:
                        self.fixture.unlink()
                        seen.append("删掉了")
                    except PermissionError:
                        seen.append("删不掉")
                time.sleep(0.02)

        watcher = threading.Thread(target=probe)
        watcher.start()
        self.assertPassed(self.online(), 1, 1)
        watcher.join()
        self.assertEqual(seen, ["删不掉"])

    def test_other_active_platform_blocks_the_gate_modes_and_only_warns_in_full(self):
        cases = {"活动平台为 Android": rule({"active-build-target": "Android"}), "无法确定活动平台": rule(LOST, exit=1)}
        for reason, response in cases.items():
            for args in (["-Mode", "CompileOnly"], ["-Mode", "PrecheckOnly"], ["-Mode", "SkipCompile", "-ExpectCodeLoadCount", "7"]):
                with self.subTest(reason, args=args):
                    result = self.online({"build get_settings": [response]}, *args)
                    line = self.assertBlocked(result, "预检")
                    self.assertIn(reason, line)
                    self.assertIn("StandaloneWindows64", line)
                    self.assertNotIsolated(result)
            with self.subTest(reason, mode="Full"):
                result = self.online({"build get_settings": [response]})
                self.assertPassed(result, 1, 1)
                self.assertIn(f"提醒：{reason}", result.output)
        self.assertNotIn("提醒：", self.online().output)

    def test_empty_or_broken_scene_responses_block(self):
        cases = {"空输出": rule(""), "损坏": rule("{not json"), "空数组": rule("[]"),
                 "缺 isDirty": rule({"name": "A", "path": "Assets/A.unity"}),
                 "isDirty 非布尔": rule([scene("Assets/A.unity"), dict(scene("Assets/B.unity"), isDirty="false")]),
                 "非零退出": rule(LOST, exit=1)}
        for label, response in cases.items():
            with self.subTest(label):
                result = self.online({"scene list_open": [response]})
                self.assertIn("scene list_open 响应为空或无法解析", self.assertBlocked(result, "预检"))
                self.assertNotIsolated(result)

    def test_project_path_outside_this_checkout_blocks_right_after_the_run_directory(self):
        (self.repo / "Other").mkdir()
        for project in ("Other", "Missing"):
            with self.subTest(project):
                result = self.online({}, project=project)
                self.assertEqual(result.code, 2, result.output)
                self.assertTrue(result.lines[0].startswith("运行目录："), result.output)
                self.assertTrue(result.lines[1].startswith("blocked: [预检] -ProjectPath"), result.output)
                self.assertEqual(result.calls, [])
                self.assertNotIsolated(result)

    def test_previous_failed_run_only_means_idle(self):
        old = finished(("OnlineMergeBoardTests.OldFailure", "Failed"))
        result = self.online({"test status": [rule(old, exit=6), rule(PASSED, after={"unity:test run": 1})]})
        self.assertPassed(result, 1, 1)
        self.assertNotIn("OldFailure", result.output)

    def test_old_status_file_is_never_taken_as_this_run(self):
        old = finished(("OnlineMergeBoardTests.OldPass", "Passed"))
        result = self.online({"test status": [rule(old)], "test run": [rule()]}, "-TimeoutSeconds", PLAYMODE_DEADLINE)
        self.assertIn("不能采信旧结果", self.assertBlocked(result, "PlayMode"))
        self.assertEqual(result.calls.count("test run"), 1)
        self.assertIsolationKept(result)

    def test_dirty_scene_after_the_reload_blocks_before_the_isolated_fixture(self):
        dirty = [scene("Assets/A.unity"), scene("Assets/B.unity", dirty=True)]
        result = self.online({"scene list_open": [rule(scene()), rule(dirty, after={"unity:script recompile": 1})]})
        self.assertIn("Assets/B.unity", self.assertBlocked(result, "编译后核对"))
        self.assertEqual(result.calls.count("script recompile"), 1)
        self.assertEqual(result.started, [])

    def test_busy_tests_right_after_the_server_starts_block_and_keep_the_database(self):
        result = self.online({"test status": [rule({"status": "no_tests"}),
                                              rule({"status": "running"}, after={"dotnet:run": 1})]})
        self.assertIn("已有 Unity 测试在运行", self.assertBlocked(result, "服务启动后核对"))
        self.assertNotIn("test run", result.calls)
        self.assertIsolationKept(result)

    def test_changes_right_before_the_run_or_during_it_block(self):
        """预检、编译后、服务启动后各核对一次（editor status 编译时还多读一次），之后的变化由 test run 前的那次核对拦下。"""
        moved = editor(project=r"D:\Moved\GameUnity")
        cases = {
            "末场景脏": ({"scene list_open": [rule(scene()), rule([scene("Assets/A.unity"), scene("Assets/B.unity", dirty=True)],
                                                                  after={"unity:scene list_open": 3})]}, "Assets/B.unity", "未结束", 0),
            "测试忙": ({"test status": [rule({"status": "no_tests"}), rule({"status": "running"}, after={"unity:test status": 3})]},
                    "已有 Unity 测试在运行", "未结束", 0),
            "路径变化": ({"editor status": [rule(editor()), rule(moved, after={"unity:editor status": 4})]}, "工程不符", "未结束", 0),
            "运行中路径变化": ({"editor status": [rule(editor()), rule(moved, after={"unity:test run": 1})]}, "工程不符", "已结束", 1),
        }
        for label, (overrides, reason, state, runs) in cases.items():
            with self.subTest(label):
                result = self.online(overrides)
                line = self.assertBlocked(result, "PlayMode")
                self.assertIn(reason, line)
                self.assertIn(f"PlayMode={state}", line)
                self.assertEqual(result.calls.count("test run"), runs)
                self.assertIsolationKept(result)


class DisconnectTests(OnlineScriptTestCase):
    def test_disconnects_and_timeouts_block_with_the_stage_and_next_step(self):
        cases = {
            "预检断连": ({"editor status": [rule(LOST, exit=1)]}, [], "预检", "EDITOR_CONNECTION_LOST"),
            "编译触发超时": ({"script recompile": [rule({"errors": [{"code": "REQUEST_TIMEOUT", "message": "超时"}]}, exit=1)]},
                       [], "编译", "REQUEST_TIMEOUT"),
            "编译轮询断连": ({"script recompile_status": [rule(LOST, exit=1)]}, [], "编译", "连续 6 次查询失败"),
            "测试启动断连": ({"test run": [rule(LOST, exit=1)]}, [], "PlayMode", "test run 未确认启动"),
            "测试轮询超时": ({"test status": [rule({"status": "no_tests"}),
                                          rule({"status": "running"}, after={"unity:test run": 1})]},
                       ["-TimeoutSeconds", PLAYMODE_DEADLINE], "PlayMode",
                       f"等待 PlayMode 测试：总期限 {PLAYMODE_DEADLINE} 秒已用尽"),
        }
        for label, (overrides, args, stage, reason) in cases.items():
            with self.subTest(label):
                result = self.online(overrides, *args)
                self.assertIn(reason, self.assertBlocked(result, stage))
                self.assertLessEqual(result.calls.count("test run"), 1)
                if stage == "PlayMode":
                    self.assertIsolationKept(result)
                else:
                    self.assertEqual(result.started, [])


class DiagnosticsTests(OnlineScriptTestCase):
    def stages(self, result):
        report = next(line for line in result.lines if line.startswith("阶段诊断："))
        return {part.split(" ")[0]: part for part in report.removeprefix("阶段诊断：").split("；")}

    def assertCounts(self, result, stage, polls, failures, expired):
        self.assertRegex(self.stages(result)[stage],
                         rf"^{stage} \d+\.\d s，轮询 {polls}，查询失败 {failures}，到期 {expired}$")

    def assertDiagnosticsFile(self, result, outcome):
        """diagnostics.json 的结局与每阶段四个数和终端那一行一致，不含原始输出。"""
        self.assertIsNotNone(result.diagnostics, result.output)
        self.assertEqual(result.diagnostics["outcome"], outcome)
        written = {name: f"{name} {stage['seconds']:.1f} s，轮询 {stage['polls']}，查询失败 {stage['queryFailures']}，"
                         f"到期 {stage['expired']}" for name, stage in result.diagnostics["stages"].items()}
        self.assertEqual(written, self.stages(result))
        self.assertNotIn(SECRET, (result.run_dir / "diagnostics.json").read_text(encoding="utf-8"))

    def test_success_reports_every_stage_including_zeros_without_raw_output(self):
        result = self.online({}, "-TestFilter", "LoginOpens|ReconnectResends")
        self.assertPassed(result, 1, 1)
        self.assertEqual(list(self.stages(result)), ["预检", "编译", "编译后核对", "服务启动", "服务启动后核对", "PlayMode"])
        # 每次核对 3 次查询，预检多读一次活动平台，编译后带过滤时多读一次用例清单；编译与 PlayMode 各等一次状态与一次 editor status。
        for stage, polls in {"预检": 4, "编译": 2, "编译后核对": 4, "服务启动": 0, "服务启动后核对": 3, "PlayMode": 5}.items():
            self.assertCounts(result, stage, polls, 0, 0)
        self.assertDiagnosticsFile(result, "passed")
        self.assertIsNone(result.diagnostics["lastFailure"])
        self.assertEqual({key: result.diagnostics[key] for key in ("mode", "scriptRecompileCalls", "codeLoadCount")},
                         {"mode": "Full", "scriptRecompileCalls": 1, "codeLoadCount": 7})
        self.assertNoLeak(result)

    def test_query_failures_and_expired_waits_are_counted_apart(self):
        recovered = self.online({"script recompile_status": [rule(LOST, exit=1), rule(CLEAN, since=("script recompile", 2))]})
        self.assertPassed(recovered, 1, 1)
        self.assertCounts(recovered, "编译", 4, 2, 0)
        self.assertCounts(recovered, "PlayMode", 5, 0, 0)
        self.assertDiagnosticsFile(recovered, "passed")
        self.assertEqual(recovered.diagnostics["lastFailure"], {"query": "script recompile_status", "exitCode": 1,
                                                                "tail": "EDITOR_CONNECTION_LOST Editor 连接中断"})
        expired = self.online({"test status": [rule({"status": "no_tests"}),
                                               rule({"status": "running"}, after={"unity:test run": 1})]},
                              "-TimeoutSeconds", PLAYMODE_DEADLINE)
        self.assertBlocked(expired, "PlayMode")
        self.assertCounts(expired, "编译", 2, 0, 0)
        self.assertCounts(expired, "PlayMode", r"\d+", 0, 1)
        self.assertDiagnosticsFile(expired, "blocked")

    def test_failed_and_blocked_runs_also_write_the_file(self):
        failed = self.online({"script recompile_status": [rule(BROKEN_BUILD)]})
        self.assertEqual(failed.code, 1, failed.output)
        self.assertDiagnosticsFile(failed, "failed")
        dirty = self.online({"scene list_open": [rule(scene(dirty=True))]})
        self.assertBlocked(dirty, "预检")
        self.assertDiagnosticsFile(dirty, "blocked")
        broken = self.online({"scene list_open": [rule(LOST, exit=1)]})
        self.assertBlocked(broken, "预检")
        self.assertCounts(broken, "预检", 3, 1, 0)
        self.assertEqual(broken.diagnostics["lastFailure"]["query"], "scene list_open")


class RunDirectoryTests(OnlineScriptTestCase):
    def test_default_run_directory_is_new_and_printed_first(self):
        result = self.online({})
        self.assertPassed(result, 1, 1)
        self.assertEqual(result.run_dir.parent, self.repo / ".agents" / "runs")
        self.assertRegex(result.run_dir.name, r"^merge-authority-[0-9a-f]{32}$")
        self.assertTrue((result.run_dir / "diagnostics.json").is_file())

    def test_given_run_directory_holds_the_diagnostics_and_the_kept_database(self):
        given = self.repo.parent / "given-run"
        broken = finished(("OnlineMergeBoardTests.Broken", "Failed"))
        result = self.online({"test status": [rule({"status": "no_tests"}), rule(broken, exit=6, after={"unity:test run": 1})]},
                             "-RunDirectory", str(given))
        self.assertEqual(result.code, 1, result.output)
        self.assertEqual(result.run_dir, given)
        self.assertEqual(result.diagnostics["outcome"], "failed")
        self.assertTrue((given / "database").is_dir())
        self.assertTrue((given / "results-1.json").is_file())
        self.assertIn(f"保留 MongoDB 数据目录：{given / 'database'}", result.output)
        self.assertEqual(result.databases, [])


class RulesFileTests(OnlineScriptTestCase):
    def test_limits_and_test_states_come_from_the_rules_file(self):
        self.edit_rules(maxQueryFailures=2)
        result = self.online({"script recompile_status": [rule(LOST, exit=1)]})
        self.assertIn("连续 3 次查询失败", self.assertBlocked(result, "编译"))
        self.edit_rules(busyTestStatuses=["running", "no_tests"], idleTestStatuses=["completed"])
        self.assertIn("已有 Unity 测试在运行（test status=no_tests）", self.assertBlocked(self.online({}), "预检"))
        self.edit_rules(busyTestStatuses=["running"], idleTestStatuses=["completed", "no_tests"], compileFailedRechecks=0)
        result = self.online({"script recompile_status": [rule(STALE), rule(CLEAN, since=("script recompile", 2))]})
        self.assertEqual(result.code, 1, result.output)
        self.assertIn("errors 为空", result.output)

    def test_missing_or_broken_rules_file_blocks_before_the_editor(self):
        rules = json.loads(self.rules_file.read_text(encoding="utf-8"))
        cases = {"缺失": None, "损坏": "{not json", "缺项": json.dumps({"busyTestStatuses": ["running"]}),
                 "类型不对": json.dumps({**rules, "pollSeconds": "1"}),
                 # J7：轮询间隔与期限须大于 0，与 core.editor_rules 同口径
                 "轮询为 0": json.dumps({**rules, "pollSeconds": 0}),
                 "期限为 0": json.dumps({**rules, "onlineDeadlineSeconds": 0})}
        for label, text in cases.items():
            with self.subTest(label):
                if text is None:
                    self.rules_file.unlink(missing_ok=True)
                else:
                    self.rules_file.write_text(text, encoding="utf-8")
                result = self.online({})
                self.assertIn(f"规则文件缺失或损坏：{self.rules_file}", self.assertBlocked(result, "预检"))
                self.assertEqual(result.calls, [])
                self.assertEqual(result.diagnostics["outcome"], "blocked")


class ModeTests(OnlineScriptTestCase):
    def assertModeFile(self, result, mode, recompiles, loads):
        self.assertEqual({key: result.diagnostics[key] for key in ("outcome", "mode", "scriptRecompileCalls", "codeLoadCount")},
                         {"outcome": "passed", "mode": mode, "scriptRecompileCalls": recompiles, "codeLoadCount": loads})

    def test_compile_and_precheck_only_never_look_for_mongodb_or_start_services(self):
        self.env["DGAME_MONGOD"] = str(self.repo / "missing" / "mongod.exe")
        full = self.online({})
        self.assertIn("环境变量 DGAME_MONGOD 指向的文件不存在", self.assertBlocked(full, "预检"))
        self.assertEqual(full.calls, [])

        compiled = self.online({"editor status": [rule(editor()), rule(editor(loads=8), after={"unity:script recompile": 1})]},
                               "-Mode", "CompileOnly", "-TestFilter", "LoginOpens")
        self.assertEqual(compiled.code, 0, compiled.output)
        self.assertIn("Unity 编译通过：codeLoadCount=8", compiled.lines)
        self.assertEqual(compiled.calls.count("script recompile"), 1)
        self.assertNotIn("test run", compiled.calls)
        self.assertEqual((compiled.started, compiled.databases), ([], []))
        self.assertFalse(self.fixture.exists())
        self.assertModeFile(compiled, "CompileOnly", 1, 8)
        self.assertEqual(list(compiled.diagnostics["stages"]),
                         ["预检", "编译", "编译后核对", "服务启动", "服务启动后核对", "PlayMode"])

        checked = self.online({}, "-Mode", "PrecheckOnly")
        self.assertEqual(checked.code, 0, checked.output)
        self.assertIn("Unity 预检通过", checked.lines)
        self.assertEqual(sorted(set(checked.calls)), ["build get_settings", "editor status", "scene list_open", "test status"])
        self.assertEqual(checked.started, [])
        self.assertModeFile(checked, "PrecheckOnly", 0, None)
        self.assertIn("已有 Unity 测试在运行", self.assertBlocked(
            self.online({"test status": [rule({"status": "running"})]}, "-Mode", "PrecheckOnly"), "预检"))

    def test_skip_compile_reads_the_given_build_then_runs_playmode(self):
        result = self.online({}, "-Mode", "SkipCompile", "-ExpectCodeLoadCount", "7")
        self.assertPassed(result, 1, 1)
        self.assertNotIn("script recompile", result.calls)
        self.assertIn("mongod start", result.started)
        self.assertModeFile(result, "SkipCompile", 0, 7)

    def test_skip_compile_blocks_unless_the_given_build_compiled_cleanly(self):
        cases = {
            "版本不符": ({"editor status": [rule(editor(loads=6))]}, "codeLoadCount=6"),
            "正在编译": ({"editor status": [rule(editor()), rule(dict(editor(), compiling=True),
                                                                   after={"unity:scene list_open": 1})]}, "不是待测的"),
            "从未编译": ({"script recompile_status": [rule({"status": "idle"})]}, "上次编译状态为 idle"),
            "有错": ({"script recompile_status": [rule(BROKEN_BUILD)]}, "errors 1 条"),
        }
        for label, (overrides, reason) in cases.items():
            with self.subTest(label):
                result = self.online(overrides, "-Mode", "SkipCompile", "-ExpectCodeLoadCount", "7")
                line = self.assertBlocked(result, "编译")
                self.assertIn(reason, line)
                self.assertIn("先以 -Mode CompileOnly 编译", line)
                self.assertNotIsolated(result)
                self.assertEqual(result.diagnostics["scriptRecompileCalls"], 0)

    def test_usage_errors_exit_2_without_a_run(self):
        cases = {"非法模式": ["-Mode", "Fast"], "缺版本": ["-Mode", "SkipCompile"],
                 "多给版本": ["-Mode", "Full", "-ExpectCodeLoadCount", "7"], "空过滤": ["-TestFilter", " | "]}
        for label, args in cases.items():
            with self.subTest(label):
                result = self.online({}, *args)
                self.assertEqual(result.code, 2, result.output)
                self.assertTrue(result.lines[0].startswith("用法错误："), result.output)
                self.assertEqual((result.calls, result.run_dir), ([], None))
                self.assertFalse((self.repo / ".agents").exists())


class TotalDeadlineTests(OnlineScriptTestCase):
    def test_waits_share_one_deadline_and_report_the_stage(self):
        # 编译等待约 4 秒、域重载等待约 12 秒，单看都在 14 秒内，合计超出：到期落在第二段。机器慢时第一段仍有约 10 秒余量。
        result = self.online({
            "script recompile_status": [rule({"status": "compiling"}), rule(CLEAN, since=("script recompile", 4))],
            "editor status": [rule(editor()), rule(editor(status="reloading"), since=("script recompile", 0)),
                              rule(editor(), since=("script recompile", 12))],
        }, "-TimeoutSeconds", "14")
        line = self.assertBlocked(result, "编译")
        self.assertIn("等待编译后的域重载：总期限 14 秒已用尽", line)
        self.assertEqual(result.calls.count("script recompile_status"), 5)
        self.assertEqual(result.started, [])
        self.assertEqual(result.diagnostics["stages"]["编译"]["expired"], 1)


class FailureTests(OnlineScriptTestCase):
    def test_compile_failures_exit_1_before_the_fixture(self):
        cases = {"非零退出且 failed": {"script recompile": [rule({"status": "failed"}, exit=6)],
                                    "script recompile_status": [rule(BROKEN_BUILD)]},
                 "触发后确认失败": {"script recompile_status": [rule(BROKEN_BUILD)]}}
        for label, overrides in cases.items():
            with self.subTest(label):
                result = self.online(overrides)
                self.assertEqual(result.code, 1, result.output)
                self.assertIn("Unity 编译未通过（1 个错误）", result.output)
                self.assertIn("error CS1002", result.output)
                self.assertIsNone(self.first_blocked(result))
                self.assertEqual(result.started, [])
                self.assertEqual(result.calls.count("script recompile"), 1)

    def test_stale_compilation_failed_is_rechecked_read_only(self):
        """CompileFailedTransient：前两次 compilationFailed 为 true、之后为 false 判通过；一直为 true 且 errors 为空判失败。"""
        transient = {"script recompile_status": [rule(STALE), rule(CLEAN, after={"unity:script recompile_status": 2})]}
        stuck = {"script recompile_status": [rule(STALE)]}
        for mode in ("Full", "CompileOnly", "SkipCompile"):
            args = ["-Mode", mode] + (["-ExpectCodeLoadCount", "7"] if mode == "SkipCompile" else [])
            with self.subTest(mode):
                cleared = self.online(transient, *args)
                self.assertEqual(cleared.code, 0, cleared.output)
                self.assertEqual(cleared.calls.count("script recompile_status"), 3)
                self.assertEqual(cleared.calls.count("script recompile"), 0 if mode == "SkipCompile" else 1)
                kept = self.online(stuck, *args)
                self.assertEqual(kept.calls.count("script recompile_status"), 1 + RECHECKS)
                self.assertEqual(kept.started, [])
                if mode == "SkipCompile":
                    self.assertIn("先以 -Mode CompileOnly 编译", self.assertBlocked(kept, "编译"))
                else:
                    self.assertEqual(kept.code, 1, kept.output)
                    self.assertIn("errors 为空", kept.output)
                    self.assertIn("读 console 的 error", kept.output)

    def test_unknown_or_unparsable_non_zero_compile_responses_are_blocked(self):
        for label, response in {"无法解析": rule("garbage", exit=1), "未知状态": rule({"status": "weird"}, exit=6)}.items():
            with self.subTest(label):
                result = self.online({"script recompile": [response]})
                self.assertIn("script recompile 未确认启动", self.assertBlocked(result, "编译"))
                self.assertEqual(result.started, [])

    def test_failed_skipped_or_empty_runs_fail(self):
        broken = finished(("OnlineMergeBoardTests.Broken", "Failed"), ("OnlineMergeBoardTests.Fine", "Passed"))
        skipped = finished(("OnlineMergeBoardTests.Skipped", "Skipped"))
        cases = {
            "失败": (broken, 6, "FAIL OnlineMergeBoardTests.Broken: expected 1"),
            "跳过": (skipped, 0, "跳过 1"),
            "零用例": (finished(total=0), 2, "Unity 联机验收未通过：通过 0/0"),
        }
        for label, (status, code, text) in cases.items():
            with self.subTest(label):
                result = self.online({"test status": [rule({"status": "no_tests"}),
                                                      rule(status, exit=code, after={"unity:test run": 1}),
                                                      rule(status, exit=code, detail="failures", after={"unity:test run": 1})]},
                                     "-TestFilter", "Online")
                self.assertEqual(result.code, 1, result.output)
                self.assertIn(text, result.output)
                self.assertIsNone(self.first_blocked(result))
                if label == "失败":
                    self.assertIn("  at Case () [0x0] in Assets/Tests/Case.cs:12", result.output)


class FilterAndDetailTests(OnlineScriptTestCase):
    """失败详情、结果文件、多个片段合成一次运行、过滤通过时的耗时列表与开跑前的零匹配检查。"""

    def failed_run(self, status):
        return {"test status": [rule({"status": "no_tests"}), rule(status, exit=6, after={"unity:test run": 1})]}

    def test_failure_lines_carry_the_message_and_two_asset_frames(self):
        """FailureDetail：Expected / But was 进续行，超过 6 行注明剩余行数和完整结果的路径，Windows 风格 Assets\\ 栈帧取前两条。"""
        message = "\x1b[31m等待超时\x1b[0m\n  Expected: 3\n  But was:  2\n\n" + "\n".join(f"  第 {n} 行" for n in range(1, 7))
        stack = ("at Wait () [0x0] in D:\\W\\GameUnity\\Assets\\Tests\\PlayMode\\Fixture.cs:88\n"
                 "at Library.Run () [0x0] in <0>:0\n"
                 "at Case () [0x0] in D:\\W\\GameUnity\\Assets\\Tests\\PlayMode\\OnlineMergeBoardTests.cs:232\n"
                 "at Third () [0x0] in Assets/Tests/PlayMode/Other.cs:5")
        broken = {"status": "completed", "summary": {"total": 1, "passed": 0, "failed": 1, "skipped": 0, "inconclusive": 0},
                  "results": [{"fullName": "OnlineMergeBoardTests.Broken", "status": "Failed", "duration": 9.0,
                               "message": message, "stackTrace": stack}]}
        result = self.online(self.failed_run(broken), "-TestFilter", "Broken")
        self.assertEqual(result.code, 1, result.output)
        start = result.lines.index("FAIL OnlineMergeBoardTests.Broken: 等待超时")
        self.assertEqual(result.lines[start + 1:start + 10], [
            "  Expected: 3", "  But was:  2", "  第 1 行", "  第 2 行", "  第 3 行", "  第 4 行",
            f"  （另 2 行）{result.run_dir / 'results-1.json'}",
            r"  at Wait () [0x0] in D:\W\GameUnity\Assets\Tests\PlayMode\Fixture.cs:88",
            r"  at Case () [0x0] in D:\W\GameUnity\Assets\Tests\PlayMode\OnlineMergeBoardTests.cs:232",
        ])
        self.assertNotIn("Other.cs", result.output)
        self.assertNotIn("\x1b", result.output)

    def test_several_fragments_share_one_run_and_one_result_file(self):
        """重叠的片段也只启动一次：过滤原样合并，结果只有 results-1.json，失败时带详情，通过时 failures 为空。"""
        case, bravo = "OnlineMergeBoardTests.AlphaBroken", "OnlineMergeBoardTests.Bravo"
        for label, overrides, code in (
                ("失败", self.failed_run(finished((case, "Failed"), (bravo, "Passed"))), 1),
                ("通过", {"test status": [rule({"status": "no_tests"}),
                                        rule(finished((case, "Passed"), (bravo, "Passed")), after={"unity:test run": 1})]}, 0)):
            with self.subTest(label):
                result = self.online(overrides, "-TestFilter", "Alpha | AlphaBroken|Bravo")
                self.assertEqual(result.code, code, result.output)
                self.assertIsNone(self.first_blocked(result))
                self.assertEqual([entry[3] for entry in result.unity if entry[1] == "test run"], ["Alpha|AlphaBroken|Bravo"])
                self.assertEqual([path.name for path in result.run_dir.glob("results-*.json")], ["results-1.json"])
                written = json.loads((result.run_dir / "results-1.json").read_text(encoding="utf-8"))
                self.assertEqual(written["filter"], "Alpha|AlphaBroken|Bravo")
                self.assertEqual([(item["fullName"], item["duration"]) for item in written["status"]["results"]],
                                 [(case, 1.5), (bravo, 1.5)])
                self.assertNotIn("Activity", written["status"])
                if code:
                    self.assertIn(f"FAIL {case}: expected 1", result.lines)
                    self.assertIn("Unity 联机验收未通过：通过 1/2，失败 1，跳过 0，不确定 0", result.output)
                    self.assertEqual(written["failures"]["results"][0]["message"], "expected 1\n  but was 2")
                else:
                    self.assertPassed(result, 2, 2)
                    self.assertIsNone(written["failures"])

    def test_unmatched_segments_are_all_listed_before_anything_starts(self):
        """任一段零匹配就在编译后失败：列出全部写错的段（[Explicit] 用例不算匹配），不起服务也不跑测试。"""
        for args in ([], ["-Mode", "SkipCompile", "-ExpectCodeLoadCount", "7"]):
            with self.subTest(args):
                result = self.online({}, "-TestFilter", "loginopens|NoSuchCase | HandRun", *args)
                self.assertEqual(result.code, 1, result.output)
                self.assertIn("-TestFilter 有 2 段未匹配任何 PlayMode 用例：'NoSuchCase'、'HandRun'", result.output)
                self.assertIsNone(self.first_blocked(result))
                self.assertNotIn("test run", result.calls)
                self.assertEqual((result.started, result.databases), ([], []))
                self.assertEqual(result.diagnostics["outcome"], "failed")
        lost = self.online({"test list": [rule(LOST, exit=1)]}, "-TestFilter", "LoginOpens")
        self.assertIn("读不到 PlayMode 用例清单", self.assertBlocked(lost, "编译后核对"))
        self.assertEqual(lost.started, [])

    def test_filtered_passes_list_every_duration_and_full_runs_the_slowest_five(self):
        names = [f"OnlineMergeBoardTests.Case{n}" for n in range(1, 8)]
        passed = finished(*((name, "Passed") for name in names))
        for number, case in enumerate(passed["results"], 1):
            case["duration"] = float(number)
        listed = lambda result: [line for line in result.lines if line.endswith(tuple(names))]
        filtered = self.online({"test status": [rule({"status": "no_tests"}), rule(passed, after={"unity:test run": 1})]},
                               "-TestFilter", "Case")
        self.assertPassed(filtered, 7, 7)
        self.assertEqual(listed(filtered), [f"  {n:6.1f} s  OnlineMergeBoardTests.Case{n}" for n in range(7, 0, -1)])
        full = self.online({"test status": [rule({"status": "no_tests"}), rule(passed, after={"unity:test run": 1})]})
        self.assertPassed(full, 7, 7)
        self.assertEqual(len(listed(full)), 5)


class IsolatedOnlyTests(OnlineScriptTestCase):
    """Run-Isolated.ps1 -Only：组名取自验收程序，写错或与 -From、-Exercise 同给时不起服务，跑时只起演练阶段。"""

    def isolated(self, *args, command=None):
        self.write_stub_responses({})
        (self.stub / "groups.txt").write_text("主流程\n坏档\n玩家下线\n", encoding="utf-8")
        script = self.script.with_name("Run-Isolated.ps1")
        given = ["-Command", f"& '{script}' {command}; exit $LASTEXITCODE"] if command else ["-File", str(script), *args]
        completed = subprocess.run(["pwsh.exe", "-NoProfile", *given], cwd=self.repo, env=self.env, capture_output=True,
                                   stdin=subprocess.DEVNULL, timeout=180)
        log = [line.split("\t") for path in (self.stub / "dotnet.log", self.stub / "mongod.log") if path.exists()
               for line in path.read_text(encoding="utf-8").splitlines()]
        return types.SimpleNamespace(code=completed.returncode, log=log, kinds=[entry[1] for entry in log],
                                     output=(completed.stdout + b"\n" + completed.stderr).decode("utf-8", "replace"),
                                     runs=list((self.repo / ".agents" / "runs").glob("merge-authority-*")))

    def test_unknown_groups_are_listed_before_anything_starts(self):
        for only in ("坏档|不存在|也没有", ""):
            with self.subTest(only):
                result = self.isolated("-Only", only)
                self.assertEqual(result.code, 2, result.output)
                self.assertIn("'不存在'、'也没有'" if only else "''", result.output)
                self.assertIn("可选的组：主流程、坏档、玩家下线", result.output)
                self.assertEqual((result.kinds, result.runs), (["build", "groups"], []))

    def test_only_cannot_be_combined_with_from_or_a_callback(self):
        for label, result in (("-From", self.isolated("-Only", "坏档", "-From", "switch")),
                              ("-Exercise", self.isolated(command="-Only 坏档 -Exercise { '不该执行' }"))):
            with self.subTest(label):
                self.assertEqual(result.code, 2, result.output)
                self.assertIn("用法错误：-Only 不能与 -From 或 -Exercise 同时给", result.output)
                self.assertEqual((result.log, result.runs), ([], []))

    def test_only_runs_the_exercise_phase_with_the_chosen_groups(self):
        result = self.isolated("-Only", "玩家下线| 坏档")
        self.assertEqual(result.code, 0, result.output)
        self.assertEqual([entry[2] for entry in result.log if entry[1] == "exercise"], ["坏档|玩家下线"])
        self.assertEqual({entry[2] for entry in result.log if entry[1] == "build"}, {"MergeAuthority", "Main", "GameHeadless"})
        self.assertEqual((result.kinds.count("run"), result.kinds.count("start")), (1, 1))
        self.assertIn("提醒：-Only 只跑了演练阶段的坏档、玩家下线，不是完整结果", result.output)
        self.assertEqual(len(result.runs), 1)
        self.assertFalse((result.runs[0] / "database").exists())
        self.assertFalse((result.runs[0] / "headless-baseline.json").exists())


class ScreenshotFolderTests(OnlineScriptTestCase):
    """残留的取图目录：不带过滤时挪开，任何出口都挪回；带过滤不动。"""

    def setUp(self):
        super().setUp()
        self.shots = self.project / "Library" / "DGame.MergeBoard.Screenshots"
        self.shots.mkdir()
        (self.shots / "old.png").write_text("old", encoding="utf-8")

    def parked(self):
        return list(self.shots.parent.glob(self.shots.name + ".*"))

    def shooting(self, result):
        """每次 test run 时取图目录在不在。"""
        return [entry[4] == "shots" for entry in result.unity if entry[1] == "test run"]

    def after_run(self, status, code=0):
        return {"test status": [rule({"status": "no_tests"}), rule(status, exit=code, after={"unity:test run": 1})]}

    def test_full_runs_park_the_folder_and_bring_it_back_on_every_exit(self):
        stopped = {"status": "error", "message": "Last started test: OnlineMergeBoardTests.Bravo"}
        cases = {
            "通过": ({}, 0),
            "用例失败": (self.after_run(finished(("OnlineMergeBoardTests.Broken", "Failed")), 6), 1),
            "blocked": ({"test run": [rule(LOST, exit=1)]}, 2),
            "Play 被停": (self.after_run(stopped, 1), 2),
        }
        for label, (overrides, code) in cases.items():
            with self.subTest(label):
                result = self.online(overrides)
                self.assertEqual(result.code, code, result.output)
                self.assertEqual(self.shooting(result), [False])
                self.assertIn("取图目录已挪开", result.output)
                self.assertIn(f"取图目录已挪回：{self.shots}", result.output)
                self.assertEqual((self.shots / "old.png").read_text(encoding="utf-8"), "old")
                self.assertEqual(self.parked(), [])
                self.assertFalse(self.fixture.exists())
                if label == "Play 被停":
                    self.assertIn("测试没有跑完（error）：Last started test: OnlineMergeBoardTests.Bravo",
                                  self.assertBlocked(result, "PlayMode"))

    def test_a_folder_that_reappears_keeps_both(self):
        (self.stub / "shots-reappear").write_text("", encoding="utf-8")
        result = self.online({})
        self.assertPassed(result, 1, 1)
        parked = self.parked()
        self.assertEqual(len(parked), 1)
        self.assertTrue((parked[0] / "old.png").is_file())
        self.assertEqual(list(self.shots.iterdir()), [])
        self.assertIn(f"两份都保留，原来那份在 {parked[0]}", result.output)

    def test_filtered_runs_and_modes_without_playmode_leave_it_alone(self):
        for args, shooting in ((["-TestFilter", "LoginOpens"], [True]), (["-Mode", "CompileOnly"], [])):
            with self.subTest(args):
                result = self.online({}, *args)
                self.assertEqual(result.code, 0, result.output)
                self.assertEqual(self.shooting(result), shooting)
                self.assertNotIn("取图目录", result.output)
                self.assertTrue((self.shots / "old.png").is_file())


class GateSeamTests(OnlineScriptTestCase):
    """门槛经 gate.UnityEditor 调真实脚本（真实 pwsh 加替身 CLI）。"""

    def setUp(self):
        super().setUp()
        from workflow_lib import core

        real = core.Run.execute  # 照生产实现执行，只把子进程环境换成替身环境
        patcher = mock.patch.object(core.Run, "execute",
                                    lambda run, args, **options: real(run, args, **{**options, "env": self.env}))
        patcher.start()
        self.addCleanup(patcher.stop)

    def editor(self, loads=None):
        from workflow_lib import core, gate

        context = types.SimpleNamespace(repo=self.repo, project=self.project, runs=self.repo / ".agents" / "runs")
        editor = gate.UnityEditor(core.Run(context, "gate-seam"))
        editor.code_load_count = loads
        return editor

    def test_gate_reads_the_first_blocked_line_and_the_failure_details(self):
        from workflow_lib import core

        dirty = {"scene list_open": [rule(scene(dirty=True))]}
        direct = self.first_blocked(self.online(dirty))
        self.write_stub_responses(dirty)
        with self.assertRaises(core.WorkflowError) as blocked:
            self.editor(loads=7).playmode_online()
        self.assertEqual((blocked.exception.status, str(blocked.exception)), ("blocked", direct))
        self.assertEqual(blocked.exception.result["mode"], "SkipCompile")
        self.assertEqual(blocked.exception.result["stages"]["预检"]["polls"], 3)

        broken = finished(("OnlineMergeBoardTests.Broken", "Failed"))
        self.write_stub_responses({"test status": [rule({"status": "no_tests"}), rule(broken, exit=6, after={"unity:test run": 1})]})
        with self.assertRaises(core.WorkflowError) as failed:
            self.editor(loads=7).playmode_online()
        self.assertEqual(failed.exception.status, "failed")
        self.assertIn("FAIL OnlineMergeBoardTests.Broken: expected 1", str(failed.exception))

    def test_gate_compile_rechecks_a_stale_compilation_failed(self):
        """CompileFailedTransient（跨接缝）：残留后恢复判通过并交出 codeLoadCount；一直为 true 判失败并提示读 console。"""
        from workflow_lib import core

        self.write_stub_responses({"script recompile_status": [rule(STALE), rule(CLEAN, after={"unity:script recompile_status": 2})]})
        editor = self.editor()
        result = editor.compile()
        self.assertEqual((result["mode"], result["scriptRecompileCalls"], editor.code_load_count), ("CompileOnly", 1, 7))
        self.assertEqual(result["stages"]["编译"]["polls"], 4)  # 编译状态 1 次加重查 2 次，再等重载 1 次

        self.write_stub_responses({"script recompile_status": [rule(STALE)]})
        with self.assertRaises(core.WorkflowError) as stuck:
            self.editor().compile()
        message = str(stuck.exception)
        self.assertEqual(stuck.exception.status, "failed")
        self.assertIn("Unity 编译未通过（0 个错误）：\nerrors 为空：", message)
        self.assertIn("读 console 的 error", message)
        self.assertEqual(stuck.exception.result["stages"]["编译"]["polls"], 1 + RECHECKS)


if __name__ == "__main__":
    unittest.main()
