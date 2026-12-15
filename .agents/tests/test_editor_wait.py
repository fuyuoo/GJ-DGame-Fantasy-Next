"""workflow.py editor-wait: the clock, sleep and `editor status` query are injected; nothing really waits or calls Unity."""

import contextlib
import io
import json
import shutil
import types
from unittest import mock

from workflow_testing import REPO, TempProjectTestCase
from workflow_lib import core, editor_wait

RULES = REPO / core.EDITOR_RULES


class EditorWaitTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.unity = self.project()
        (self.unity / "Tools").mkdir()
        (self.unity / "Tools" / "unity.exe").write_text("exe\n", encoding="utf-8")
        self.rules = self.unity.parent / core.EDITOR_RULES
        self.rules.parent.mkdir(parents=True)
        shutil.copyfile(RULES, self.rules)
        self.now = 0
        self.sleeps = []
        self.queries = []
        self.states = lambda now: self.status()  # 按当前时刻给出 editor status；None 为查询失败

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
        self.assertEqual(self.now, 15)  # 第 9 秒起稳定，满 6 秒
        self.assertIn("已稳定：status=ready", out)
        self.assertIn("codeLoadCount=8", out)
        self.assertIn("失败 2 次", out)
        self.assertFalse((self.unity.parent / ".agents" / "runs").exists())  # 不建报告目录

    def test_code_load_count_change_restarts_the_window(self):
        self.states = lambda now: self.status(code_load=7 if now < 4 else 8)
        code, _ = self.wait()
        self.assertEqual((code, self.now), (0, 10))

    def test_play_mode_settles_on_playing(self):
        self.states = lambda now: self.status("playing", code_load=9)
        code, out = self.wait()
        self.assertEqual((code, self.now), (0, 6))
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
        self.assertEqual((code, self.now), (0, 18), out)
        self.assertIn("codeLoadCount=8", out)

    def test_deadline_returns_124_and_caps_at_170_seconds(self):
        self.states = lambda now: self.status("compiling")
        code, out = self.wait("--timeout", "600")
        self.assertEqual(code, editor_wait.UNFINISHED)
        self.assertEqual(sum(self.sleeps), 170)
        self.assertIn("未稳定，再发一次同一命令", out)
        self.assertIn("status=compiling", out)

        self.sleeps.clear()
        self.now = 0
        code, _ = self.wait("--timeout", "3")
        self.assertEqual((code, self.sleeps), (editor_wait.UNFINISHED, [1, 1, 1]))

    def test_another_project_returns_2_at_once(self):
        self.states = lambda now: self.status(projectPath="D:\\Other\\GameUnity")
        code, out = self.wait()
        self.assertEqual((code, self.sleeps), (2, []))
        self.assertIn("工程不符：projectPath=D:\\Other\\GameUnity", out)

    def test_failures_longer_than_the_disconnect_window_return_2(self):
        self.states = lambda now: None
        code, out = self.wait()
        self.assertEqual((code, self.now), (2, 121))
        self.assertIn("Editor 已断开", out)
        self.assertIn("EDITOR_CONNECTION_LOST", out)

    def test_failures_within_the_disconnect_window_keep_waiting(self):
        self.states = lambda now: None if now < 100 else self.status()
        code, _ = self.wait()
        self.assertEqual((code, self.now), (0, 106))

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

    def test_rules_file_sets_window_and_poll_interval(self):
        rules = json.loads(self.rules.read_text(encoding="utf-8"))
        self.rules.write_text(json.dumps({**rules, "editorWaitStableSeconds": 4, "pollSeconds": 2}), encoding="utf-8")
        code, _ = self.wait()
        self.assertEqual((code, self.now, self.sleeps), (0, 4, [2, 2]))

    def test_missing_cli_returns_2(self):
        (self.unity / "Tools" / "unity.exe").unlink()
        code, out = self.wait()
        self.assertEqual((code, self.queries), (2, []))
        self.assertIn("worktree-env --apply", out)


if __name__ == "__main__":
    import unittest
    unittest.main()
