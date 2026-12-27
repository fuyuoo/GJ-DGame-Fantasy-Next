#!/usr/bin/env python3
"""Claude Code PreToolUse guard: deny Bash commands that write repository files outside `.agents/runs/` or read
the user-level Claude Code settings and credentials files, or start a nested `claude -p` session.

Registered in the project `.claude/settings.json` (`hooks.PreToolUse`, matcher `Bash`). Reads one hook input JSON
on stdin (`tool_name`, `tool_input.command`, `cwd`) and prints at most one decision JSON on stdout.

Rules (spec #156「守卫判定」): R1 redirections, R2 tee, R3 sed/perl in-place edits, R4 inline Python writing files,
R5 Python that would open the interactive interpreter. R4 also follows reassigned names (including `+=` and tuple
assignment), constants joined with `+`, f-strings, `Path` or `os.path.join`, and loops or comprehensions over literal
lists, written in place or stored in a variable first (#702); the inline code is only parsed, never run.
Protected: everything under this checkout and the other git worktrees of the same repository, except each checkout's
own `.agents/runs/`; a worktree nested inside the main checkout (`.claude/worktrees/`) is judged against itself.
R6 (#163): reading `~/.claude/settings*.json` or `~/.claude/.credentials*` with a file command,
an input redirection, a path inside interpreter code, or a recursive search of `~/.claude` or a parent directory;
the home directory comes from the environment. R7 (#376): a command named `claude` with `-p` or `--print` before any
`--`, in any segment of a pipe or `&&` chain; other `claude` uses, arguments after `--` (`claude mcp add s -- node x -p 1`)
and the text `claude -p` inside arguments are allowed.
Anything that cannot be resolved statically is allowed. Two visible cases are allowed on purpose (#697): an outer
variable assigned more than once and used inside a function, and a path a loop body changes after writing to it.
Running a script file under `.agents/runs/` is not inspected; bulk mechanical replacements may be done that way.
Any internal error prints one line to stderr and exits 1, which Claude Code treats as a non-blocking error, so the
command still runs. Rollback: delete the `hooks` key from `.claude/settings.json`.
"""

from __future__ import annotations

from fnmatch import fnmatchcase
import json
import os
import re
import sys
from pathlib import Path

REPO = os.path.normpath(str(Path(__file__).resolve().parents[2]))
HINT = "仓库文件用 Edit（多处相同改动用 replace_all）或整份 Write；Bash 只往 .agents/runs/ 写临时文件（matt-workflow 须知 6）。"
SECRET_HINT = "不读取、不打印用户级配置和任何令牌、密钥（AGENTS.md 授权边界）。"
SESSION_HINT = "“全新会话”类验收记为用户操作，写进给用户的操作清单（matt-workflow 整局验收票）。"
RULE_HINTS = {"R6": SECRET_HINT, "R7": SESSION_HINT}
WINDOWS = os.name == "nt"

WORD_BREAKS = " \t\n;&|()<>"
REDIR = re.compile(r"(\d*)(&>>|&>|>>|>\||>&|>|<<<|<<-|<<|<&|<>|<)(?!\()")
ASSIGN = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*\+?=")
DRIVE = re.compile(r"^/([A-Za-z])(?:/(.*))?$", re.S)
PYTHON = re.compile(r"^(python[0-9.]*|py)$")
PREFIX_WORDS = {"if", "then", "else", "elif", "do", "while", "until", "!", "{", "time", "command", "exec",
                "nohup", "builtin", "env"}
WRITE_OPS = {">", ">>", ">|", "&>", "&>>", ">&"}
PY_INFO = {"--version", "--help", "--help-all", "--help-env", "--help-xoptions"}


def native(path):
    """Git Bash drive form `/c/x` as `c:/x` on Windows; other paths unchanged."""
    drive = DRIVE.match(path) if WINDOWS else None
    return f"{drive.group(1)}:/{drive.group(2) or ''}" if drive else path


def home(var):
    return native(os.environ.get(var) or os.path.expanduser("~"))


# R6: user-level settings and credentials files directly under `~/.claude/`; session logs and memory stay readable.
SECRET_NAMES = ("settings*.json", ".credentials*")
SECRET_SAMPLES = ("settings.json", "settings.local.json", ".credentials.json")
CLAUDE_DIRS = sorted({os.path.normcase(os.path.normpath(os.path.join(home(var), ".claude")))
                      for var in ("HOME", "USERPROFILE") if os.path.isabs(home(var))})
GLOB = re.compile(r"[*?\[]")
HOME_REF = re.compile(r"^(?:~|\$\{?(?:env:)?(HOME|USERPROFILE)\}?|%(HOME|USERPROFILE)%)(?=[\\/]|$)", re.I)
CODE_PATH = re.compile(r"""[^\s'"`(),;|&<>=]*[\\/]\.claude[\\/]+[^\s'"`(),;|&<>=\\/]+""", re.I)
READERS = {"cat", "tac", "type", "head", "tail", "less", "more", "nl", "od", "xxd", "hexdump", "strings", "base64",
           "bat", "sed", "awk", "gawk", "jq", "cut", "sort", "uniq", "diff", "cp", "grep", "egrep", "fgrep", "rgrep",
           "rg", "findstr", "get-content", "gc", "select-string"}
INTERPRETERS = {"pwsh", "powershell", "cmd", "bash", "sh", "node"}  # besides Python: take inline code strings
SEARCH_SHORT_VALUE = {"rg": "efgtTmABCMjEr", "grep": "efmABCdD"}
SEARCH_LONG_VALUE = {"--regexp", "--file", "--max-count", "--after-context", "--before-context", "--context",
                     "--include", "--exclude", "--exclude-dir", "--exclude-from", "--directories", "--devices",
                     "--label", "--binary-files", "--glob", "--iglob", "--type", "--type-not", "--type-add",
                     "--max-columns", "--threads", "--encoding", "--replace", "--max-depth", "--sort", "--sortr",
                     "--pre", "--pre-glob", "--ignore-file", "--max-filesize", "--path-separator"}


class Word:
    def __init__(self):
        self.text = ""
        self.quoted = False
        self.dynamic = False
        self.tilde = False
        self.subs = []


class Redir:
    def __init__(self, op, target):
        self.op = op
        self.target = target
        self.body = ""


class Command:
    def __init__(self, piped):
        self.words = []
        self.redirs = []
        self.piped = piped


class Parser:
    """Minimal Bash lexer: quotes, expansions, heredocs, redirections, subshells and command substitutions."""

    def __init__(self, source):
        self.s = source
        self.i = 0
        self.pending = []

    def peek(self, offset=0):
        j = self.i + offset
        return self.s[j] if j < len(self.s) else ""

    def parse(self, closing=False):
        items, cmd, piped, depth = [], None, False, 0
        while self.i < len(self.s):
            c = self.peek()
            if c in " \t":
                self.i += 1
            elif c == "\\" and self.peek(1) == "\n":
                self.i += 2
            elif c == "\n":
                self.i += 1
                self.read_heredocs()
                cmd, piped = None, False
            elif c == "#":
                end = self.s.find("\n", self.i)
                self.i = len(self.s) if end < 0 else end
            elif c in "<>" and self.peek(1) == "(":
                cmd = cmd or self.start(items, piped)
                cmd.words.append(self.read_word())
            elif REDIR.match(self.s, self.i):
                cmd = cmd or self.start(items, piped)
                cmd.redirs.append(self.read_redir())
            elif c in ";&|":
                op = self.s[self.i:self.i + 2] if self.s[self.i:self.i + 2] in ("&&", "||", "|&", ";;") else c
                self.i += len(op)
                cmd, piped = None, op in ("|", "|&")
            elif c == "(":
                if cmd is None and self.peek(1) == "(":
                    self.skip_arith()
                    continue
                self.i += 1
                items.append("(")
                depth += 1
                cmd, piped = None, False
            elif c == ")":
                self.i += 1
                if closing and depth == 0:
                    return items
                if depth:
                    items.append(")")
                    depth -= 1
                cmd, piped = None, False
            else:
                cmd = cmd or self.start(items, piped)
                word = self.read_word()
                if word.text == "[[" and not word.quoted:
                    self.skip_dbracket()
                else:
                    cmd.words.append(word)
        return items

    @staticmethod
    def start(items, piped):
        cmd = Command(piped)
        items.append(cmd)
        return cmd

    def read_redir(self):
        match = REDIR.match(self.s, self.i)
        self.i = match.end()
        op = match.group(2)
        while self.peek() in (" ", "\t"):
            self.i += 1
        redir = Redir(op, self.read_word())
        if op in ("<<", "<<-"):
            self.pending.append(redir)
        return redir

    def read_heredocs(self):
        for redir in self.pending:
            strip, delimiter, body = redir.op == "<<-", redir.target.text, []
            while self.i < len(self.s):
                end = self.s.find("\n", self.i)
                end = len(self.s) if end < 0 else end
                line = self.s[self.i:end]
                self.i = min(end + 1, len(self.s))
                if (line.lstrip("\t") if strip else line) == delimiter:
                    break
                body.append(line)
            redir.body = "\n".join(body)
        self.pending = []

    def read_word(self):
        word, buf = Word(), []
        if self.s[self.i:self.i + 2] in ("<(", ">("):
            self.i += 2
            word.subs.append(self.parse(closing=True))
            word.dynamic = True
            return word
        while self.i < len(self.s):
            c = self.peek()
            if c in WORD_BREAKS:
                break
            if c == "\\":
                if self.peek(1) != "\n":
                    buf.append(self.peek(1))
                    word.quoted = True
                self.i += 2
            elif c == "'":
                end = self.s.find("'", self.i + 1)
                end = len(self.s) if end < 0 else end
                buf.append(self.s[self.i + 1:end])
                self.i = end + 1
                word.quoted = True
            elif c == '"':
                self.i += 1
                self.read_dquote(word, buf)
            elif c == "$":
                self.read_dollar(word, buf, False)
            elif c == "`":
                self.read_backtick(word, buf)
            else:
                if c == "~" and not buf:
                    word.dynamic = word.tilde = True
                buf.append(c)
                self.i += 1
        word.text = "".join(buf)
        return word

    def read_dquote(self, word, buf):
        word.quoted = True
        while self.i < len(self.s):
            c = self.peek()
            if c == '"':
                self.i += 1
                return
            if c == "\\" and self.peek(1) in '"\\$`\n':
                if self.peek(1) != "\n":
                    buf.append(self.peek(1))
                self.i += 2
            elif c == "$":
                self.read_dollar(word, buf, True)
            elif c == "`":
                self.read_backtick(word, buf)
            else:
                buf.append(c)
                self.i += 1

    def read_dollar(self, word, buf, in_dquote):
        nxt, start = self.peek(1), self.i
        if nxt == "(" and self.peek(2) == "(":
            self.i += 1
            self.skip_arith()
        elif nxt == "(":
            self.i += 2
            word.subs.append(self.parse(closing=True))
        elif nxt == "{":
            end = self.s.find("}", self.i)
            self.i = len(self.s) if end < 0 else end + 1
        elif nxt == "'" and not in_dquote:
            j = self.i + 2
            while j < len(self.s) and self.s[j] != "'":
                j += 2 if self.s[j] == "\\" else 1
            buf.append(self.s[self.i + 2:j])
            self.i = j + 1
            word.quoted = True
            return
        elif nxt.isalnum() or nxt == "_":
            j = self.i + 1
            while j < len(self.s) and (self.s[j].isalnum() or self.s[j] == "_"):
                j += 1
            self.i = j
        elif nxt and nxt in "@*#?$!-":
            self.i += 2
        else:
            buf.append("$")
            self.i += 1
            return
        buf.append(self.s[start:self.i])
        word.dynamic = True

    def read_backtick(self, word, buf):
        j = self.i + 1
        while j < len(self.s) and self.s[j] != "`":
            j += 2 if self.s[j] == "\\" else 1
        buf.append(self.s[self.i:j + 1])
        self.i = j + 1
        word.dynamic = True

    def skip_arith(self):
        depth = 0
        while self.i < len(self.s):
            c = self.peek()
            self.i += 1
            if c == "(":
                depth += 1
            elif c == ")":
                depth -= 1
                if depth == 0:
                    return

    def skip_dbracket(self):
        while self.i < len(self.s):
            c = self.peek()
            if c in "'\"":
                end = self.s.find(c, self.i + 1)
                self.i = len(self.s) if end < 0 else end + 1
            elif self.s.startswith("]]", self.i) and self.s[self.i - 1] in " \t":
                self.i += 2
                return
            else:
                self.i += 1


def resolve(text, cwd):
    """Absolute normalized path, or None when the target is dynamic, a device or outside any checkout path."""
    if not text or "$" in text or "`" in text or text.startswith("~"):
        return None
    text = native(text)
    if WINDOWS and (text.startswith(("/", "\\")) or text.upper().rstrip(":") == "NUL"):
        return None  # Git Bash root, /tmp, /usr, /dev/null, UNC paths and the NUL device: outside the repository
    if not os.path.isabs(text):
        if cwd is None:
            return None
        text = os.path.join(cwd, text)
    return os.path.normpath(text)


def checkout_roots():
    """This checkout plus every worktree of the same repository, longest first so a nested worktree wins."""
    roots = {REPO}
    git = Path(REPO, ".git")
    try:
        common = git
        if git.is_file():  # this copy runs inside a worktree: `gitdir: <common>/worktrees/<name>`
            gitdir = Path(REPO, git.read_text(encoding="utf-8").split(":", 1)[1].strip())
            common = (gitdir / (gitdir / "commondir").read_text(encoding="utf-8").strip()).resolve()
        roots.add(os.path.normpath(str(common.parent)))
        for entry in (common / "worktrees").iterdir():
            roots.add(os.path.normpath(str(Path((entry / "gitdir").read_text(encoding="utf-8").strip()).parent)))
    except (OSError, IndexError):
        pass  # no git metadata (or a broken worktree entry): judge with the roots found so far
    return sorted(roots, key=len, reverse=True)


ROOTS = checkout_roots()


def protected(path):
    """Checkout-relative display path when `path` is inside a checkout of this repository but not under that
    checkout's `.agents/runs/`."""
    if path is None:
        return None
    norm = os.path.normcase(path)
    for root in ROOTS:
        base = os.path.normcase(root)
        if norm == base or norm.startswith(base + os.sep):
            runs = os.path.join(base, ".agents", "runs")
            if norm == runs or norm.startswith(runs + os.sep):
                return None
            return os.path.relpath(path, root).replace("\\", "/")
    return None


def home_path(text, tilde, cwd):
    """Like `resolve`, but a leading `~` (unquoted), `$HOME`, `${HOME}`, `$USERPROFILE`, `$env:USERPROFILE` or
    `%USERPROFILE%` becomes the home directory from the environment."""
    ref = HOME_REF.match(text)
    if ref and (tilde or not text.startswith("~")):
        text = home((ref.group(1) or ref.group(2) or "HOME").upper()) + text[ref.end():]
    return resolve(text, cwd)


def same_dir(pattern, directory):
    a, b = pattern.split(os.sep), directory.split(os.sep)
    return len(a) == len(b) and all(fnmatchcase(y, x) for x, y in zip(a, b))


def secret(path):
    """`~/.claude/<name>` when `path` (globs allowed) can name a user-level settings or credentials file."""
    if path is None:
        return None
    folder, name = os.path.split(os.path.normcase(path))
    if not any(same_dir(folder, d) for d in CLAUDE_DIRS):
        return None
    if GLOB.search(name):
        hit = any(fnmatchcase(sample, name) for sample in SECRET_SAMPLES)
    else:
        hit = any(fnmatchcase(name, pattern) for pattern in SECRET_NAMES)
    return f"~/.claude/{os.path.split(path)[1]}" if hit else None


def contains_claude(path):
    """True when a recursive search rooted at `path` reaches `~/.claude` itself."""
    if path is None or GLOB.search(path):
        return False
    root = os.path.normcase(path).rstrip(os.sep) + os.sep
    return any(d + os.sep == root or d.startswith(root) for d in CLAUDE_DIRS)


def word_secret(word, cwd):
    return secret(home_path(word.text, word.tilde, cwd))


def first_hit(hits):
    return next((hit for hit in hits if hit), None)


def code_secret(code, cwd):
    """First settings or credentials path named inside interpreter code (`python -c`, heredoc, `pwsh -c`)."""
    return first_hit(secret(home_path(match.group(), True, cwd)) for match in CODE_PATH.finditer(code))


def search_roots(name, args):
    """Directory operands of a recursive `grep -r` / `rg`; `[]` means the current directory, None not recursive."""
    tool = "rg" if name == "rg" else "grep"
    recursive, pattern_given, operands, k = name in ("rg", "rgrep"), False, [], 0
    while k < len(args):
        text = args[k].text
        following = args[k + 1].text if k + 1 < len(args) else ""
        if text == "--":
            operands.extend(args[k + 1:])
            break
        if text.startswith("--"):
            key = text.split("=", 1)[0]
            pattern_given |= key in ("--regexp", "--file")
            recursive |= key in ("--recursive", "--dereference-recursive") or text == "--directories=recurse"
            if "=" not in text and key in SEARCH_LONG_VALUE:
                recursive |= key == "--directories" and following == "recurse"
                k += 1
        elif text.startswith("-") and len(text) > 1:
            for j, ch in enumerate(text[1:], 1):
                recursive |= tool == "grep" and ch in "rR"
                if ch in SEARCH_SHORT_VALUE[tool]:
                    pattern_given |= ch in "ef"
                    if j == len(text) - 1:
                        recursive |= tool == "grep" and ch == "d" and following == "recurse"
                        k += 1
                    break
        else:
            operands.append(args[k])
        k += 1
    if not recursive:
        return None
    return operands if pattern_given else operands[1:]


def check_secret(cmd, name, args, cwd):
    for redir in cmd.redirs:
        hit = word_secret(redir.target, cwd) if redir.op in ("<", "<>") else None
        if hit:
            return deny("R6", f"输入重定向读取用户级配置 {hit}")
    if name in READERS:
        hit = first_hit(word_secret(w, cwd) for w in args)
        if hit:
            return deny("R6", f"{name} 读取用户级配置 {hit}")
        roots = search_roots(name, args) if name in ("grep", "egrep", "fgrep", "rgrep", "rg") else None
        if roots is not None:
            paths = [(home_path(w.text, w.tilde, cwd), w.text) for w in roots] or [(cwd, "当前目录")]
            shown = next((text for path, text in paths if contains_claude(path)), None)
            if shown:
                return deny("R6", f"{name} 递归搜索 {shown}，范围含 ~/.claude")
    elif name and (PYTHON.match(name) or name in INTERPRETERS):
        codes = [w.text for w in args] + [r.body if r.op in ("<<", "<<-") else r.target.text
                                          for r in cmd.redirs if r.op in ("<<", "<<-", "<<<")]
        hit = first_hit(code_secret(c, cwd) for c in codes)
        if hit:
            return deny("R6", f"{name} 代码读取用户级配置 {hit}")
    return None


def deny(rule, detail):
    return f"守卫 {rule}：{detail}。{RULE_HINTS.get(rule, HINT)}"


def arguments(cmd):
    words = list(cmd.words)
    while words and not words[0].quoted and (words[0].text in PREFIX_WORDS or ASSIGN.match(words[0].text)):
        words.pop(0)
    if not words or words[0].dynamic:
        return None, words
    name = re.split(r"[\\/]", words[0].text)[-1].lower()
    return (name[:-4] if name.endswith(".exe") else name), words[1:]


def target(word, cwd):
    return None if word.dynamic else protected(resolve(word.text, cwd))


def tee_targets(args, cwd):
    options = True
    for word in args:
        if options and word.text == "--":
            options = False
        elif not (options and word.text.startswith("-") and word.text != "-"):
            yield target(word, cwd)


def inplace_targets(name, args, cwd):
    """Files of `sed -i` / `perl -i` when the command edits in place."""
    in_place, script, operands, k = False, False, [], 0
    takes_rest = "ef" if name == "sed" else "eEMmIxl0dDCF"
    while k < len(args):
        text = args[k].text
        if text == "--":
            operands.extend(args[k + 1:])
            break
        if text.startswith("--"):
            in_place |= text.startswith("--in-place")
            if text in ("--expression", "--file"):
                script, k = True, k + 1
            script |= text.startswith(("--expression=", "--file="))
        elif text.startswith("-") and len(text) > 1:
            for j, ch in enumerate(text[1:], 1):
                if ch == "i":
                    in_place = True
                    break
                if ch in takes_rest:
                    script |= ch in "eE" or (name == "sed" and ch == "f")
                    if j == len(text) - 1 and ch in "efEI":
                        k += 1
                    break
        else:
            operands.append(args[k])
        k += 1
    if not in_place:
        return
    for word in operands[0 if script else 1:]:
        yield target(word, cwd)


def check_python(cmd, name, args, cwd):
    mode, code, k = None, None, 0
    while k < len(args) and mode is None:
        text = args[k].text
        if text == "-":
            mode = "stdin"
        elif text in PY_INFO:
            mode = "info"
        elif text == "--":
            mode = "script" if k + 1 < len(args) else None
            break
        elif text.startswith("--"):
            pass
        elif text.startswith("-") and len(text) > 1:
            for j, ch in enumerate(text[1:], 1):
                if ch in "Vh?":
                    mode = "info"
                elif ch == "m":
                    mode = "module"
                elif ch == "c":
                    mode = "code"
                    rest = text[j + 1:]
                    code = rest if rest else (args[k + 1].text if k + 1 < len(args) else "")
                elif ch in "XW":
                    k += 1 if j == len(text) - 1 else 0
                else:
                    continue
                break
        else:
            mode = "script"
        k += 1
    if mode in ("script", "module", "info"):
        return None
    source, inline = cmd.piped, None
    for redir in cmd.redirs:
        if redir.op in ("<<", "<<-"):
            source, inline = bool(redir.body.strip()), redir.body
        elif redir.op == "<<<":
            source, inline = True, redir.target.text
        elif redir.op in ("<", "<&", "<>"):
            source, inline = True, None
    if mode == "code":
        inline = code
    elif not source:
        return deny("R5", f"{name} 没有脚本、-c 或 -m，标准输入也没有内容，会进入交互解释器")
    for path in python_targets(inline or ""):
        hit = protected(resolve(path, cwd))
        if hit:
            return deny("R4", f"内联 Python 写入 {hit}")
    return None


def python_targets(code):
    """String targets of file-writing calls in inline Python; unresolvable expressions are skipped. A literal or a
    name that is the same literal everywhere counts wherever it stands; other visible paths come from `PathFlow`."""
    if not re.search(r"open|write_|shutil|os\.re", code):
        return []
    global ast
    import ast  # only inline Python pays the import

    try:
        tree = ast.parse(code)
    except (SyntaxError, ValueError):
        return []
    nodes = list(ast.walk(tree))

    def literal(node, names):
        if isinstance(node, ast.Constant) and isinstance(node.value, str):
            return node.value
        if isinstance(node, ast.Name):
            return names.get(node.id)
        func = getattr(node, "func", None)
        is_path = (isinstance(func, ast.Name) and func.id == "Path") or (
            isinstance(func, ast.Attribute) and func.attr == "Path" and isinstance(func.value, ast.Name)
            and func.value.id == "pathlib")
        if is_path and len(node.args) == 1 and not node.keywords:
            return literal(node.args[0], {})
        return None

    stores, values = {}, {}
    for node in nodes:
        if isinstance(node, ast.Name) and isinstance(node.ctx, ast.Store):
            stores[node.id] = stores.get(node.id, 0) + 1
        if isinstance(node, ast.Assign) and len(node.targets) == 1 and isinstance(node.targets[0], ast.Name):
            value = literal(node.value, {})
            if value is not None:
                values.setdefault(node.targets[0].id, []).append(value)
    names = {k: v[0] for k, v in values.items() if len(v) == stores.get(k) and len(set(v)) == 1}

    def arg(call, index, keyword):
        if len(call.args) > index:
            return call.args[index]
        return next((kw.value for kw in call.keywords if kw.arg == keyword), None)

    def writes(mode):
        return isinstance(mode, ast.Constant) and isinstance(mode.value, str) and any(c in mode.value for c in "wax+")

    def written(node):
        """Path expression of a file-writing call, or None."""
        func, path = node.func, None
        owner = func.value.id if isinstance(func, ast.Attribute) and isinstance(func.value, ast.Name) else None
        if (isinstance(func, ast.Name) and func.id == "open") or (
                isinstance(func, ast.Attribute) and func.attr == "open" and owner in ("io", "codecs")):
            path = arg(node, 0, "file") if writes(arg(node, 1, "mode")) else None
        elif isinstance(func, ast.Attribute) and func.attr == "open":
            path = func.value if writes(arg(node, 0, "mode")) else None
        elif isinstance(func, ast.Attribute) and func.attr in ("write_text", "write_bytes"):
            path = func.value
        elif (owner == "shutil" and func.attr in ("copy", "copy2", "copyfile", "copytree", "move")) or (
                owner == "os" and func.attr in ("replace", "rename")):
            path = arg(node, 1, "dst")
        return path

    paths = [written(node) for node in nodes if isinstance(node, ast.Call)]
    found = [value for value in (literal(path, names) for path in paths if path is not None) if value is not None]
    if any(path is not None for path in paths):
        flow = PathFlow(written)
        try:
            flow.scope(tree.body, {})
        except RecursionError:  # expressions nested too deep to follow: keep what was found so far
            pass
        # After `os.chdir` a relative path is no longer relative to the shell's directory.
        found += [path for path in flow.found if "chdir(" not in code or os.path.isabs(path)]
    return found


class PathFlow:
    """Follows assignments, joined constants and loops over literal lists in statement order, without running the
    code (#702). `env` maps a name to a tuple of the values it may hold at that point: strings, or a tuple of such
    value sets for a literal list. `()` means unknown; a branch adds its values to those of the other branches."""

    LIMIT = 100_000  # visited nodes; nested loops over long lists stop being followed here

    def __init__(self, written):
        self.written = written
        self.found = []
        self.visited = 0
        self.functions = []  # bodies met in the current scope, with their parameter names
        self.history = {}  # every value set bound to each name in the current scope

    def scope(self, body, env):
        """Follow a module or function body, then the functions defined in it. A function may run at any time, so
        it only sees the outer names that held one single value throughout."""
        outer, self.functions, self.history = (self.functions, self.history), [], {}
        self.run(body, env)
        functions = self.functions
        constants = {**env, **{name: sets.pop() if len(sets) == 1 else () for name, sets in self.history.items()}}
        constants = {name: values for name, values in constants.items() if len(values) == 1}
        for function, parameters in functions:
            self.scope(function, {name: v for name, v in constants.items() if name not in parameters})
        self.functions, self.history = outer

    def run(self, body, env):
        for statement in body:
            self.step(statement, env)

    def branches(self, bodies, env):
        ends = []
        for body in bodies:
            ends.append(dict(env))
            self.run(body, ends[-1])
        self.merge(env, ends)

    @staticmethod
    def merge(env, ends):
        for name in {name for end in ends for name in end}:
            env[name] = tuple(dict.fromkeys(value for end in ends for value in end.get(name, ())))

    def step(self, node, env):
        if self.visited > self.LIMIT:
            return
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            self.functions.append((node.body, self.parameters(node)))
        elif isinstance(node, ast.ClassDef):
            self.run(node.body, dict(env))
        elif isinstance(node, ast.If):
            self.visit(node.test, env)
            self.branches([node.body, node.orelse], env)
        elif isinstance(node, (ast.For, ast.AsyncFor)):
            self.visit(node.iter, env)
            self.loop(node, env)
            self.run(node.orelse, env)
        elif isinstance(node, ast.While):
            self.visit(node.test, env)
            self.branches([node.body, []], env)
            self.run(node.orelse, env)
        elif isinstance(node, (ast.With, ast.AsyncWith)):
            for item in node.items:
                self.visit(item.context_expr, env)
                if item.optional_vars:
                    self.bind(item.optional_vars, (), env)
            self.run(node.body, env)
        elif hasattr(node, "handlers"):  # try, try-star
            self.branches([node.body + node.orelse, *(handler.body for handler in node.handlers)], env)
            self.run(node.finalbody, env)
        elif hasattr(node, "cases"):  # match
            self.visit(node.subject, env)
            self.branches([[], *(case.body for case in node.cases)], env)
        else:
            self.visit(node, env)
            if isinstance(node, ast.Assign):
                values = self.values(node.value, env)
                for target_node in node.targets:
                    self.bind(target_node, values, env)
            elif isinstance(node, ast.AnnAssign) and node.value:
                self.bind(node.target, self.values(node.value, env), env)
            elif isinstance(node, ast.AugAssign):
                self.bind(node.target, self.values(ast.BinOp(node.target, node.op, node.value), env), env)

    def loop(self, node, env):
        rounds = self.rounds(node.iter, env)
        if not rounds:  # unknown list: the body may run or not
            inner = dict(env)
            self.bind(node.target, (), inner)
            self.run(node.body, inner)
            self.merge(env, [env.copy(), inner])
            return
        ends = []
        for values in rounds:
            self.bind(node.target, values, env)
            self.run(node.body, env)
            ends.append(dict(env))
        if any(isinstance(child, ast.Break) for child in ast.walk(node)):
            self.merge(env, ends)

    def rounds(self, node, env):
        """Value sets the loop variable takes one after another, or `()` when the list is unknown."""
        lists = [value for value in self.values(node, env) if isinstance(value, tuple)]
        return lists[0] if len(lists) == 1 else ()

    @staticmethod
    def parameters(node):
        a = node.args
        return {p.arg for p in [*a.posonlyargs, *a.args, *a.kwonlyargs, a.vararg, a.kwarg] if p}

    def bind(self, node, values, env):
        if isinstance(node, ast.Name):
            env[node.id] = values
            self.history.setdefault(node.id, set()).add(values)
        elif isinstance(node, ast.Starred):
            self.bind(node.value, (), env)
        elif isinstance(node, (ast.Tuple, ast.List)):
            fits = values and all(isinstance(v, tuple) and len(v) == len(node.elts) for v in values) and not any(
                isinstance(element, ast.Starred) for element in node.elts)
            for k, element in enumerate(node.elts):
                self.bind(element, tuple(dict.fromkeys(x for v in values for x in v[k])) if fits else (), env)

    def visit(self, node, env):
        """Check every file-writing call inside an expression or simple statement."""
        self.visited += 1
        if self.visited > self.LIMIT:
            return
        if isinstance(node, ast.Lambda):
            self.visit(node.body, {k: v for k, v in env.items() if k not in self.parameters(node)})
            return
        if isinstance(node, (ast.ListComp, ast.SetComp, ast.GeneratorExp, ast.DictComp)):
            self.comprehension(node, node.generators, dict(env))
            return
        if isinstance(node, ast.Call):
            path = self.written(node)
            if path is not None:
                self.found += [value for value in self.values(path, env) if isinstance(value, str)]
        for child in ast.iter_child_nodes(node):
            self.visit(child, env)
        if isinstance(node, ast.NamedExpr):
            self.bind(node.target, self.values(node.value, env), env)

    def comprehension(self, node, generators, env):
        if not generators:
            for part in ([node.key, node.value] if isinstance(node, ast.DictComp) else [node.elt]):
                self.visit(part, env)
            return
        first = generators[0]
        self.visit(first.iter, env)
        for values in self.rounds(first.iter, env) or ((),):
            if self.visited > self.LIMIT:
                return
            self.bind(first.target, values, env)
            for condition in first.ifs:
                self.visit(condition, env)
            self.comprehension(node, generators[1:], env)

    def values(self, node, env):
        """Possible values of an expression; `()` when any part of it is unknown."""
        if isinstance(node, ast.Constant):
            return (node.value,) if isinstance(node.value, str) else ()
        if isinstance(node, ast.Name):
            return env.get(node.id, ())
        if isinstance(node, (ast.List, ast.Tuple, ast.Set)):
            if any(isinstance(element, ast.Starred) for element in node.elts):
                return ()
            return (tuple(self.values(element, env) for element in node.elts),)
        if isinstance(node, ast.BinOp) and isinstance(node.op, (ast.Add, ast.Div)):
            return self.joined([node.left, node.right], env, "".join if isinstance(node.op, ast.Add) else join_path)
        if isinstance(node, ast.JoinedStr):
            parts = [part.value if isinstance(part, ast.FormattedValue) and part.conversion == -1
                     and part.format_spec is None else part for part in node.values]
            return self.joined(parts, env, "".join)
        if isinstance(node, ast.Call) and node.args and not node.keywords and ast.unparse(node.func) in (
                "Path", "pathlib.Path", "os.path.join"):
            return self.joined(node.args, env, join_path)
        return ()

    def joined(self, nodes, env, join):
        combined = [()]
        for node in nodes:
            strings = [value for value in self.values(node, env) if isinstance(value, str)]
            if len(combined) * len(strings) > 100:
                return ()
            combined = [parts + (value,) for parts in combined for value in strings]
        if any(sum(map(len, parts)) > 4096 for parts in combined):  # file content, not a path
            return ()
        return tuple(dict.fromkeys(join(parts) for parts in combined))


def join_path(parts):
    return os.path.join(*parts)


def check_command(cmd, name, args, cwd):
    for word in cmd.words + [r.target for r in cmd.redirs]:
        for sub in word.subs:
            reason = analyze(sub, cwd)
            if reason:
                return reason
    reason = check_secret(cmd, name, args, cwd)
    if reason:
        return reason
    options = [word.text for word in args]
    if name == "claude" and {"-p", "--print"} & set(options[:options.index("--")] if "--" in options else options):
        return deny("R7", "Bash 里启动嵌套的 claude -p / --print 会话")
    for redir in cmd.redirs:
        if redir.op in WRITE_OPS and not (redir.op == ">&" and re.fullmatch(r"\d+-?|-", redir.target.text)):
            hit = target(redir.target, cwd)
            if hit:
                return deny("R1", f"重定向写入 {hit}")
    if name == "tee":
        hit = first_hit(tee_targets(args, cwd))
        if hit:
            return deny("R2", f"tee 写入 {hit}")
    elif name in ("sed", "perl"):
        hit = first_hit(inplace_targets(name, args, cwd))
        if hit:
            return deny("R3", f"{name} 原地编辑 {hit}")
    elif name and PYTHON.match(name):
        return check_python(cmd, name, args, cwd)
    return None


def next_cwd(name, args, cwd):
    if name == "popd":
        return None
    if name not in ("cd", "pushd"):
        return cwd
    args = [w for w in args if not (w.text.startswith("-") and w.text != "-" and not w.quoted)]
    if not args:
        return home_path("~", True, cwd) if name == "cd" else None  # bare `cd` is `cd ~`; bare `pushd` swaps
    if args[0].text == "-":
        return None
    return home_path(args[0].text, args[0].tilde, cwd)


def analyze(items, cwd):
    stack = []
    for item in items:
        if item == "(":
            stack.append(cwd)
        elif item == ")":
            cwd = stack.pop() if stack else cwd
        else:
            name, args = arguments(item)
            reason = check_command(item, name, args, cwd)
            if reason:
                return reason
            cwd = next_cwd(name, args, cwd)
    return None


def decide(payload):
    if payload["tool_name"] != "Bash":
        return None
    command, cwd = payload["tool_input"]["command"], payload["cwd"]
    if not isinstance(command, str) or not isinstance(cwd, str):
        raise TypeError("tool_input.command and cwd must be strings")
    return analyze(Parser(command).parse(), resolve(cwd, None))


def main():
    try:
        reason = decide(json.loads(sys.stdin.buffer.read().decode("utf-8")))
    except Exception as error:  # the guard must never block Bash because of its own defect
        print(f"bash_write_guard: {type(error).__name__}: {error}", file=sys.stderr)
        return 1
    if reason:
        sys.stdout.write(json.dumps({"hookSpecificOutput": {
            "hookEventName": "PreToolUse", "permissionDecision": "deny", "permissionDecisionReason": reason}}))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
