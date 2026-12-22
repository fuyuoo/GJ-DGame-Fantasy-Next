#!/usr/bin/env python3
"""Publish a spec and its tickets as GitHub issues in one run.

    python -X utf8 .agents/skills/feature-design/scripts/publish_issues.py --spec <spec.md> --tickets <tickets.md> [--dry-run]

Drafts: the spec's first line is `# <title>`; tickets are sections headed `# T<n> <title>`, a trailing `---` line is
dropped. Placeholders `#SPEC`, `SPECNUM` and `#T<n>` are filled with issue numbers; a leading backslash (`\\#SPEC`,
`\\SPECNUM`, `\\#T<n>`) keeps the literal text and only drops the backslash. `#T<n>` under `## Blocked by` become
`gh issue create --blocked-by`. Every issue gets `ready-for-agent`. Numbers go to `published.json` next to the spec
draft after each creation, so a rerun skips what already exists. All checks run before the first write.
Test filters written in the drafts (`-TestFilter "A|B"` and GameClientTests `--filter X`) must match an existing test
name or a new one the drafts name in backquotes.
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
CHECKOUT = Path(__file__).resolve().parents[4]
FILTER = re.compile(r"""(?P<option>-TestFilter|--filter)\s+(?:"(?P<double>[^"]*)"|'(?P<single>[^']*)'|(?P<bare>[A-Za-z][\w.]*))""")
UNITY_TEST = re.compile(r"^\s*\[(?P<attributes>(?:Unity)?Test\b.*)\]\s*\n\s*public [\w.<>]+ (?P<name>\w+)\s*\(", re.M)
UNITY_CLASS = re.compile(r"^(?:\w+ )*class (\w+)", re.M)  # 顶格的类；这个程序集没有命名空间
CLIENT_TEST = re.compile(r"\(nameof\((\w+)\),")
NEW_NAME = re.compile(r"`(?:\w+\.)?([A-Z]\w+)`")
NOT_A_TEST = re.compile(r"(?:Cases|Tests|Config|Mgr|UI|Component)$")


class PublishError(Exception):
    pass


def run_gh(args, stdin=None):
    result = subprocess.run(["gh", *args], input=stdin, capture_output=True, text=True, encoding="utf-8")
    return result.returncode, result.stdout, result.stderr


def kind(match):
    """'#SPEC', 'SPECNUM' or 'T<n>' for a placeholder match; None when it is escaped."""
    if match.group(1):
        return None
    return f"T{match.group(2)}" if match.group(2) else match.group(0)


def tokens(text):
    """Placeholders that will be filled, as their kinds in order; escaped ones are skipped."""
    return [key for key in map(kind, TOKEN.finditer(text)) if key]


def escapes(text):
    return sum(1 for match in TOKEN.finditer(text) if match.group(1))


def resolve(text, spec, numbers):
    """Fill the placeholders whose numbers are known; unknown ones stay for the final pass."""
    def fill(match):
        key = kind(match)
        if key is None:
            return match.group(1)
        number = numbers.get(key) if key.startswith("T") else spec
        if not number:
            return match.group(0)
        return str(number) if key == "SPECNUM" else f"#{number}"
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
            current = []
            sections.append((f"T{heading.group(1)}", heading.group(2).strip(), current))
        elif current is not None:
            current.append(line)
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


def filter_fragments(text):
    """(`-TestFilter` or `--filter`, fragment) for the two runners checked here; placeholders and other tools are skipped."""
    for line in text.split("\n"):
        for match in FILTER.finditer(line):
            value = (match["double"] or match["single"] or match["bare"] or "").replace("\\|", "|")
            if match["option"] == "--filter":
                before = line[:match.start()]
                command = before.rsplit("`", 1)[-1]
                # 反引号里只写了 `--filter X` 时，归同一行上最近提到的那条命令。
                if "GameClientTests" not in (command if command.strip() else before[max(before.rfind("test run"), 0):]):
                    continue
            for fragment in value.split("|") if match["option"] == "-TestFilter" else [value]:
                if re.fullmatch(r"[\w.]+", fragment.strip(), re.A):
                    yield match["option"], fragment.strip()


def new_test_names(text):
    """Backquoted names of four or more words, except under a line about EditMode, which neither runner covers."""
    names, editmode = set(), None
    for line in text.split("\n"):
        indent = len(line) - len(line.lstrip())
        if editmode is not None and line.strip() and indent <= editmode:
            editmode = None
        if "EditMode" in line and "PlayMode" not in line:
            editmode = indent
        if editmode is None:
            names.update(name for name in NEW_NAME.findall(line)
                         if len(re.findall(r"[A-Z][a-z0-9]*", name)) >= 4 and not NOT_A_TEST.search(name))
    return names


def existing_test_names():
    """Names each runner matches against: `Class.Method` in PlayMode without [Explicit], bare case names in GameClientTests."""
    playmode, client = set(), set()
    for path in (CHECKOUT / "GameUnity/Assets/Tests/PlayMode").rglob("*.cs"):
        text = path.read_text(encoding="utf-8-sig")
        for match in UNITY_TEST.finditer(text):
            owners = UNITY_CLASS.findall(text, 0, match.start())
            if owners and "Explicit" not in match["attributes"]:
                playmode.add(f"{owners[-1]}.{match['name']}")
    for path in (CHECKOUT / "GameClientTests").glob("*.cs"):
        client.update(CLIENT_TEST.findall(path.read_text(encoding="utf-8-sig")))
    return {"-TestFilter": playmode, "--filter": client}


def filter_errors(texts):
    """Fragments no runner would match: Run-UnityOnline.ps1 ignores case, GameClientTests does not."""
    used = [(owner, option, fragment) for owner, text in texts for option, fragment in filter_fragments(text)]
    if not used:
        return []
    fresh = set().union(*(new_test_names(text) for _, text in texts))
    known = {option: names | fresh for option, names in existing_test_names().items()}
    known["-TestFilter"] = {name.lower() for name in known["-TestFilter"]}
    return [f"{owner}的过滤片段 `{fragment}`（{option}）匹配不到现有用例，也不是草稿里点名的新用例名的一部分"
            "（新用例名用反引号写全；故意零匹配的写成 <占位>）"
            for owner, option, fragment in dict.fromkeys(used)
            if not any((fragment.lower() if option == "-TestFilter" else fragment) in name for name in known[option])]


def validate(spec_path, tickets_path, spec_body, tickets, state):
    errors = filter_errors([(f"{spec_path.name}（spec）", spec_body)]
                           + [(f"{tickets_path.name}（{key}）", body) for key, (_, body) in tickets.items()])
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
    texts = [spec_body, *(body for _, body in tickets.values())]
    keys = [key for text in texts for key in tokens(text)]
    counts = {"#SPEC": keys.count("#SPEC"), "SPECNUM": keys.count("SPECNUM"),
              "#T<n>": sum(key.startswith("T") for key in keys)}
    literal = sum(escapes(text) for text in texts)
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
    validate(spec_path, tickets_path, spec_body, tickets, state)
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
