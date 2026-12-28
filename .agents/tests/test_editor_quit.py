"""workflow.py editor-quit: Unity processes, `editor quit` and the clock are stand-ins; no Editor is touched."""

import contextlib
import io
import json
import types
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase, write_files
from workflow_lib import editor_quit, host, wait


class EditorQuitTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.unity = self.project()
        write_files(self.unity, {"Tools/unity.exe": "exe\n"})
        self.now = 0
        self.gone_at = 6
        self.editor = {"pid": 7, "project": str(self.unity).replace("\\", "/"), "batchmode": False}
        self.others = [{"pid": 9, "project": "D:\\other", "batchmode": False}]
        self.answer = 0, json.dumps({"quitting": True})
        self.failures = 0
        self.sent = []

    def processes(self):
        if self.sent and self.failures:
            self.failures -= 1
            raise OSError("pwsh")
        alive = self.editor and not (self.sent and self.now >= self.gone_at)
        return [*self.others, *([self.editor] if alive else [])]

    def query(self, cli, project, timeout, command):
        self.sent.append(command)
        return self.answer

    def sleep(self, seconds):
        self.now += seconds

    def quit(self, *extra):
        import workflow
        output = io.StringIO()
        clock = types.SimpleNamespace(monotonic=lambda: self.now, sleep=self.sleep)
        with mock.patch.multiple(editor_quit, time=clock, query=self.query), \
                mock.patch.object(host, "unity_processes", self.processes), \
                contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = workflow.main(["--project", str(self.unity), "editor-quit", *extra])
        return code, output.getvalue()

    def test_returns_only_after_the_process_is_gone(self):
        self.failures = 1  # 查不到进程不等于已退出
        code, out = self.quit()
        self.assertEqual((code, self.now, self.sent), (0, self.gone_at, [("editor", "quit")]), out)
        self.assertIn("pid=7", out)
        self.assertFalse((self.unity.parent / ".agents" / "runs").exists())

    def test_a_project_still_held_open_is_not_reported_as_quit(self):
        with mock.patch.object(host, "project_open", lambda project: self.now < 10):
            code, out = self.quit()
        self.assertEqual((code, self.now), (0, 10), out)

    def test_a_refused_quit_stops_at_once_with_the_reason(self):
        self.answer = 6, json.dumps({"errors": [{"code": "Failed", "message": "Cannot quit: unsaved changes in A.unity"}]})
        code, out = self.quit()
        self.assertEqual((code, self.now), (2, 0), out)
        self.assertIn("unsaved changes in A.unity", out)

    def test_an_editor_that_stays_returns_124(self):
        self.gone_at = 1000
        code, out = self.quit("--timeout", "10")
        self.assertEqual((code, self.now), (wait.UNFINISHED, 10), out)
        self.assertIn("还没退出", out)

    def test_a_hanging_cli_still_waits_for_the_process(self):
        self.answer = None, "TimeoutExpired"
        self.assertEqual(self.quit()[0], 0)

    def test_nothing_is_sent_without_this_checkouts_editor(self):
        editor, self.editor = self.editor, None
        self.assertEqual(self.quit()[0], 0)  # 只有别的工程的 Editor
        self.editor = {**editor, "batchmode": True}
        self.assertEqual(self.quit()[0], 2)
        self.editor = None
        with mock.patch.object(host, "project_open", lambda project: True):
            self.assertEqual(self.quit()[0], 2)
        self.editor = editor
        (self.unity / "Tools" / "unity.exe").unlink()
        self.assertEqual(self.quit()[0], 2)
        self.assertEqual(self.sent, [])


if __name__ == "__main__":
    unittest.main()
