"""workflow.py wait: block until a background command's log has its `exit=` line.

The background command is started as `<command> > <log> 2>&1; echo exit=$? >> <log>`. Bash foreground commands
are moved to the background after about 180 seconds, so one wait lasts at most LIMIT seconds; when it ends
unfinished the caller sends the same command again. No report directory, no lock.
"""

from __future__ import annotations

from pathlib import Path
import sys
import time

INTERVAL = 5
LIMIT = 170
TAIL = 20
UNFINISHED = 124  # 与 coreutils timeout 相同；被等命令自己以 124 退出时，靠“已结束 / 未结束”一行区分


def wait(log, timeout=LIMIT):
    """Exit code of the waited command, UNFINISHED when the deadline passes, 2 when `exit=` is not an integer."""
    log = Path(log)
    deadline = time.monotonic() + min(timeout, LIMIT)
    while True:
        lines = read_lines(log)
        value = next((line[len("exit="):].strip() for line in reversed(lines) if line.startswith("exit=")), None)
        if value is not None:
            print("\n".join(lines[-TAIL:]))
            try:
                code = int(value)
            except ValueError:
                print(f"{log} 的 exit= 行不是整数：exit={value}", file=sys.stderr)
                return 2
            print(f"已结束 exit={code}")
            return code
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            print("未结束，再发一次同一命令" + ("" if log.exists() else f"（日志还不存在：{log}）"))
            return UNFINISHED
        time.sleep(min(INTERVAL, remaining))


def read_lines(log):
    try:
        return log.read_bytes().decode("utf-8", errors="replace").splitlines()
    except FileNotFoundError:
        return []
