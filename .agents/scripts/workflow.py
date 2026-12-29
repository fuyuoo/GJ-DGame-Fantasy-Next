#!/usr/bin/env python3
"""DGame workflow: structure checks, validation profiles and approved Luban export."""

from __future__ import annotations

import argparse
from pathlib import Path
import sys

from workflow_lib import (checks, csc, editor_open, editor_quit, editor_wait, fixture_db, gate, host, improvement_queue,
                          luban, playmode, wait, worktree_env)
from workflow_lib.approval import approve
from workflow_lib.core import Context, Run, WorkflowError, project_lock, read_json, redact


LUBAN_NEXT_STEP = ("在 Unity Editor 依次执行 test_status → script_recompile（含资源刷新）→ script_recompile_status，"
                   "再运行 python -X utf8 .agents/scripts/workflow.py editor-wait 等域重载结束，"
                   "最后运行 python -X utf8 .agents/scripts/workflow.py verify --profile code")


def non_negative(text, kind=int):
    value = kind(text)
    if value < 0:
        raise argparse.ArgumentTypeError(f"must be 0 or greater: {text}")
    return value


def gigabytes(text):
    return non_negative(text, float)


def approval_path(text):
    if not text.strip():  # Path("") 是当前目录，读它只会报权限错误
        raise argparse.ArgumentTypeError("审批路径为空；用 approve 输出的“下一步”整行")
    return Path(text)


def name_filter(text):
    if not playmode.fragments(text):
        raise argparse.ArgumentTypeError("没有用例名片段")
    return text


def parser():
    root = argparse.ArgumentParser(description=__doc__)
    root.add_argument("--project", type=Path, help="Unity project root; defaults to GameUnity.")
    commands = root.add_subparsers(dest="command", required=True)
    commands.add_parser("check", help="Validate DGame workflow structure and references, then run the Python tests (minutes).")
    verify = commands.add_parser("verify", help="Run a validation profile.")
    verify.add_argument("--profile", choices=("commit", "docs", "code", "pre-merge", "gate"), required=True,
                        help="commit: structure, red lines and unused Python names only (pre-commit hook); "
                             "gate: the merge gate (pre-merge, Server.sln, Unity compile, EditMode, online PlayMode).")
    approval = commands.add_parser("approve", help="Record reviewed approval for a Luban preview plan.")
    approval.add_argument("--plan", required=True, type=Path)
    approval.add_argument("--by", required=True, help="Entry that triggered the approval, not a login name: "
                               "'feature-build' or '对话' (also for exports the user confirms in repo-maintain), "
                               "optionally ' #<issue>'.")
    approval.add_argument("--reason", required=True, help="Authorization source: user confirmation or 'feature-build #<spec>' "
                               "(no leading /: Git Bash rewrites it into a drive path, which is blocked).")
    luban_parser = commands.add_parser("luban", help="Validate or explicitly authorize the DGame client and server export.")
    sub = luban_parser.add_subparsers(dest="action", required=True)
    target = argparse.ArgumentParser(add_help=False)
    target.add_argument("--target", choices=luban.TARGETS, default="all",
                        help="Export target: all (client then server), client or server.")
    sub.add_parser("validate", parents=[target], help="Validate registered tables without writing production outputs.")
    sub.add_parser("test", parents=[target], help="Run standard and LazyLoad exporters in isolation.")
    preview = sub.add_parser("preview", parents=[target],
                             help="Preview a production export and create an approval-bound plan.")
    preview.add_argument("--mode", choices=("lazyload", "standard"), default="lazyload")
    apply = sub.add_parser("apply", help="Apply an approved production export plan.")
    apply.add_argument("--plan", type=Path, required=True)
    apply.add_argument("--approval", type=approval_path, required=True)
    fixture = commands.add_parser("clean-fixture-db",
                                  help="Preview MergeAuthority fixture MongoDB data directories under .agents/runs.")
    fixture.add_argument("--apply", action="store_true",
                         help="Delete them; each run needs the user's confirmation in chat.")
    fixture.add_argument("--run", action="append", type=fixture_db.run_guid, metavar="GUID",
                         help="Only this run (32 lowercase hex of merge-authority-<guid>); repeatable.")
    fixture.add_argument("--keep-latest", type=non_negative, metavar="N",
                         help="Keep the N candidates with the latest file writes; applied after --run.")
    waiting = commands.add_parser("wait", help="Wait for the `exit=` line of a background command's log "
                                  "(no report directory, no lock).")
    waiting.add_argument("log", type=Path)
    waiting.add_argument("--timeout", type=non_negative, default=wait.LIMIT,
                         help=f"Seconds, at most {wait.LIMIT} (larger values count as {wait.LIMIT}); "
                              f"exit {wait.UNFINISHED} when still unfinished.")
    settling = commands.add_parser("editor-wait", help="After a call that may reload the domain, poll this checkout's "
                                   "read-only `editor status` until the Editor is stable for the rules file's window "
                                   "(no report directory, no lock).")
    settling.add_argument("--timeout", type=non_negative, default=wait.LIMIT,
                          help=f"Seconds, at most {wait.LIMIT}; exit {wait.UNFINISHED} when still unsettled, "
                               "2 for a missing CLI or rules file, another project, no open Editor, a disconnect or "
                               "compile errors holding the Editor up.")
    opening = commands.add_parser("editor-open", help="Start this checkout's Unity Editor detached, or adopt the running "
                                  "one, then wait like editor-wait. Run it in the main session, not in a subagent.")
    opening.add_argument("--timeout", type=non_negative, default=wait.LIMIT,
                         help=f"Seconds, at most {wait.LIMIT}; exit {wait.UNFINISHED}: send the same command again.")
    closing = commands.add_parser("editor-quit", help="Quit this checkout's Unity Editor and wait until its process is "
                                  "gone; refused (exit 2) while an open scene or prefab is unsaved (no report directory, no lock).")
    closing.add_argument("--timeout", type=non_negative, default=wait.LIMIT,
                         help=f"Seconds, at most {wait.LIMIT}; exit {wait.UNFINISHED} when the process is still there.")
    playing = commands.add_parser("playmode", help="Compile, run the matching PlayMode tests in this checkout's Editor and "
                                  "print every result with failure details. No server: online cases are skipped.")
    playing.add_argument("--filter", type=name_filter, required=True, metavar="A|B",
                         help="Test name fragments (case-insensitive); one that matches nothing fails before the run.")
    playing.add_argument("--no-compile", action="store_true", help="Only check the Editor, do not compile first.")
    playing.add_argument("--shots", action="store_true", help=f"Create GameUnity/{playmode.SHOTS} so the tests save screenshots.")
    playing.add_argument("--timeout", type=non_negative, default=wait.LIMIT,
                         help=f"Seconds, default {wait.LIMIT}, at most {playmode.MAX_TIMEOUT}; above {wait.LIMIT} only in "
                              f"the background; exit {wait.UNFINISHED}: send the same command again.")
    compiling = commands.add_parser("csc", help="Compile an assembly without Unity, using its last Editor compile's "
                                    "arguments and references; blocked when Library/Bee has none.")
    compiling.add_argument("assembly", nargs="+", help="Name in the .asmdef, e.g. GameLogic; put changed dependencies "
                           "first (GameProto GameLogic) so the later ones reference them.")
    machine = commands.add_parser("host", help="Free memory, CPU, Unity Editors (PID, project, batchmode) and the "
                                  "worktrees holding a Workflow lock or online fixture (no report directory, no lock).")
    machine.add_argument("--wait", action="store_true", help="First wait until --free and --commit are both met.")
    machine.add_argument("--free", type=gigabytes, default=5, metavar="GB", help="Free memory; default 5.")
    machine.add_argument("--commit", type=gigabytes, default=10, metavar="GB", help="Commit headroom; default 10.")
    machine.add_argument("--timeout", type=non_negative, default=wait.LIMIT,
                         help=f"Seconds, at most {wait.LIMIT}; exit {wait.UNFINISHED} when still not met.")
    env = commands.add_parser("worktree-env", help="List gitignored environment files this worktree lacks "
                              "(the fixed list is worktree_env.ITEMS) and check each .claude/skills entry.")
    env.add_argument("--apply", action="store_true",
                     help="Copy from the main checkout or generate from tracked templates without overwriting; "
                          "replace old skill copies and links to another checkout with links to this checkout.")
    queue = commands.add_parser("queue", help=f"Improvement queue, issue #{improvement_queue.ISSUE} "
                                "(no report directory, no lock).")
    actions = queue.add_subparsers(dest="action", required=True)
    ticking = actions.add_parser("done", help="Tick open rows and append where they went.")
    ticking.add_argument("--row", action="append", required=True, metavar="LINE|KEYWORD",
                         help="An open row, by line number or a keyword only it contains; repeatable.")
    ticking.add_argument("--note", required=True, help="Commit, issue or reason, e.g. '维护收尾 #530：`1a2b3c4d`'.")
    ageing = actions.add_parser("age", help="Maintenance round: add 1 to the idle count of every open row; "
                                f"rows reaching {improvement_queue.EXPIRES} are ticked and struck out.")
    ageing.add_argument("--keep", action="append", default=[], metavar="LINE|KEYWORD",
                        help="Leave this open row's count unchanged; repeatable.")
    adding = actions.add_parser("add", help="Append one row; exit 2 without writing when a similar open row exists.")
    adding.add_argument("--source", required=True, help="Source ticket or PR, e.g. '#497'.")
    adding.add_argument("--text", help="One-sentence description; required unless --same is given.")
    decision = adding.add_mutually_exclusive_group()
    decision.add_argument("--same", metavar="LINE|KEYWORD",
                          help="Same problem: only add the source to this open row (its line number or a keyword).")
    decision.add_argument("--new", action="store_true", help="A different problem despite the listed candidates.")
    for action in (ticking, ageing, adding):
        action.add_argument("--dry-run", action="store_true", help="Print the resulting rows without writing.")
    return root


def dispatch(run, args):
    if args.command == "check":
        run.step("workflow-structure", lambda: checks.structure(run.context))
        run.step("workflow-unit-tests", lambda: checks.unit_tests(run))
    elif args.command == "verify" and args.profile == "gate":
        with project_lock(run):
            gate.verify_gate(run)
    elif args.command == "verify":
        checks.verify(run, args.profile)
    elif args.command == "approve":
        entry = run.step("approval-record", lambda: approve(run, args.plan, args.by, args.reason))
        if entry["status"] == "passed":
            # 正斜杠加引号：Git Bash 与 PowerShell 里都能原样执行。
            run.data["next"] = (f'python .agents/scripts/workflow.py luban apply --plan "{args.plan.resolve().as_posix()}"'
                                f' --approval "{Path(entry["result"]["approval"]).as_posix()}"')
    elif args.command == "playmode":
        playmode.playmode(run, args.filter, not args.no_compile, args.shots, args.timeout)
    elif args.command == "csc":
        csc.compile_assemblies(run, args.assembly)
    elif args.command == "clean-fixture-db":
        run.step("fixture-db-clean" if args.apply else "fixture-db-preview",
                 lambda: fixture_db.clean(run, args.apply, args.run, args.keep_latest))
    elif args.command == "worktree-env":
        run.step("worktree-env", lambda: worktree_env.sync(run, args.apply))
    elif args.command == "luban":
        with project_lock(run):
            if args.action == "validate":
                run.step("luban-validation", lambda: luban.validate(run, target=args.target))
            elif args.action == "test":
                run.step("luban-regression", lambda: luban.isolated_export(run, args.target))
            elif args.action == "preview":
                entry = run.step("luban-preview", lambda: luban.preview(run, args.mode, args.target))
                if entry["status"] == "passed":
                    plan = entry["result"]["plan"]
                    run.data["next"] = (f"python .agents/scripts/workflow.py approve --plan {plan} --by \"<入口> #<issue号>\" --reason <授权来源>"
                                        "（入口取 feature-build 或 对话，repo-maintain 中经用户确认的导表写 对话），"
                                        "再执行它输出的“下一步”（luban apply 整行）")
            else:
                plan = read_json(args.plan)
                export = run.step("luban-export", lambda: luban.apply(run, plan, args.approval))
                if export["status"] == "passed":
                    # 导表不驱动 Editor（只有合并门槛和 playmode 驱动）；导表后的编译与测试由 Agent 完成。
                    run.data["next"] = LUBAN_NEXT_STEP


def main(argv=None):
    args = parser().parse_args(argv)
    if sys.version_info < (3, 11):
        print("Python 3.11 or newer is required.", file=sys.stderr)
        return 2
    if args.command == "wait":
        return wait.wait(args.log, args.timeout)
    if args.command == "queue":
        if args.action == "done":
            return improvement_queue.done(args.row, args.note, args.dry_run)
        if args.action == "age":
            return improvement_queue.age(args.keep, args.dry_run)
        return improvement_queue.add(args.source, args.text, args.same, args.new, args.dry_run)
    try:
        context = Context(args.project)
    except WorkflowError as exc:
        print(str(exc), file=sys.stderr)
        return 2
    if args.command == "editor-wait":
        return editor_wait.editor_wait(context, args.timeout)
    if args.command == "editor-open":
        return editor_open.editor_open(context, args.timeout)
    if args.command == "editor-quit":
        return editor_quit.editor_quit(context, args.timeout)
    if args.command == "host":
        return host.host(context, args.wait, args.free, args.commit, args.timeout)
    run = Run(context, " ".join(argv if argv is not None else sys.argv[1:]))
    # 首行给报告目录：后台运行时据此读 report.json 看当前步骤。
    print(f"报告目录：{run.path}", flush=True)
    try:
        dispatch(run, args)
    except WorkflowError as exc:
        run.data["steps"].append({"name": "dispatch", "status": exc.status, "message": str(exc), "required": True})
    except KeyboardInterrupt:
        run.data["steps"].append({"name": "interrupted", "status": "blocked", "message": "Inspect the in-flight operation before retrying.", "required": True})
    except Exception as exc:
        run.data["steps"].append({"name": "unexpected-error", "status": "failed", "message": f"{type(exc).__name__}: {exc}", "required": True})
    code = run.finish()
    print(f"{run.data['status']}: {run.path / 'report.md'}")
    for step in redact(run.data)["steps"]:
        print(f"  {step['name']}: {step['status']}")
        if step.get("message"):
            print("    " + step["message"])
    if run.data.get("summary"):
        print(run.data["summary"])
    if run.data.get("next"):
        print(f"下一步：{run.data['next']}")
    return wait.UNFINISHED if run.data.get("unfinished") else code


if __name__ == "__main__":
    sys.stdout.reconfigure(errors="backslashreplace")  # 输出尾部可能含控制台编码表示不了的字符
    raise SystemExit(main())
