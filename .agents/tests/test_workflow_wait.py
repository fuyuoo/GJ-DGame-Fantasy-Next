"""workflow.py wait: the clock and sleep are injected through the module's `time`; nothing really waits."""

import contextlib
import io
from pathlib import Path
import types
from unittest import mock

from workflow_testing import TempProjectTestCase
from workflow_lib import wait


class WaitTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.log = Path(self.tmp.name) / "runs" / "check.log"
        self.now = 0.0
        self.sleeps = []
        self.on_sleep = None

    def sleep(self, seconds):
        self.sleeps.append(seconds)
        self.now += seconds
        if self.on_sleep:
            self.on_sleep(len(self.sleeps))

    def wait(self, *extra):
        import workflow
        output = io.StringIO()
        clock = types.SimpleNamespace(monotonic=lambda: self.now, sleep=self.sleep)
        with mock.patch.object(wait, "time", clock), contextlib.redirect_stdout(output), \
                contextlib.redirect_stderr(output):
            code = workflow.main(["wait", str(self.log), *extra])
        return code, output.getvalue()

    def write(self, text):
        self.log.parent.mkdir(parents=True, exist_ok=True)
        self.log.write_text(text, encoding="utf-8", newline="\n")

    def test_finished_returns_the_exit_code_and_prints_the_tail(self):
        self.write("".join(f"line {n}\n" for n in range(30)) + "exit=3\n")
        code, out = self.wait()
        self.assertEqual(code, 3)
        lines = out.splitlines()
        self.assertEqual(lines[-1], "已结束 exit=3")
        self.assertEqual(lines[:-1], [f"line {n}" for n in range(11, 30)] + ["exit=3"])
        self.assertEqual(self.sleeps, [])
        self.assertEqual([p.name for p in self.log.parent.iterdir()], ["check.log"])  # 不建报告目录

    def test_timeout_returns_124_and_caps_at_170_seconds(self):
        self.write("still running\n")
        code, out = self.wait("--timeout", "600")
        self.assertEqual(code, 124)
        self.assertIn("未结束；下一条消息只再发一次同一命令（连发会串行）", out)
        self.assertEqual(sum(self.sleeps), 170)
        self.assertTrue(all(seconds <= 5 for seconds in self.sleeps))

        self.sleeps.clear()
        code, _ = self.wait("--timeout", "12")
        self.assertEqual((code, self.sleeps), (124, [5, 5, 2]))

    def test_missing_log_is_awaited_within_the_same_deadline(self):
        self.on_sleep = lambda count: count == 3 and self.write("built\nexit=0\n")
        code, out = self.wait()
        self.assertEqual(code, 0)
        self.assertEqual(len(self.sleeps), 3)
        self.assertTrue(out.endswith("built\nexit=0\n已结束 exit=0\n"))

        self.log.unlink()
        self.on_sleep = None
        code, out = self.wait("--timeout", "10")
        self.assertEqual(code, 124)
        self.assertIn("日志还不存在", out)

    def test_exit_line_with_seconds_or_in_capitals_is_accepted(self):
        for line, expected in (("exit=0 sec=289", 0), ("exit=3 sec=1.5", 3), ("EXIT 0", 0), ("EXIT=1", 1)):
            with self.subTest(line):
                self.write(f"output\n{line}\n")
                code, out = self.wait()
                self.assertEqual((code, self.sleeps), (expected, []))
                self.assertTrue(out.endswith(f"已结束 exit={expected}\n"))

    def test_ordinary_output_starting_with_exit_does_not_finish(self):
        self.write("exit 3 processes\nexited 0\n")
        self.assertEqual(self.wait("--timeout", "5")[0], 124)

    def test_malformed_exit_line_returns_2(self):
        self.write("output\nexit=abc\n")
        code, out = self.wait()
        self.assertEqual(code, 2)
        self.assertIn("exit=abc", out)
        self.assertNotIn("已结束", out)

    def test_negative_timeout_is_a_usage_error(self):
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as exit:
            self.wait("--timeout", "-1")
        self.assertEqual(exit.exception.code, 2)
