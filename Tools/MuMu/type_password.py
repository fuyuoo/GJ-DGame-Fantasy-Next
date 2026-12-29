"""把受邀测试账号的口令输进 MuMu 上内测包的登录框。只由 mumu.sh 的 login 调用，先要有用户授权；四项核对都过才输入，不打印口令。
用法：python type_password.py <账号> <用户授权的入口主机名> <adb 序列号> <包名>"""

import json
import re
import subprocess
import sys
from pathlib import Path

account, host, serial, package = sys.argv[1:]
MUMU = Path(r"C:\Program Files\Netease\MuMu\nx_main")
PRIVATE = Path.home() / ".dgame-invite"
ALLOWED = "com.dgame.fantasy.qa"  # 用户的授权只含这个包，冒烟包（.smoke）不在内


def run(*args):
    return subprocess.run([str(arg) for arg in args], capture_output=True, encoding="utf-8", errors="replace").stdout


def check(name, ok):
    print(("通过  " if ok else "不通过  ") + name)
    if not ok:
        sys.exit("停下：未输入")


machines = [item for item in json.loads(run(MUMU / "MuMuManager.exe", "info", "-v", "all")).values() if isinstance(item, dict)]
here = [item for item in machines if str(item.get("adb_port")) == serial.split(":")[1]]
check("adb 序列号对应的实例是 DGame-QA 或它的两台复制机", len(here) == 1 and here[0]["name"] in ("DGame-QA", "DGame-QA-Clone", "DGame-QA-Clone2") and bool(here[0].get("is_android_started")))
focus = [item for item in re.findall(r"mCurrentFocus=(.*)", run(MUMU / "adb.exe", "-s", serial, "shell", "dumpsys", "window")) if item.strip() != "null"]
check(f"前台是内测包 {ALLOWED}", package == ALLOWED and bool(focus) and all(re.search(rf"\s{re.escape(package)}/\S*UnityPlayerActivity\}}", item) for item in focus))
mapping = json.loads((PRIVATE / "invite-b2.json").read_text(encoding="utf-8-sig"))
check("入口主机与授权一致", mapping["entryHost"] == host)
accounts = json.loads((PRIVATE / mapping["accounts"]).read_text(encoding="utf-8-sig"))
check("映射指定的账号文件里有该账号", account in accounts)
typed = subprocess.run([str(MUMU / "adb.exe"), "-s", serial, "shell", "input", "text", accounts[account]], capture_output=True)
print("已输入" if typed.returncode == 0 else f"输入失败，退出码 {typed.returncode}")
sys.exit(typed.returncode)
