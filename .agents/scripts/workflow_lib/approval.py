"""Production export approval: plan, per-file fingerprint, approval record and one-time consumption."""

from __future__ import annotations

import os
from pathlib import Path
import re
import time
import uuid

from .core import blocked, canonical, digest, file_hash, read_json, utcnow, within, write_json

PLAN_SCHEMA = 3
FINGERPRINT_SKIPPED_DIRS = ("__pycache__", ".luban_cache", ".luban-cache")
DRIVE_PREFIX = re.compile(r"[A-Za-z]:[\\/]")
# --by 写触发审批的入口名：feature-build 为调用入口即授权的导表，对话为用户在对话里逐次确认（repo-maintain 中的导表也写对话）。
APPROVER = re.compile(r"(feature-build|对话)( #\d+)?")


def fingerprint(repo, scope):
    """Per-file hashes under repository-relative paths; caches, Unity .meta sidecars and Office ~$ lock files excluded."""
    repo = Path(repo).resolve()
    files = {}
    for name in scope:
        root = within(repo / name, repo)
        for path in [root] if root.is_file() else root.rglob("*"):
            relative = path.relative_to(repo)
            if (path.is_file() and path.suffix != ".meta" and not path.name.startswith("~$")
                    and not any(part in FINGERPRINT_SKIPPED_DIRS for part in relative.parts)):
                files[relative.as_posix()] = file_hash(path)
    return files


def fingerprint_changes(expected, actual, limit=10):
    """Sorted '<类型> <路径>' lines, at most `limit`, plus a remainder note."""
    changes = sorted(
        [(path, "新增") for path in actual.keys() - expected.keys()]
        + [(path, "删除") for path in expected.keys() - actual.keys()]
        + [(path, "修改") for path in expected.keys() & actual.keys() if expected[path] != actual[path]])
    lines = [f"  {kind} {path}" for path, kind in changes[:limit]]
    if len(changes) > limit:
        lines.append(f"  还有 {len(changes) - limit} 条未列出")
    return lines


def make_plan(run, parameters, scope, preview):
    """Write the run's preview.json binding the parameters to the current per-file fingerprint of `scope`."""
    context = run.context
    plan = {
        "schemaVersion": PLAN_SCHEMA, "parameters": parameters, "project": str(context.project),
        "createdAt": utcnow(), "expiresAt": time.time() + 3600,
        "fingerprint": {"scope": list(scope), "files": fingerprint(context.repo, scope)},
        "preview": preview, "nonce": uuid.uuid4().hex,
    }
    path = run.path / "preview.json"
    write_json(path, plan)
    return {"plan": str(path), "planHash": digest(plan), "preview": preview}


def validate_plan(context, plan):
    if plan.get("schemaVersion") != PLAN_SCHEMA:
        blocked(f"计划格式版本 {plan.get('schemaVersion')} 已不支持（当前 {PLAN_SCHEMA}），重新运行 luban preview。")
    if Path(plan.get("project", "")).resolve() != context.project:
        blocked("Approval belongs to a different project.")
    if time.time() >= plan.get("expiresAt", 0):
        blocked("Preview expired; create a new preview.")
    recorded = plan["fingerprint"]
    changes = fingerprint_changes(recorded["files"], fingerprint(context.repo, recorded["scope"]))
    if changes:
        blocked("导表输入或生产输出在 preview 之后有变化，重新 preview 并审批：\n" + "\n".join(changes))


def approve(run, plan_file, by, reason):
    """Record the entry that triggered the approval and the authorization source; both are required."""
    if not by.strip() or not reason.strip():
        blocked("审批需要入口名（--by）和授权来源（--reason）。")
    for name, value in (("--by", by), ("--reason", reason)):
        # 合法的入口名与授权来源不会以盘符开头；这是 Git Bash 改写了以 / 开头的参数。
        if DRIVE_PREFIX.match(value):
            blocked(f"{name} 以盘符路径开头（{value}）：Git Bash 会把以 / 开头的参数改写成 Git 安装路径，"
                    "去掉开头的 / 后重新运行。")
    if not APPROVER.fullmatch(by):
        blocked(f"--by 写触发审批的入口名，不写登录名（收到 {by}）：取 feature-build 或 对话，"
                "可带 ' #<issue号>'，例如 --by \"feature-build #156\"、--by \"对话 #59\"；"
                "repo-maintain 中经用户在对话里确认的导表写 对话 #<号>。")
    plan = read_json(plan_file)
    validate_plan(run.context, plan)
    approval = {
        "schemaVersion": 1, "project": str(run.context.project), "planHash": digest(plan),
        "approvedBy": by, "reason": reason, "approvedAt": utcnow(),
        "expiresAt": plan["expiresAt"], "approvalId": uuid.uuid4().hex,
    }
    path = run.path / "approval.json"
    write_json(path, approval)
    return {"approval": str(path), "planHash": approval["planHash"]}


def consume_approval(run, plan, approval_file):
    """Check the approval against the plan and mark the plan used; a second consumption is blocked."""
    approval = read_json(approval_file)
    validate_plan(run.context, plan)
    if approval.get("schemaVersion") != 1 or approval.get("project") != str(run.context.project):
        blocked("Invalid approval schema or project.")
    if approval.get("planHash") != digest(plan) or time.time() >= approval.get("expiresAt", 0):
        blocked("Approval does not match this preview or has expired.")
    # Bind consumption to the preview, including when it is approved twice.
    receipt = run.context.runs / "approvals" / (digest(plan) + ".used")
    receipt.parent.mkdir(parents=True, exist_ok=True)
    try:
        fd = os.open(receipt, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    except FileExistsError:
        blocked("Approval already consumed. Inspect prior outcome before requesting another attempt.")
    with os.fdopen(fd, "w", encoding="utf-8") as stream:
        stream.write(canonical({"runId": run.path.name, "consumedAt": utcnow()}))
    return approval
