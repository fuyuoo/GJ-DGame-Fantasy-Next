"""feature-design publish script: placeholders, native blocking, ready-for-agent, resumable reruns and pre-write checks.

Every test injects a fake `gh` executor; nothing reaches GitHub.
"""

import contextlib
import importlib.util
import io
import json
from pathlib import Path
import re
import tempfile
import unittest

REPO = Path(__file__).resolve().parents[2]
SCRIPT = REPO / ".agents/skills/feature-design/scripts/publish_issues.py"
REPO_ARGS = ["-R", "fuyuoo/GJ-DGame-Fantasy-Next"]

SPEC = """# 演示 spec

短名 `demo`，集成分支 `feat/SPECNUM-demo`。

| 票 | 阻塞 |
|---|---|
| #T1 | — |
| #T2 | — |
| #T3 | #T1 #T2 |

字面写法：\\#SPEC、\\SPECNUM、\\#T1。
"""

TICKETS = """# T1 第一张

## Parent

Part of #SPEC

## What to build

完成后交给 #T3 验收（前向引用）。字面 \\#SPEC 不回填。

```bash
# T9 代码块里的注释不是票
```

## Blocked by

None (can start immediately)

---

# T2 第二张

## Parent

Part of #SPEC

## Blocked by

- #T1

---

# T3 整局验收

## Parent

Part of #SPEC（SPECNUM）

## Blocked by

- #T1
- #T2
"""

HELP = "Flags:\n      --blocked-by numbers   Mark the new issue as blocked by these issue numbers or URLs\n"


def load():
    spec = importlib.util.spec_from_file_location("test_publish_issues_module", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class FakeGh:
    """Records every call; `issue create` returns a new issue URL, optionally failing on the n-th create."""

    def __init__(self, fail_on_create=None):
        self.calls = []
        self.next = 500
        self.creates = 0
        self.fail_on_create = fail_on_create
        self.bodies = {}

    def __call__(self, args, stdin=None):
        self.calls.append((list(args), stdin))
        if args[:2] == ["issue", "create"] and "--help" in args:
            return 0, HELP, ""
        if args[:2] == ["issue", "create"]:
            self.creates += 1
            if self.creates == self.fail_on_create:
                return 1, "", "HTTP 502: Bad Gateway"
            number, self.next = self.next, self.next + 1
            self.bodies[number] = stdin
            return 0, f"https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/{number}\n", ""
        if args[:2] == ["issue", "edit"]:
            self.bodies[int(args[2])] = stdin
            return 0, "", ""
        return 1, "", f"unexpected gh call {args}"

    def writes(self):
        return [args for args, _ in self.calls if args[:2] in (["issue", "create"], ["issue", "edit"])
                and "--help" not in args]

    def creates_made(self):
        return [args for args in self.writes() if args[1] == "create"]


class PublishIssuesTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.dir = Path(self.tmp.name)
        self.module = load()

    def drafts(self, spec=SPEC, tickets=TICKETS):
        (self.dir / "spec.md").write_text(spec, encoding="utf-8")
        (self.dir / "tickets.md").write_text(tickets, encoding="utf-8")

    def run_script(self, gh, *extra):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = self.module.main(["--spec", str(self.dir / "spec.md"),
                                     "--tickets", str(self.dir / "tickets.md"), *extra], gh=gh)
        return code, out.getvalue(), err.getvalue()

    def state(self):
        return json.loads((self.dir / "published.json").read_text(encoding="utf-8"))

    def final_bodies(self, gh, state):
        numbers = [state["spec"], *state["tickets"].values()]
        return {number: gh.bodies[number] for number in numbers}

    def test_publishes_spec_then_tickets_with_blocked_by_labels_and_filled_placeholders(self):
        self.drafts()
        gh = FakeGh()
        code, out, err = self.run_script(gh)
        self.assertEqual(code, 0, err)
        self.assertEqual(self.state(), {"spec": 500, "tickets": {"T1": 501, "T2": 502, "T3": 503}})
        creates = gh.creates_made()
        self.assertEqual([args[args.index("--title") + 1] for args in creates], ["演示 spec", "第一张", "第二张", "整局验收"])
        blocked = [args[args.index("--blocked-by") + 1] if "--blocked-by" in args else None for args in creates]
        self.assertEqual(blocked, [None, None, "501", "501,502"])
        for args in creates:
            self.assertEqual(args[args.index("--label") + 1], "ready-for-agent")
            self.assertEqual(args[args.index("--body-file") + 1], "-")
        for args, _ in gh.calls:
            self.assertEqual(args[-2:], REPO_ARGS, args)
        bodies = self.final_bodies(gh, self.state())
        for number, body in bodies.items():
            self.assertNotIn("\\", body, number)
            # 去掉草稿里的转义字面句后，不应再有任何占位。
            rest = body.replace("字面写法：#SPEC、SPECNUM、#T1。", "").replace("字面 #SPEC 不回填", "")
            self.assertNotRegex(rest, r"#SPEC|SPECNUM|#T\d", number)
        self.assertIn("feat/500-demo", bodies[500])
        self.assertIn("| #503 | #501 #502 |", bodies[500])
        self.assertIn("字面写法：#SPEC、SPECNUM、#T1。", bodies[500])
        self.assertIn("交给 #503 验收", bodies[501])
        self.assertIn("字面 #SPEC 不回填", bodies[501])
        self.assertIn("Part of #500（500）", bodies[503])
        self.assertIn("- #501\n- #502", bodies[503])
        self.assertNotIn("---", bodies[501])
        self.assertIn("# T9 代码块里的注释不是票", bodies[501])
        # 只有建票时仍含占位的正文被回填：spec（自身号）与 T1（前向引用 #T3）。
        edits = [args[2] for args in gh.writes() if args[1] == "edit"]
        self.assertEqual(edits, ["500", "501"])

    def test_rerun_after_third_create_fails_skips_created_issues_and_matches_one_shot(self):
        self.drafts()
        failing = FakeGh(fail_on_create=3)
        code, _, err = self.run_script(failing)
        self.assertNotEqual(code, 0)
        self.assertIn("HTTP 502", err)
        self.assertEqual(self.state(), {"spec": 500, "tickets": {"T1": 501}})
        rerun = FakeGh()
        rerun.next = 502
        rerun.bodies = dict(failing.bodies)
        code, _, err = self.run_script(rerun)
        self.assertEqual(code, 0, err)
        titles = [args[args.index("--title") + 1] for args in rerun.creates_made()]
        self.assertEqual(titles, ["第二张", "整局验收"])
        resumed = self.state()

        (self.dir / "published.json").unlink()
        once = FakeGh()
        self.assertEqual(self.run_script(once)[0], 0)
        self.assertEqual(resumed, self.state())
        self.assertEqual(self.final_bodies(rerun, resumed), self.final_bodies(once, self.state()))

    def test_invalid_drafts_exit_nonzero_without_writes(self):
        cases = {
            "undefined": (SPEC, TICKETS.replace("- #T1\n- #T2", "- #T1\n- #T7"), "未定义的 #T7"),
            "forward blocker": (SPEC, TICKETS.replace("## Blocked by\n\nNone (can start immediately)",
                                                      "## Blocked by\n\n- #T2"), "T1 被编号不小于自己的 #T2 阻塞"),
            "self blocker": (SPEC, TICKETS.replace("- #T1\n\n---", "- #T2\n\n---"), "T2 被编号不小于自己的 #T2 阻塞"),
            "missing part of": (SPEC, TICKETS.replace("Part of #SPEC\n\n## Blocked by\n\n- #T1", "\n## Blocked by\n\n- #T1"),
                                "T2 缺 `Part of #SPEC`"),
            "spec title": ("演示 spec\n\n正文 #T1\n", TICKETS, "spec 首行须为"),
        }
        for name, (spec, tickets, message) in cases.items():
            with self.subTest(name):
                self.drafts(spec, tickets)
                gh = FakeGh()
                code, _, err = self.run_script(gh)
                self.assertNotEqual(code, 0)
                self.assertIn(message, err)
                self.assertEqual(gh.writes(), [])
                self.assertFalse((self.dir / "published.json").exists())

    def test_dry_run_prints_plan_without_writes(self):
        self.drafts()
        gh = FakeGh()
        code, out, err = self.run_script(gh, "--dry-run")
        self.assertEqual(code, 0, err)
        self.assertEqual(gh.writes(), [])
        self.assertFalse((self.dir / "published.json").exists())
        self.assertIn("spec（待建）：演示 spec", out)
        self.assertRegex(out, r"T1（待建）第一张\s+← —")
        self.assertRegex(out, r"T3（待建）整局验收\s+← T1 T2")
        self.assertIn("占位：#SPEC 3，SPECNUM 2，#T<n> 9；转义字面 4（不回填）", out)

    def test_gh_without_blocked_by_support_stops_before_writes(self):
        self.drafts()
        gh = FakeGh()
        original = gh.__call__

        def old_gh(args, stdin=None):
            if "--help" in args:
                gh.calls.append((list(args), stdin))
                return 0, "Flags:\n  --title string\n", ""
            return original(args, stdin)

        code, _, err = self.run_script(old_gh)
        self.assertNotEqual(code, 0)
        self.assertIn("--blocked-by", err)
        self.assertEqual(gh.writes(), [])


if __name__ == "__main__":
    unittest.main()
