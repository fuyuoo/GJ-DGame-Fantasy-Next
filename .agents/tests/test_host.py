"""workflow.py host and the project lock's takeover: processes, memory and clock are injected except where noted."""

import contextlib
import io
import json
import os
import subprocess
import sys
import types
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase, git_worktree, write_files
from workflow_lib import core, host, wait

SECRET = "hub-access-token-value"
PROCESSES = [
    {"ProcessId": 10, "CommandLine": f'"C:\\Program Files\\Unity\\Unity.exe" -projectpath "D:\\a b\\GameUnity" -accessToken {SECRET}'},
    {"ProcessId": 11, "CommandLine": '"Unity.exe" "-adb2" "-batchMode" "-name" "AssetImportWorker0" "-projectPath" "D:/a b/GameUnity"'},
    {"ProcessId": 12, "CommandLine": "Unity.exe -batchmode -projectPath D:/other -logFile D:/other.log -runTests"},
    {"ProcessId": 13, "CommandLine": '"D:\\x\\Tools\\unity.exe" command --project-path D:\\x editor status'},
    {"ProcessId": 14, "CommandLine": None},
]
EXPECTED = [{"pid": 10, "project": os.path.normpath("D:/a b/GameUnity"), "batchmode": False, "log": None},
            {"pid": 12, "project": os.path.normpath("D:/other"), "batchmode": True, "log": "D:/other.log"},
            {"pid": 14, "project": None, "batchmode": None, "log": None}]


def finished_pid():
    process = subprocess.Popen([sys.executable, "-c", ""])
    process.wait()
    return process.pid  # process 随后被回收，pid 不再存在


class HostTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.main, self.worktree = git_worktree(self.tmp.name)
        self.now, self.sleeps = 0.0, []
        self.space = lambda now: {"freeGB": 8.0, "commitGB": 20.0}

    def sleep(self, seconds):
        self.sleeps.append(seconds)
        self.now += seconds

    def host(self, *extra, processes=PROCESSES):
        import workflow
        output = io.StringIO()
        clock = types.SimpleNamespace(monotonic=lambda: self.now, sleep=self.sleep)
        query = mock.Mock(return_value=processes) if isinstance(processes, list) else mock.Mock(side_effect=processes)
        with mock.patch.multiple(host, time=clock, query_processes=query, memory=lambda: self.space(self.now),
                                 cpu_percent=lambda: 42), \
                contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = workflow.main(["--project", str(self.worktree / "GameUnity"), "host", *extra])
        return code, output.getvalue()

    def test_editors_are_listed_without_command_lines_workers_or_the_cli(self):
        with mock.patch.object(host, "query_processes", return_value=PROCESSES):
            self.assertEqual(host.unity_processes(), EXPECTED)
        code, out = self.host()
        self.assertEqual(code, 0)
        self.assertIn("空闲 8.0 GB，提交余量 20.0 GB", out)
        self.assertIn("CPU：42%", out)
        self.assertIn("Unity：3 个", out)
        self.assertIn(f"pid=12 {os.path.normpath('D:/other')} batchmode", out)
        for hidden in (SECRET, "accessToken", "-runTests", "pid=11", "pid=13"):
            self.assertNotIn(hidden, out)
        self.assertFalse((self.worktree / ".agents" / "runs").exists())  # 不建报告目录

    def test_locks_and_fixtures_of_every_worktree_are_reported(self):
        self.assertIn("占用中的 worktree：无", self.host()[1])
        owner = {"pid": finished_pid(), "createdAt": core.utcnow()}
        write_files(self.main, {f".agents/runs/{core.LOCK_NAME}": json.dumps(owner)})
        write_files(self.worktree, {host.FIXTURE.as_posix(): "1\n2\n"})
        out = self.host()[1]
        self.assertIn(f"Workflow 锁 pid={owner['pid']}（已退出，残留锁）", out)
        self.assertIn("联机夹具", out)

    def test_a_part_that_cannot_be_read_does_not_hide_the_others(self):
        code, out = self.host(processes=OSError("pwsh 不在"))
        self.assertEqual(code, 0)
        self.assertIn("Unity：读不到（OSError: pwsh 不在）", out)
        self.assertIn("CPU：42%", out)

    def test_wait_returns_when_both_thresholds_are_met(self):
        self.space = lambda now: {"freeGB": 5.0 if now >= 10 else 4.9, "commitGB": 10.0 if now >= 15 else 9.9}
        code, out = self.host("--wait")
        self.assertEqual((code, self.sleeps), (0, [wait.INTERVAL] * 3))
        self.assertIn("已满足", out)

    def test_wait_expires_with_124_and_caps_at_the_limit(self):
        code, out = self.host("--wait", "--free", "9", "--timeout", "600")
        self.assertEqual((code, sum(self.sleeps)), (wait.UNFINISHED, wait.LIMIT))
        self.assertIn(wait.AGAIN, out)

    @unittest.skipUnless(sys.platform == "win32", "Windows API")
    def test_real_memory_and_cpu_are_in_range(self):
        space = host.memory()
        self.assertGreater(space["freeGB"], 0)
        self.assertGreater(space["commitGB"], 0)
        with mock.patch.object(host, "CPU_SAMPLE_SECONDS", 0.1):
            self.assertIn(host.cpu_percent(), range(0, 101))


class ProjectLockTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.context = core.Context(self.project())
        self.lock = self.context.runs / core.LOCK_NAME

    def write_lock(self, text):
        self.lock.parent.mkdir(parents=True, exist_ok=True)
        self.lock.write_text(text, encoding="utf-8")

    def acquire(self):
        """Take the lock once; returns the run, checking the lock names this process and is removed afterwards."""
        run = core.Run(self.context, "test")
        with core.project_lock(run):
            self.assertEqual(core.lock_owner(self.lock)["pid"], os.getpid())
        self.assertEqual(list(self.context.runs.glob(core.LOCK_NAME + "*")), [])
        return run

    def assert_blocked(self):
        before = self.lock.read_bytes()
        with self.assertRaises(core.WorkflowError) as raised, core.project_lock(core.Run(self.context, "test")):
            pass
        self.assertEqual(raised.exception.status, "blocked")
        self.assertEqual(self.lock.read_bytes(), before)

    def test_lock_of_a_finished_process_is_taken_over_and_reported(self):
        self.assertEqual(self.acquire().data["steps"], [])
        pid = finished_pid()
        self.write_lock(json.dumps({"pid": pid, "createdAt": core.utcnow()}))
        run = self.acquire()
        step = core.read_json(run.path / "report.json")["steps"][0]
        self.assertEqual((step["name"], step["status"], step["result"]["pid"]), ("stale-lock", "passed", pid))

    def test_pid_reused_after_the_lock_was_made_is_taken_over(self):
        self.write_lock(json.dumps({"pid": os.getpid(), "createdAt": "2000-01-01T00:00:00+00:00"}))
        self.assertEqual(self.acquire().data["steps"][0]["name"], "stale-lock")

    def test_running_owner_or_unreadable_lock_stays_blocked(self):
        for text in (json.dumps({"pid": os.getpid(), "createdAt": core.utcnow()}), "", "{}", "not json"):
            with self.subTest(text):
                self.write_lock(text)
                self.assert_blocked()

    def test_uninspectable_owner_counts_as_running(self):
        self.write_lock(json.dumps({"pid": 1, "createdAt": core.utcnow()}))
        with mock.patch.object(core, "process_started", return_value=0.0):
            self.assert_blocked()

    def test_a_lock_replaced_by_another_takeover_is_put_back(self):
        stale = {"pid": finished_pid(), "createdAt": core.utcnow()}
        fresh = json.dumps({"pid": os.getpid(), "createdAt": core.utcnow()})
        self.write_lock(json.dumps(stale))

        def replaced(owner):
            self.lock.write_text(fresh, encoding="utf-8")  # 判断之后、改名之前，别的进程已接管
            return False
        with mock.patch.object(core, "owner_running", replaced):
            self.assertIsNone(core.recover_lock(self.lock))
        self.assertEqual(self.lock.read_text(encoding="utf-8"), fresh)


if __name__ == "__main__":
    unittest.main()
