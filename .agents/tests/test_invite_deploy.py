"""部署两步（#749）：跑真实的 invite-remote.sh，系统命令换成替身，/etc、/tmp、/opt 换到临时目录，看上传和安装各改了什么。"""

import base64
import hashlib
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tarfile
import tempfile
import unittest

from test_invite_backup import INVITE, bash

SERVICE, MONGO = "dgame-invite-b2", "dgame-invite-b2-mongod"
OLD, NEW = "aaaaaaaaaa-20260101000000", "bbbbbbbbbb-20260102000000"

# 改系统的命令只记到 $STUB/calls，归属和权限另记到 $STUB/modes（Windows 上设不出来，只能看参数）；$STUB/broken 写着的那条 systemctl 命令会失败。
# ln、readlink 把指向存成普通文件（Git Bash 的 ln -s 会复制目录）；ln 没带 -n 就失败：真实主机上会把链接建进旧版本目录里。
# 替身是 bash 函数，不是 PATH 里的脚本：机器忙时启动一个进程偶尔要停几秒到几十秒，一次安装几十个进程叠加起来会超过期限。
LOG = 'echo "$FUNCNAME $*" >>"$STUB/calls"\n'
STUBS = {
    "systemctl": 'local command="$*"; if [ "$1" = restart ]; then set -- "$@" "$(<"$STUB/srv/current")"; fi\n' + LOG +
                 '[ ! -f "$STUB/broken" ] || [ "$command" != "$(<"$STUB/broken")" ]',
    "useradd": LOG,
    "chown": 'echo "chown $*" >>"$STUB/modes"',
    "chmod": 'echo "chmod $*" >>"$STUB/modes"',
    "id": "return 1",
    "sleep": ":",
    "curl": LOG + "return 1",
    "openssl": "echo key",
    "journalctl": 'echo "$(<"$STUB/journal")"',
    "ln": '[[ $1 == -*n* ]] || { echo "ln 缺 -n"; return 1; }\nprintf %s "${@: -2:1}" >"${!#}"',
    "readlink": '[ -f "$1" ] && echo "$(<"$1")"',
    "install": 'local dir="" paths=()\nwhile [ $# -gt 0 ]; do case $1 in -d) dir=1 ;; -m|-o|-g) shift ;; *) paths+=("$1") ;; esac; shift; done\n'
               'if [ -n "$dir" ]; then mkdir -p "${paths[@]}"; else cp "${paths[@]}"; fi',
}


def posix(path):
    """Git Bash 写法（/d/…）：GNU tar 会把 D:/… 当成远程主机。"""
    return re.sub(r"^([A-Za-z]):", lambda drive: "/" + drive[1].lower(), Path(path).as_posix())


class InviteHost(unittest.TestCase):
    """一台假主机：临时目录里的根目录、/etc、/tmp、/opt，加上盖住系统命令的替身。"""

    def setUp(self):
        self.dir = Path(tempfile.mkdtemp(prefix="invite-deploy-"))
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        self.root = self.dir / "srv"
        script = (INVITE / "invite-remote.sh").read_text(encoding="utf-8")
        for name in ("etc", "tmp", "opt"):
            script = script.replace(f"/{name}/", f"{posix(self.dir)}/{name}/")
        self.script = self.write("remote.sh", script)
        self.stubs = self.write("stubs.sh", "".join(f"{name}() {{\n{body}\n}}\n" for name, body in STUBS.items()))
        mongo = re.search(r"^MONGO_VERSION=(\S+)", script, re.M)[1]
        tools = re.search(r"^TOOLS_VERSION=(\S+)", script, re.M)[1]
        for name in (f"mongodb-linux-x86_64-ubuntu2404-{mongo}/bin/mongod", f"mongodb-database-tools-{tools}/usr/bin/mongodump"):
            self.write(f"opt/dgame-invite/{name}", "#!/usr/bin/env bash\nexit 0\n")
        self.write("journal", "Startup Complete\n")
        for name in ("tmp", "etc/systemd/system"):
            (self.dir / name).mkdir(parents=True)
        # 真的听一个本机端口：安装要等到数据库端口能连上。
        database = socket.create_server(("127.0.0.1", 0))
        self.addCleanup(database.close)
        self.port = database.getsockname()[1]

    def write(self, name, text):
        path = self.dir / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")
        return path

    def pack(self, release, target="r-2", generation="2", broken=False):
        """像 Deploy-Invite.ps1 那样打包后放到 /tmp；broken 时清单写成后内容又变了。"""
        stage = self.dir / "stage" / release
        files = {"server/Main": "main", "tools/InviteAccess": "access", "signing.public.xml": "<key/>",
                 "release.env": f"DGAME_TARGET_RELEASE={target}\nDGAME_RELEASE_GENERATION={generation}\nDGAME_GAMEPLAY_ROOT=/x\n"}
        for name, text in files.items():
            self.write(f"stage/{release}/{name}", text)
        digest = lambda text: hashlib.sha256(text.encode()).hexdigest()
        self.write(f"stage/{release}/manifest.sha256", "".join(f"{digest(text)}  {name}\n" for name, text in files.items()))
        if broken:
            self.write(f"stage/{release}/server/Main", "half")
        archive = self.dir / "tmp" / f"{release}.tgz"
        with tarfile.open(archive, "w:gz") as tar:
            tar.add(stage, release)
        return archive

    def remote(self, *args):
        # 非交互的 bash 启动时先读 BASH_ENV：外层核对的和里层执行脚本的是同一份替身。
        env = os.environ | {"STUB": posix(self.dir), "BASH_ENV": posix(self.stubs)}
        # 有一个替身没生效就不跑，免得碰到本机的命令。
        command = ('for name in ' + " ".join(STUBS) + '; do '
                   '[ "$(type -t $name)" = function ] || { echo "替身没生效：$name"; exit 97; }; done; exec bash "$0" "$@"')
        return subprocess.run([bash(), "-c", command, posix(self.script), posix(self.root), SERVICE, MONGO, str(self.port), *args],
                              capture_output=True, text=True, encoding="utf-8", env=env, timeout=180)

    def calls(self):
        path = self.dir / "calls"
        return path.read_text(encoding="utf-8").splitlines() if path.exists() else []

    def files(self, *names):
        """主机上的目录和文件内容，用来比对前后有没有变。"""
        return {path.relative_to(self.dir).as_posix(): path.read_bytes() if path.is_file() else None
                for name in names or ("srv", "etc") for path in (self.dir / name).rglob("*")}

    def ok(self, result):
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        return result.stdout

    def refused(self, result, message):
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertIn(message, result.stdout, result.stderr)


class InviteUploadTests(InviteHost):
    def test_first_upload_only_prepares_the_release(self):
        archive = self.pack(NEW)
        self.ok(self.remote("upload", NEW))
        self.assertEqual({path.name for path in self.root.iterdir()}, {".dgame-invite", "releases"})
        self.assertEqual((self.root / ".dgame-invite").read_text().strip(), SERVICE)
        for path in (self.dir / "stage" / NEW).rglob("*"):
            if path.is_file():
                self.assertEqual((self.root / "releases" / NEW / path.relative_to(self.dir / "stage" / NEW)).read_bytes(), path.read_bytes())
        self.assertFalse(archive.exists())
        self.assertEqual(self.files("etc"), {"etc/systemd": None, "etc/systemd/system": None})
        self.assertEqual(self.calls(), [])
        # 归 root、只读，两个程序入口有执行位：没有执行位服务起不来。
        target = f"{posix(self.root)}/releases/{NEW}"
        self.assertEqual((self.dir / "modes").read_text(encoding="utf-8").splitlines(),
                         [f"chown -R root:root {target}", f"chmod -R u=rwX,go=rX {target}", f"chmod 755 {target}/server/Main {target}/tools/InviteAccess"])

    def test_upload_leaves_the_running_version_alone(self):
        self.write("srv/.dgame-invite", f"{SERVICE}\n")
        self.write("srv/current", f"releases/{OLD}")
        self.write(f"srv/releases/{OLD}/release.env", "old\n")
        self.write("srv/gameplay/state/pointer.json", "{}")
        self.write(f"etc/{SERVICE}/net.env", "old\n")
        self.write(f"etc/systemd/system/{SERVICE}.service", "# dgame-invite old\n")
        before = self.files()
        self.pack(NEW)
        self.ok(self.remote("upload", NEW))
        after = {name: body for name, body in self.files().items() if not name.startswith(f"srv/releases/{NEW}")}
        self.assertEqual(after, before)
        self.assertEqual(self.calls(), [])

    def test_broken_archive_leaves_nothing_behind(self):
        archive = self.pack(NEW, broken=True)
        self.refused(self.remote("upload", NEW), "版本文件摘要与清单不符")
        self.assertEqual(list((self.root / "releases").iterdir()), [])
        self.assertFalse(archive.exists())

        archive.write_bytes(b"not a tgz")
        self.refused(self.remote("upload", NEW), "解包失败")
        self.assertEqual(list((self.root / "releases").iterdir()), [])

    def test_existing_release_is_not_overwritten(self):
        self.pack(NEW)
        self.ok(self.remote("upload", NEW))
        before = self.files()
        self.pack(NEW, target="r-3")
        self.refused(self.remote("upload", NEW), "已存在")
        self.assertEqual(self.files(), before)

    def test_foreign_root_is_refused(self):
        for owner in (None, "dgame-invite-other\n"):
            with self.subTest(owner):
                self.write("srv/data", "theirs")
                if owner:
                    self.write("srv/.dgame-invite", owner)
                before = self.files()
                self.pack(NEW)
                self.refused(self.remote("upload", NEW), "不属于本服务")
                self.assertEqual(self.files(), before)


class InviteInstallTests(InviteHost):
    def setUp(self):
        super().setUp()
        for release, target, generation in ((OLD, "r-1", "1"), (NEW, "r-2", "2")):
            self.pack(release, target, generation)
            self.ok(self.remote("upload", release))

    def install(self, release, target, generation):
        (self.dir / "calls").unlink(missing_ok=True)
        return self.remote("install", release, "192.0.2.10", "192.0.2.20", target, generation)

    def installed(self, result, release):
        self.assertIn("已启动", self.ok(result))
        self.assertEqual((self.root / "current").read_text(), f"releases/{release}")
        # 只重启一次，重启时当前版本已经换好。
        restarts = [line for line in self.calls() if "restart" in line]
        self.assertEqual(restarts, [f"systemctl restart {SERVICE} releases/{release}"])

    def test_install_switches_and_restarts_and_the_old_version_can_come_back(self):
        self.installed(self.install(NEW, "r-2", "2"), NEW)
        self.assertIn("DGAME_INVITE_OUTER_IP=192.0.2.20", (self.dir / "etc" / SERVICE / "net.env").read_text())
        self.assertTrue((self.dir / "etc/systemd/system" / f"{SERVICE}.service").is_file())
        secret = (self.dir / "etc" / SERVICE / "secret.env").read_bytes()

        self.installed(self.install(OLD, "r-1", "1"), OLD)
        self.assertEqual((self.dir / "etc" / SERVICE / "secret.env").read_bytes(), secret)
        self.assertTrue((self.root / "releases" / NEW / "manifest.sha256").is_file())

    def test_refused_install_changes_nothing(self):
        self.installed(self.install(OLD, "r-1", "1"), OLD)
        for case, release, target, generation, message in (
                ("没有这个版本", "cccccccccc-20260103000000", "r-2", "2", "没有版本"),
                ("版本名越界", f"../releases/{NEW}", "r-2", "2", "版本名不合法"),
                ("目标不同", NEW, "r-3", "2", "目标发布号或代次与当前映射不同"),
                ("代次不同", NEW, "r-2", "22", "目标发布号或代次与当前映射不同")):
            with self.subTest(case):
                before = self.files()
                self.refused(self.install(release, target, generation), message)
                self.assertEqual(self.files(), before)
                self.assertEqual(self.calls(), [])
        with self.subTest("文件被改过"):
            self.write(f"srv/releases/{NEW}/server/Main", "changed")
            before = self.files()
            self.refused(self.install(NEW, "r-2", "2"), "版本文件摘要与清单不符")
            self.assertEqual(self.files(), before)
            self.assertEqual(self.calls(), [])

    def test_interrupted_install_can_be_repeated(self):
        self.assertIn("要退回就 Install 上一版本", self.ok(self.install(OLD, "r-1", "1")))
        # 上一次断在切换之后、重启之前：当前版本已是新版，进程还是旧的。
        self.write("srv/current", f"releases/{NEW}")
        again = self.install(NEW, "r-2", "2")
        self.installed(again, NEW)
        self.assertNotIn("要退回就", again.stdout)

    def test_unit_that_cannot_start_is_reported(self):
        for command, message in ((f"enable --now {MONGO}", "数据库单元启动失败"), (f"enable {SERVICE}", "游戏单元启用失败"),
                                 (f"restart {SERVICE}", "游戏单元重启失败")):
            with self.subTest(command):
                self.write("broken", command)
                self.refused(self.install(NEW, "r-2", "2"), f"FAIL {message}")

    def test_failed_download_is_reported(self):
        shutil.rmtree(self.dir / "opt")
        self.refused(self.install(NEW, "r-2", "2"), "FAIL 下载 MongoDB 失败")

    def test_service_that_does_not_start_is_reported(self):
        for journal in ("部署未就绪：缺少表\n", "Main process exited\n"):
            with self.subTest(journal):
                self.write("journal", journal)
                self.refused(self.install(NEW, "r-2", "2"), "60 秒内未就绪")


class InviteAdmitTests(InviteHost):
    def setUp(self):
        super().setUp()
        for name in ("candidates", "commands"):
            (self.root / "gameplay" / name).mkdir(parents=True)

    def pack_candidate(self, name="candidate.json"):
        source = self.write(f"stage/c-1/{name}", "{}")
        with tarfile.open(self.dir / "tmp/c-1.tgz", "w:gz") as tar:
            tar.add(source.parent, "c-1")

    def left(self):
        """/tmp 里的归档，和玩法目录里解包用的临时目录。"""
        return [path.name for path in (*(self.dir / "tmp").iterdir(), *(self.root / "gameplay").glob("admit.*"))]

    def test_candidate_is_admitted_once_and_a_refusal_leaves_nothing_behind(self):
        self.pack_candidate()
        self.ok(self.remote("gameplay", "admit", "c-1"))
        self.assertEqual((self.root / "gameplay/candidates/c-1/candidate.json").read_text(), "{}")
        self.assertEqual(self.left(), [])

        before = self.files()
        self.pack_candidate()
        self.refused(self.remote("gameplay", "admit", "c-1"), "候选不可变")
        self.assertEqual((self.files(), self.left()), (before, []))

    def test_refused_client_list_leaves_nothing_behind(self):
        self.write("tmp/r-9.release.json", "{}")
        self.refused(self.remote("gameplay", "release", "0", "r-9"), "要给出代次")
        self.assertEqual(self.left(), [])

    def test_wrong_archive_leaves_nothing_behind(self):
        before = self.files()
        self.pack_candidate("other.json")
        self.refused(self.remote("gameplay", "admit", "c-1"), "归档里没有 c-1/candidate.json")
        self.assertEqual((self.files(), self.left()), (before, []))

        self.write("tmp/c-1.tgz", "not a tgz")
        self.refused(self.remote("gameplay", "admit", "c-1"), "解包失败")
        self.assertEqual((self.files(), self.left()), (before, []))


class DeployInviteInstallTests(unittest.TestCase):
    """Deploy-Invite.ps1 的 Install：ssh、scp 是只记参数的替身，映射用仓库里的脱敏样例（主机名不可解析）。
    Upload 的本机一侧（构建、打包、传归档、交给远端的命令）没有自动用例守着：改到它时用替身跑一次真实的 -Action Upload。"""

    def setUp(self):
        self.dir = Path(tempfile.mkdtemp(prefix="invite-install-"))
        self.addCleanup(shutil.rmtree, self.dir, ignore_errors=True)
        for name in ("ssh", "scp"):
            (self.dir / f"{name}.ps1").write_text(
                f"Add-Content -LiteralPath $PSScriptRoot/calls -Value \"{name} $args\"\nexit [int] $env:STUB_{name.upper()}_EXIT\n", encoding="utf-8")

    def deploy(self, *args, ssh=0, scp=0):
        # 替身没排在最前就不跑脚本。
        command = (f"foreach ($name in 'ssh', 'scp') {{ if ((Get-Command $name).Source -ne (Join-Path '{self.dir}' \"$name.ps1\")) {{ exit 97 }} }}\n"
                   f"& '{INVITE.parent / 'Deploy-Invite.ps1'}' -Mapping '{INVITE / 'invite.sample.json'}' {' '.join(args)}")
        env = os.environ | {"PATH": f"{self.dir}{os.pathsep}{os.environ['PATH']}", "STUB_SSH_EXIT": str(ssh), "STUB_SCP_EXIT": str(scp)}
        result = subprocess.run(["pwsh.exe", "-NoProfile", "-Command", command], capture_output=True, text=True,
                                encoding="utf-8", errors="replace", env=env, timeout=180)
        self.assertNotEqual(result.returncode, 97, "ssh、scp 替身没生效")
        return result

    def calls(self):
        path = self.dir / "calls"
        return path.read_text(encoding="utf-8").splitlines() if path.exists() else []

    def test_bad_arguments_fail_before_any_connection(self):
        for args, message in ((("-Action", "Install"), "-Release"),
                              (("-Action", "Install", "-Release", "'a;b'"), "-Release"),
                              (("-Action", "Deploy"), "Upload,Install")):
            with self.subTest(args):
                result = self.deploy(*args)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(message, result.stderr)
                self.assertEqual(self.calls(), [])

    def test_install_only_runs_the_checked_out_script_with_the_mapping_target(self):
        result = self.deploy("-Action", "Install", "-Release", NEW)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(result.stdout.splitlines()[-1], f"已安装 {NEW}")
        copy, run = self.calls()
        self.assertTrue(copy.startswith("scp ") and copy.endswith(f"invite-remote.sh invite-sample-host:/tmp/{NEW}.sh"), copy)
        self.assertIn(f"sudo -n bash /tmp/{NEW}.sh /srv/dgame-invite dgame-invite dgame-invite-mongod 27117 "
                      f"install {NEW} 192.0.2.10 192.0.2.10 sample-release-1 1;", run)
        # 清理之后仍以远端脚本的退出码结束，否则装失败会报成已安装。
        self.assertTrue(run.endswith("; exit $code"), run)

    def test_failed_install_is_reported(self):
        failed = self.deploy("-Action", "Install", "-Release", NEW, ssh=57)
        self.assertNotEqual(failed.returncode, 0)
        self.assertEqual(len(self.calls()), 2)
        self.assertNotIn("已安装", failed.stdout)
        # 报错走标准错误，中文按本机代码页输出，只认退出码。
        self.assertIn("57", failed.stderr)

    def test_failed_copy_leaves_nothing_on_the_host(self):
        failed = self.deploy("-Action", "Install", "-Release", NEW, scp=1)
        self.assertNotEqual(failed.returncode, 0)
        self.assertNotIn("已安装", failed.stdout)
        copy, clean = self.calls()
        self.assertTrue(copy.startswith("scp "), copy)
        self.assertTrue(clean.endswith(f"invite-sample-host rm -f /tmp/{NEW}.sh /tmp/{NEW}.tgz"), clean)

    def test_failed_client_list_copy_leaves_nothing_on_the_host(self):
        payload = base64.b64encode(b'{"release": "r-9"}').decode()
        (self.dir / "release.json").write_text(f'{{"payload": "{payload}"}}', encoding="utf-8")
        failed = self.deploy("-Action", "GameplayRelease", "-Generation", "9", "-ClientRelease", f"'{self.dir / 'release.json'}'", scp=1)
        self.assertNotEqual(failed.returncode, 0)
        copy, clean = self.calls()
        self.assertTrue(copy.endswith("invite-sample-host:/tmp/r-9.release.json"), copy)
        self.assertTrue(clean.endswith("invite-sample-host rm -f /tmp/r-9.release.json"), clean)


if __name__ == "__main__":
    unittest.main()
