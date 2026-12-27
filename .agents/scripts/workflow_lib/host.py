"""workflow.py host: free memory, commit headroom, CPU, Unity Editors and the locks held by this repository's worktrees.

Read-only: no report directory, no lock. Command lines are parsed in memory and never printed or stored (a Hub-started
Editor carries an access token there); only the PID, the project and log paths and whether it is batchmode leave this
module.
The merge gate stores one snapshot at its start and one at its end.
"""

from __future__ import annotations

import ctypes
import json
import os
from pathlib import Path
import re
import subprocess
import time

from .core import LOCK_NAME, lock_owner, owner_running
from .wait import AGAIN, INTERVAL, LIMIT, UNFINISHED

GB = 1024 ** 3
CPU_SAMPLE_SECONDS = 3  # Windows 没有现成的历史均值，当场取样
FIXTURE = Path("GameUnity") / "Library" / "DGame.MergeBoard.OnlineFixture"  # 联机脚本运行中有；中断残留的由下一次运行清掉
UNITY_QUERY = ("[Console]::OutputEncoding=[Text.Encoding]::UTF8; ConvertTo-Json -Compress -InputObject "
               "@(Get-CimInstance Win32_Process -Filter \"Name='Unity.exe'\" -ErrorAction Stop | "
               "Select-Object ProcessId, CommandLine)")


class MemoryStatus(ctypes.Structure):
    _fields_ = [("length", ctypes.c_ulong), ("load", ctypes.c_ulong),
                *((name, ctypes.c_ulonglong) for name in ("totalPhys", "availPhys", "totalPageFile", "availPageFile",
                                                          "totalVirtual", "availVirtual", "availExtended"))]


def memory():
    """Free physical memory and commit headroom in GB."""
    status = MemoryStatus(length=ctypes.sizeof(MemoryStatus))
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
        raise ctypes.WinError()
    return {"freeGB": round(status.availPhys / GB, 1), "commitGB": round(status.availPageFile / GB, 1)}


def cpu_times():
    """System-wide (idle, total) CPU time; kernel time already includes idle time."""
    idle, kernel, user = ctypes.c_ulonglong(), ctypes.c_ulonglong(), ctypes.c_ulonglong()
    if not ctypes.windll.kernel32.GetSystemTimes(ctypes.byref(idle), ctypes.byref(kernel), ctypes.byref(user)):
        raise ctypes.WinError()
    return idle.value, kernel.value + user.value


def cpu_percent():
    idle, total = cpu_times()
    time.sleep(CPU_SAMPLE_SECONDS)
    idle_after, total_after = cpu_times()
    return round(100 * (1 - (idle_after - idle) / max(1, total_after - total)))


def query_processes():
    """[{ProcessId, CommandLine}] of every Unity.exe. The result stays in memory: do not log or store it."""
    completed = subprocess.run(["pwsh.exe", "-NoProfile", "-Command", UNITY_QUERY], stdin=subprocess.DEVNULL,
                               capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30)
    if completed.returncode:
        raise OSError(f"查询 Unity 进程失败，pwsh 退出码 {completed.returncode}")
    return json.loads(completed.stdout)


def unity_processes():
    """Editors as {pid, project, batchmode, log}. The project CLI is also named unity.exe but has no -projectPath, and
    asset import workers belong to an Editor already listed; both are left out. project is None when the command line is
    unreadable, log when there is no -logFile."""
    editors = []
    for process in query_processes():
        line = process.get("CommandLine")
        if line is None:
            editors.append({"pid": process["ProcessId"], "project": None, "batchmode": None, "log": None})
            continue
        words = [quoted or bare for quoted, bare in re.findall(r'"([^"]*)"|(\S+)', line)]
        lower = [word.lower() for word in words]
        if "-projectpath" not in lower[:-1] or "-adb2" in lower:
            continue
        editors.append({"pid": process["ProcessId"], "project": os.path.normpath(words[lower.index("-projectpath") + 1]),
                        "batchmode": "-batchmode" in lower,
                        "log": words[lower.index("-logfile") + 1] if "-logfile" in lower[:-1] else None})
    return editors


def project_open(project):
    """Whether a Unity process has the project open: it keeps Temp/UnityLockfile opened exclusively, also while the
    domain reloads; a file left by a crash can be opened."""
    try:
        (Path(project) / "Temp" / "UnityLockfile").open("rb").close()
    except FileNotFoundError:
        return False
    except OSError:
        return True
    return False


def worktree_locks(repo):
    """Worktrees of this repository (this one included) with a Workflow lock or an online fixture file."""
    listing = subprocess.run(["git", "worktree", "list", "--porcelain"], cwd=repo, stdin=subprocess.DEVNULL,
                             capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30)
    if listing.returncode:
        raise OSError(f"git worktree list 退出码 {listing.returncode}")
    busy = []
    for line in listing.stdout.splitlines():
        if not line.startswith("worktree "):
            continue
        worktree = Path(line[len("worktree "):])
        lock, fixture = worktree / ".agents" / "runs" / LOCK_NAME, (worktree / FIXTURE).exists()
        if not lock.exists() and not fixture:
            continue
        owner = lock_owner(lock)
        busy.append({"worktree": str(worktree), "lock": lock.exists(), "pid": owner and owner["pid"],
                     "running": owner_running(owner) if owner else None, "onlineFixture": fixture})
    return busy


def snapshot(repo):
    """Everything at once; a part that cannot be read becomes {"error": reason}, so it never fails its caller."""
    def part(function):
        try:
            return function()
        except (OSError, ValueError, AttributeError, subprocess.SubprocessError) as exc:
            return {"error": f"{type(exc).__name__}: {exc}"[:200]}

    return {"memory": part(memory), "cpuPercent": part(cpu_percent), "unity": part(unity_processes),
            "worktrees": part(lambda: worktree_locks(repo))}


def describe(data):
    unread = lambda part: f"读不到（{part['error']}）"
    failed = lambda part: isinstance(part, dict) and "error" in part
    space, cpu, unity, worktrees = (data[key] for key in ("memory", "cpuPercent", "unity", "worktrees"))
    lines = ["内存：" + (unread(space) if failed(space) else
                       f"空闲 {space['freeGB']} GB，提交余量 {space['commitGB']} GB"),
             "CPU：" + (unread(cpu) if failed(cpu) else f"{cpu}%（{CPU_SAMPLE_SECONDS} 秒均值）")]
    if failed(unity):
        lines.append("Unity：" + unread(unity))
    else:
        lines.append(f"Unity：{len(unity)} 个")
        lines += [f"  pid={item['pid']} " + ("命令行读不到" if item["project"] is None else
                                             f"{item['project']}{' batchmode' if item['batchmode'] else ''}")
                  for item in unity]
    if failed(worktrees):
        lines.append("占用中的 worktree：" + unread(worktrees))
    else:
        lines.append("占用中的 worktree：" + ("" if worktrees else "无"))
        for item in worktrees:
            state = {True: "运行中", False: "已退出，残留锁", None: "状态未知"}[item["running"]]
            uses = ([f"Workflow 锁 pid={item['pid']}（{state}）"] if item["lock"] else []) + \
                   (["联机夹具（运行中，或中断残留）"] if item["onlineFixture"] else [])
            lines.append(f"  {item['worktree']}：" + "，".join(uses))
    return "\n".join(lines)


def host(context, waiting=False, free=5, commit=10, timeout=LIMIT):
    """Print one snapshot; with `waiting`, first poll until both thresholds (GB) are met, UNFINISHED at the deadline."""
    code, note = 0, None
    if waiting:
        deadline = time.monotonic() + min(timeout, LIMIT)
        while True:
            space = memory()
            if space["freeGB"] >= free and space["commitGB"] >= commit:
                note = f"已满足：空闲 ≥ {free} GB，提交余量 ≥ {commit} GB"
                break
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                code = UNFINISHED
                note = f"{AGAIN}（未满足：空闲 ≥ {free} GB、提交余量 ≥ {commit} GB）"
                break
            time.sleep(min(INTERVAL, remaining))
    print(describe(snapshot(context.repo)))
    if note:
        print(note)
    return code
