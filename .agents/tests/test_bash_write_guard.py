"""Bash write guard (PreToolUse hook): every allow and deny sample of spec #156「守卫判定」, malformed input, other tools.

Each case pipes one hook input JSON into a copy of the guard inside a temporary checkout, once with `cwd` at the
checkout root and once at its `.agents/runs/x`; a relative target written from `.agents/runs/x` is a temporary file.
"""

from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import shutil
import subprocess
import sys

from workflow_testing import REPO, TempProjectTestCase

GUARD = REPO / ".agents" / "scripts" / "bash_write_guard.py"
HINT = "仓库文件用 Edit（多处相同改动用 replace_all）或整份 Write；Bash 只往 .agents/runs/ 写临时文件（matt-workflow 须知 6）。"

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
]


class BashWriteGuardTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.root = (Path(self.tmp.name) / "repo").resolve()
        (self.root / ".agents" / "scripts").mkdir(parents=True)
        (self.root / ".agents" / "runs" / "x").mkdir(parents=True)
        self.guard = self.root / ".agents" / "scripts" / GUARD.name
        shutil.copy2(GUARD, self.guard)
        self.cwds = (str(self.root), str(self.root / ".agents" / "runs" / "x"))

    def run_guard(self, raw):
        data = raw if isinstance(raw, bytes) else json.dumps(raw).encode("utf-8")
        return subprocess.run([sys.executable, "-X", "utf8", str(self.guard)], input=data, capture_output=True,
                              timeout=60)

    def bash(self, command, cwd, **extra):
        return self.run_guard({"tool_name": "Bash", "tool_input": {"command": command}, "cwd": cwd, **extra})

    def assert_decisions(self, cases):
        jobs = [(name, command, cwd, rule) for name, command, *rules in cases for cwd, rule in zip(self.cwds, rules)]
        with ThreadPoolExecutor(max_workers=8) as pool:
            results = list(pool.map(lambda job: self.bash(job[1], job[2]), jobs))
        for (name, command, cwd, rule), result in zip(jobs, results):
            with self.subTest(case=name, cwd=cwd):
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
                self.assertTrue(reason.endswith(HINT), reason)

    def test_allow_samples(self):
        self.assert_decisions(ALLOW)

    def test_deny_samples(self):
        self.assert_decisions(DENY)

    def test_git_bash_drive_path(self):
        posix = self.root.as_posix()
        drive = f"/{posix[0].lower()}{posix[2:]}" if posix[1:2] == ":" else posix
        self.assert_decisions([("drive-form", f"cd {drive}/docs && echo x > a.md", "R1", "R1")])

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
