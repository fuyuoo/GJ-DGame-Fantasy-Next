"""Process execution, reports, redaction, paths and the project lock."""

from __future__ import annotations

import contextlib
import ctypes
import hashlib
import json
import locale
import os
from pathlib import Path
import re
import subprocess
import time
import uuid
from datetime import datetime, timezone


class WorkflowError(Exception):
    """result: what the step already knows (e.g. stage diagnostics), kept in the report next to the message."""

    def __init__(self, message, status="failed", result=None):
        super().__init__(message)
        self.status = status
        self.result = result


def blocked(message, result=None):
    raise WorkflowError(message, "blocked", result)


def utcnow():
    return datetime.now(timezone.utc).isoformat()


def canonical(value):
    return json.dumps(value, sort_keys=True, ensure_ascii=False, separators=(",", ":"))


def digest(value):
    return hashlib.sha256(canonical(value).encode("utf-8")).hexdigest()


def file_hash(path):
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read_json(path):
    try:
        return json.loads(Path(path).read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as exc:
        raise WorkflowError(f"Cannot read JSON {path}: {exc}") from exc


def unity_command(cli, project, *args):
    """Argument list for one project Unity CLI command with JSON output (no execution; callers pick how to run it)."""
    return [cli, "command", "--project-path", project, *args, "--format", "json", "--no-log-proxy"]


# 联机脚本旁的 Editor 规则文件：联机脚本、合并门槛与 editor-wait 三方共读。
EDITOR_RULES = Path("GameServer") / "Tests" / "MergeAuthority" / "EditorRules.json"


def rule_floor(key):
    """pollSeconds and every *DeadlineSeconds must be positive (0 polls in a tight loop or expires at once); counts
    such as maxQueryFailures and compileFailedRechecks may be 0."""
    return 1 if key == "pollSeconds" or key.endswith("DeadlineSeconds") else 0


def editor_rules(repo, keys):
    """The named integer rules from EditorRules.json, each at least its rule_floor; a missing or broken file blocks
    with its path."""
    path = Path(repo) / EDITOR_RULES
    try:
        rules = read_json(path)
    except WorkflowError:
        rules = None
    bad = [key for key in keys
           if not isinstance(rules, dict) or type(rules.get(key)) is not int or rules[key] < rule_floor(key)]
    if bad:
        blocked(f"规则文件缺失或损坏：{path}（{'、'.join(bad)} 缺失或无效）")
    return rules


# Run.save 替换 report.json 时，Windows 上读报告、杀毒或索引的进程可能短时占用目标（#264）。
# 32 共享冲突、33 锁冲突；5 拒绝访问可能是占用，也可能是真权限问题，所以耗尽后原样抛出、不改写成“被占用”。
REPLACE_BUSY_WINERRORS = (5, 32, 33)
REPORT_REPLACE_DELAYS = (0.1, 0.2, 0.4, 0.8, 1.6)  # 最多替换 6 次，累计等待 3.1 秒


def write_json(path, value, replace_delays=()):
    """Write a temporary file, then atomically replace `path`.

    `replace_delays` only retries that replace on the Windows busy codes above; other errors and the
    temporary-file write raise at once. Plan and approval files keep the default single attempt."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for delay in replace_delays:
        try:
            os.replace(temporary, path)
            return
        except OSError as exc:
            if getattr(exc, "winerror", None) not in REPLACE_BUSY_WINERRORS:
                raise
        time.sleep(delay)
    os.replace(temporary, path)


SECRET_KEY = re.compile(r"(token|password|authorization|secret|api.?key|cookie|^command_?line$)", re.I)
SECRET_TEXT = re.compile(
    r'(?i)(bearer\s+)[A-Za-z0-9._~+/=-]+|'
    r'(["\']?(?:evalToken|access_token|api_key|password|authorization|secret|command_?line)["\']?\s*[:=]\s*)'
    r'("(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'|[^\s,}]+)'
)


def redact(value):
    if isinstance(value, dict):
        return {k: "[REDACTED]" if SECRET_KEY.search(k) else redact(v) for k, v in value.items()}
    if isinstance(value, list):
        return [redact(item) for item in value]
    if isinstance(value, str):
        if value.lstrip().startswith(("{", "[")):
            try:
                parsed = json.loads(value)
            except ValueError:
                try:
                    records = [json.loads(line) for line in value.splitlines() if line.strip()]
                except ValueError:
                    pass
                else:
                    return "\n".join(json.dumps(redact(record), ensure_ascii=False) for record in records)
            else:
                return json.dumps(redact(parsed), ensure_ascii=False)
        return SECRET_TEXT.sub(lambda m: (m.group(1) or m.group(2)) + "[REDACTED]", value)
    return value


def within(path, root):
    path, root = Path(path).resolve(), Path(root).resolve()
    if not path.is_relative_to(root):
        raise WorkflowError(f"Path escapes allowed root: {path}")
    return path


class Context:
    def __init__(self, project=None):
        self.project = Path(project).resolve() if project else (Path(__file__).resolve().parents[3] / "GameUnity").resolve()
        for folder in ("Assets", "Packages", "ProjectSettings"):
            if not (self.project / folder).is_dir():
                blocked(f"Not a Unity project: missing {self.project / folder}")
        self.repo = self.project.parent
        root_name = Path(__file__).resolve().parents[2].name
        self.scripts = self.repo / root_name / "scripts"
        self.runs = self.repo / ".agents" / "runs"
        self.solution = self.project / "GameUnity.sln"


class Run:
    def __init__(self, context, command):
        self.context = context
        self.path = context.runs / (datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ") + "-" + uuid.uuid4().hex[:8])
        self.path.mkdir(parents=True)
        self.data = {
            "schemaVersion": 1, "runId": self.path.name, "project": str(context.project),
            "command": command, "startedAt": utcnow(), "finishedAt": None,
            "status": "blocked", "steps": [], "commands": [],
        }
        self.save()

    def save(self):
        write_json(self.path / "report.json", redact(self.data), REPORT_REPLACE_DELAYS)

    def step(self, name, function, required=True):
        entry = {"name": name, "required": required, "status": "blocked", "startedAt": utcnow()}
        self.data["steps"].append(entry)
        self.save()
        try:
            result = function()
            entry.update(status="passed", result=redact(result))
        except WorkflowError as exc:
            entry.update(status=exc.status, message=str(exc))
            if exc.result is not None:
                entry["result"] = redact(exc.result)
        except Exception as exc:
            entry.update(status="failed", message=f"{type(exc).__name__}: {exc}")
        entry["finishedAt"] = utcnow()
        self.save()
        return entry

    def skip(self, name, reason, required=False):
        self.data["steps"].append({"name": name, "required": required, "status": "skipped", "message": reason})
        self.save()

    def execute(self, args, cwd=None, timeout=60, env=None, mutating=False):
        args = [str(arg) for arg in args]
        cwd = Path(cwd or self.context.project)
        record = {"args": args, "cwd": str(cwd), "startedAt": utcnow(), "mutating": mutating}
        self.data["commands"].append(record)
        self.save()
        try:
            child_env = dict(os.environ if env is None else env)
            child_env["PYTHONUTF8"] = "1"
            # 子进程不读父进程输入：pause 等交互提示立即结束，而不是卡到超时。
            completed = subprocess.run(
                args, cwd=cwd, env=child_env, stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout,
                shell=False,
            )
            completed.stdout = decode_output(completed.stdout)
            completed.stderr = decode_output(completed.stderr)
            record.update(exitCode=completed.returncode, stdout=redact(completed.stdout), stderr=redact(completed.stderr))
        except FileNotFoundError as exc:
            record.update(error="executable_not_found")
            blocked(f"Executable not found: {args[0]}")
        except subprocess.TimeoutExpired as exc:
            record.update(error="timeout", stdout=redact(decode_output(exc.stdout or b"")),
                          stderr=redact(decode_output(exc.stderr or b"")))
            suffix = " Mutation outcome is unknown; inspect state, do not replay." if mutating else ""
            blocked(f"Command timed out after {timeout}s.{suffix}")
        finally:
            record["finishedAt"] = utcnow()
            self.save()
        return completed

    def finish(self):
        self.data["finishedAt"] = utcnow()
        self.data["status"] = aggregate(self.data["steps"])
        self.save()
        render_report(self.path, self.data)
        return {"passed": 0, "failed": 1, "blocked": 2}[self.data["status"]]


def workspace_state(run):
    """HEAD and whether the worktree is clean; .agents/runs is ignored, so reports do not dirty it."""
    try:
        head = run.execute(["git", "rev-parse", "HEAD"], cwd=run.context.repo)
        status = run.execute(["git", "status", "--porcelain"], cwd=run.context.repo)
    except WorkflowError:
        return {"commit": None, "clean": False}
    if head.returncode or status.returncode:
        return {"commit": None, "clean": False}
    return {"commit": head.stdout.strip(), "clean": not status.stdout.strip()}


def previous_reports(run, worktrees=()):
    """Readable report.json contents of the other runs in this checkout (or in all the given worktrees), newest first."""
    folders = [Path(worktree) / ".agents" / "runs" for worktree in worktrees] or [run.context.runs]
    paths = [path for folder in folders for path in folder.glob("*/report.json")]
    for path in sorted(paths, key=lambda path: path.parent.name, reverse=True):
        if path.parent == run.path:
            continue
        try:
            data = read_json(path)
        except WorkflowError:
            continue
        if isinstance(data, dict):
            yield data


def list_worktrees(run):
    """Every worktree of this repository, the main checkout first."""
    completed = run.execute(["git", "worktree", "list", "--porcelain"], cwd=run.context.repo)
    worktrees = [line[len("worktree "):] for line in completed.stdout.splitlines() if line.startswith("worktree ")]
    if completed.returncode or not worktrees:
        blocked(f"git worktree list 失败（退出码 {completed.returncode}），无法确定主 checkout：{completed.stderr.strip()[:300]}")
    return [Path(worktree) for worktree in worktrees]


def same_content(run, old, new, *pathspecs):
    """Whether the files each pathspec list selects are identical in both commits; False when git cannot compare
    (e.g. the commit is gone or damaged).

    --quiet instead of a file list: up to a hundred candidates would put megabytes of names into report.json. Without
    rename detection a move out of the selected paths still counts as a deletion there."""
    if not isinstance(old, str) or not re.fullmatch(r"[0-9a-f]{40,64}", old):
        return False
    try:
        return all(run.execute(["git", "diff", "--quiet", "--no-renames", old, new, "--", *paths],
                               cwd=run.context.repo).returncode == 0 for paths in pathspecs)
    except WorkflowError:
        return False


def everything_except(paths):
    """Pathspec list for the whole repository without `paths` (case-insensitive)."""
    return [".", *(f":(exclude,icase){path}" for path in paths)]


def reference(run_id, commit, worktree):
    """Step result that cites an earlier passed run, in this or another worktree, instead of running again."""
    return {"reference": f"引用 {run_id}（{commit}）", "runId": run_id, "commit": commit, "worktree": str(worktree)}


def aggregate(steps):
    if any(step["status"] == "failed" for step in steps):
        return "failed"
    required = [step for step in steps if step.get("required", True)]
    if not required or any(step["status"] != "passed" for step in required):
        return "blocked"
    return "passed"


def decode_output(value):
    if isinstance(value, str):
        return value
    try:
        return value.decode("utf-8-sig")
    except UnicodeDecodeError:
        return value.decode(locale.getencoding(), errors="replace")


def render_report(path, data=None):
    path = Path(path)
    data = redact(data if data is not None else read_json(path / "report.json"))
    # An interrupted run stays blocked even if its completed steps passed.
    status = aggregate(data["steps"]) if data.get("finishedAt") else "blocked"
    lines = [f"# Workflow {data['runId']}", "", f"- Status: {status}",
             f"- Project: `{data['project']}`", f"- Command: `{data['command']}`", ""]
    if data.get("result"):
        lines[-1:-1] = [f"- Result: `{json.dumps(data['result'], ensure_ascii=False)}`"]
    if data.get("next"):
        lines[-1:-1] = [f"- Next: {data['next']}"]
    for step in data["steps"]:
        lines.append(f"## {step['name']}: {step['status']}")
        lines.append(step.get("message", json.dumps(step.get("result", ""), ensure_ascii=False)))
        lines.append("")
    lines.extend(["## Evidence", "", "See report.json for redacted commands, output, timestamps, and exit codes.", ""])
    (path / "report.md").write_text("\n".join(lines), encoding="utf-8")
    return status


ANSI_ESCAPE = re.compile(r"\x1b\[[0-9;?]*[ -/]*[@-~]")


def output_tail(completed, limit=20):
    """Last lines of a failed command, so the first result already says why it failed.

    Colour escapes are dropped: pwsh colours errors raised before a script can switch to plain text (e.g. parameter
    binding), and they would otherwise end up in report messages."""
    lines = ANSI_ESCAPE.sub("", f"{completed.stdout}\n{completed.stderr}").strip().splitlines()
    omitted = len(lines) - limit
    marker = [f"[{omitted} earlier lines omitted; full output is in report.json]"] if omitted > 0 else []
    return "\n".join(marker + lines[-limit:])


def require_success(completed, description):
    if completed.returncode:
        raise WorkflowError(f"{description} exited with {completed.returncode}. Output tail:\n{output_tail(completed)}")
    return completed.stdout


LOCK_NAME = "editor.lock"
ERROR_INVALID_PARAMETER = 87  # OpenProcess 对不存在的 pid 报这个；拒绝访问等其他错误说明进程在
STILL_ACTIVE = 259
FILETIME_EPOCH_SECONDS = 11644473600  # FILETIME 从 1601 年起算


def process_started(pid):
    """Start time (UTC timestamp) of a running process, 0.0 when it runs but cannot be inspected, None when there is
    no such process."""
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.restype = ctypes.c_void_p
    handle = kernel.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
    if not handle:
        return None if ctypes.get_last_error() == ERROR_INVALID_PARAMETER else 0.0
    handle = ctypes.c_void_p(handle)
    try:
        code = ctypes.c_ulong()
        if kernel.GetExitCodeProcess(handle, ctypes.byref(code)) and code.value != STILL_ACTIVE:
            return None
        times = [ctypes.c_ulonglong() for _ in range(4)]
        if not kernel.GetProcessTimes(handle, *map(ctypes.byref, times)):
            return 0.0
        return times[0].value / 1e7 - FILETIME_EPOCH_SECONDS
    finally:
        kernel.CloseHandle(handle)


def lock_owner(path):
    """{pid, createdAt} from a lock file; None when it is gone or unreadable (e.g. killed before writing it)."""
    try:
        owner = json.loads(Path(path).read_text(encoding="utf-8"))
        datetime.fromisoformat(owner["createdAt"])
        return owner if type(owner["pid"]) is int else None
    except (OSError, ValueError, TypeError, KeyError):
        return None


def owner_running(owner):
    """False when the owner's process is gone or its PID now belongs to a process started after the lock was made."""
    started = process_started(owner["pid"])
    return started is not None and started <= datetime.fromisoformat(owner["createdAt"]).timestamp()


def recover_lock(path):
    """Remove the lock left by a process that no longer runs and return its owner; None when it must stay."""
    owner = lock_owner(path)
    if owner is None or owner_running(owner):
        return None
    # 先改名再核对内容：另一个进程可能刚接管并写了新锁，拿错了就放回去。
    taken = path.with_name(f"{path.name}.{uuid.uuid4().hex}")
    try:
        os.rename(path, taken)
    except OSError:
        return None
    if lock_owner(taken) != owner:
        os.rename(taken, path)
        return None
    taken.unlink()
    return owner


@contextlib.contextmanager
def project_lock(run):
    context = run.context
    context.runs.mkdir(parents=True, exist_ok=True)
    path = context.runs / LOCK_NAME
    acquire = lambda: os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    recovered = None
    try:
        try:
            fd = acquire()
        except FileExistsError:
            recovered = recover_lock(path)
            if recovered is None:
                raise
            fd = acquire()
    except FileExistsError:
        owner = path.read_text(encoding="utf-8", errors="replace").strip() if path.exists() else "刚被释放"
        blocked(f"Project operation already locked: {path}（持锁 {owner}）。持锁进程还在运行就等它结束；"
                "锁内容为空或损坏时无法自动回收，用 workflow.py host 确认没有门槛或导表在跑再删除此锁。")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as stream:
            stream.write(canonical({"pid": os.getpid(), "createdAt": utcnow(), "project": str(context.project)}))
        if recovered:
            run.step("stale-lock", lambda: {"recovered": "回收残留锁：持锁进程已不存在", **recovered}, required=False)
        yield
    finally:
        path.unlink(missing_ok=True)
