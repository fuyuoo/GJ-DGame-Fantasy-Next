#!/usr/bin/env python3
"""Publish a spec and its tickets as GitHub issues in one run.

    python -X utf8 .agents/skills/feature-design/scripts/publish_issues.py --spec <spec.md> --tickets <tickets.md> [--dry-run]

Drafts: the spec's first line is `# <title>`; tickets are sections headed `# T<n> <title>`, a trailing `---` line is
dropped. Placeholders `#SPEC`, `SPECNUM` and `#T<n>` are filled with issue numbers; a leading backslash (`\\#SPEC`,
`\\SPECNUM`, `\\#T<n>`) keeps the literal text and only drops the backslash. `#T<n>` under `## Blocked by` become
`gh issue create --blocked-by`. Every issue gets `ready-for-agent`. Numbers go to `published.json` next to the spec
draft after each creation, so a rerun skips what already exists. All checks run before the first write.
Exit codes: 0 done, 1 invalid drafts or a failed `gh` call.
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import re
import subprocess
import sys

REPO = "fuyuoo/GJ-DGame-Fantasy-Next"
LABEL = "ready-for-agent"
# 反斜杠转义优先；#SPEC 后紧跟字母数字时不算（让 #SPECNUM 落到 SPECNUM）。
TOKEN = re.compile(r"\\(#SPEC(?![A-Za-z0-9_])|SPECNUM|#T\d+)|#SPEC(?![A-Za-z0-9_])|SPECNUM|#T(\d+)")
TICKET = re.compile(r"^# T(\d+)\s+(\S.*)$")
FENCE = re.compile(r"^\s*(```|~~~)")
ISSUE_URL = re.compile(r"/issues/(\d+)\s*$")


class PublishError(Exception):
    pass


def run_gh(args, stdin=None):
    result = subprocess.run(["gh", *args], input=stdin, capture_output=True, text=True, encoding="utf-8")
    return result.returncode, result.stdout, result.stderr


def tokens(text):
    """Placeholders that will be filled, as ('SPEC' | 'SPECNUM' | 'T<n>') in order; escaped ones are skipped."""
    found = []
    for match in TOKEN.finditer(text):
        if match.group(1):
            continue
        token = match.group(0)
        found.append("SPEC" if token == "#SPEC" else token if token == "SPECNUM" else f"T{match.group(2)}")
    return found


def escapes(text):
    return sum(1 for match in TOKEN.finditer(text) if match.group(1))


def resolve(text, spec, numbers):
    """Fill the placeholders whose numbers are known; unknown ones stay for the final pass."""
    def fill(match):
        if match.group(1):
            return match.group(1)
        token = match.group(0)
        if token == "#SPEC":
            return f"#{spec}" if spec else token
        if token == "SPECNUM":
            return str(spec) if spec else token
        number = numbers.get(f"T{match.group(2)}")
        return f"#{number}" if number else token
    return TOKEN.sub(fill, text)


def blockers(body):
    lines, inside = [], False
    for line in body.split("\n"):
        if re.match(r"^#{1,2} ", line):
            inside = line.strip() == "## Blocked by"
        elif inside:
            lines.append(line)
    return sorted({key for key in tokens("\n".join(lines)) if key.startswith("T")}, key=lambda key: int(key[1:]))


def parse_spec(path):
    lines = path.read_text(encoding="utf-8-sig").split("\n")
    if not lines[0].startswith("# ") or not lines[0][2:].strip():
        raise PublishError(f"spec 首行须为 `# <标题>`：{path}")
    return lines[0][2:].strip(), "\n".join(lines[1:]).strip() + "\n"


def parse_tickets(path):
    sections, current, fenced = [], None, False
    for number, line in enumerate(path.read_text(encoding="utf-8-sig").split("\n"), 1):
        if FENCE.match(line):
            fenced = not fenced
        heading = None if fenced else TICKET.match(line)
        if heading:
            current = [f"T{heading.group(1)}", heading.group(2).strip(), []]
            sections.append(current)
        elif current:
            current[2].append(line)
        elif line.strip():
            raise PublishError(f"tickets 第 {number} 行在第一个 `# T<n> <标题>` 之前：{line.strip()}")
    if not sections:
        raise PublishError(f"tickets 里没有 `# T<n> <标题>` 小节：{path}")
    tickets = {}
    for key, title, lines in sections:
        while lines and (not lines[-1].strip() or lines[-1].strip() == "---"):
            lines.pop()
        if key in tickets:
            raise PublishError(f"{key} 重复定义")
        tickets[key] = (title, "\n".join(lines).strip() + "\n")
    return dict(sorted(tickets.items(), key=lambda item: int(item[0][1:])))


def validate(spec_body, tickets, state):
    errors = []
    texts = [("spec", spec_body)] + [(key, body) for key, (_, body) in tickets.items()]
    for owner, text in texts:
        for ref in sorted({key for key in tokens(text) if key.startswith("T") and key not in tickets}):
            errors.append(f"{owner} 引用了未定义的 #{ref}")
    for key, (_, body) in tickets.items():
        if not re.search(r"Part of #SPEC(?![A-Za-z0-9_])", body):
            errors.append(f"{key} 缺 `Part of #SPEC`")
        for blocker in blockers(body):
            if int(blocker[1:]) >= int(key[1:]):
                errors.append(f"{key} 被编号不小于自己的 #{blocker} 阻塞")
    unknown = sorted(set(state["tickets"]) - set(tickets))
    if unknown:
        errors.append(f"published.json 里有草稿未定义的票：{', '.join(unknown)}")
    if errors:
        raise PublishError("发布前校验未通过，未建任何 issue：\n  " + "\n  ".join(errors))


def print_plan(title, spec_body, tickets, state):
    published = state["tickets"]
    spec = f"#{state['spec']}" if state["spec"] else "待建"
    print(f"spec（{spec}）：{title}")
    for key, (name, body) in tickets.items():
        number = f"#{published[key]}" if key in published else "待建"
        blocked_by = " ".join(blockers(body)) or "—"
        print(f"  {key}（{number}）{name}  ← {blocked_by}")
    counts = {"#SPEC": 0, "SPECNUM": 0, "#T<n>": 0}
    literal = 0
    for text in [spec_body, *(body for _, body in tickets.values())]:
        for key in tokens(text):
            counts["#T<n>" if key.startswith("T") else "#SPEC" if key == "SPEC" else "SPECNUM"] += 1
        literal += escapes(text)
    print("占位：" + "，".join(f"{name} {count}" for name, count in counts.items()) + f"；转义字面 {literal}（不回填）")


def gh_call(gh, args, stdin=None):
    code, out, err = gh([*args, "-R", REPO], stdin)
    if code:
        raise PublishError(f"gh {' '.join(args[:2])} 失败（退出码 {code}）：{(err or out).strip()}")
    return out


def create(gh, title, body, blocked_by=()):
    args = ["issue", "create", "--title", title, "--body-file", "-", "--label", LABEL]
    if blocked_by:
        args += ["--blocked-by", ",".join(str(number) for number in blocked_by)]
    out = gh_call(gh, args, body)
    match = ISSUE_URL.search(out.strip())
    if not match:
        raise PublishError(f"无法从 gh 输出解析 issue 号：{out.strip()}")
    return int(match.group(1))


def publish(spec_path, tickets_path, dry_run=False, gh=run_gh):
    title, spec_body = parse_spec(spec_path)
    tickets = parse_tickets(tickets_path)
    state_path = spec_path.parent / "published.json"
    state = (json.loads(state_path.read_text(encoding="utf-8")) if state_path.is_file()
             else {"spec": None, "tickets": {}})
    validate(spec_body, tickets, state)
    if any(blockers(body) for _, body in tickets.values()) and "--blocked-by" not in gh_call(
            gh, ["issue", "create", "--help"]):
        raise PublishError("当前 gh 的 `issue create` 不支持 --blocked-by（需要 gh ≥ 2.94）")
    print_plan(title, spec_body, tickets, state)
    if dry_run:
        return state

    def save():
        state_path.write_text(json.dumps(state, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    if not state["spec"]:
        state["spec"] = create(gh, title, spec_body)
        save()
        print(f"spec → #{state['spec']}")
    spec, numbers = state["spec"], state["tickets"]
    created_with = {}
    for key, (name, body) in tickets.items():
        # 建票时已知的号：spec 与编号更小的票（按顺序建，重跑时同样成立）。
        known = {other: number for other, number in numbers.items() if int(other[1:]) < int(key[1:])}
        created_with[key] = resolve(body, spec, known)
        if key in numbers:
            continue
        numbers[key] = create(gh, name, created_with[key], [numbers[b] for b in blockers(body)])
        save()
        print(f"{key} → #{numbers[key]}")
    final = resolve(spec_body, spec, numbers)
    if final != spec_body:
        gh_call(gh, ["issue", "edit", str(spec), "--body-file", "-"], final)
    for key, (_, body) in tickets.items():
        final = resolve(body, spec, numbers)
        if final != created_with[key]:
            gh_call(gh, ["issue", "edit", str(numbers[key]), "--body-file", "-"], final)
    print("完成：" + json.dumps(state, ensure_ascii=False))
    return state


def main(argv=None, gh=run_gh):
    parser = argparse.ArgumentParser(description="发布 spec 与 tickets 草稿为 GitHub issue。")
    parser.add_argument("--spec", required=True, type=Path)
    parser.add_argument("--tickets", required=True, type=Path)
    parser.add_argument("--dry-run", action="store_true", help="只校验并打印标题、阻塞图与占位统计")
    args = parser.parse_args(argv)
    try:
        publish(args.spec, args.tickets, args.dry_run, gh)
    except (PublishError, OSError, json.JSONDecodeError) as error:
        print(error, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
