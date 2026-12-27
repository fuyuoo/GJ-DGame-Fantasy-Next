"""workflow.py editor-open: Unity processes, Popen, `editor status` and the clock are stand-ins; no Editor is started."""

import contextlib
import io
import json
import os
from pathlib import Path
import types
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase, write_files
from workflow_lib import core, editor_open, editor_wait, host, wait

VERSION = "2022.3.62f3"
POLL, STABLE, DISCONNECT = 1, 5, 20


class EditorOpenTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.unity = self.project()
        write_files(self.unity, {"Tools/unity.exe": "exe\n",
                                 "ProjectSettings/ProjectVersion.txt": f"m_EditorVersion: {VERSION}\nm_X: y\n"})
        write_files(self.unity.parent, {core.EDITOR_RULES.as_posix(): json.dumps({
            "pollSeconds": POLL, "editorWaitStableSeconds": STABLE, "editorWaitDisconnectSeconds": DISCONNECT})})
        self.programs = Path(self.tmp.name) / "Programs"
        self.now = 0
        self.ready_at = 0
        self.exits_at = None
        self.processes = []
        self.launches = []
        self.log_text = ""
        self.deny_breakaway = False

    def install(self, path):
        write_files(self.programs, {path: "unity\n"})
        return self.programs / path

    def popen(self, command, creationflags, **options):
        if creationflags & editor_open.BREAKAWAY and self.deny_breakaway:
            raise PermissionError(5, "denied")
        self.launches.append(command)
        Path(command[4]).write_text(self.log_text, encoding="utf-8")
        exited = lambda: self.exits_at is not None and self.now >= self.exits_at
        return types.SimpleNamespace(pid=4321, poll=lambda: 1 if exited() else None)

    def query(self, cli, project, timeout):
        if self.now < self.ready_at:
            return 12, '{"errors":[{"code":"EDITOR_NOT_RUNNING","message":"No Pipeline instance found"}]}'
        return 0, json.dumps({"status": "ready", "codeLoadCount": 1, "projectPath": str(self.unity)})

    def sleep(self, seconds):
        self.now += seconds

    def open(self, *extra):
        import workflow
        output = io.StringIO()
        clock = types.SimpleNamespace(monotonic=lambda: self.now, sleep=self.sleep)
        with mock.patch.multiple(editor_wait, time=clock, query=self.query), \
                mock.patch.object(host, "unity_processes", lambda: self.processes), \
                mock.patch.object(editor_open.subprocess, "Popen", self.popen), \
                mock.patch.dict(os.environ, {"ProgramFiles": str(self.programs)}), \
                contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = workflow.main(["--project", str(self.unity), "editor-open", *extra])
        return code, output.getvalue()

    def test_starts_the_project_version_and_waits_past_the_disconnect_window(self):
        hub = self.install(f"Unity/Hub/Editor/{VERSION}/Editor/Unity.exe")
        self.install("Unity 2021.3.5f1/Editor/Unity.exe")
        self.ready_at = 3 * DISCONNECT  # 首次导入比断开判定时长久
        code, out = self.open()
        self.assertEqual((code, self.now), (0, self.ready_at + STABLE), out)
        [command] = self.launches
        self.assertEqual(command[:4], [str(hub), "-projectPath", str(self.unity.resolve()), "-logFile"])
        self.assertRegex(command[4], r"Logs[\\/]editor-\d{8}-\d{6}\.log$")
        self.assertIn("pid=4321", out)
        self.assertIn(command[4], out)
        self.assertNotIn("作业对象", out)
        self.assertFalse((self.unity.parent / ".agents" / "runs").exists())

    def test_standalone_install_comes_before_the_hub(self):
        self.install(f"Unity/Hub/Editor/{VERSION}/Editor/Unity.exe")
        standalone = self.install(f"Unity {VERSION}/Editor/Unity.exe")
        self.open()
        self.assertEqual(self.launches[0][0], str(standalone))

    def test_running_editor_is_adopted_and_a_second_command_keeps_waiting(self):
        self.install(f"Unity {VERSION}/Editor/Unity.exe")
        self.processes = [{"pid": 7, "project": str(self.unity).replace("\\", "/"), "batchmode": False}]
        self.ready_at = 200
        code, out = self.open()
        self.assertEqual(code, editor_wait.UNFINISHED)
        self.assertIn(wait.AGAIN, out)
        code, out = self.open()
        self.assertEqual((code, self.launches), (0, []), out)
        self.assertIn("已在运行：pid=7", out)

    def test_compile_errors_in_the_new_log_return_2_and_the_machine_load_is_printed_first(self):
        self.install(f"Unity {VERSION}/Editor/Unity.exe")
        self.processes = [{"pid": 9, "project": "D:\\other", "batchmode": False}]
        write_files(self.unity, {"Logs/editor-20200101-000000.log": "Starting: bee_backend\nA.cs(1,1): error CS0001: old\n"
                                                                    "*** Tundra build failed\n"})
        self.log_text = "Starting: bee_backend\nB.cs(1,1): error CS0002: new\n*** Tundra build failed\n"
        self.ready_at = 1000
        code, out = self.open()
        self.assertEqual(code, 2, out)
        self.assertIn("error CS0002", out)
        self.assertNotIn("error CS0001", out)
        self.assertRegex(out, r"(?s)全机 Unity 1 个，空闲内存 [\d.]+ GB.*已启动 Editor")

    def test_editor_that_exits_while_starting_returns_2(self):
        self.install(f"Unity {VERSION}/Editor/Unity.exe")
        self.ready_at, self.exits_at = 100, 3
        code, out = self.open()
        self.assertEqual((code, self.now), (2, 3))
        self.assertIn("Editor 进程已退出", out)

    def test_nothing_is_started_when_it_cannot_be_opened_safely(self):
        code, out = self.open()
        self.assertEqual(code, 2)
        self.assertIn(f"Unity {VERSION}", out)
        self.install(f"Unity {VERSION}/Editor/Unity.exe")
        self.processes = [{"pid": 8, "project": str(self.unity), "batchmode": True}]
        code, out = self.open()
        self.assertEqual(code, 2)
        self.assertIn("batchmode", out)
        self.processes = []
        (self.unity / "Tools" / "unity.exe").unlink()
        self.assertEqual(self.open()[0], 2)
        self.assertEqual(self.launches, [])

    def test_a_job_without_breakaway_still_starts_and_warns(self):
        self.install(f"Unity {VERSION}/Editor/Unity.exe")
        self.deny_breakaway = True
        code, out = self.open()
        self.assertEqual((code, len(self.launches)), (0, 1))
        self.assertIn("在主会话里运行", out)


if __name__ == "__main__":
    unittest.main()
