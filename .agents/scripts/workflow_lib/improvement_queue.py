"""workflow.py queue: the improvement queue issue. add: append one row, or add a source to an existing row;
done: tick rows and note where they went; age: count one more idle round for the rows left open.

The row format is defined in the issue body. The body is read again right before writing; if it changed meanwhile,
nothing is written. It is read back after writing; a change someone else overwrote is redone from the latest body,
at most ATTEMPTS writes. No report directory, no lock.
Exit codes: 0 done, 1 `gh` failed or the change did not stay, 2 nothing written (suspected duplicate, bad arguments or a changed body).
"""

from __future__ import annotations

from collections import Counter
import datetime
import re
import subprocess
import sys

from .core import WorkflowError, blocked

REPO = "fuyuoo/GJ-DGame-Fantasy-Next"
ISSUE = "466"
LIST_HEADING = "## 清单"
OPEN = "- [ ] "
CLOSED = "- [x] "
SEPARATOR = " · "
IDLE, EXPIRES = "轮空 ", 3
ATTEMPTS = 3
# 疑似重复的口径，按 2026-12 的真实清单校准：同一问题的几行都能命中，误报只有个位数。
SHARED_WORDS, WORD_RATIO, UNIQUE_WORD, PHRASE_RATIO, MIN_PHRASES = 3, 0.5, 24, 0.4, 6


def run_gh(args, stdin=None):
    result = subprocess.run(["gh", *args], input=stdin, capture_output=True, text=True, encoding="utf-8")
    return result.returncode, result.stdout, result.stderr


def gh(args, stdin=None):
    code, out, err = run_gh([*args, "-R", REPO], stdin)
    if code:
        raise WorkflowError(f"gh {' '.join(args[:3])} 失败（退出码 {code}）：{(err or out).strip()}")
    return out


def read_body():
    return gh(["issue", "view", ISSUE, "--json", "body", "-q", ".body"]).replace("\r\n", "\n").rstrip("\n")


def words(text):
    """Identifiers: commands, files, test names."""
    return {word.lower() for word in re.findall(r"[A-Za-z][\w-]{2,}", text, re.A)}


def phrases(text):
    """Pairs of neighbouring Chinese characters."""
    return {run[index:index + 2] for run in re.findall(r"[\u4e00-\u9fff]+", text) for index in range(len(run) - 1)}


def similar(left, right):
    left_words, right_words = words(left), words(right)
    shared = left_words & right_words
    if any(len(word) >= UNIQUE_WORD for word in shared):
        return True
    if len(shared) >= SHARED_WORDS and len(shared) >= WORD_RATIO * min(len(left_words), len(right_words)):
        return True
    left_phrases, right_phrases = phrases(left), phrases(right)
    shorter = min(len(left_phrases), len(right_phrases))
    return shorter >= MIN_PHRASES and len(left_phrases & right_phrases) >= PHRASE_RATIO * shorter


def description(row):
    """`来源 · 日期 · 描述 · 轮空 N` → 描述."""
    return row.split(SEPARATOR, 2)[-1].rsplit(SEPARATOR, 1)[0]


def listed(rows):
    return "\n".join(f"  第 {number} 行：{row}" for number, row in rows.items())


def pick(rows, key, option="--same"):
    found = {number: row for number, row in rows.items() if (number == int(key) if key.isdigit() else key in row)}
    if len(found) != 1:
        blocked(f"{option} {key} 须恰好对应一行未勾的清单项，实际 {len(found)} 行" + (f"：\n{listed(found)}" if found else ""))
    return next(iter(found))


def open_rows(body):
    """(lines, start and end of the list, {line number: open row})."""
    lines = body.split("\n")
    if LIST_HEADING not in lines:
        blocked(f"#{ISSUE} 正文里没有「{LIST_HEADING}」小节")
    start = lines.index(LIST_HEADING) + 1
    end = next((index for index in range(start, len(lines)) if lines[index].startswith("## ")), len(lines))
    return lines, start, end, {index + 1: lines[index] for index in range(start, end) if lines[index].startswith(OPEN)}


def done_body(body, keys, note):
    lines, _, _, rows = open_rows(body)
    numbers = [pick(rows, key, "--row") for key in keys]
    for number in numbers:
        lines[number - 1] = f"{CLOSED}{rows[number][len(OPEN):]}{SEPARATOR}{note}"
    return "\n".join(lines) + "\n", "\n".join(f"勾选第 {number} 行：{lines[number - 1]}" for number in dict.fromkeys(numbers))


def aged_body(body, keep):
    lines, _, _, rows = open_rows(body)
    kept = {pick(rows, key, "--keep") for key in keep}
    counts = {}
    for number, row in rows.items():
        head, mark, idle = row.rpartition(IDLE)
        if not mark or not idle.isdigit():
            blocked(f"第 {number} 行不是以「轮空 <N>」结尾，没有写入：{row}")
        counts[number] = (head, int(idle) + 1)
    expired = []
    for number, (head, idle) in counts.items():
        if number in kept:
            continue
        lines[number - 1] = f"{head}{IDLE}{idle}"
        if idle >= EXPIRES:
            lines[number - 1] = f"{CLOSED}~~{lines[number - 1][len(OPEN):]}~~{SEPARATOR}过期"
            expired.append(number)
    message = f"轮空加 1：{len(counts) - len(kept) - len(expired)} 行；到 {EXPIRES} 次过期：{len(expired)} 行；不计：{len(kept)} 行"
    return "\n".join(lines) + "\n", "\n".join([message, *(f"  第 {number} 行：{lines[number - 1]}" for number in expired)])


def updated_body(body, source, text, same, new):
    """(new body or None when nothing changes, message)."""
    lines, start, end, rows = open_rows(body)
    if same is not None:
        number = pick(rows, same)
        sources, rest = rows[number][len(OPEN):].split(SEPARATOR, 1)
        if source in sources.split("、"):
            return None, f"已有来源 {source}：{rows[number]}"
        lines[number - 1] = f"{OPEN}{sources}、{source}{SEPARATOR}{rest}"
        message, added = f"补来源：{lines[number - 1]}", []
    else:
        candidates = {number: row for number, row in rows.items() if similar(description(row), text)}
        if candidates and not new:
            blocked(f"疑似已在清单里，没有写入：\n{listed(candidates)}\n"
                    "同一问题加 --same <行号或关键词> 只补来源，不同问题加 --new 新增")
        row = f"{OPEN}{source}{SEPARATOR}{datetime.date.today().isoformat()}{SEPARATOR}{text}{SEPARATOR}轮空 0"
        message, added = f"新增：{row}", [row]
    items = [line for line in lines[start:end] if line.strip()] + added
    tail = ["", *lines[end:]] if end < len(lines) else []
    return "\n".join([*lines[:start], "", *items, *tail]) + "\n", message


def add(source, text, same=None, new=False, dry_run=False):
    text = " ".join((text or "").split())
    if same is None and not text:
        print("新增一行需要 --text", file=sys.stderr)
        return 2
    return write(lambda body: updated_body(body, source.strip(), text, same, new), dry_run)


def done(keys, note, dry_run=False):
    return write(lambda body: done_body(body, keys, " ".join(note.split())), dry_run)


def age(keep, dry_run=False):
    return write(lambda body: aged_body(body, keep), dry_run)


def kept(before, changed):
    """Read back after writing: True when every line we changed is there, False when none is (someone overwrote the
    body with an older copy). Only some of them is an error: redoing `age` would count a round twice."""
    try:
        current = Counter(read_body().split("\n"))
    except WorkflowError as exc:
        raise WorkflowError(f"已写入，但回读失败；先看 #{ISSUE} 正文再决定是否重发：{exc}") from exc
    wanted = Counter(changed.split("\n"))
    ours = [line for line in wanted - Counter(before.split("\n")) if line]
    present = [line for line in ours if current[line] >= wanted[line]]
    if present and len(present) < len(ours):
        raise WorkflowError(f"#{ISSUE} 正文只留下了本次改动的一部分（{len(present)}/{len(ours)} 行），"
                            "没有重做；核对正文后只补缺的行")
    return len(present) == len(ours)


def write(change, dry_run):
    try:
        for _ in range(ATTEMPTS):
            body = read_body()
            changed, message = change(body)
            if not changed or dry_run:
                break
            if read_body() != body:
                blocked(f"读取之后 #{ISSUE} 正文在此期间被改过，没有写入；再发一次同一命令")
            gh(["issue", "edit", ISSUE, "--body-file", "-"], changed)
            if kept(body, changed):
                break
        else:
            raise WorkflowError(f"写了 {ATTEMPTS} 次都被别人的写入覆盖，#{ISSUE} 正文里没有本次改动；稍后再发一次同一命令")
    except WorkflowError as exc:
        print(exc, file=sys.stderr)
        return 2 if exc.status == "blocked" else 1
    print(message + ("（预览，未写入）" if dry_run else ""))
    return 0
