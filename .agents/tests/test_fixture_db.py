"""clean-fixture-db: a temporary .agents/runs with matching and non-matching directories, the mongod list injected."""

import _winapi
import contextlib
import io
import json
import os
from pathlib import Path
import shutil
import types
from unittest import mock

from workflow_testing import TempProjectTestCase
from workflow_lib import core, fixture_db

GUID = "0123456789abcdef0123456789abcdef"
IN_USE = "fedcba9876543210fedcba9876543210"
LINKED = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"
SECOND = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"
UPPER = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC"  # 大写十六进制不是夹具创建的名字


class CleanFixtureDbTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.project_path = self.project()
        self.runs = self.project_path.parent / ".agents" / "runs"
        for name in (GUID, IN_USE, SECOND):
            self.write(f"merge-authority-{name}/database/journal/WiredTigerLog.1", 100)
            self.write(f"merge-authority-{name}/database/mongod.lock", 5)
            self.write(f"merge-authority-{name}/mongo.log", 7)
            self.write(f"merge-authority-{name}/headless.json", 3)
        # 不在范围：名字不合规、大写十六进制、手工探针、其他运行记录。
        self.write("merge-authority-x/database/collection.wt", 9)
        self.write(f"merge-authority-{UPPER}/database/collection.wt", 9)
        self.write("protocol-save-probe/release-run/database/collection.wt", 9)
        self.write("f135/shot.png", 4)
        # database 是指向运行目录外的目录联接。
        outside = self.project_path.parent / "outside"
        (outside / "keep.wt").parent.mkdir(parents=True)
        (outside / "keep.wt").write_bytes(b"k")
        self.write(f"merge-authority-{LINKED}/mongo.log", 1)
        _winapi.CreateJunction(str(outside), str(self.runs / f"merge-authority-{LINKED}" / "database"))
        self.in_use = str(self.runs / f"merge-authority-{IN_USE}" / "database").upper().replace("/", "\\")
        self.mongod = (0, json.dumps([{"ProcessId": 1, "CommandLine": f'mongod.exe --dbpath "{self.in_use}"'},
                                      {"ProcessId": 2, "CommandLine": None}]))

    def write(self, relative, size):
        path = self.runs / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(b"x" * size)

    def files(self):
        """Every file and directory under .agents/runs except Workflow report directories."""
        return sorted(str(path.relative_to(self.runs)) for path in self.runs.rglob("*")
                      if not (self.runs / path.relative_to(self.runs).parts[0] / "report.json").exists())

    def clean(self, *extra, mongod=None):
        import workflow
        calls = []

        def execute(run, args, **kwargs):
            calls.append([str(arg) for arg in args])
            code, stdout = mongod or self.mongod
            return types.SimpleNamespace(returncode=code, stdout=stdout, stderr="Get-CimInstance failed")

        output = io.StringIO()
        with mock.patch.object(core.Run, "execute", execute), contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(self.project_path), "clean-fixture-db", *extra])
        first = output.getvalue().splitlines()[0]
        report = core.read_json(Path(first.split("：", 1)[1]) / "report.json")
        self.assertEqual([call[0] for call in calls], ["pwsh.exe"])
        return types.SimpleNamespace(code=code, report=report, step=report["steps"][-1], output=output.getvalue())

    def database(self, name):
        return str(self.runs / f"merge-authority-{name}" / "database")

    def test_preview_lists_unused_fixture_databases_and_deletes_nothing(self):
        before = self.files()
        result = self.clean()
        self.assertEqual(result.code, 0)
        self.assertEqual(result.step["name"], "fixture-db-preview")
        found = result.step["result"]
        self.assertEqual([item["path"] for item in found["paths"]], [self.database(GUID), self.database(SECOND)])
        self.assertEqual((found["candidates"], found["bytes"]), (2, 210))
        self.assertTrue(found["oldest"] and found["newest"])
        self.assertEqual(self.files(), before)
        self.assertIn("预览：候选 2 个", result.output)
        self.assertIn("clean-fixture-db --apply", result.output)

    def test_apply_deletes_only_matching_unused_databases(self):
        before = self.files()
        result = self.clean("--apply")
        self.assertEqual(result.code, 0)
        self.assertEqual(result.step["name"], "fixture-db-clean")
        found = result.step["result"]
        self.assertEqual((found["deleted"], found["freedBytes"], found["failed"]), (2, 210, []))
        deleted = {f"merge-authority-{name}" for name in (GUID, SECOND)}
        gone = set(before) - set(self.files())
        self.assertEqual({Path(name).parts[:2] for name in gone}, {(run, "database") for run in deleted})
        for kept in (f"merge-authority-{GUID}/mongo.log", f"merge-authority-{GUID}/headless.json",
                     f"merge-authority-{IN_USE}/database/mongod.lock", "merge-authority-x/database/collection.wt",
                     f"merge-authority-{UPPER}/database/collection.wt",
                     "protocol-save-probe/release-run/database/collection.wt", "f135/shot.png"):
            self.assertTrue((self.runs / kept).is_file(), kept)
        self.assertTrue((self.project_path.parent / "outside" / "keep.wt").is_file())
        self.assertTrue(os.path.lexists(self.database(LINKED)))
        self.assertTrue((Path(self.database(LINKED)) / "keep.wt").is_file())
        self.assertEqual({item["path"]: item["reason"] for item in found["skipped"]},
                         {self.database(IN_USE): "运行中的 mongod 正在使用",
                          self.database(LINKED): "目录联接或符号链接"})
        self.assertEqual(found["unreadableMongod"], 1)

    def test_failed_process_query_blocks_and_deletes_nothing(self):
        before = self.files()
        for name, mongod in {"exit code": (1, ""), "not json": (0, "Access denied")}.items():
            with self.subTest(name):
                result = self.clean("--apply", mongod=mongod)
                self.assertEqual(result.code, 2)
                self.assertEqual(result.step["status"], "blocked")
                self.assertIn("不删除任何目录", result.step["message"])
                self.assertEqual(self.files(), before)

    def test_one_failed_deletion_is_failed_and_the_rest_are_deleted(self):
        real = shutil.rmtree

        def rmtree(path, *args, **kwargs):
            if GUID in str(path):
                raise PermissionError("locked")
            real(path, *args, **kwargs)

        with mock.patch.object(fixture_db.shutil, "rmtree", rmtree):
            result = self.clean("--apply")
        self.assertEqual(result.code, 1)
        self.assertEqual(result.step["status"], "failed")
        self.assertIn(self.database(GUID), result.step["message"])
        self.assertTrue(Path(self.database(GUID)).is_dir())
        self.assertFalse(Path(self.database(SECOND)).exists())
        self.assertEqual(result.report["result"]["deleted"], 1)
        self.assertIn("失败 1 个", result.output)

    def age(self, name, days):
        """Back-date every file and the database directory of one run by `days`."""
        database = Path(self.database(name))
        stamp = database.stat().st_mtime - days * 86400
        for path in [database, *database.rglob("*")]:
            os.utime(path, (stamp, stamp))

    def paths(self, items):
        return [item["path"] for item in items]

    def test_run_filter_keeps_only_the_named_runs(self):
        before = self.files()
        result = self.clean("--run", SECOND, "--run", IN_USE, "--run", LINKED[:-1] + "0")
        found = result.step["result"]
        self.assertEqual(result.code, 0)
        self.assertEqual(self.paths(found["paths"]), [self.database(SECOND)])
        self.assertEqual(self.paths(found["skipped"]), [self.database(IN_USE)])
        self.assertEqual(found["notFound"], [LINKED[:-1] + "0"])
        self.assertIn(f"clean-fixture-db --run {SECOND} --run {IN_USE} --run {LINKED[:-1]}0 --apply", result.output)
        self.assertEqual(self.files(), before)

        applied = self.clean("--run", SECOND, "--apply")
        self.assertEqual(applied.step["result"]["deleted"], 1)
        self.assertFalse(Path(self.database(SECOND)).exists())
        self.assertTrue(Path(self.database(GUID)).is_dir())

    def test_keep_latest_keeps_the_most_recently_written_candidates(self):
        self.age(GUID, 2)
        self.age(SECOND, 1)
        newest = "dddddddddddddddddddddddddddddddd"
        self.write(f"merge-authority-{newest}/database/collection.wt", 10)
        before = self.files()

        one = self.clean("--keep-latest", "1").step["result"]
        self.assertEqual(self.paths(one["kept"]), [self.database(newest)])
        self.assertEqual(self.paths(one["paths"]), [self.database(GUID), self.database(SECOND)])
        self.assertEqual(one["bytes"], 210)

        zero = self.clean("--keep-latest", "0").step["result"]
        self.assertEqual(zero["kept"], [])
        self.assertEqual(self.paths(zero["paths"]), [self.database(GUID), self.database(SECOND), self.database(newest)])

        # 先按 --run 过滤，再在剩下的里保留：最新的 newest 不在过滤结果里，保留的是 SECOND。
        both = self.clean("--run", GUID, "--run", SECOND, "--keep-latest", "1")
        self.assertEqual(self.paths(both.step["result"]["kept"]), [self.database(SECOND)])
        self.assertEqual(self.paths(both.step["result"]["paths"]), [self.database(GUID)])
        self.assertIn(f"--run {GUID} --run {SECOND} --keep-latest 1 --apply", both.output)
        self.assertIn("apply 时按当时的目录重新计算保留项", both.output)
        self.assertEqual(self.files(), before)

        applied = self.clean("--keep-latest", "1", "--apply").step["result"]
        self.assertEqual(applied["deleted"], 2)
        self.assertTrue(Path(self.database(newest)).is_dir())
        self.assertFalse(Path(self.database(GUID)).exists() or Path(self.database(SECOND)).exists())

    def test_malformed_run_and_negative_keep_latest_are_usage_errors(self):
        import workflow
        before = sorted(self.runs.iterdir())
        for extra in (["--run", GUID.upper()], ["--run", GUID[:-1]], ["--run", f"merge-authority-{GUID}"],
                      ["--keep-latest", "-1"], ["--keep-latest", "x"]):
            with self.subTest(extra), contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as exit:
                workflow.main(["--project", str(self.project_path), "clean-fixture-db", *extra])
            self.assertEqual(exit.exception.code, 2)
        self.assertEqual(sorted(self.runs.iterdir()), before)  # 用法错误不建报告目录
