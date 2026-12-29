"""workflow.py playmode: the Unity CLI and Run-UnityOnline.ps1 are FakeTools; clock and sleep are injected."""

import contextlib
import io
import json
import types
from unittest import mock

from test_gate import FakeTools, GateTestCase, ONLINE, listed, ndjson
from workflow_lib import core, editor_wait, gate, host, playmode, wait

LIST, RUN, STATUS = "test list --mode playmode", "test run", "test status"
CASES = listed(gate.PLAYMODE_ASSEMBLY, "Offline.Alpha", "Offline.Bravo")


def finished(*results):
    """test status after a run; results are (full name, status[, message])."""
    count = lambda status: sum(1 for case in results if case[1] == status)
    return (6 if count("Failed") else 0, {
        "status": "completed",
        "summary": {"total": len(results), "passed": count("Passed"), "failed": count("Failed"),
                    "skipped": count("Skipped"), "inconclusive": count("Inconclusive")},
        "results": [{"fullName": name, "status": status, "duration": 1.5,
                     "message": message[0] if message else "expected 1\n  but was 2" if status == "Failed" else None,
                     "stackTrace": "at NUnit.X () in <0>\nat Case () in Assets/Tests/Case.cs:12" if status == "Failed" else None}
                    for name, status, *message in results]})


class PlayModeTests(GateTestCase):
    def setUp(self):
        super().setUp()
        self.now = 1000
        self.answers = [finished(("Offline.Alpha", "Passed"), ("Offline.Bravo", "Passed"))]
        self.editor = "ready"

    def sleep(self, seconds):
        self.now += seconds

    def query(self, cli, project, timeout):
        return 0, json.dumps({"status": self.editor, "projectPath": str(project)})

    def next_status(self, run):
        return self.answers.pop(0) if len(self.answers) > 1 else self.answers[0]

    def play(self, *args, **responses):
        import workflow
        tools = FakeTools(self.project_path.resolve(), **{LIST: (0, CASES), RUN: (0, ""), STATUS: self.next_status, **responses})
        tools.KEYS = (*FakeTools.KEYS, STATUS)
        clock = types.SimpleNamespace(monotonic=lambda: self.now, time=lambda: self.now, sleep=self.sleep)
        output = io.StringIO()
        with mock.patch.object(core.Run, "execute", lambda run, *a, **k: tools(run, *a, **k)), \
                mock.patch.object(playmode, "time", clock), mock.patch.object(editor_wait, "query", self.query), \
                contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(self.project_path), "playmode", *args])
        return types.SimpleNamespace(code=code, output=output.getvalue(), calls=tools.calls, invocations=tools.invocations)

    def test_compiles_then_runs_the_whole_filter_once_and_lists_every_result(self):
        self.answers = [(0, {"status": "running"}), *self.answers]
        result = self.play("--filter", "alpha|Bravo")
        self.assertEqual(result.code, 0, result.output)
        self.assertEqual(result.calls, [f"{ONLINE} CompileOnly", LIST, RUN, STATUS, STATUS])
        run = next(call.args for call in result.invocations if call.key == RUN)
        self.assertEqual(run[run.index("--filter") + 1], "alpha|Bravo")
        self.assertIn("--async-tests", run)
        for name in ("Offline.Alpha", "Offline.Bravo"):
            self.assertIn(f"Passed     1.5 s  {name}", result.output)
        self.assertIn("PlayMode 通过：2/2", result.output)
        self.assertFalse((self.project_path / playmode.SHOTS).exists())

    def test_a_failed_compile_stops_before_the_tests(self):
        result = self.play("--filter", "Alpha", **{f"{ONLINE} CompileOnly": (
            1, "Unity 编译未通过（1 个错误）：\nA.cs(1,1): error CS1002\n阶段诊断：预检 0.4 s\n")})
        self.assertEqual(result.code, 1, result.output)
        self.assertEqual(result.calls, [f"{ONLINE} CompileOnly"])
        self.assertIn("error CS1002", result.output)

    def test_no_compile_only_prechecks_and_shots_creates_the_directory(self):
        result = self.play("--filter", "Alpha", "--no-compile", "--shots")
        self.assertEqual(result.code, 0, result.output)
        self.assertEqual(result.calls[0], f"{ONLINE} PrecheckOnly")
        self.assertTrue((self.project_path / playmode.SHOTS).is_dir())
        self.assertIn("DGame.MergeBoard.Screenshots", result.output)
        self.assertNotIn("旧图", result.output)

    def test_shots_moves_the_old_pictures_into_the_report_directory(self):
        folder = self.project_path / playmode.SHOTS
        folder.mkdir(parents=True)
        (folder / "old.png").write_text("old", encoding="utf-8")
        result = self.play("--filter", "Alpha", "--shots")
        self.assertEqual(result.code, 0, result.output)
        self.assertEqual(list(folder.iterdir()), [])
        [moved] = self.project_path.parent.rglob("old-shots/old.png")
        self.assertIn(str(moved.parent.resolve()), result.output)

    def test_every_unmatched_fragment_is_listed_and_nothing_runs(self):
        result = self.play("--filter", "Alpha|Nope | Neither")
        self.assertEqual(result.code, 1, result.output)
        self.assertIn("'Nope'、'Neither'", result.output)
        self.assertNotIn(RUN, result.calls)
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            self.play("--filter", " | ")

    def test_fragments_matching_only_explicit_cases_print_a_command_and_nothing_runs(self):
        cases = ndjson(*(json.loads(line) for line in CASES.splitlines()),
                       {"FullName": "Offline.AlphaCost", "Explicit": True}, {"FullName": "Offline.FrameCost", "Explicit": True},
                       {"FullName": "Offline.Memory", "Explicit": True})
        result = self.play("--filter", "Alpha|framecost|Memory|Nope", **{LIST: (0, cases)})
        self.assertEqual(result.code, 1, result.output)
        self.assertNotIn(RUN, result.calls)
        self.assertIn("1 段未匹配任何 PlayMode 用例：'Nope'", result.output)
        self.assertIn("只匹配到 [Explicit] 用例：'framecost'、'Memory'。它们要手动跑", result.output)
        project = self.project_path.resolve().as_posix()
        self.assertIn(f'{project}/Tools/unity.exe command --project-path "{project}" test run --mode playmode '
                      '--filter "framecost|Memory" --filter-type testname --include-explicit true --async-tests true',
                      result.output)
        self.assertEqual(self.play("--filter", "Alpha", **{LIST: (0, cases)}).code, 0)  # 同段还有普通用例就照常跑

    def test_a_refused_list_is_blocked(self):
        result = self.play("--filter", "Alpha", **{LIST: (1, {"errors": [{"code": "X", "message": "no editor"}]})})
        self.assertEqual(result.code, 2, result.output)
        self.assertIn("no editor", result.output)

    def test_online_cases_without_a_server_are_listed_and_do_not_fail_the_run(self):
        self.answers = [finished(("Offline.Alpha", "Passed"), ("Online.One", "Skipped", playmode.ONLINE_SKIP),
                                 ("Online.Two(Poor)", "Skipped", playmode.ONLINE_SKIP))]
        result = self.play("--filter", "Alpha")
        self.assertEqual(result.code, 0, result.output)
        self.assertIn("PlayMode 通过：1/3\n没跑的联机用例 2 条：\n  Online.One\n  Online.Two(Poor)\n", result.output)
        self.assertIn('Run-UnityOnline.ps1 -ProjectPath GameUnity -TestFilter "Online.One|Online.Two(Poor)"', result.output)

    def test_online_skips_do_not_hide_other_problems(self):
        online = ("Online.One", "Skipped", playmode.ONLINE_SKIP)
        for others, shown in (((), "通过 0/1"),
                              ((("Offline.Alpha", "Passed"), ("Offline.Bravo", "Failed")), "FAIL Offline.Bravo"),
                              ((("Offline.Alpha", "Passed"), ("Offline.Bravo", "Skipped", "音频被禁用")),
                               "SKIP Offline.Bravo: 音频被禁用"),
                              ((("Offline.Alpha", "Passed"), ("Offline.Bravo", "Inconclusive")), "不确定 1")):
            with self.subTest(shown):
                self.answers = [finished(online, *others)]
                result = self.play("--filter", "Alpha")
                self.assertEqual(result.code, 1, result.output)
                self.assertIn("PlayMode 未通过", result.output)
                self.assertIn(shown, result.output)
                self.assertIn('-TestFilter "Online.One"', result.output)

    def test_failures_print_message_and_asset_frames_and_skips_do_not_pass(self):
        self.answers = [finished(("Offline.Alpha", "Failed"), ("Offline.Bravo", "Passed"))]
        result = self.play("--filter", "Alpha|Bravo")
        self.assertEqual(result.code, 1, result.output)
        for text in ("FAIL Offline.Alpha", "but was 2", "Assets/Tests/Case.cs:12", "通过 1/2，失败 1"):
            self.assertIn(text, result.output)
        self.assertNotIn("NUnit.X", result.output)
        self.answers = [finished(("Offline.Alpha", "Skipped"))]
        self.assertEqual(self.play("--filter", "Alpha").code, 1)

    def test_deadline_exits_124_and_the_same_command_keeps_waiting_without_a_new_run(self):
        done = self.answers
        self.answers = [(0, {"status": "running"})]
        first = self.play("--filter", "Alpha|Bravo", "--timeout", "5")
        self.assertEqual(first.code, wait.UNFINISHED, first.output)
        self.assertIn(wait.AGAIN, first.output)
        self.answers = done
        again = self.play("--filter", "Alpha|Bravo")
        self.assertEqual(again.code, 0, again.output)
        self.assertEqual(again.calls, [STATUS])
        self.assertIn("PlayMode 通过：2/2", again.output)
        self.assertIn(RUN, self.play("--filter", "Alpha|Bravo").calls)  # 取到结果后，再发就是新的一轮

    def test_a_long_run_killed_after_the_resume_window_is_still_resumed(self):
        done, killed_at = self.answers, self.now + playmode.RESUME_SECONDS + 100

        def status(run):
            if self.now >= killed_at:
                raise KeyboardInterrupt
            return 0, {"status": "running"}
        self.assertEqual(self.play("--filter", "Alpha", "--timeout", "3600", **{STATUS: status}).code, 2)
        self.answers = done
        self.assertEqual(self.play("--filter", "Alpha").calls, [STATUS])

    def test_timeout_defaults_to_170_seconds_and_an_explicit_one_reaches_an_hour(self):
        self.answers = [(0, {"status": "running"})]
        for extra, seconds in (((), 170), (("--timeout", "600"), 600), (("--timeout", "9999"), 3600)):
            with self.subTest(extra):
                started = self.now
                self.assertEqual(self.play("--filter", "Alpha", *extra).code, wait.UNFINISHED)
                self.assertEqual(self.now - started, seconds)

    def test_a_long_timeout_also_covers_an_editor_that_settles_late(self):
        ready_at = self.now + 300
        self.query = lambda cli, project, timeout: (0, json.dumps(
            {"status": "ready" if self.now >= ready_at else "compiling", "projectPath": str(project)}))
        with mock.patch.object(editor_wait, "time", types.SimpleNamespace(monotonic=lambda: self.now, sleep=self.sleep)), \
                mock.patch.object(host, "unity_processes", lambda: []):
            result = self.play("--filter", "Alpha", "--timeout", "600")
        self.assertEqual(result.code, 0, result.output)
        self.assertIn("PlayMode 通过：2/2", result.output)

    def test_an_old_or_different_unfinished_run_is_not_resumed(self):
        done = self.answers
        for seconds, text in ((playmode.RESUME_SECONDS + 1, "Alpha"), (0, "Bravo")):
            with self.subTest(text):
                self.answers = [(0, {"status": "running"})]
                self.play("--filter", "Alpha", "--timeout", "5")
                self.now += seconds
                self.answers = done
                self.assertIn(RUN, self.play("--filter", text).calls)

    def test_a_refused_start_or_an_unfinished_state_is_blocked(self):
        refused = self.play("--filter", "Alpha", **{RUN: (1, {"errors": [{"code": "X", "message": "compile errors"}]})})
        self.assertEqual(refused.code, 2, refused.output)
        self.assertIn("compile errors", refused.output)
        self.assertNotIn(STATUS, refused.calls)
        self.answers = [(1, {"status": "error", "message": "Tests did not complete"})]
        stopped = self.play("--filter", "Alpha")
        self.assertEqual(stopped.code, 2, stopped.output)
        self.assertIn("Tests did not complete", stopped.output)

    def test_lost_connection_is_blocked_after_the_disconnect_window(self):
        self.write_rules(editorWaitDisconnectSeconds=20)
        self.answers = [(1, "")]
        result = self.play("--filter", "Alpha")
        self.assertEqual(result.code, 2, result.output)
        self.assertIn("Editor 已断开", result.output)
