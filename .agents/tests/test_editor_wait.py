"""workflow.py editor-wait: the clock, sleep and `editor status` query are injected; nothing really waits or calls Unity."""

import contextlib
import io
import json
import types
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase
from workflow_lib import core, editor_wait, host, wait

POLL, STABLE, DISCONNECT = 1, 5, 50  # 受控规则：轮询间隔、稳定窗口、断开判定时长（秒）
# Editor 日志的片段，格式取自真实日志：一次编译从 bee_backend 启动行开始，失败时错误先后打印两遍。
START = 'Starting: C:\\Unity\\Editor\\Data\\bee_backend.exe --ipc --dagfile="Library/Bee/1900b0aEDbg.dag"\n'
ERROR = "Assets\\A.cs(11,17): error CS0246: The type or namespace name 'Timeout' could not be found\n"
FAILED = f"{START}##### Output\n{ERROR}*** Tundra build failed (1.73 seconds), 2 items updated\n## Output:\n{ERROR}"
SUCCEEDED = f"{START}*** Tundra build success (4.48 seconds), 3 items updated\n"


class EditorWaitTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.unity = self.project()
        (self.unity / "Tools").mkdir()
        (self.unity / "Tools" / "unity.exe").write_text("exe\n", encoding="utf-8")
        self.rules = self.unity.parent / core.EDITOR_RULES
        self.rules.parent.mkdir(parents=True)
        self.write_rules()
        self.now = 0
        self.sleeps = []
        self.queries = []
        self.processes = []
        self.states = lambda now: self.status()  # 按当前时刻给出 editor status；None 为查询失败

    def write_rules(self, **overrides):
        rules = {"pollSeconds": POLL, "editorWaitStableSeconds": STABLE, "editorWaitDisconnectSeconds": DISCONNECT}
        self.rules.write_text(json.dumps({**rules, **overrides}), encoding="utf-8")

    def status(self, status="ready", code_load=7, **extra):
        return {"status": status, "compiling": status == "compiling", "domainReloadInProgress": status == "reloading",
                "codeLoadCount": code_load, "playMode": "playing" if status == "playing" else "stopped",
                "projectPath": str(self.unity), **extra}

    def query(self, cli, project, timeout):
        self.queries.append(self.now)
        state = self.states(self.now)
        return (1, '{"errors":[{"code":"EDITOR_CONNECTION_LOST"}]}') if state is None else (0, json.dumps(state))

    def sleep(self, seconds):
        self.sleeps.append(seconds)
        self.now += seconds

    def wait(self, *extra):
        import workflow
        output = io.StringIO()
        clock = types.SimpleNamespace(monotonic=lambda: self.now, sleep=self.sleep)
        with mock.patch.object(editor_wait, "time", clock), mock.patch.object(editor_wait, "query", self.query), \
                mock.patch.object(host, "unity_processes", lambda: self.processes), \
                contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = workflow.main(["--project", str(self.unity), "editor-wait", *extra])
        return code, output.getvalue()

    def test_compile_then_reload_then_new_code_settles_after_the_stable_window(self):
        def states(now):
            if now < 4:
                return self.status("compiling")
            if now < 6:
                return None  # 域重载中连接断开
            if now < 9:
                return self.status("reloading")
            return self.status(code_load=8)
        self.states = states
        code, out = self.wait()
        self.assertEqual(code, 0, out)
        self.assertEqual(self.now, 9 + STABLE)  # 第 9 秒起稳定，满一个稳定窗口
        self.assertIn("已稳定：status=ready", out)
        self.assertIn("codeLoadCount=8", out)
        self.assertIn("失败 2 次", out)
        self.assertFalse((self.unity.parent / ".agents" / "runs").exists())  # 不建报告目录

    def test_code_load_count_change_restarts_the_window(self):
        self.states = lambda now: self.status(code_load=7 if now < 4 else 8)
        code, _ = self.wait()
        self.assertEqual((code, self.now), (0, 4 + STABLE))

    def test_play_mode_settles_on_playing(self):
        self.states = lambda now: self.status("playing", code_load=9)
        code, out = self.wait()
        self.assertEqual((code, self.now), (0, STABLE))
        self.assertIn("playMode=playing", out)

    def test_compile_starting_three_seconds_after_refresh_is_not_taken_as_settled(self):
        def states(now):
            if now < 3:
                return self.status()  # Refresh 刚返回，编译还没开始
            if now < 10:
                return self.status("compiling")
            if now < 12:
                return self.status("reloading")
            return self.status(code_load=8)
        self.states = states
        code, out = self.wait()
        self.assertEqual((code, self.now), (0, 12 + STABLE), out)
        self.assertIn("codeLoadCount=8", out)

    def test_deadline_returns_124_and_caps_at_170_seconds(self):
        self.states = lambda now: self.status("compiling")
        code, out = self.wait("--timeout", "600")
        self.assertEqual(code, editor_wait.UNFINISHED)
        self.assertEqual(sum(self.sleeps), editor_wait.LIMIT)
        self.assertIn(wait.AGAIN, out)
        self.assertIn("status=compiling", out)

        self.sleeps.clear()
        self.now = 0
        code, _ = self.wait("--timeout", str(3 * POLL))
        self.assertEqual((code, self.sleeps), (editor_wait.UNFINISHED, [POLL] * 3))

    def test_only_the_last_finished_compile_counts_and_repeats_are_dropped(self):
        self.assertEqual(editor_wait.compile_errors(SUCCEEDED + FAILED), [ERROR.strip()])
        for name, text in (("已修好", FAILED + SUCCEEDED), ("正在重新编译", FAILED + START),
                           ("编译成功后 eval 的错误", SUCCEEDED + ERROR)):
            with self.subTest(name):
                self.assertEqual(editor_wait.compile_errors(text), [])

    def test_an_editor_held_up_by_compile_errors_returns_2_with_them(self):
        log = self.unity / "editor.log"
        self.processes = [{"pid": 1, "project": str(self.unity), "batchmode": False, "log": str(log)}]
        self.states = lambda now: self.status("compiling")
        log.write_text(FAILED, encoding="utf-8")
        code, out = self.wait()  # 停住一阵就报，不等到期
        self.assertEqual(code, 2, out)
        self.assertLess(self.now, wait.LIMIT)
        self.assertEqual(out.count("error CS0246"), 1)
        self.assertIn("Safe Mode", out.splitlines()[-1])
        self.assertNotIn(wait.AGAIN, out)

        log.write_text(FAILED + SUCCEEDED, encoding="utf-8")
        self.assertEqual(self.wait()[0], wait.UNFINISHED)
        self.processes[0]["log"] = None  # 不是 editor-open 启动的，不拿旧日志顶替
        self.assertEqual(self.wait()[0], wait.UNFINISHED)

    def test_a_growing_log_is_not_taken_as_held_up(self):
        log = self.unity / "editor.log"
        log.write_text(FAILED, encoding="utf-8")
        self.processes = [{"pid": 1, "project": str(self.unity), "batchmode": False, "log": str(log)}]

        for importing, expected in ((100, 0), (wait.LIMIT + 1, wait.UNFINISHED)):  # 一直在导入时，到期也不报旧错误
            def states(now):
                if now < importing:
                    with log.open("a", encoding="utf-8") as stream:
                        stream.write("importing\n")
                    return self.status("compiling")
                return self.status(code_load=8)
            with self.subTest(importing):
                self.now, self.states = 0, states
                self.assertEqual(self.wait()[0], expected)

    def test_another_project_returns_2_at_once(self):
        self.states = lambda now: self.status(projectPath="D:\\Other\\GameUnity")
        code, out = self.wait()
        self.assertEqual((code, self.sleeps), (2, []))
        self.assertIn("工程不符：projectPath=D:\\Other\\GameUnity", out)

    def test_failures_longer_than_the_disconnect_window_return_2(self):
        self.states = lambda now: None
        code, out = self.wait()
        self.assertEqual((code, self.now), (2, DISCONNECT + POLL))  # 连续失败超过断开判定时长后的第一次查询
        self.assertIn("Editor 已断开", out)
        self.assertIn("EDITOR_CONNECTION_LOST", out)

    def not_running(self, instance_error, project_open=False):
        """`editor status` answers EDITOR_NOT_RUNNING in pretty-printed JSON (its last line is just `}`)."""
        response = json.dumps({"success": False, "errors": [{"code": "EDITOR_NOT_RUNNING",
                                                             "message": "No Pipeline instance found\nsecond line"}]},
                              indent=2)
        self.now = 0
        self.query = lambda cli, project, timeout: (12, response)
        status = json.dumps({"success": False, "errors": [{"code": instance_error, "message": "x"}]})
        with mock.patch.object(editor_wait, "instance_status", lambda *args: status), \
                mock.patch.object(editor_wait, "project_open", lambda project: project_open):
            return self.wait()

    def test_disconnect_names_the_cli_error_of_a_pretty_printed_response(self):
        code, out = self.not_running("STATUS_PIPELINE_LOAD_PENDING")
        self.assertEqual((code, self.now), (2, DISCONNECT + POLL))
        self.assertIn("最后一次退出码 12：EDITOR_NOT_RUNNING No Pipeline instance found）", out)

    def test_no_open_editor_returns_2_at_once_but_a_held_project_keeps_waiting(self):
        code, out = self.not_running("STATUS_NO_INSTANCES")
        self.assertEqual((code, self.now), (2, 0))
        self.assertIn("editor-open", out)
        code, out = self.not_running("STATUS_NO_INSTANCES", project_open=True)
        self.assertEqual((code, self.now), (2, DISCONNECT + POLL))

    def test_failures_within_the_disconnect_window_keep_waiting(self):
        recovered = DISCONNECT - 10
        self.states = lambda now: None if now < recovered else self.status()
        code, _ = self.wait()
        self.assertEqual((code, self.now), (0, recovered + STABLE))

    def test_missing_or_broken_rules_file_returns_2_with_its_path(self):
        self.rules.write_text('{"pollSeconds": 1}', encoding="utf-8")
        code, out = self.wait()
        self.assertEqual((code, self.queries), (2, []))
        self.assertIn(f"规则文件缺失或损坏：{self.rules}", out)
        self.assertIn("editorWaitStableSeconds", out)

        self.rules.unlink()
        code, out = self.wait()
        self.assertEqual((code, self.queries), (2, []))
        self.assertIn(str(self.rules), out)

    def test_non_positive_poll_interval_returns_2(self):
        """J7：pollSeconds 为 0 会紧密轮询，与联机脚本、门槛同口径拒绝；稳定窗口为 0 合法。"""
        for value in (0, -1):
            with self.subTest(value):
                self.write_rules(pollSeconds=value)
                code, out = self.wait()
                self.assertEqual((code, self.queries), (2, []))
                self.assertIn("pollSeconds 缺失或无效", out)
        self.write_rules(editorWaitStableSeconds=0)
        self.assertEqual(self.wait()[0], 0)

    def test_rules_file_sets_window_and_poll_interval(self):
        self.write_rules(editorWaitStableSeconds=4, pollSeconds=2)
        code, _ = self.wait()
        self.assertEqual((code, self.now, self.sleeps), (0, 4, [2, 2]))

    def test_missing_cli_returns_2(self):
        (self.unity / "Tools" / "unity.exe").unlink()
        code, out = self.wait()
        self.assertEqual((code, self.queries), (2, []))
        self.assertIn("worktree-env --apply", out)


if __name__ == "__main__":
    unittest.main()
