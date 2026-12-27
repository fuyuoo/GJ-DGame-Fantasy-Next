"""invite-remote.sh 的备份核对：跑真实脚本，数据库程序和 sudo 换成替身，看新旧游戏库是不是都比了。"""

import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

from workflow_testing import REPO

INVITE = REPO / "Tools" / "BuildTools" / "Invite"
OLD, NEW = "dgame_invite_game", "dgame_invite_game_r19"

# 替身都读写 $STUB 下的 <库>.csv：live 是在用的库，restored 是恢复出来的（库名前缀已换）。
STUBS = {
    "sudo": 'shift 2; exec "$@"',
    "install": 'mkdir -p "${!#}"',
    "mongod": "exit 0",
    "mongodump": 'for a in "$@"; do case $a in --archive=*) echo data >"${a#--archive=}" ;; esac; done\n'
                 'for f in "$STUB"/live/*.csv; do echo "x done dumping $(basename "$f" .csv).MergeSaveData ($(grep -c . "$f") documents)" >&2; done\n'
                 'echo "x done dumping dgame_invite_auth.Account (3 documents)" >&2',
    "mongorestore": 'echo "9 document(s) restored successfully. 0 document(s) failed to restore." >&2',
    "mongoexport": 'while [ $# -gt 0 ]; do case $1 in --db) db=$2 ;; --uri) uri=$2 ;; esac; shift; done\n'
                   'case $uri in *:27127) from=live ;; *) from=restored ;; esac\n'
                   '[ -f "$STUB/$from/$db.csv" ] || exit 1\n'
                   'echo "_id,ConfirmedSequence"; cat "$STUB/$from/$db.csv"',
}


def bash():
    git = shutil.which("git")
    candidate = Path(git).resolve().parents[1] / "bin" / "bash.exe" if git else None
    return str(candidate) if candidate and candidate.is_file() else shutil.which("bash")


class InviteBackupTests(unittest.TestCase):
    def setUp(self):
        self.dir = Path(tempfile.mkdtemp(prefix="invite-backup-"))
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        script = (INVITE / "invite-remote.sh").read_text(encoding="utf-8")
        opt = (self.dir / "opt").as_posix()
        self.assertEqual(script.count("OPT=/opt/dgame-invite\n"), 1)
        self.script = self.dir / "remote.sh"
        self.script.write_text(script.replace("OPT=/opt/dgame-invite\n", f"OPT='{opt}'\n"), encoding="utf-8", newline="\n")
        value = lambda name: re.search(rf"^{name}=(\S+)", script, re.M).group(1)
        mongo = f"mongodb-linux-x86_64-ubuntu2404-{value('MONGO_VERSION')}/bin"
        tools = f"mongodb-database-tools-{value('TOOLS_VERSION')}/usr/bin"
        for name, body in STUBS.items():
            folder = self.dir / ("bin" if name in ("sudo", "install") else f"opt/{mongo if name == 'mongod' else tools}")
            folder.mkdir(parents=True, exist_ok=True)
            (folder / name).write_text(f"#!/usr/bin/env bash\n{body}\n", encoding="utf-8", newline="\n")
        for name in ("live", "restored", "root/backup"):
            (self.dir / name).mkdir(parents=True)

    def put(self, where, database, *saves):
        if where == "restored":
            database = database.replace("dgame_invite", "dgame_restore")
        (self.dir / where / f"{database}.csv").write_text("".join(f"{line}\n" for line in saves), encoding="utf-8", newline="\n")

    def remote(self, *args):
        env = os.environ | {"STUB": self.dir.as_posix(), "BIN": (self.dir / "bin").as_posix()}
        command = 'PATH="$(cd "$BIN" && pwd):$PATH" exec bash "$0" "$@"'
        return subprocess.run([bash(), "-c", command, self.script.as_posix(), (self.dir / "root").as_posix(), "dgame-invite-b2",
                               "dgame-invite-b2-mongod", "27127", *args],
                              capture_output=True, text=True, encoding="utf-8", env=env,
                              timeout=180)  # 单跑几秒；check 并行负载下超过过 60 秒

    def check(self):
        backup = self.remote("backup")
        self.assertEqual(backup.returncode, 0, backup.stdout + backup.stderr)
        name = re.search(r"备份 (\S+\.archive\.gz)", backup.stdout).group(1)
        return self.remote("restore-check", name)

    def test_both_databases_are_compared(self):
        for where in ("live", "restored"):
            self.put(where, OLD, "1,165", "2,40")
            self.put(where, NEW, "7,0")
        result = self.check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn(f"一致 {OLD}：2 份存档", result.stdout)
        self.assertIn(f"一致 {NEW}：1 份存档", result.stdout)
        self.assertNotIn("跳过", result.stdout)

    def test_either_database_mismatch_fails(self):
        for broken in (OLD, NEW):
            with self.subTest(broken):
                for where in ("live", "restored"):
                    self.put(where, OLD, "1,165")
                    self.put(where, NEW, "7,12")
                self.put("restored", broken, "1,3")
                result = self.check()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(f"不一致 {broken}：", result.stdout)
                self.assertIn("FAIL 隔离库", result.stdout)
                self.assertFalse((self.dir / "root" / "restore-check").exists(), "失败也要清理临时实例")

    def test_missing_database_is_named_and_skipped(self):
        for where in ("live", "restored"):
            self.put(where, OLD, "1,165")
        result = self.check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn(f"跳过 {NEW}：备份里没有这个库", result.stdout)

    def test_database_lost_in_restore_fails(self):
        for where in ("live", "restored"):
            self.put(where, OLD, "1,165")
        self.put("live", NEW, "7,12")
        result = self.check()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn(f"不一致 {NEW}：", result.stdout)

    def test_no_saves_at_all_fails(self):
        for where in ("live", "restored"):
            self.put(where, OLD)
        self.assertNotEqual(self.check().returncode, 0)

    def test_every_topology_database_is_listed(self):
        listed = re.search(r"^SAVE_DATABASES=\((.+)\)$", (INVITE / "invite-remote.sh").read_text(encoding="utf-8"), re.M).group(1).split()
        for topology in INVITE.glob("Fantasy.*.jsonc"):
            lines = [line for line in topology.read_text(encoding="utf-8").splitlines() if not line.strip().startswith("//")]
            worlds = json.loads("\n".join(lines))["worlds"]
            name = next(world for world in worlds if world["name"] == "GameWorld")["databases"][0]["name"]
            self.assertIn(name, listed, topology.name)
            self.assertTrue(name.startswith("dgame_invite_"), "恢复核对只认这个前缀")


if __name__ == "__main__":
    unittest.main()
