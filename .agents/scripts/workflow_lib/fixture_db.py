"""MongoDB data directories left by the MergeAuthority fixture: preview by default, delete only with --apply.

Scope is fixed: `.agents/runs/merge-authority-<32 lowercase hex>/database`. Logs, reports, screenshots
and every other run record stay untouched.
"""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import json
import os
import re
import shutil
import stat

from .core import WorkflowError, blocked

GUID = re.compile(r"[0-9a-f]{32}")
RUN_NAME = re.compile(r"merge-authority-(" + GUID.pattern + ")")
CLEAN_COMMAND = "python -X utf8 .agents/scripts/workflow.py clean-fixture-db"
# 本机没有 wmic；夹具的 mongod 由当前用户启动，命令行可读。系统服务或其他用户的 mongod 命令行为 null。
MONGOD_QUERY = ("ConvertTo-Json -Compress -InputObject @(Get-CimInstance Win32_Process "
                "-Filter \"Name='mongod.exe'\" -ErrorAction Stop | Select-Object ProcessId, CommandLine)")


def run_guid(text):
    """argparse type for --run: the 32 lowercase hex digits after `merge-authority-`."""
    if not GUID.fullmatch(text):
        raise argparse.ArgumentTypeError(f"not 32 lowercase hex digits: {text}")
    return text


def clean(run, apply, guids=None, keep_latest=None):
    """Scan candidates (only `guids` when given), skip links and directories in use, keep the `keep_latest`
    most recently written, then delete the rest only when `apply`."""
    command_lines, unreadable = running_mongod(run)
    candidates, skipped = scan(run.context.runs, command_lines, set(guids or ()))
    kept = []
    if keep_latest is not None:
        # measure 的时间是定宽 UTC 字符串，可直接比较；同一秒按路径定序。
        newest_first = sorted(candidates, key=lambda item: (item["modified"], item["path"]), reverse=True)
        kept = sorted(newest_first[:keep_latest], key=lambda item: item["path"])
        candidates = [item for item in candidates if item not in kept]
    result = {
        "mode": "apply" if apply else "preview",
        "candidates": len(candidates),
        "bytes": sum(item["bytes"] for item in candidates),
        "oldest": min((item["modified"] for item in candidates), default=None),
        "newest": max((item["modified"] for item in candidates), default=None),
        "skipped": skipped,
        "unreadableMongod": unreadable,
        "paths": candidates,
    }
    if guids:
        found = {item["run"] for item in candidates + kept + skipped}
        result["runs"] = sorted(set(guids))
        result["notFound"] = sorted(set(guids) - found)
    if keep_latest is not None:
        result["kept"] = kept
    kept_text = f"保留最新 {len(kept)} 个，" if keep_latest is not None else ""
    scope = "".join(f" --run {guid}" for guid in guids or ()) + (f" --keep-latest {keep_latest}" if keep_latest is not None else "")
    if not apply:
        run.data["summary"] = (f"预览：候选 {result['candidates']} 个，共 {gigabytes(result['bytes'])}"
                               f"（{result['oldest'] or '-'} 至 {result['newest'] or '-'}），"
                               + kept_text
                               + f"跳过 {len(skipped)} 个，命令行读不到的 mongod {unreadable} 个；逐个路径见报告。"
                               + ("\napply 时按当时的目录重新计算保留项。" if keep_latest is not None else "")
                               + (f"\n没有找到这些运行的夹具库：{'、'.join(result['notFound'])}" if result.get("notFound") else ""))
        run.data["next"] = f"删除须用户在对话里确认后运行 {CLEAN_COMMAND}{scope} --apply"
        return result
    deleted, failed = [], []
    for item in candidates:
        try:
            shutil.rmtree(item["path"])
            deleted.append(item)
        except OSError as exc:
            failed.append({**item, "error": f"{type(exc).__name__}: {exc}"})
    result.update(deleted=len(deleted), freedBytes=sum(item["bytes"] for item in deleted), failed=failed)
    run.data["summary"] = (f"删除 {len(deleted)}/{len(candidates)} 个，释放 {gigabytes(result['freedBytes'])}，"
                           f"失败 {len(failed)} 个，" + kept_text
                           + f"跳过 {len(skipped)} 个。")
    if failed:
        run.data["result"] = result
        raise WorkflowError("以下目录删除失败，其余已删除：\n"
                            + "\n".join(f"{item['path']}：{item['error']}" for item in failed))
    return result


def running_mongod(run):
    """Normalized command lines of running mongod.exe, plus how many could not be read."""
    completed = run.execute(["pwsh.exe", "-NoProfile", "-Command", MONGOD_QUERY], cwd=run.context.repo)
    try:
        processes = json.loads(completed.stdout) if not completed.returncode else None
    except ValueError:
        processes = None
    if not isinstance(processes, list):
        blocked(f"查询运行中的 mongod 失败（退出码 {completed.returncode}），不删除任何目录：{completed.stderr.strip()[:300]}")
    lines = [process.get("CommandLine") for process in processes if isinstance(process, dict)]
    readable = [normalize(line) for line in lines if line]
    return readable, len(lines) - len(readable)


def scan(runs, command_lines, guids):
    candidates, skipped = [], []
    if not runs.is_dir():
        return candidates, skipped
    for entry in sorted(runs.iterdir()):
        match = RUN_NAME.fullmatch(entry.name)
        if not match or guids and match.group(1) not in guids:
            continue
        database, guid = entry / "database", match.group(1)
        if is_link(entry) or not entry.is_dir() or not os.path.lexists(database):
            continue
        if is_link(database):
            skipped.append({"path": str(database), "run": guid, "reason": "目录联接或符号链接"})
        elif not database.is_dir():
            skipped.append({"path": str(database), "run": guid, "reason": "不是目录"})
        elif any(normalize(database) in line for line in command_lines):
            skipped.append({"path": str(database), "run": guid, "reason": "运行中的 mongod 正在使用"})
        else:
            size, modified = measure(database)
            candidates.append({"path": str(database), "run": guid, "bytes": size, "modified": modified})
    return candidates, skipped


def is_link(path):
    """Symlink or Windows reparse point (directory junction); never followed or deleted through."""
    try:
        info = os.lstat(path)
    except OSError:
        return False
    return stat.S_ISLNK(info.st_mode) or bool(getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT)


def measure(directory):
    """Total file bytes and the latest write time (UTC date and time) under `directory`."""
    total, latest = 0, os.lstat(directory).st_mtime
    for root, _, files in os.walk(directory):
        for name in files:
            info = os.lstat(os.path.join(root, name))
            total += info.st_size
            latest = max(latest, info.st_mtime)
    return total, datetime.fromtimestamp(latest, timezone.utc).strftime("%Y-%m-%d %H:%M:%SZ")


def normalize(path):
    return str(path).replace("\\", "/").lower()


def gigabytes(size):
    return f"{size / 1024 ** 3:.2f} GB"
