"""Bash write guard (PreToolUse hook): every allow and deny sample of spec #156「守卫判定」, the R6 user-settings reads
of #163, the R7 nested `claude -p` sessions of #376, malformed input, other tools.

Each case feeds one hook input JSON to a copy of the guard inside a temporary checkout, once with `cwd` at the
checkout root and once at its `.agents/runs/x`; a relative target written from `.agents/runs/x` is a temporary file.
The sample tables call the guard's main() in this process (a Python start per sample is slow on a busy machine); the
first sample of each table and the other tests run it as a real process.
"""

import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from unittest import mock

from workflow_testing import REPO, TempProjectTestCase

GUARD = REPO / ".agents" / "scripts" / "bash_write_guard.py"
HINT = "仓库文件用 Edit（多处相同改动用 replace_all）或整份 Write；Bash 只往 .agents/runs/ 写临时文件（matt-workflow 须知 6）。"
SECRET_HINT = "不读取、不打印用户级配置和任何令牌、密钥（AGENTS.md 授权边界）。"
SESSION_HINT = "“全新会话”类验收记为用户操作，写进给用户的操作清单（matt-workflow 整局验收票）。"
PROBE_HOME = {"HOME": "/c/Users/probe", "USERPROFILE": "C:\\Users\\probe"}

# (name, command, rule expected with cwd at the checkout root, rule expected with cwd at .agents/runs/x)
ALLOW = [
    ("git-commit-heredoc", "git commit -m \"$(cat <<'EOF'\nDon't > break (x)\n\nCo-Authored-By: A <a@b.c>\nEOF\n)\"",
     None, None),
    ("gh-body-file", "gh issue edit 1 --body-file .agents/runs/x/body.md", None, None),
    ("gh-view-to-runs", "gh issue view 1 --json body -q .body > .agents/runs/x/body.md", None, None),
    ("cd-runs-heredoc", "cd .agents/runs/x && cat > a.py <<'EOF'\nprint('a > b')\nEOF", None, None),
    ("python-stdin-read-only", "python -X utf8 - <<'EOF'\nimport pathlib\n"
     "print(len(pathlib.Path('GameUnity/Assets/A.cs').read_text()))\nEOF", None, None),
    ("stderr-devnull", "git status 2>/dev/null", None, None),
    ("devnull-both", "git status >/dev/null 2>&1", None, None),
    ("nul-device", "git status > NUL", None, None),
    ("fd-dup", "echo x >&2", None, None),
    ("quoted-gt", 'echo "a > b"', None, None),
    ("dbracket-compare", "[[ $a > $b ]] && echo yes", None, None),
    ("arith-expansion", "echo $(( a > b ))", None, None),
    ("arith-command", "(( a > b )) && echo yes", None, None),
    ("tmp-outside", "echo x > /tmp/a.txt", None, None),
    ("variable-target", 'echo x > "$LOG"', None, None),
    ("python-script", "python -X utf8 .agents/scripts/workflow.py check", None, None),
    ("pipe-into-python", "echo x | python -", None, None),
    ("python-stdout-write", "python -c \"import sys; sys.stdout.write('a > b\\n')\"", None, None),
    ("python-read-then-write-runs", "python - <<'EOF'\nimport re\n"
     "s = open('GameUnity/Assets/A.cs', encoding='utf-8').read()\ns = re.sub(r'\\s+', ' ', s)\n"
     "open('.agents/runs/x/out.txt', 'w').write(s)\nEOF", None, None),
    ("python-loop-variable", "python - <<'EOF'\nfrom glob import glob\nfor p in glob('**/*.cs'):\n"
     "    open(p, 'w').write('')\nEOF", None, None),
    ("cd-variable", 'cd "$D" && echo x > a.txt', None, None),
    ("cd-home", "cd ~ && echo x > a.txt", None, None),
    ("cd-previous", "cd - && echo x > a.txt", None, None),
    ("python-version", "python --version", None, None),
    ("python-V", "python -V", None, None),
    # Beyond the spec list: heredoc fed to gh, heredoc inside an assignment.
    ("gh-body-stdin", "gh issue comment 1 --body-file - <<'EOF'\n- [x] a > b\nEOF", None, None),
    ("assignment-heredoc", "x=$(cat <<EOF\nhello > there\nEOF\n)\necho \"$x\"", None, None),
]

DENY = [
    ("heredoc-cs", "cat > GameUnity/Assets/A.cs <<'EOF'\nclass A {}\nEOF", "R1", None),
    ("issue-109-python-open", "cd GameClientTests && python - <<'EOF'\ns = 'x'\n"
     "open('Foo.cs','w',encoding='utf-8',newline='\\n').write(s)\nEOF", "R4", None),
    ("sed-in-place", "sed -i 's/a/b/' docs/a.md", "R3", None),
    ("perl-pi", "perl -pi -e 's/a/b/' x.cs", "R3", None),
    ("issue-143-printf-append", "printf '%s\\n' x >> docs/design/x.md", "R1", None),
    ("tee-append", "echo x | tee -a AGENTS.md", "R2", None),
    ("python-c-write-text", "python -c \"import pathlib; pathlib.Path('a.md').write_text('x')\"", "R4", None),
    ("issue-102-empty-heredoc", "python - <<'EOF'\nEOF", "R5", "R5"),
    ("bare-python", "python", "R5", "R5"),
    ("cd-source-relative", "cd GameUnity && echo x > a.txt", "R1", None),
    ("python-path-variable", "python -X utf8 - <<'EOF'\nfrom pathlib import Path\np = Path('docs/a.md')\n"
     "p.write_text('x')\nEOF", "R4", None),
    ("parent-escape", "echo x > ../../../AGENTS.md", None, "R1"),
    # Beyond the spec list: subshell cd scope, &>, sed suffix after -e, here-string into Python.
    ("subshell-cd-scope", "(cd .agents/runs/x && echo x > a.txt) && echo y > a.txt", "R1", None),
    ("both-streams", "cmd &> build.log", "R1", None),
    ("sed-suffix", "sed -e 's/a/b/' -i.bak docs/a.md", "R3", None),
    ("python-here-string", "python3 - <<< \"open('a.md','w')\"", "R4", None),
    # R1 operators without their own sample before the #156 review: >|, &>>, N>, N>>.
    ("noclobber-override", "echo x >| docs/a.md", "R1", None),
    ("both-streams-append", "cmd &>> build.log", "R1", None),
    ("fd-redirect", "cmd 2> docs/e.log", "R1", None),
    ("fd-append", "cmd 2>> docs/e.log", "R1", None),
]


def inline(*lines):
    return "python -X utf8 - <<'EOF'\nimport os, sys\nfrom pathlib import Path\n" + "\n".join(lines) + "\nEOF"


# R4 paths visible in the code (#702): reassignment, joined constants, loops over literal lists.
PATH_FLOW_DENY = [(name, inline(*lines), "R4", None) for name, *lines in (
    ("reassigned-both-repo", "p = 'docs/a.md'", "s = open(p).read()", "open(p, 'w').write(s)",
     "p = 'docs/b.md'", "s = open(p).read()", "open(p, 'w').write(s)"),
    ("reassigned-second-repo", "p = '.agents/runs/x/a'", "open(p, 'w')", "p = 'docs/b.md'", "open(p, 'w')"),
    ("branch-may-be-repo", "p = '.agents/runs/x/a'", "if len(sys.argv) > 1:", "    p = 'docs/a.md'", "open(p, 'w')"),
    ("branch-both-sides", "if len(sys.argv) > 1:", "    p = 'docs/a.md'", "else:", "    p = '.agents/runs/x/a'",
     "open(p, 'w')"),
    ("tuple-assignment", "p, s = 'docs/a.md', 'x'", "p2 = p", "Path(p2).write_text(s)"),
    ("string-add", "root = 'docs/'", "open(root + 'a' + '.md', 'w')"),
    ("string-augmented", "p = 'docs/a'", "p += '.md'", "open(p, 'w')"),
    ("f-string", "root = 'docs'", "open(f'{root}/a.md', 'w')"),
    ("os-path-join", "root = 'docs'", "open(os.path.join(root, 'a.md'), 'w')"),
    ("path-div", "root = Path('docs')", "(root / 'design' / 'a.md').write_text('x')"),
    ("path-arguments", "root = 'docs'", "p = Path(root, 'a.md')", "with p.open('w') as f:", "    f.write('x')"),
    ("loop-list", "for p in ['.agents/runs/x/a', 'docs/a.md']:", "    s = open(p).read()", "    open(p, 'w').write(s)"),
    ("loop-list-variable", "paths = ('docs/a.md', 'docs/b.md')", "for p in paths:", "    Path(p).write_text('x')"),
    ("loop-tuples", "for p, old, new in [('docs/a.md', 'a', 'b'), ('docs/b.md', 'c', 'd')]:",
     "    s = open(p).read().replace(old, new)", "    open(p, 'w').write(s)"),
    ("loop-joined", "root = Path('docs')", "for n in ('a', 'b'):", "    (root / f'{n}.md').write_text('x')"),
    ("loop-comprehension", "[open(p, 'w').write('') for p in ['docs/a.md', 'docs/b.md']]"),
    ("loop-break", "for p in ['docs/a.md', '.agents/runs/x/a']:", "    if os.path.exists(p):", "        break",
     "open(p, 'w')"),
    ("function-uses-constant", "def save(s):", "    out = ROOT / 'a.md'", "    out.write_text(s)",
     "ROOT = Path('docs')", "save('x')"),
)]
PATH_FLOW_ALLOW = [(name, inline(*lines), None, None) for name, *lines in (
    ("reassigned-runs", "p = '.agents/runs/x/a'", "open(p, 'w')", "p = '.agents/runs/x/b'", "open(p, 'w')"),
    ("reassigned-outside", "p = 'C:/tmp/a'", "open(p, 'w')", "p = '/tmp/b'", "open(p, 'w')"),
    ("read-repo-then-reassign-runs", "p = 'docs/a.md'", "s = open(p).read()", "p = '.agents/runs/x/a'",
     "open(p, 'w').write(s)"),
    ("write-runs-then-read-repo", "p = '.agents/runs/x/a'", "open(p, 'w')", "p = 'docs/a.md'", "print(open(p).read())"),
    ("reassigned-from-argv", "p = 'docs/a.md'", "s = open(p).read()", "p = sys.argv[1]", "open(p, 'w').write(s)"),
    ("joined-runs", "root = '.agents/runs'", "open(root + '/x/a', 'w')", "open(f'{root}/x/b', 'w')",
     "open(os.path.join(root, 'x', 'c'), 'w')", "(Path(root) / 'x' / 'd').write_text('x')"),
    ("joined-outside", "root = Path('C:/tmp')", "(root / 'docs' / 'a.md').write_text('x')",
     "(Path('docs') / 'C:/tmp/a').write_text('x')"),
    ("joined-unknown", "root = Path(sys.argv[1])", "(root / 'docs/a.md').write_text('x')",
     "open(sys.argv[1] + '/a.md', 'w')", "open(f'{sys.argv[1]}/a.md', 'w')"),
    ("loop-runs", "for p in ['.agents/runs/x/a', 'C:/tmp/b']:", "    open(p, 'w')"),
    ("loop-read-repo-write-runs", "for src, out in [('docs/a.md', '.agents/runs/x/a'), ('docs/b.md', 'C:/tmp/b')]:",
     "    open(out, 'w').write(open(src).read())"),
    ("loop-argv", "for p in sys.argv[1:]:", "    open(p, 'w')"),
    ("function-parameter", "src = 'docs/a.md'", "def save(p, s, root='docs'):", "    open(p, 'w').write(s)",
     "    (Path(root) / 'a.md').write_text(s)", "save(sys.argv[1], open(src).read())"),
    ("parameter-shadows-global", "p = 'docs/a.md'", "def save(p, s):", "    Path(p).write_text(s)",
     "save('.agents/runs/x/a', open(p).read())"),
    ("comprehension-shadows-global", "p = 'docs/a.md'", "[open(p, 'w') for p in sys.argv[1:]]"),
    ("function-uses-changing-global", "p = '.agents/runs/x/a'", "def save():", "    open(p, 'w')", "save()",
     "p = 'docs/a.md'", "print(open(p).read())"),
    ("joined-after-chdir", "os.chdir('.agents/runs/x')", "root = Path('sub')", "(root / 'a').write_text('x')"),
)]

# R6 (#163): the guard takes the home directory from HOME / USERPROFILE, faked here as C:\Users\probe.
LOGS = "~/.claude/projects/D--WorkSpace-GJ-DGame-Fantasy-Next"
SECRET_DENY = [
    ("cat-tilde", "cat ~/.claude/settings.json"),
    ("cat-local", "cat ~/.claude/settings.local.json"),
    ("head-credentials", "head -c 200 ~/.claude/.credentials.json"),
    ("tail-home", 'tail -n 5 "$HOME/.claude/settings.json"'),
    ("grep-home-brace", 'grep token "${HOME}/.claude/settings.json"'),
    ("rg-userprofile", 'rg -n key "$USERPROFILE/.claude/.credentials.json"'),
    ("type", "type ~/.claude/settings.json"),
    ("cp-out", "cp ~/.claude/.credentials.json .agents/runs/x/c.json"),
    ("git-bash-drive", "cat /c/Users/probe/.claude/settings.json"),
    ("windows-backslash", "cat 'C:\\Users\\probe\\.claude\\settings.json'"),
    ("windows-forward", "cat C:/Users/probe/.claude/settings.local.json"),
    ("glob-json", "cat ~/.claude/*.json"),
    ("glob-credentials", "head ~/.claude/.cred*"),
    ("input-redirect", 'while read l; do echo "$l"; done < ~/.claude/settings.json'),
    ("dollar-redirect", 'x=$(< ~/.claude/settings.json); echo "${#x}"'),
    ("cd-then-relative", "cd ~/.claude && cat settings.json"),
    ("bare-cd-then-relative", "cd && cat .claude/settings.json"),
    ("pwsh-env", "pwsh -NoProfile -c 'Get-Content $env:USERPROFILE\\.claude\\settings.json'"),
    ("pwsh-tilde", 'pwsh -c "Get-Content ~/.claude/.credentials.json | Select-Object -First 1"'),
    ("cmd-type", "cmd //c type 'C:\\Users\\probe\\.claude\\settings.json'"),
    ("python-c", "python -c \"import os; print(open(os.path.expanduser('~/.claude/settings.json')).read())\""),
    ("python-heredoc", "python - <<'EOF'\nimport pathlib\n"
     "print(pathlib.Path(r'C:\\Users\\probe\\.claude\\.credentials.json').read_text())\nEOF"),
    ("grep-r-claude", "grep -rn token ~/.claude"),
    ("grep-r-home", "grep -r token ~"),
    ("grep-recursive-long", 'grep --recursive token "$USERPROFILE"'),
    ("rg-home", 'rg -i "api.key" $HOME'),
    ("rg-users-parent", "rg token /c/Users"),
    ("rg-cwd-home", "cd ~ && rg token"),
]
SECRET_ALLOW = [
    ("ls-claude", "ls -la ~/.claude/"),
    ("ls-logs", f"ls {LOGS}/"),
    ("wc-logs", f"wc -l {LOGS}/*.jsonl"),
    ("rg-logs", f'rg -c "tool_use" {LOGS}/'),
    ("grep-r-memory", f"grep -rn 守卫 {LOGS}/memory/"),
    ("cat-memory", f"cat {LOGS}/memory/MEMORY.md"),
    ("cat-nested-settings", f"cat {LOGS}/settings.json"),
    ("cat-other-user-file", "cat ~/.claude/keybindings.json"),
    ("cat-project-settings", "cat .claude/settings.json"),
    ("git-commit-mention", 'git commit -m "守卫 R6 拒绝 cat ~/.claude/settings.json"'),
    ("git-commit-stdin-mention", "git commit -F - <<'EOF'\n拒绝 cat ~/.claude/.credentials.json\nEOF"),
    ("gh-stdin-mention", "gh issue comment 1 --body-file - <<'EOF'\n- `cat ~/.claude/settings.json` 被拒\nEOF"),
    ("gh-body-mention", 'gh issue comment 1 --body "Read(~/.claude/settings*.json)"'),
    ("echo-mention", "echo ~/.claude/settings.json"),
    ("quoted-tilde-literal", 'cat "~/.claude/settings.json"'),
    ("variable-path", 'cat "$CFG"'),
    ("rg-quoted-tilde-pattern", 'rg "~" docs'),
    ("grep-not-recursive-home", "grep token ~"),
]

# R7 (#376): nested `claude -p` / `--print` sessions, in any segment of a pipe or `&&` chain.
SESSION_DENY = [
    ("claude-p", "claude -p x"),
    ("and-chain-print", "echo a && claude --print b"),
    ("pipe-into-claude", "cat f | claude -p"),
    ("before-double-dash", "claude -p x -- y"),
]
SESSION_ALLOW = [
    ("claude-help", "claude --help"),
    ("claude-bare", "claude"),
    ("echo-mention", "echo claude -p"),
    ("rg-mention", 'rg "claude -p" docs'),
    ("after-double-dash", "claude mcp add srv -- node server.js -p 3000"),
]


class BashWriteGuardTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.root = (Path(self.tmp.name) / "repo").resolve()
        (self.root / ".agents" / "scripts").mkdir(parents=True)
        (self.root / ".agents" / "runs" / "x").mkdir(parents=True)
        self.guard = self.root / ".agents" / "scripts" / GUARD.name
        shutil.copy2(GUARD, self.guard)
        self.module = None
        self.cwds = (str(self.root), str(self.root / ".agents" / "runs" / "x"))

    def run_guard(self, raw):
        data = raw if isinstance(raw, bytes) else json.dumps(raw).encode("utf-8")
        return subprocess.run([sys.executable, "-X", "utf8", str(self.guard)], input=data, capture_output=True,
                              timeout=60, env={**os.environ, **PROBE_HOME})

    def bash(self, command, cwd, **extra):
        return self.run_guard({"tool_name": "Bash", "tool_input": {"command": command}, "cwd": cwd, **extra})

    def bash_in_process(self, command, cwd):
        """The guard's own main() with the same input, without starting Python; returns what bash() returns."""
        data = json.dumps({"tool_name": "Bash", "tool_input": {"command": command}, "cwd": cwd}).encode("utf-8")
        with mock.patch.dict(os.environ, PROBE_HOME), mock.patch("sys.stdin", io.TextIOWrapper(io.BytesIO(data))), \
                contextlib.redirect_stdout(io.StringIO()) as out, contextlib.redirect_stderr(io.StringIO()) as err:
            if self.module is None:  # 守卫载入时就读用户目录
                spec = importlib.util.spec_from_file_location("guard_under_test", self.guard)
                self.module = importlib.util.module_from_spec(spec)
                spec.loader.exec_module(self.module)
            code = self.module.main()
        return subprocess.CompletedProcess([], code, out.getvalue().encode("utf-8"), err.getvalue().encode("utf-8"))

    def assert_decisions(self, cases):
        jobs = [(name, command, cwd, rule) for name, command, *rules in cases for cwd, rule in zip(self.cwds, rules)]
        for index, (name, command, cwd, rule) in enumerate(jobs):
            with self.subTest(case=name, cwd=cwd):
                # 每组第一条另走真进程，两种跑法的输出必须一致；真进程有期限，先跑它，守卫死循环时在这里就失败。
                real = self.bash(command, cwd) if index == 0 else None
                result = self.bash_in_process(command, cwd)
                if real:
                    self.assertEqual((real.returncode, real.stdout, real.stderr),
                                     (result.returncode, result.stdout, result.stderr))
                self.assertEqual(result.returncode, 0, result.stderr.decode("utf-8", "replace"))
                self.assertEqual(result.stderr, b"")
                if rule is None:
                    self.assertEqual(result.stdout, b"")
                    continue
                output = json.loads(result.stdout)["hookSpecificOutput"]
                self.assertEqual(output["hookEventName"], "PreToolUse")
                self.assertEqual(output["permissionDecision"], "deny")
                reason = output["permissionDecisionReason"]
                self.assertTrue(reason.startswith(f"守卫 {rule}："), reason)
                self.assertTrue(reason.endswith({"R6": SECRET_HINT, "R7": SESSION_HINT}.get(rule, HINT)), reason)

    def test_allow_samples(self):
        self.assert_decisions(ALLOW)

    def test_deny_samples(self):
        self.assert_decisions(DENY)

    def test_inline_python_visible_paths_denied(self):
        self.assert_decisions(PATH_FLOW_DENY)

    def test_inline_python_runs_outside_and_unknown_paths_allowed(self):
        self.assert_decisions(PATH_FLOW_ALLOW)

    def test_inline_python_checks_every_reassigned_path(self):
        lines = ("p = 'docs/{}.md'", "open(p, 'w')", "p = 'docs/{}.md'", "open(p, 'w')")
        for first, second, named in (("a", "b", "docs/a.md"), ("../.agents/runs/x/a", "b", "docs/b.md")):
            with self.subTest(named=named):
                result = self.bash(inline(lines[0].format(first), lines[1], lines[2].format(second), lines[3]),
                                   self.cwds[0])
                self.assertIn(f"内联 Python 写入 {named}。",
                              json.loads(result.stdout)["hookSpecificOutput"]["permissionDecisionReason"])

    def test_inline_python_huge_nested_loop_ends(self):
        items = ", ".join("'a'" for _ in range(300))
        code = inline(f"items = [{items}]", "for a in items:", "    for b in items:", "        for c in items:",
                      "            open('.agents/runs/x/' + a + b + c, 'w')")
        self.assert_decisions([("nested-loops", code, None, None)])  # 27 million rounds unless the guard stops

    def test_inline_python_too_deep_to_follow_keeps_literal_targets(self):
        deep = "s = " + "+".join(["'x'"] * 1500)
        self.assert_decisions([("deep-literal-target", inline(deep, "open('docs/a.md', 'w').write(s)"), "R4", None)])

    def test_script_file_under_runs_allowed(self):
        script = self.root / ".agents/runs/x/replace.py"
        script.write_text("open('docs/a.md', 'w').write('x')\n", encoding="utf-8")
        self.assert_decisions([
            ("python-script-file", "python -X utf8 .agents/runs/x/replace.py docs/a.md", None, None),
            ("python-script-absolute", f"python {script.as_posix()} docs/a.md", None, None),
            ("bash-script-file", "bash .agents/runs/x/replace.sh docs/a.md", None, None)])

    def test_user_settings_read_denied(self):
        self.assert_decisions([(name, command, "R6", "R6") for name, command in SECRET_DENY])

    def test_user_settings_mentions_and_session_logs_allowed(self):
        self.assert_decisions([(name, command, None, None) for name, command in SECRET_ALLOW])

    def test_nested_claude_print_session_denied(self):
        self.assert_decisions([(name, command, "R7", "R7") for name, command in SESSION_DENY])

    def test_other_claude_uses_and_mentions_allowed(self):
        self.assert_decisions([(name, command, None, None) for name, command in SESSION_ALLOW])

    def test_secret_reason_hides_home_directory(self):
        result = self.bash("cat /c/Users/probe/.claude/.credentials.json", self.cwds[0])
        reason = json.loads(result.stdout)["hookSpecificOutput"]["permissionDecisionReason"]
        self.assertIn("~/.claude/.credentials.json", reason)
        self.assertNotIn("probe", reason)

    def test_git_bash_drive_path(self):
        posix = self.root.as_posix()
        drive = f"/{posix[0].lower()}{posix[2:]}" if posix[1:2] == ":" else posix
        self.assert_decisions([("drive-form", f"cd {drive}/docs && echo x > a.md", "R1", "R1")])

    def test_nested_worktree_is_judged_against_itself(self):
        worktree = self.root / ".claude" / "worktrees" / "wt"
        (worktree / ".agents" / "runs" / "x").mkdir(parents=True)
        entry = self.root / ".git" / "worktrees" / "wt"
        entry.mkdir(parents=True)
        (entry / "gitdir").write_text(f"{(worktree / '.git').as_posix()}\n", encoding="utf-8")
        (entry / "commondir").write_text("../..\n", encoding="utf-8")
        (worktree / ".git").write_text(f"gitdir: {entry.as_posix()}\n", encoding="utf-8")
        worktree_guard = worktree / ".agents" / "scripts" / GUARD.name
        worktree_guard.parent.mkdir(parents=True)
        shutil.copy2(GUARD, worktree_guard)
        main_cwd, worktree_cwd, worktree_runs = str(self.root), str(worktree), str(worktree / ".agents" / "runs" / "x")
        for guard in (self.guard, worktree_guard):  # the hook may run the main checkout's copy or the worktree's
            self.guard = guard
            for name, command, cwd, target in (
                    ("worktree-runs-relative", "echo x > a.txt", worktree_runs, None),
                    ("worktree-runs-absolute", f"echo x > {(worktree / '.agents/runs/x/a.txt').as_posix()}",
                     main_cwd, None),
                    ("worktree-file", "echo x > docs/a.md", worktree_cwd, "docs/a.md"),
                    ("main-file-from-worktree", f"echo x > {(self.root / 'docs/a.md').as_posix()}", worktree_cwd,
                     "docs/a.md"),
                    ("main-runs-from-worktree", f"echo x > {(self.root / '.agents/runs/x/a.txt').as_posix()}",
                     worktree_cwd, None)):
                with self.subTest(guard=guard.parent.parent.parent.name, case=name):
                    result = self.bash(command, cwd)
                    self.assertEqual(result.returncode, 0, result.stderr.decode("utf-8", "replace"))
                    if target is None:
                        self.assertEqual(result.stdout, b"")
                        continue
                    reason = json.loads(result.stdout)["hookSpecificOutput"]["permissionDecisionReason"]
                    self.assertTrue(reason.startswith("守卫 R1："), reason)
                    self.assertIn(target, reason)

    def test_reason_names_target(self):
        result = self.bash("cat > GameUnity/Assets/A.cs <<'EOF'\nclass A {}\nEOF", self.cwds[0])
        reason = json.loads(result.stdout)["hookSpecificOutput"]["permissionDecisionReason"]
        self.assertIn("GameUnity/Assets/A.cs", reason)

    def test_subagent_input_is_judged_the_same(self):
        result = self.bash("sed -i 's/a/b/' docs/a.md", self.cwds[0], agent_id="a1", agent_type="general-purpose")
        self.assertIn("守卫 R3：", json.loads(result.stdout)["hookSpecificOutput"]["permissionDecisionReason"])

    def test_malformed_input_exits_1_without_output(self):
        for name, raw in (("not-json", b"{not json"), ("empty", b""), ("missing-tool-name", {"cwd": self.cwds[0]}),
                          ("missing-command", {"tool_name": "Bash", "tool_input": {}, "cwd": self.cwds[0]}),
                          ("missing-cwd", {"tool_name": "Bash", "tool_input": {"command": "python"}})):
            with self.subTest(case=name):
                result = self.run_guard(raw)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(result.stdout, b"")
                self.assertIn(b"bash_write_guard:", result.stderr)

    def test_other_tools_are_not_judged(self):
        result = self.run_guard({"tool_name": "Write", "tool_input": {"file_path": "GameUnity/Assets/A.cs"},
                                 "cwd": self.cwds[0]})
        self.assertEqual((result.returncode, result.stdout), (0, b""))
