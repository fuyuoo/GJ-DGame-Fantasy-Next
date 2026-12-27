"""workflow.py wait: block until a background command's log has its `exit=` line.

The background command is started as `<command> > <log> 2>&1; echo exit=$? >> <log>`. Bash foreground commands
are moved to the background after about 180 seconds, so one wait lasts at most LIMIT seconds; when it ends
unfinished the caller sends the same command again. No report directory, no lock.
"""

from __future__ import annotations

from pathlib import Path
import re
import sys
import time

INTERVAL = 5
LIMIT = 170
TAIL = 20
# 结束行：`exit=0`、`exit=0 sec=289`、`EXIT 0`；整数后只认行尾或 `名=值`，免得把普通输出当成结束。
EXIT_LINE = re.compile(r"(?i)exit(?:=|\s)\s*(-?\d+)(?:\s+\w+=\S*)*\s*$")
UNFINISHED = 124  # 与 coreutils timeout 相同；被等命令自己以 124 退出时，靠“已结束 / 未结束”一行区分
# 各等待命令到期时的同一句；一条消息里连发几条会依次等，子代理的提示缓存随之过期。
AGAIN = "未结束；下一条消息只再发一次同一命令（连发会串行）"


def wait(log, timeout=LIMIT):
    """Exit code of the waited command, UNFINISHED when the deadline passes, 2 when `exit=` is not an integer."""
    log = Path(log)
    deadline = time.monotonic() + min(timeout, LIMIT)
    while True:
        lines = read_lines(log)
        end = next((line for line in reversed(lines) if line.startswith("exit=") or EXIT_LINE.match(line)), None)
        if end is not None:
            print("\n".join(lines[-TAIL:]))
            match = EXIT_LINE.match(end)
            if not match:
                print(f"{log} 的 exit= 行不是整数：{end}", file=sys.stderr)
                return 2
            code = int(match[1])
            print(f"已结束 exit={code}")
            return code
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            print(AGAIN + ("" if log.exists() else f"（日志还不存在：{log}）"))
            return UNFINISHED
        time.sleep(min(INTERVAL, remaining))


def read_lines(log):
    try:
        return log.read_bytes().decode("utf-8", errors="replace").splitlines()
    except FileNotFoundError:
        return []
