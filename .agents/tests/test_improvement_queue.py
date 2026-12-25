"""workflow.py queue add: rows, duplicate candidates and the re-read before writing. `gh` is always a fake."""

import contextlib
import datetime
import io
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase
from workflow_lib import improvement_queue

HEAD = """说明，规则见链接。

## 格式

- 每项一行：`- [ ] <来源票或 PR> · <入队日期 YYYY-MM-DD> · <一句描述> · 轮空 <N>`。

## 清单

"""
LUBAN = ("- [ ] #473 · 2026-12-16 · `luban_helper.py field update` 不支持纵表字段（报“未找到字段”），"
         "`field add` 自动推断分组 · 轮空 1")
FLAKY = "- [ ] #472 基线 · 2026-12-16 · 偶发：`OnlineTests.BackpackDetailClosesOnServerCorrection` 失败一次，单跑通过 · 轮空 0"
DONE = "- [x] #460 · 2026-12-10 · `python-unused` 漏报同名属性，扫描口径需要说明 · 轮空 0 → 1a2b3c4d"
BODY = HEAD + LUBAN + "\n\n\n\n" + DONE + "\n\n" + FLAKY
TODAY = datetime.date.today().isoformat()


class FakeGh:
    """`issue view` answers the bodies in turn (the last one repeats); `issue edit` is recorded and becomes the body,
    unless someone else overwrites it: `overwrites` maps our body to theirs, one per edit."""

    def __init__(self, *bodies, fail=None, overwrites=()):
        self.bodies, self.fail, self.edits, self.calls = list(bodies), fail, [], []
        self.overwrites = list(overwrites)

    def __call__(self, args, stdin=None):
        self.calls.append(args)
        if self.fail and args[:2] == ["issue", self.fail]:
            return 1, "", "HTTP 502"
        if args[:2] == ["issue", "view"]:
            return 0, (self.bodies.pop(0) if len(self.bodies) > 1 else self.bodies[0]) + "\n", ""
        self.edits.append(stdin)
        body = stdin.rstrip("\n")
        self.bodies = [self.overwrites.pop(0)(body) if self.overwrites else body]
        return 0, "", ""


class QueueAddTests(TempProjectTestCase):
    def add(self, *args, gh=None):
        return self.queue("add", *args, gh=gh)

    def queue(self, *args, gh=None):
        import workflow
        self.gh = gh or FakeGh(BODY)
        output = io.StringIO()
        with mock.patch.object(improvement_queue, "run_gh", self.gh), contextlib.redirect_stdout(output), \
                contextlib.redirect_stderr(output):
            code = workflow.main(["queue", *args])
        return code, output.getvalue()

    def test_done_ticks_the_named_rows_and_notes_where_they_went(self):
        code, out = self.queue("done", "--row", "9", "--row", "BackpackDetail", "--note", "维护收尾 #530：`1a2b3c4d`")
        self.assertEqual(code, 0, out)
        ticked = [row.replace("- [ ]", "- [x]") + " · 维护收尾 #530：`1a2b3c4d`" for row in (LUBAN, FLAKY)]
        self.assertEqual(self.gh.edits, [BODY.replace(LUBAN, ticked[0]).replace(FLAKY, ticked[1]) + "\n"])
        self.assertIn(ticked[1], out)

        code, _ = self.queue("done", "--row", "9", "--row", "python-unused", "--note", "x")  # 有一行对不上就都不写
        self.assertEqual((code, self.gh.edits), (2, []))
        self.assertEqual((self.queue("done", "--row", "9", "--note", "x", "--dry-run")[0], self.gh.edits), (0, []))

    def test_age_counts_open_rows_and_strikes_out_the_third_round(self):
        old = "- [ ] #481 · 2026-12-17 · 三处常量没有用例 · 轮空 2"
        body = BODY + "\n" + old
        code, out = self.queue("age", "--keep", "luban_helper", gh=FakeGh(body))
        self.assertEqual(code, 0, out)
        expected = body.replace(FLAKY, FLAKY[:-1] + "1").replace(old, "- [x] ~~#481 · 2026-12-17 · 三处常量没有用例 · 轮空 3~~ · 过期")
        self.assertEqual(self.gh.edits, [expected + "\n"])
        self.assertIn("轮空加 1：1 行；到 3 次过期：1 行；不计：1 行", out)

        code, out = self.queue("age", gh=FakeGh(BODY + "\n- [ ] #1 · 2026-12-17 · 没写轮空"))
        self.assertEqual((code, self.gh.edits), (2, []))
        self.assertIn("没写轮空", out)

    def test_new_row_is_appended_and_blank_lines_between_rows_go(self):
        code, out = self.add("--source", "#497", "--text", "守卫把合规写法\n 拦下，1 次")
        self.assertEqual(code, 0, out)
        row = f"- [ ] #497 · {TODAY} · 守卫把合规写法 拦下，1 次 · 轮空 0"
        self.assertEqual(self.gh.edits, [HEAD + "\n".join([LUBAN, DONE, FLAKY, row]) + "\n"])
        self.assertIn(f"新增：{row}", out)
        self.assertTrue(all(args[2] == "466" and args[-2:] == ["-R", "fuyuoo/GJ-DGame-Fantasy-Next"]
                            for args in self.gh.calls))

    def test_dry_run_prints_the_row_and_writes_nothing(self):
        code, out = self.add("--source", "#497", "--text", "守卫把合规写法拦下", "--dry-run")
        self.assertEqual((code, self.gh.edits), (0, []))
        self.assertIn("新增：- [ ] #497", out)

    def test_suspected_duplicates_are_listed_and_need_a_decision(self):
        text = "工具摩擦：`luban_helper.py field update <纵表>` 报“未找到字段”，`table add --vertical` 推断分组"
        code, out = self.add("--source", "#496", "--text", text)
        self.assertEqual((code, self.gh.edits), (2, []))
        self.assertIn(f"第 9 行：{LUBAN}", out)
        self.assertNotIn(FLAKY, out)
        for option in ("--same", "--new"):
            self.assertIn(option, out)
        self.assertEqual(self.add("--source", "#488", "--text",
                                  "BackpackDetailClosesOnServerCorrection 又红了一次")[0], 2)  # 同一用例名

        code, _ = self.add("--source", "#496", "--text", text, "--new")
        self.assertEqual((code, len(self.gh.edits)), (0, 1))
        # 已勾选的行不算同类：问题又出现了就另起一行
        self.assertEqual(self.add("--source", "#9", "--text", "`python-unused` 漏报同名属性，扫描口径需要说明")[0], 0)

    def test_same_only_adds_the_source_to_that_row(self):
        for same in ("9", "luban_helper"):  # 行号与关键词
            code, out = self.add("--source", "#496", "--same", same)
            self.assertEqual(code, 0, out)
            updated = LUBAN.replace("#473 ·", "#473、#496 ·")
            self.assertEqual(self.gh.edits, [HEAD + "\n".join([updated, DONE, FLAKY]) + "\n"])
            self.assertIn(f"补来源：{updated}", out)

        code, out = self.add("--source", "#473", "--same", "9")
        self.assertEqual((code, self.gh.edits), (0, []))
        self.assertIn("已有来源 #473", out)

    def test_same_must_name_exactly_one_open_row(self):
        for same in ("2", "11", "13", "没有这个词", "2026-12-16", "python-unused"):  # 正文、空行、已勾选、零个、多个、已勾选
            code, _ = self.add("--source", "#496", "--same", same)
            self.assertEqual((code, self.gh.edits), (2, []), same)

    def test_body_changed_meanwhile_stops_without_writing(self):
        code, out = self.add("--source", "#497", "--text", "守卫把合规写法拦下", gh=FakeGh(BODY, BODY + "\n- [ ] 别人加的"))
        self.assertEqual((code, self.gh.edits), (2, []))
        self.assertIn("期间", out)

    def test_overwritten_change_is_redone_from_the_latest_body(self):
        theirs = "- [ ] #8 · 2026-12-20 · 别人同时加的 · 轮空 0"
        overwritten = BODY + "\n" + theirs
        for args, mine in ((("add", "--source", "#497", "--text", "守卫把合规写法拦下"), "- [ ] #497 · "),
                           (("done", "--row", "BackpackDetail", "--note", "#530"), FLAKY[len("- [ ]"):] + " · #530"),
                           (("age", "--keep", "别人同时加的"), FLAKY[:-1] + "1")):
            with self.subTest(args[0]):
                if args[0] == "age":  # --keep 的行要在第一次读到的正文里
                    gh = FakeGh(overwritten, overwrites=[lambda body: overwritten])
                else:
                    gh = FakeGh(BODY, overwrites=[lambda body: overwritten])
                code, out = self.queue(*args, gh=gh)
                self.assertEqual((code, len(self.gh.edits)), (0, 2), out)
                self.assertIn(theirs, self.gh.bodies[0])
                self.assertEqual(self.gh.bodies[0].count(mine), 1)

    def test_someone_elses_later_change_is_not_a_lost_write(self):
        gh = FakeGh(BODY, overwrites=[lambda body: body + "\n- [ ] #8 · 2026-12-20 · 别人随后加的 · 轮空 0"])
        self.assertEqual(self.add("--source", "#497", "--text", "守卫把合规写法拦下", gh=gh)[0], 0)
        self.assertEqual(len(self.gh.edits), 1)

    def test_change_lost_three_times_or_half_kept_is_an_error(self):
        gh = FakeGh(BODY, overwrites=[lambda body: BODY] * 3)
        code, out = self.add("--source", "#497", "--text", "守卫把合规写法拦下", gh=gh)
        self.assertEqual((code, len(self.gh.edits)), (1, 3))
        self.assertIn("3 次", out)
        self.assertNotIn("新增：", out)

        # 只剩一部分时不重做：轮空会加两次
        code, out = self.queue("age", gh=FakeGh(BODY, overwrites=[lambda body: body.replace(FLAKY[:-1] + "1", FLAKY)]))
        self.assertEqual((code, len(self.gh.edits)), (1, 1))
        self.assertIn("一部分", out)

    def test_gh_failure_or_missing_text_or_list_is_an_error(self):
        self.assertEqual(self.add("--source", "#1", "--text", "x", gh=FakeGh(BODY, fail="view"))[0], 1)
        self.assertEqual(self.add("--source", "#1", "--text", "x", gh=FakeGh(BODY, fail="edit"))[0], 1)
        self.assertEqual(self.add("--source", "#1", "--text", "x", gh=FakeGh("没有清单小节"))[0], 2)
        self.assertEqual(self.add("--source", "#1")[0], 2)


if __name__ == "__main__":
    unittest.main()
