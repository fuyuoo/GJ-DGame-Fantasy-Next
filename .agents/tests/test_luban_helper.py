"""Luban helper: table registration and field edits on Excel sources."""

import contextlib
import datetime
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import sys
import unittest
from unittest import mock
import zipfile

import openpyxl
import openpyxl.styles
from openpyxl.worksheet.formula import ArrayFormula

from workflow_testing import REPO, TempProjectTestCase


REGISTRY_HEADER = ("##var", "full_name", "value_type", "read_schema_from_file", "input", "index",
                   "mode", "group", "comment", "tags", "output")


def load_helper_module():
    path = REPO / ".agents/skills/luban-dev/scripts/luban_helper.py"
    spec = importlib.util.spec_from_file_location("workflow_test_luban_helper", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class LubanHelperTests(TempProjectTestCase):
    def luban_helper(self, data_dir, cache_dir):
        return load_helper_module().LubanConfigHelper(str(data_dir), str(cache_dir))

    def test_named_sheet_schema_is_detected_and_registered(self):
        data = Path(self.tmp.name) / "Datas"
        (data / "Defines").mkdir(parents=True)
        registry = openpyxl.Workbook()
        sheet = registry.active
        sheet.append(["##var", "full_name", "value_type", "read_schema_from_file", "input"])
        sheet.append(["##", "名称", "类型", "是否读取", "输入"])
        registry.save(data / "Defines/__tables__.xlsx")
        registry.close()

        workbook = openpyxl.Workbook()
        workbook.active.title = "Default"
        named = workbook.create_sheet("Named")
        named.append(["##var", "Id"])
        named.append(["##type", "int"])
        named.append(["##", "ID"])
        workbook.save(data / "named.xlsx")
        workbook.close()

        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.add_table(
                "TbAudit", [{"name": "Id", "type": "int", "group": "c"}],
                input_file="named.xlsx", sheet_name="Named"))
        workbook = openpyxl.load_workbook(data / "Defines/__tables__.xlsx", data_only=True)
        self.assertTrue(workbook.active.cell(workbook.active.max_row, 4).value)
        workbook.close()

    def test_update_field_controls_multiline_type_rows(self):
        data = Path(self.tmp.name) / "Datas"
        (data / "Defines").mkdir(parents=True)
        registry = openpyxl.Workbook()
        registry.active.append(REGISTRY_HEADER)
        registry.active.append((None, "TbAudit", "Audit", True, "multi.xlsx"))
        registry.save(data / "Defines/__tables__.xlsx")
        registry.close()
        workbook_path = data / "multi.xlsx"
        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")

        def write_sheet():
            workbook = openpyxl.Workbook()
            sheet = workbook.active
            sheet.append(["##var", "StepParam", "Other"])
            sheet.append(["##type", "GuideStepParam?", "int"])
            sheet.append(["##type", "int", None])
            sheet.append(["##", "参数", "其他"])
            workbook.save(workbook_path)
            workbook.close()

        write_sheet()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.update_field("TbAudit", "StepParam", new_type="int"))
        workbook = openpyxl.load_workbook(workbook_path, data_only=True)
        self.assertEqual([workbook.active.cell(2, 2).value, workbook.active.cell(3, 2).value], ["int", None])
        workbook.close()

        write_sheet()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.update_field("TbAudit", "StepParam", new_type="int|string"))
        workbook = openpyxl.load_workbook(workbook_path, data_only=True)
        self.assertEqual([workbook.active.cell(2, 2).value, workbook.active.cell(3, 2).value], ["int", "string"])
        workbook.close()

        write_sheet()
        with contextlib.redirect_stdout(io.StringIO()):
            with self.assertRaisesRegex(ValueError, "需要 3 行 ##type"):
                helper.update_field("TbAudit", "StepParam", new_type="int|string|long")
        workbook = openpyxl.load_workbook(workbook_path, data_only=True)
        self.assertEqual(workbook.active.cell(2, 2).value, "GuideStepParam?")
        workbook.close()

    def test_enum_add_writes_named_sheet_and_comment_column(self):
        data = Path(self.tmp.name) / "Datas"
        (data / "Defines").mkdir(parents=True)
        enums = openpyxl.Workbook()
        enums.active.title = "通用"
        enums.create_sheet("二合")
        for sheet in enums.worksheets:
            sheet.append(["##var", "full_name", "flags", "unique", "group", "comment", "tags", "*items"])
            sheet.append(["##var", None, None, None, None, None, None, "name", "alias", "value", "comment", "tags"])
            sheet.append(["##", "全名", "位标记", "唯一", None, None, None, "枚举名", "别名", "值", "注释", None])
        enums.save(data / "Defines/__enums__.xlsx")
        enums.close()

        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")
        items = [{"name": "Manual", "value": 1, "alias": "手动"}, {"name": "Auto", "value": 2, "alias": "自动"}]
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertFalse(helper.add_enum("MergeEmitMode", items, "不存在"))
            self.assertTrue(helper.add_enum("MergeEmitMode", items, "二合", comment="发射方式"))

        workbook = openpyxl.load_workbook(data / "Defines/__enums__.xlsx", data_only=True)
        self.assertEqual(workbook["通用"].max_row, 3)
        merge = workbook["二合"]
        self.assertEqual([merge.cell(4, 2).value, merge.cell(4, 6).value, merge.cell(4, 7).value],
                         ["MergeEmitMode", "发射方式", None])
        workbook.close()

        enum = helper.get_enum("MergeEmitMode")
        self.assertEqual((enum["sheet"], enum["comment"]), ("二合", "发射方式"))
        self.assertEqual([item["name"] for item in enum["items"]], ["Manual", "Auto"])

        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.update_enum("MergeEmitMode", comment="棋子发射方式"))
        self.assertEqual(helper.get_enum("MergeEmitMode")["comment"], "棋子发射方式")

    def test_enum_add_item_keeps_comments_and_positions(self):
        data = Path(self.tmp.name) / "Datas"
        (data / "Defines").mkdir(parents=True)
        path = data / "Defines/__enums__.xlsx"
        blank = (None,) * 12
        mode = [(None, "EmitMode", False, True, None, "发射方式", None, "Manual", "手动", 1, "手动注释", None),
                (None,) * 7 + ("Auto", "自动", 2, "自动注释", None)]
        note = ("##", "分隔说明", *blank[2:])
        state = [(None, "CellState", False, True, "c", None, "格子", "Empty", "空格", 1, "空", None)]
        workbook = openpyxl.Workbook()
        for row in [("##var", "full_name"), ("##var",), ("##", "全名"), *mode, note, *state]:
            workbook.active.append(row)
        workbook.active.cell(5, 8).font = openpyxl.styles.Font(bold=True)
        workbook.save(path)
        workbook.close()
        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")

        def rows():
            book = openpyxl.load_workbook(path)
            values = list(book.active.iter_rows(min_row=4, max_col=12, values_only=True))
            bold = book.active.cell(6, 8).font.bold
            book.close()
            return values, bold

        with contextlib.redirect_stdout(io.StringIO()):
            self.assertTrue(helper.add_enum_item("EmitMode", "Timed", 3, "定时", "定时注释"))
            self.assertTrue(helper.add_enum_item("CellState", "Normal", 2))
        timed = (None,) * 7 + ("Timed", "定时", 3, "定时注释", None)
        normal = (None,) * 7 + ("Normal", None, 2, None, None)
        self.assertEqual(rows(), ([*mode, timed, note, *state, normal], True))

        before = path.read_bytes()
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            self.assertFalse(helper.add_enum_item("EmitMode", "Auto", 9))
            self.assertFalse(helper.add_enum_item("EmitMode", "Other", 3))
            self.assertFalse(helper.add_enum_item("没有", "Other", 3))
        self.assertIn("Auto 已存在", output.getvalue())
        self.assertIn("值 3 已被 Timed 使用", output.getvalue())
        self.assertEqual(path.read_bytes(), before)


class RegistryTestCase(TempProjectTestCase):
    """临时 Datas 目录加 __tables__.xlsx，经命令行入口运行 helper。"""

    COMMAND = "table"

    def setUp(self):
        super().setUp()
        cwd = os.getcwd()
        os.chdir(self.tmp.name)  # 命令行入口把 .luban_cache 建在当前目录
        self.addCleanup(os.chdir, cwd)
        self.data = Path(self.tmp.name) / "Datas"
        (self.data / "Defines").mkdir(parents=True)
        self.registry = self.data / "Defines/__tables__.xlsx"
        self.module = load_helper_module()

    def write_registry(self, *rows, blank_tail=0):
        workbook = openpyxl.Workbook()
        sheet = workbook.active
        sheet.append(REGISTRY_HEADER)
        sheet.append(("##", "全名", "记录类名", "从excel读取定义", "文件列表", "表id字段", "模式", "分组", "注释", None, "输出文件名"))
        for row in rows:
            sheet.append(row)
        last = sheet.max_row
        for row_num in range(last + 1, last + 1 + blank_tail):
            sheet.cell(row_num, 2).font = openpyxl.styles.Font(bold=True)  # 空白格式行
        workbook.save(self.registry)
        workbook.close()

    def run_helper(self, *args, command=None):
        """command 给出时代替类上的 COMMAND。"""
        output = io.StringIO()
        command = command or self.COMMAND
        argv = ["luban_helper.py", "--data-dir", str(self.data), *([command] if command else []), *args]
        with mock.patch.object(sys, "argv", argv), contextlib.redirect_stdout(output):
            code = self.module.main()
        return code, output.getvalue()

    def registry_rows(self):
        workbook = openpyxl.load_workbook(self.registry)
        rows = [list(row) for row in workbook.active.iter_rows(max_col=11, values_only=True)]
        workbook.close()
        return rows

    def write_sheet(self, relative, title, rows, max_column=None):
        """写单 Sheet 工作簿；max_column 给出时在第 1 行该列放一个空格式格（模拟 max_column 大于实际列数）。"""
        path = self.data / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        workbook = openpyxl.Workbook()
        sheet = workbook.active
        sheet.title = title
        for row in rows:
            sheet.append(row)
        if max_column:
            sheet.cell(1, max_column).font = openpyxl.styles.Font(bold=True)
        workbook.save(path)
        workbook.close()
        return path

    def cells(self, relative):
        workbook = openpyxl.load_workbook(self.data / relative)
        sheet = workbook.active
        values = {(cell.row, cell.column): cell.value for row in sheet.iter_rows() for cell in row
                  if cell.value is not None}
        workbook.close()
        return values

    def write_data(self, relative, sheets):
        """sheets: {Sheet 名: [(Id, Name), ...] 或 None（非 Luban Sheet）}"""
        path = self.data / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        workbook = openpyxl.Workbook()
        workbook.remove(workbook.active)
        for name, rows in sheets.items():
            sheet = workbook.create_sheet(name)
            if rows is None:
                sheet.append(["说明"])
                continue
            sheet.append(["##var", "Id", "Name"])
            sheet.append(["##type", "int", "string"])
            sheet.append(["##group", None, None])
            sheet.append(["##", "编号", "名称"])
            for row in rows:
                sheet.append([None, *row])
        workbook.save(path)
        workbook.close()
        return path

    def data_rows(self, relative, sheet_name=None):
        """Id、Name 两列非空的数据行（第 5 行起）。"""
        workbook = openpyxl.load_workbook(self.data / relative)
        sheet = workbook[sheet_name] if sheet_name else workbook.active
        rows = [tuple(row[1:3]) for row in sheet.iter_rows(min_row=5, values_only=True) if any(row[1:3])]
        workbook.close()
        return rows


class TableRegisterTests(RegistryTestCase):
    """`table register` / `table unregister` 只动 __tables__.xlsx 的登记行。"""

    FULL_ARGS = ("--value-type", "New", "--read-schema-from-file", "true", "--input", "二合/新表.xlsx",
                 "--index", "Id", "--mode", "", "--group", "c", "--comment", "新表", "--tags", "",
                 "--output", "")

    def test_register_idempotent(self):
        self.write_registry((None, "TbOld", "Old", True, "old.xlsx", None, None, None, "旧表", None, None))
        code, _ = self.run_helper("register", "TbNew", *self.FULL_ARGS)
        self.assertEqual(code, 0)
        before = self.registry.read_bytes()

        code, output = self.run_helper("register", "TbNew", *self.FULL_ARGS)

        self.assertEqual(code, 0)
        self.assertIn("已登记", output)
        self.assertEqual(self.registry.read_bytes(), before)
        self.assertEqual([row[1] for row in self.registry_rows()].count("TbNew"), 1)

    def test_register_conflict_lists_diff(self):
        self.write_registry((None, "TbNew", "New", True, "二合/新表.xlsx", "Id", None, "c", "新表", "group_by:Id", None))
        before = self.registry.read_bytes()

        code, output = self.run_helper("register", "TbNew", *self.FULL_ARGS[:-6], "--comment", "改过")

        self.assertNotEqual(code, 0)
        self.assertIn("comment", output)
        self.assertIn("tags", output)  # 没给出的列按空值比较
        self.assertNotIn("value_type", output)
        self.assertEqual(self.registry.read_bytes(), before)

    def test_register_update_overwrites(self):
        self.write_registry((None, "TbNew", "New", True, "二合/新表.xlsx", "Id", None, "c", "新表", "group_by:Id", "new_out"))

        code, _ = self.run_helper("register", "TbNew", "--comment", "改过", "--group", "s", "--update")

        self.assertEqual(code, 0)
        self.assertEqual(self.registry_rows()[2],
                         [None, "TbNew", "New", True, "二合/新表.xlsx", "Id", None, "s", "改过", "group_by:Id", "new_out"])

    def test_register_appends_after_last_non_empty(self):
        self.write_registry((None, "TbOld", "Old", True, "old.xlsx", None, None, None, "旧表", None, None),
                            blank_tail=20)

        code, _ = self.run_helper("register", "TbNew", *self.FULL_ARGS)

        self.assertEqual(code, 0)
        rows = self.registry_rows()
        self.assertEqual(rows[3][1:5], ["TbNew", "New", True, "二合/新表.xlsx"])
        self.assertTrue(all(value is None for row in rows[4:] for value in row))

    def test_register_skips_section_rows(self):
        self.write_registry((None, "TbOld", "Old", True, "old.xlsx", None, None, None, "旧表", None, None),
                            ("##", None, None, None, None, None, None, None, None, None, None),
                            ("##", "二合玩法", None, None, None, None, None, None, None, None, None),
                            (None, "TbSection", None, None, None, None, None, None, None, None, None),
                            blank_tail=5)

        code, _ = self.run_helper("register", "TbSection", *self.FULL_ARGS)

        self.assertEqual(code, 0)
        rows = self.registry_rows()
        self.assertEqual(rows[5][1:3], ["TbSection", None])  # 分区标题行原样保留
        self.assertEqual(rows[6][1:3], ["TbSection", "New"])
        code, _ = self.run_helper("register", "二合玩法", *self.FULL_ARGS)
        self.assertEqual(code, 0)
        self.assertEqual(self.registry_rows()[7][1], "二合玩法")

    def test_register_writes_group_and_output(self):
        self.write_registry()

        code, _ = self.run_helper("register", "TbNew", "--value-type", "New", "--input", "二合/新表.xlsx",
                                  "--group", "c", "--output", "merge_new")

        self.assertEqual(code, 0)
        row = self.registry_rows()[2]
        self.assertEqual((row[7], row[10]), ("c", "merge_new"))
        self.assertFalse((self.data / "二合").exists())

    def test_register_new_requires_value_type_and_input(self):
        self.write_registry()
        before = self.registry.read_bytes()

        code, output = self.run_helper("register", "TbNew", "--comment", "缺列")

        self.assertNotEqual(code, 0)
        self.assertIn("--value-type", output)
        self.assertEqual(self.registry.read_bytes(), before)

    def test_unregister(self):
        self.write_registry((None, "TbOld", "Old", True, "old.xlsx", None, None, None, "旧表", None, None),
                            (None, "TbKeep", "Keep", True, "keep.xlsx", None, None, None, "保留", None, None))
        source = openpyxl.Workbook()
        source.save(self.data / "old.xlsx")
        source.close()
        source_bytes = (self.data / "old.xlsx").read_bytes()

        code, _ = self.run_helper("unregister", "TbOld")

        self.assertEqual(code, 0)
        self.assertEqual([row[1] for row in self.registry_rows()[2:]], ["TbKeep"])
        self.assertEqual((self.data / "old.xlsx").read_bytes(), source_bytes)
        code, _ = self.run_helper("unregister", "TbOld")
        self.assertNotEqual(code, 0)

    def test_first_table_is_found_whatever_the_title_row_count(self):
        """标题行只有两行时第一张表在第 3 行；只有表名的分区标题行不是登记行。"""
        def row(name, file):
            return (None, name, "Old", True, file, *[None] * 6)

        def names():
            return [values[1] for values in self.registry_rows()[2:]]

        def run_ok(*args, command=None):
            code, output = self.run_helper(*args, command=command)
            self.assertEqual(code, 0, output)

        section = (None, "TbOld", *[None] * 9)
        for title_rows in ((), (("##", "说明"), section)):
            with self.subTest(title_rows=len(title_rows) + 2):
                extra = [item[1] for item in title_rows]
                self.write_registry(*title_rows, row("demo.TbOld", "TbOld.xlsx"), row("TbShare", "TbOld.xlsx"))
                self.write_data("TbOld.xlsx", {"Sheet": [(1, "一")]})
                run_ok("update", "TbOld", "--comment", "改过")
                self.assertEqual(self.registry_rows()[2 + len(extra)][8], "改过")
                run_ok("TbOld", "TbCopy", command="copy")
                self.assertEqual(names(), [*extra, "demo.TbOld", "TbShare", "TbCopy"])
                run_ok("TbOld", "TbNew", "--migrate-data", command="rename")
                self.assertEqual(names(), [*extra, "TbNew", "TbShare", "TbCopy"])
                self.assertEqual([values[4] for values in self.registry_rows()[2 + len(extra):]], ["TbNew.xlsx"] * 3)
                run_ok("delete", "TbNew")
                self.assertEqual(names(), [*extra, "TbShare", "TbCopy"])
                (self.data / "TbNew.xlsx").unlink()

    def test_table_add_registers_like_register(self):
        self.write_registry((None, "TbOld", "Old", True, "old.xlsx", None, None, None, "旧表", None, None),
                            blank_tail=10)

        code, _ = self.run_helper("add", "TbNew", "--fields", "Id:int:编号:c", "--input", "new.xlsx",
                                  "--output", "new_out")

        self.assertEqual(code, 0)
        row = self.registry_rows()[3]
        self.assertEqual((row[1], row[7], row[10]), ("TbNew", "c", "new_out"))
        self.assertTrue((self.data / "new.xlsx").is_file())
        before = self.registry.read_bytes()
        _, output = self.run_helper("add", "TbNew", "--fields", "Id:int:编号:c", "--input", "new.xlsx")
        self.assertIn("table register TbNew --update", output)
        self.assertEqual(self.registry.read_bytes(), before)


class RowKeyTests(RegistryTestCase):
    """`row add` / `update` / `delete` / `get` 按主键定位，覆盖多文件、多 Sheet 表。"""

    COMMAND = "row"

    def test_row_by_key(self):
        self.write_registry((None, "TbKey", "Key", True, "key.xlsx", "Id", None, None, None, None, None),
                            (None, "TbJoint", "Joint", True, "joint.xlsx", "Id+Name", None, None, None, None, None))
        self.write_data("key.xlsx", {"Sheet": [(3, "三"), (1, "一"), (2, "二")]})
        self.write_data("joint.xlsx", {"Sheet": [(1, "一")]})

        code, _ = self.run_helper("update", "TbKey", "--key", "1", "--data", '{"Name": "一改"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("key.xlsx"), [(3, "三"), (1, "一改"), (2, "二")])

        code, _ = self.run_helper("delete", "TbKey", "--key", "2", "--force")
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("key.xlsx"), [(3, "三"), (1, "一改")])

        before = (self.data / "key.xlsx").read_bytes()
        code, output = self.run_helper("update", "TbKey", "0", "--key", "3", "--data", '{"Name": "x"}')
        self.assertNotEqual(code, 0)
        self.assertIn("只能给出一个", output)
        code, _ = self.run_helper("delete", "TbKey", "0", "--key", "3", "--force")
        self.assertNotEqual(code, 0)
        code, output = self.run_helper("delete", "TbKey", "--key", "9", "--force")
        self.assertNotEqual(code, 0)
        self.assertIn("未找到", output)
        self.assertEqual((self.data / "key.xlsx").read_bytes(), before)

        joint_before = (self.data / "joint.xlsx").read_bytes()
        code, output = self.run_helper("update", "TbJoint", "--key", "1", "--data", '{"Name": "x"}')
        self.assertNotEqual(code, 0)
        self.assertIn("Id+Name", output)
        code, _ = self.run_helper("delete", "TbJoint", "--key", "1", "--force")
        self.assertNotEqual(code, 0)
        self.assertEqual((self.data / "joint.xlsx").read_bytes(), joint_before)

    def test_row_add_idempotent(self):
        self.write_registry((None, "TbKey", "Key", True, "key.xlsx", None, None, None, None, None, None))
        self.write_data("key.xlsx", {"Sheet": [(3, "三"), (1, "一")]})

        code, _ = self.run_helper("add", "TbKey", "--data", '{"Id": 2, "Name": "二"}')
        self.assertEqual(code, 0)
        before = (self.data / "key.xlsx").read_bytes()

        code, output = self.run_helper("add", "TbKey", "--data", '{"Id": 2, "Name": "二"}')
        self.assertEqual(code, 0)
        self.assertIn("跳过", output)
        self.assertEqual((self.data / "key.xlsx").read_bytes(), before)

        code, output = self.run_helper("add", "TbKey", "--data", '{"Id": 1, "Name": "壹"}')
        self.assertNotEqual(code, 0)
        self.assertIn("Name: 现有 '一' ≠ 给出 '壹'", output)
        self.assertEqual((self.data / "key.xlsx").read_bytes(), before)

        code, _ = self.run_helper("add", "TbKey", "--data", '{"Id": 1, "Name": "壹"}', "--update")
        self.assertEqual(code, 0)
        self.assertEqual(sorted(self.data_rows("key.xlsx")), [(1, "壹"), (2, "二"), (3, "三")])

    def test_null_clears_when_overwriting_by_key(self):
        self.write_registry((None, "TbKey", "Key", True, "key.xlsx", None, None, None, None, None, None))
        self.write_data("key.xlsx", {"Sheet": [(1, "一"), (2, "二")]})

        # --update 给出 null 时清空，重放不带 --update 的同一条判为已存在
        code, _ = self.run_helper("add", "TbKey", "--data", '{"Id": 1, "Name": null}', "--update")
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("key.xlsx"), [(1, None), (2, "二")])
        code, output = self.run_helper("add", "TbKey", "--data", '{"Id": 1, "Name": null}')
        self.assertEqual(code, 0)
        self.assertIn("已存在", output)

        code, _ = self.run_helper("update", "TbKey", "--key", "2", "--data", '{"Name": null}')
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("key.xlsx"), [(1, None), (2, None)])

    def test_row_multi_file(self):
        self.write_registry((None, "TbText", "Text", True, "通用/a.xlsx,二合/b.xlsx,二合/c.xlsx",
                             None, None, None, None, None, None))
        self.write_data("通用/a.xlsx", {"通用": [(1, "一")], "说明页": None, "#Other": [(1, "别表")],
                                       "道具": [(2, "二")]})
        self.write_data("二合/b.xlsx", {"棋子": [(3, "三")]})
        self.write_data("二合/c.xlsx", {"界面": [(4, "四")]})
        files = ("通用/a.xlsx", "二合/b.xlsx", "二合/c.xlsx")

        for key, name in ((1, "一"), (2, "二"), (3, "三"), (4, "四")):
            code, output = self.run_helper("get", "TbText", "--field", "Id", "--value", str(key))
            self.assertEqual(code, 0)
            self.assertIn(f'"Name": "{name}"', output)

        snapshot = {path: (self.data / path).read_bytes() for path in files}
        code, output = self.run_helper("add", "TbText", "--data", '{"Id": 2, "Name": "二"}')
        self.assertEqual(code, 0)
        self.assertIn("跳过", output)
        code, output = self.run_helper("add", "TbText", "--data", '{"Id": 3, "Name": "叁"}')
        self.assertNotEqual(code, 0)
        self.assertIn("二合/b.xlsx@棋子", output)
        for relative in ("--target 通用/a.xlsx", "--target 二合/d.xlsx@界面"):
            code, output = self.run_helper("add", "TbText", "--data", '{"Id": 5, "Name": "五"}', *relative.split())
            self.assertNotEqual(code, 0)
            self.assertIn("通用/a.xlsx@道具", output)  # 列出可选位置
        self.assertEqual({path: (self.data / path).read_bytes() for path in files}, snapshot)

        # 缺 --target：保持原写入位置（helper 解析到的文件）只加提示
        code, output = self.run_helper("add", "TbText", "--data", '{"Id": 5, "Name": "五"}')
        self.assertEqual(code, 0)
        self.assertIn("--target", output)
        self.assertEqual(self.data_rows("二合/c.xlsx"), [(4, "四"), (5, "五")])

        snapshot = {path: (self.data / path).read_bytes() for path in files}
        code, _ = self.run_helper("add", "TbText", "--data", '{"Id": 6, "Name": "六"}', "--target", "通用/a.xlsx@道具")
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("通用/a.xlsx", "道具"), [(2, "二"), (6, "六")])
        self.assertEqual(self.data_rows("通用/a.xlsx", "通用"), [(1, "一")])
        self.assertEqual(self.data_rows("通用/a.xlsx", "#Other"), [(1, "别表")])
        for path in files[1:]:
            self.assertEqual((self.data / path).read_bytes(), snapshot[path])
        # 登记表 input 列的 Sheet@文件 写法同样可用
        code, _ = self.run_helper("add", "TbText", "--data", '{"Id": 7, "Name": "七"}', "--target", "道具@通用/a.xlsx")
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("通用/a.xlsx", "道具"), [(2, "二"), (6, "六"), (7, "七")])

        # batch rows / import 在多位置表上只提示一次 --target
        rows = '[{"Id": 8, "Name": "八"}, {"Id": 9, "Name": "九"}, {"Id": 4, "Name": "四"}]'
        code, output = self.run_helper("rows", "TbText", "--data", rows, command="batch")
        self.assertEqual(code, 0)
        self.assertEqual(output.count("--target"), 1)
        (self.data / "rows.json").write_text(rows, encoding="utf-8")
        code, output = self.run_helper("TbText", str(self.data / "rows.json"), command="import")
        self.assertEqual(code, 0)
        self.assertEqual(output.count("--target"), 1)
        self.assertEqual(output.count("跳过"), 3)

        code, _ = self.run_helper("update", "TbText", "--key", "3", "--data", '{"Name": "叁"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("二合/b.xlsx"), [(3, "叁")])
        code, _ = self.run_helper("delete", "TbText", "--key", "1", "--force")
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("通用/a.xlsx", "通用"), [])

    def test_row_add_insert_uses_sheet_model(self):
        """智能插入按横表模型找行：`##` 注释行和空行不算数据，表尾 A 列独占的 `##` 行之后才追加。"""
        self.write_registry((None, "TbKey", "Key", True, "key.xlsx", None, None, None, None, None, None))
        self.write_sheet("key.xlsx", "Sheet", [("##var", "Id", "Name"), ("##type", "int", "string"),
                                               ("##group",), ("##", "编号", "名称"),
                                               (None, 1, "一"), ("##", "注", "中间注释"), (None, None, None),
                                               (None, 5, "五"), ("##",)], max_column=8)

        for key in (3, 9):
            code, output = self.run_helper("add", "TbKey", "--data", json.dumps({"Id": key, "Name": str(key)}))
            self.assertEqual(code, 0)
            self.assertIn(f"✓ 已添加数据行（ID: {key}）", output)

        workbook = openpyxl.load_workbook(self.data / "key.xlsx")
        rows = [row[:3] for row in workbook.active.iter_rows(min_row=5, values_only=True)]
        workbook.close()
        self.assertEqual(rows, [(None, 1, "一"), ("##", "注", "中间注释"), (None, None, None), (None, 3, "3"),
                                (None, 5, "五"), ("##", None, None), (None, 9, "9")])


class CommentColumnTests(RegistryTestCase):
    """`##` 开头的备注列可按列名写；不认识的键一律拒绝，不写任何格。"""

    COMMAND = "row"

    def setUp(self):
        super().setUp()
        self.write_registry((None, "TbNote", "Note", True, "note.xlsx", None, None, None, None, None, None))
        self.path = self.write_sheet("note.xlsx", "Sheet", [
            ("##var", "Id", "##备注", "Name"), ("##type", "int", None, "string"), ("##group",), ("##", "编号", None, "名称"),
            (None, 1, "旧备注", "一")])

    def rows(self):
        cells = self.cells("note.xlsx")
        return [tuple(cells.get((row, column)) for column in (2, 3, 4)) for row in range(5, 5 + 3) if (row, 2) in cells]

    def test_add_writes_the_comment_and_stays_idempotent(self):
        data = '{"Id": 2, "Name": "二", "##备注": "新"}'
        self.assertEqual(self.run_helper("add", "TbNote", "--data", data)[0], 0)
        self.assertEqual(self.rows(), [(1, "旧备注", "一"), (2, "新", "二")])
        code, output = self.run_helper("add", "TbNote", "--data", '{"Id": 1, "Name": "一"}')  # 没给出的备注列不比较
        self.assertEqual(code, 0)
        self.assertIn("跳过", output)
        code, output = self.run_helper("add", "TbNote", "--data", '{"Id": 1, "Name": "一", "##备注": "改"}')
        self.assertEqual(code, 1)
        self.assertIn("##备注: 现有 '旧备注' ≠ 给出 '改'", output)
        code, output = self.run_helper("rows", "TbNote", "--data", '[{"Id": 3, "##备注": "三"}]', command="batch")
        self.assertEqual((code, self.rows()[2]), (0, (3, "三", None)), output)

    def test_update_by_index_or_key_writes_only_the_comment(self):
        self.assertEqual(self.run_helper("update", "TbNote", "0", "--data", '{"##备注": "按索引"}')[0], 0)
        self.assertEqual(self.rows(), [(1, "按索引", "一")])
        self.assertEqual(self.run_helper("update", "TbNote", "--key", "1", "--data", '{"##备注": null}')[0], 0)
        self.assertEqual(self.rows(), [(1, None, "一")])

    def test_comment_columns_stay_out_of_fields_and_reads(self):
        self.assertNotIn("备注", self.run_helper("list", "TbNote", command="field")[1])
        self.assertNotIn("备注", self.run_helper("list", "TbNote")[1])

    def test_unknown_key_is_refused_without_writing(self):
        before = self.path.read_bytes()
        source = Path(self.tmp.name) / "rows.json"
        source.write_text('[{"Id": 2}, {"Id": 3, "Nmae": "三"}]', encoding="utf-8")
        for command, args in (
                ("row", ("add", "TbNote", "--data", '{"Id": 2, "Nmae": "二"}')),
                ("row", ("add", "TbNote", "--data", '{"Id": 2, "##备注2": "二"}')),
                ("row", ("add", "TbNote", "--update", "--data", '{"Id": 1, "Nmae": "二"}')),
                ("row", ("update", "TbNote", "0", "--data", '{"Name": "二", "Nmae": "二"}')),
                ("row", ("update", "TbNote", "--key", "1", "--data", '{"Name": "二", "Nmae": "二"}')),
                ("batch", ("rows", "TbNote", "--data", source.read_text(encoding="utf-8"))),
                ("import", ("TbNote", str(source)))):
            with self.subTest(command=command, args=args):
                code, output = self.run_helper(*args, command=command)
                self.assertEqual(code, 1, output)
                self.assertIn("不认识的键", output)
                self.assertEqual(self.path.read_bytes(), before)


class UpsertOutcomeTests(RegistryTestCase):
    """直接调用按主键 upsert 的函数：四种结果、null 清格、短数组只比给出的列；函数本身不打印。"""

    def setUp(self):
        super().setUp()
        self.write_registry((None, "TbKey", "Key", True, "key.xlsx", None, None, None, None, None, None),
                            (None, "TbMerge", "Merge", True, "TbMerge.xlsx", None, None, None, None, None, None))
        self.write_data("key.xlsx", {"Sheet": [(1, "一"), (2, "二")]})
        self.write_sheet("TbMerge.xlsx", "界面文本", ArrayContinuationTests.MERGE, max_column=11)
        self.helper = self.module.LubanConfigHelper(str(self.data), str(Path(self.tmp.name) / ".luban_cache"))

    def upsert(self, table, data, update=False, lang=None):
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            outcome = self.helper._upsert_row(self.helper._locate(table), data, update, lang)
        self.assertEqual(output.getvalue(), "")
        return outcome

    def test_four_outcomes(self):
        before = (self.data / "key.xlsx").read_bytes()
        outcome = self.upsert("TbKey", {"Id": 1, "Name": "一"})
        self.assertEqual((outcome.kind, outcome.key_text, outcome.where), ("skipped", "Id=1", "key.xlsx@Sheet 第 5 行"))
        outcome = self.upsert("TbKey", {"Id": 2, "Name": "贰"})
        self.assertEqual((outcome.kind, outcome.diffs), ("conflict", [("Name", "二", "贰")]))
        self.assertEqual((self.data / "key.xlsx").read_bytes(), before)

        outcome = self.upsert("TbKey", {"Id": 2, "Name": "贰"}, update=True)
        self.assertEqual((outcome.kind, outcome.where, outcome.written), ("updated", "key.xlsx@Sheet 第 6 行", ["Id", "Name"]))
        self.assertEqual(self.upsert("TbKey", {"Id": 3, "Name": "三"}).kind, "appended")
        self.assertEqual(self.data_rows("key.xlsx"), [(1, "一"), (2, "贰"), (3, "三")])

    def test_null_clears_and_short_array(self):
        outcome = self.upsert("TbKey", {"Id": 1, "Name": None}, update=True)
        self.assertEqual((outcome.kind, outcome.written), ("updated", ["Id", "Name"]))
        self.assertEqual(self.data_rows("key.xlsx"), [(1, None), (2, "二")])
        self.assertEqual(self.upsert("TbKey", {"Id": 1, "Name": None}).kind, "skipped")

        # 已有 ["背包", "Backpack"]：短数组只比首列；首列不同只报这一列
        self.assertEqual(self.upsert("TbMerge", {"ID": 1, "Content": ["背包"]}).kind, "skipped")
        outcome = self.upsert("TbMerge", {"ID": 1, "Content": ["书包"]})
        self.assertEqual((outcome.kind, outcome.diffs), ("conflict", [("Content[中国]", "背包", "书包")]))

    def test_write_errors_raise(self):
        self.write_data("key.xlsx", {"Sheet": [(1, "一"), (1, "壹")]})
        with self.assertRaisesRegex(self.module.RowWriteError, "Id=1 出现在 2 处"):
            self.upsert("TbKey", {"Id": 1, "Name": "一"})
        with self.assertRaisesRegex(self.module.RowWriteError, "超过"):
            self.upsert("TbMerge", {"ID": 3, "Content": ["a", "b", "c"]})


class BeanFieldsTests(RegistryTestCase):
    """`bean add --fields` 简写只在括号外的逗号处切分；Bean 与字段的分组、字段增改删写完读回一致。"""

    COMMAND = "bean"
    OLD = (None, "Old", None, 1, None, "旧", None, "c", "标签", "X", "横坐标", "int", "s", "横", "t1", "v1")

    def write_beans(self, *rows):
        blank = (None,) * 8
        return self.write_sheet("Defines/__beans__.xlsx", "Sheet1", [
            ("##var", "full_name", "parent", "valueType", "sep", "alias", "comment", "group", "tags", "*fields"),
            ("##var", *blank, "name", "alias", "type", "group", "comment", "tags", "variants"),
            ("##", "全名"), *rows])

    def bean_rows(self):
        """Bean 表第 4 行起的原始内容，按现有布局取 16 列，去掉表尾空行。"""
        workbook = openpyxl.load_workbook(self.data / "Defines/__beans__.xlsx")
        rows = list(workbook.active.iter_rows(min_row=4, max_col=16, values_only=True))
        workbook.close()
        while rows and not any(rows[-1]):
            rows.pop()
        return rows

    def bean(self, name):
        return json.loads(self.run_ok("get", name))

    def fields(self, name):
        return [(f["name"], f["type"], f["group"], f["comment"]) for f in self.bean(name)["fields"]]

    def run_ok(self, *args):
        code, output = self.run_helper(*args)
        self.assertEqual(code, 0, output)
        return output

    def test_bean_group_and_field_commands_round_trip(self):
        blank = (None,) * 16
        note = ("##", None, *(None,) * 7, "说明", *(None,) * 6)
        tail = (None, "mod.Tail", *(None,) * 7, "T", None, "int", None, None, None, None)
        self.write_beans(self.OLD, blank, note, tail)

        output = self.run_ok("add", "Gift", "--group", "c", "--fields", "Level:int:等级,Rate:int:万分比:s")
        self.assertIn("客户端（Level）；两端都不导（Rate）", output)
        self.assertEqual(self.bean("Gift")["group"], "c")
        output = self.run_ok("update", "Gift", "--group", "")
        self.assertIn("客户端和服务端（Level）；服务端（Rate）", output)
        self.assertEqual(self.bean("Gift")["group"], "")
        self.assertIn("导出到: 服务端", self.run_ok("add", "Empty", "--group", "s", "--fields", "[]"))
        self.assertIn("导出到: 客户端和服务端", self.run_ok("update", "Empty", "--group", "cs"))
        self.assertEqual(self.bean("Empty")["group"], "c,s")
        others = self.bean_rows()[4:]

        # 加：写在该 Bean 最后一个字段之后；不写分组时沿用全部字段一致的分组，再受 Bean 的分组限制
        self.assertIn("两端都不导", self.run_ok("field", "add", "Old", "Y", "int", "--comment", "竖"))
        self.run_ok("field", "add", "Old", "Z", "list,int", "--group", "c", "--comment", "深", "--alias", "深度")
        self.assertIn("导出到: 客户端", self.run_ok("field", "add", "Old", "W", "int"))
        self.assertEqual(self.fields("Old"), [("X", "int", "s", "横"), ("Y", "int", "s", "竖"),
                                              ("Z", "list,int", "c", "深"), ("W", "int", "", "")])
        self.assertEqual(self.bean("Old")["fields"][2]["alias"], "深度")

        # 改：只动给出的几项，空串清掉分组
        self.assertIn("导出到: 客户端", self.run_ok("field", "update", "Old", "Y", "--new-name", "Height", "--type",
                                                    "float", "--group", "", "--comment", "高"))
        self.run_ok("field", "update", "Old", "Z", "--comment", "")
        self.assertEqual(self.fields("Old")[1:3], [("Height", "float", "", "高"), ("Z", "list,int", "c", "")])

        # 删：定义行上的首个字段删掉后由下一个顶上，Bean 自己的列和其他行都不变
        self.run_ok("field", "delete", "Old", "Z", "--force")
        self.run_ok("field", "delete", "Old", "X", "--force")
        self.assertEqual(self.bean_rows()[:4], [(*self.OLD[:9], "Height", None, "float", None, "高", None, None),
                                                (None,) * 9 + ("W", None, "int", None, None, None, None), blank, note])
        for name in ("Height", "W"):
            self.run_ok("field", "delete", "Old", name, "--force")
        self.assertEqual(self.bean_rows()[:3], [(*self.OLD[:9], *(None,) * 7), blank, note])
        self.run_ok("field", "add", "Old", "X", "int")
        self.assertEqual(self.bean_rows()[0], (*self.OLD[:9], "X", None, "int", None, None, None, None))
        self.assertEqual(self.bean_rows()[3], tail)
        self.assertEqual(self.bean_rows()[4:], others)

    def test_broken_bean_field_commands_write_nothing(self):
        path = self.write_beans(self.OLD, (None,) * 9 + ("Y", None, "int", None, None, None, None))
        before = path.read_bytes()
        for args, notice in ((("add", "None", "Z", "int"), "未找到 Bean"), (("add", "Old", "Y", "int"), "已存在"),
                             (("add", "Old", "", "int"), "缺少名字"), (("add", "Old", "Z", " "), "缺少类型"),
                             (("update", "None", "X", "--type", "int"), "未找到 Bean"),
                             (("update", "Old", "Z", "--type", "int"), "未找到字段"),
                             (("update", "Old", "X"), "没有指定"), (("update", "Old", "X", "--type", ""), "缺少类型"),
                             (("update", "Old", "X", "--new-name", " "), "缺少名字"),
                             (("update", "Old", "X", "--new-name", "Y"), "已存在"),
                             (("delete", "None", "X", "--force"), "未找到 Bean"),
                             (("delete", "Old", "Z", "--force"), "未找到字段")):
            with self.subTest(args):
                code, output = self.run_helper("field", *args)
                self.assertEqual(code, 1, output)
                self.assertIn(notice, output)
                self.assertEqual(path.read_bytes(), before)
        with mock.patch("builtins.input", return_value="no"):
            self.assertEqual(self.run_helper("field", "delete", "Old", "X")[0], 1)
        self.assertEqual(path.read_bytes(), before)
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as stop:
            self.run_helper("field")
        self.assertEqual(stop.exception.code, 2)

    def test_bean_delete_keeps_the_section_row_before_the_next_bean(self):
        section = ("##", "分区二", *[None] * 14)
        note = ("##", None, *[None] * 7, "说明", *[None] * 6)
        two = (None, "Two", *[None] * 7, "T", None, "int", None, None, None, None)
        extra = (*[None] * 9, "Y", None, "int", None, None, None, None)
        self.write_beans(self.OLD, note, extra, (None,) * 16, section, two)
        self.run_ok("delete", "Old", "--force")
        self.assertEqual(self.bean_rows(), [section, two])

    def test_fields_keep_bracketed_commas_and_group(self):
        self.write_beans(self.OLD)

        code, _ = self.run_helper("add", "Gift", "--fields",
                                  "Level:int#range=[0,255]:等级:c,Rate:(int#range=[0,10000]):万分比,Name:string:名称")
        self.assertEqual(code, 0)
        _, output = self.run_helper("get", "Gift")
        self.assertEqual([(f["name"], f["type"], f["comment"], f["group"]) for f in json.loads(output)["fields"]],
                         [("Level", "int#range=[0,255]", "等级", "c"), ("Rate", "(int#range=[0,10000])", "万分比", ""),
                          ("Name", "string", "名称", "")])
        _, output = self.run_helper("get", "Old")
        bean = json.loads(output)
        self.assertEqual((bean["group"], bean["fields"][0]["group"]), ("c", "s"))


class VerticalLayoutTests(RegistryTestCase):
    """竖表（mode=one）按工程现有版式生成与读取；--key 是字段名，只改值列。"""

    COMMAND = None
    HEADER = [("##column#var", "##type", None, "##group", "##"), (None, None, "具体参数", None, "描述")]

    def test_table_add_vertical_matches_project_layout(self):
        self.write_registry()
        fields = '[{"name": "MaxLevel", "type": "int#range=[1,]", "comment": "最高等级", "group": "c"},' \
                 ' {"name": "Prices", "type": "(list#sep=;),int", "comment": "价格", "group": "c"}]'

        code, _ = self.run_helper("table", "add", "TbSingle", "--fields", fields,
                                  "--input", "二合/单例配置表.xlsx", "--vertical")

        self.assertEqual(code, 0)
        workbook = openpyxl.load_workbook(self.data / "二合/单例配置表.xlsx")
        self.assertEqual(workbook.sheetnames, ["单例配置表"])
        rows = list(workbook.active.iter_rows(values_only=True))
        workbook.close()
        self.assertEqual(rows, [*self.HEADER, ("MaxLevel", "int#range=[1,]", 0, "c", "最高等级"),
                                ("Prices", "(list#sep=;),int", None, "c", "价格")])
        row = self.registry_rows()[2]
        self.assertEqual((row[1], row[4], row[6]), ("TbSingle", "二合/单例配置表.xlsx", "one"))

    def write_vertical(self):
        self.write_registry((None, "TbSingle", "Single", True, "single.xlsx", None, "one", None, None, None, None))
        return self.write_sheet("single.xlsx", "single", [
            *self.HEADER,
            ("Level", "int#range=[0,]", 5, None, "等级"),
            ("Ids", "(list#sep=;),int#ref=TbX", "1;2", None, "引用"),
            ("Arr", "(array#sep=;),int", "3;4", "c", "数组"),
        ])

    def test_vertical_read(self):
        self.write_vertical()

        code, output = self.run_helper("field", "list", "TbSingle")

        self.assertEqual(code, 0)
        fields = json.loads(output)
        self.assertEqual([(f["name"], f["type"], f["value"], f["comment"]) for f in fields], [
            ("Level", "int#range=[0,]", 5, "等级"),
            ("Ids", "(list#sep=;),int#ref=TbX", "1;2", "引用"),
            ("Arr", "(array#sep=;),int", "3;4", "数组"),
        ])
        code, output = self.run_helper("row", "get", "TbSingle", "--field", "Arr", "--value", "-")
        self.assertEqual(json.loads(output), {"name": "Arr", "type": "(array#sep=;),int", "comment": "数组",
                                              "group": "c", "value": "3;4"})

        # Luban 原生的 ##column / ##vertical 同样按行 1 标记定列；日期值输出为 ISO 文本
        for marker in ("##column", "##vertical"):
            self.write_sheet("single.xlsx", "single", [(marker, "##type", None, "##group", "##"),
                                                       ("Day", "datetime", datetime.date(2026, 12, 15), None, "日期")])
            _, output = self.run_helper("field", "list", "TbSingle")
            self.assertEqual([(f["name"], f["value"], f["comment"]) for f in json.loads(output)],
                             [("Day", "2026-12-15 00:00:00", "日期")], marker)

    def test_vertical_row_commands(self):
        self.write_vertical()
        before = self.cells("single.xlsx")

        code, _ = self.run_helper("row", "update", "TbSingle", "--key", "Level", "--data", '{"value": 7}')
        self.assertEqual(code, 0)
        code, _ = self.run_helper("row", "update", "TbSingle", "--key", "Ids", "--data", '{"Ids": "9"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.cells("single.xlsx"), {**before, (3, 3): 7, (4, 3): "9"})

        changed = (self.data / "single.xlsx").read_bytes()
        for args in (("row", "update", "TbSingle", "--key", "Level", "--data", '{"type": "long"}'),
                     ("row", "update", "TbSingle", "0", "--data", '{"Level": 1}'),
                     ("row", "update", "TbSingle", "--key", "Missing", "--data", '{"value": 1}')):
            code, _ = self.run_helper(*args)
            self.assertNotEqual(code, 0, args)
        for args in (("row", "add", "TbSingle", "--data", '{"Level": 1}'),
                     ("row", "delete", "TbSingle", "--key", "Level", "--force")):
            code, output = self.run_helper(*args)
            self.assertNotEqual(code, 0, args)
            self.assertIn("field add", output)
            self.assertIn("field delete", output)
        self.assertEqual((self.data / "single.xlsx").read_bytes(), changed)

        self.run_helper("field", "add", "TbSingle", "Extra", "--type", "int", "--comment", "新增", "--group", "s")
        self.assertEqual(self.cells("single.xlsx")[(6, 1)], "Extra")
        self.assertEqual([self.cells("single.xlsx").get((6, col)) for col in range(2, 6)], ["int", None, "s", "新增"])
        self.run_helper("field", "delete", "TbSingle", "Ids", "--force")
        _, output = self.run_helper("field", "list", "TbSingle")
        self.assertEqual([f["name"] for f in json.loads(output)], ["Level", "Arr", "Extra"])

    def test_vertical_group_is_blank_unless_given(self):
        """没写分组的字段留空；--fields 或 --groups 给了才写。"""
        self.write_registry()
        self.run_helper("table", "add", "TbSingle", "--fields", "Level:int:等级,Name:string:名称:c",
                        "--input", "single.xlsx", "--vertical")
        self.run_helper("field", "add", "TbSingle", "Icon", "--type", "string")
        _, output = self.run_helper("field", "list", "TbSingle")
        self.assertEqual([(f["name"], f["group"]) for f in json.loads(output)],
                         [("Level", None), ("Name", "c"), ("Icon", None)])

        self.run_helper("table", "add", "TbOther", "--fields", "Level:int:等级,Name:string:名称:c",
                        "--input", "other.xlsx", "--groups", "c,s", "--vertical")
        _, output = self.run_helper("field", "list", "TbOther")
        self.assertEqual([f["group"] for f in json.loads(output)], ["c,s", "c"])

    def test_vertical_field_update(self):
        self.write_vertical()
        before = self.cells("single.xlsx")

        self.run_helper("field", "update", "TbSingle", "Arr", "--group", "")
        cells = {key: value for key, value in self.cells("single.xlsx").items() if value is not None}
        self.assertEqual(cells, {key: value for key, value in before.items() if value is not None and key != (5, 4)})

        self.run_helper("field", "update", "TbSingle", "Level", "--new-name", "Lv", "--type", "long",
                        "--comment", "级", "--group", "s")
        self.assertEqual([self.cells("single.xlsx").get((3, col)) for col in range(1, 6)], ["Lv", "long", 5, "s", "级"])

        changed = (self.data / "single.xlsx").read_bytes()
        _, output = self.run_helper("field", "update", "TbSingle", "Missing", "--group", "c")
        self.assertIn("未找到字段 'Missing'", output)
        for args, notice in ((("update", "TbSingle", "Lv", "--new-name", "Arr"), "'Arr' 已存在"),
                             (("update", "TbSingle", "Lv"), "没有指定"),
                             (("update", "TbSingle", "Lv", "--new-name", ""), "新字段名"),
                             (("add", "TbSingle", "Extra"), "缺少类型")):
            code, output = self.run_helper("field", *args)
            self.assertEqual(code, 1, args)
            self.assertIn(notice, output)
        self.assertEqual((self.data / "single.xlsx").read_bytes(), changed)
        _, output = self.run_helper("field", "update", "TbSingle", "Lv", "--group", "c")
        self.assertIn("导出到: 客户端", output)

        # 没有 ##group 列时说明原因，不当成改好了
        self.write_sheet("single.xlsx", "single", [("##column", "##type", None, "##"), ("Level", "int", 5, "等级")])
        _, output = self.run_helper("field", "update", "TbSingle", "Level", "--group", "c")
        self.assertIn("##group", output)
        self.assertNotIn("已修改", output)


class ArrayContinuationTests(RegistryTestCase):
    """数组字段的横向续列：列范围、语言名、整组与按语言列写入。"""

    COMMAND = "row"

    # 二合式：一行注释、一行语言名；通用式：注释、序号行、语言名行；无语言行：只有序号行
    MERGE = [("##var", "ID", "ArgNum", "##备注", "Content"),
             ("##type", "int", "int", None, "array,string"),
             ("##group",),
             ("##", "文本ID", "参数数量", None, "内容"),
             ("##", None, None, "备注", "中国", "欧美"),
             (None, 1, None, "标题", "背包", "Backpack"),
             (None, 2, 1, None, "{0}个", None)]
    COMMON = [("##var", "ID", "ArgNum", "##备注", "Content"),
              ("##type", "int", "int", None, "array,string"),
              ("##group",),
              ("##", "文本ID", "参数数量", None, "内容"),
              ("##", None, None, None, "0", "1", "2"),
              ("##", None, None, "备注", "中国", "欧美", "日本"),
              (None, 1, None, None, "天", "Day", None)]
    INDEXED = [("##var", "ID", "Content", None, None, "Next"),
               ("##type", "int", "array,string", None, None, "int"),
               ("##", "文本ID", "内容", None, None, "下一个"),
               ("##", None, 0, 1, None, None),
               (None, 1, "一", "one", None, 5)]

    def setUp(self):
        super().setUp()
        self.write_registry(*[(None, name, name[2:], True, f"{name}.xlsx", None, None, None, None, None, None)
                              for name in ("TbMerge", "TbCommon", "TbIndexed")])
        self.write_sheet("TbMerge.xlsx", "界面文本", self.MERGE, max_column=11)
        self.write_sheet("TbCommon.xlsx", "通用文本", self.COMMON, max_column=41)
        self.write_sheet("TbIndexed.xlsx", "Sheet", self.INDEXED, max_column=20)

    def content_field(self, table):
        _, output = self.run_helper("list", table, command="field")
        return next(f for f in json.loads(output) if f["name"] == "Content")

    def test_field_list_reports_columns_and_langs(self):
        self.assertEqual({key: self.content_field("TbMerge")[key] for key in ("columns", "langs")},
                         {"columns": "E:F", "langs": ["中国", "欧美"]})
        self.assertEqual({key: self.content_field("TbCommon")[key] for key in ("columns", "langs")},
                         {"columns": "E:G", "langs": ["中国", "欧美", "日本"]})
        self.assertEqual({key: self.content_field("TbIndexed")[key] for key in ("columns", "langs")},
                         {"columns": "C:D", "langs": ["0", "1"]})

    def test_row_get_returns_all_lang_columns(self):
        _, output = self.run_helper("get", "TbMerge", "--field", "ID", "--value", "1")
        self.assertEqual(json.loads(output)["Content"], ["背包", "Backpack"])
        _, output = self.run_helper("get", "TbCommon", "--field", "ID", "--value", "1")
        self.assertEqual(json.loads(output)["Content"], ["天", "Day", None])
        _, output = self.run_helper("get", "TbIndexed", "--field", "ID", "--value", "1")
        self.assertEqual(json.loads(output), {"ID": 1, "Content": ["一", "one"], "Next": 5})

    def test_lang_writes_one_column(self):
        before = self.cells("TbMerge.xlsx")

        code, _ = self.run_helper("update", "TbMerge", "--key", "2", "--lang", "1", "--data", '{"Content": "{0} pcs"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.cells("TbMerge.xlsx"), {**before, (7, 6): "{0} pcs"})
        code, _ = self.run_helper("update", "TbMerge", "--key", "1", "--lang", "欧美", "--data", '{"Content": "Bag"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.cells("TbMerge.xlsx"), {**before, (7, 6): "{0} pcs", (6, 6): "Bag"})

        code, _ = self.run_helper("update", "TbCommon", "--key", "1", "--data", '{"Content": ["日", "Day", "日"]}')
        self.assertEqual(code, 0)
        _, output = self.run_helper("get", "TbCommon", "--field", "ID", "--value", "1")
        self.assertEqual(json.loads(output)["Content"], ["日", "Day", "日"])

    def test_out_of_range_rejected(self):
        before = (self.data / "TbMerge.xlsx").read_bytes()
        for args, message in (
                (("update", "TbMerge", "--key", "1", "--lang", "2", "--data", '{"Content": "x"}'), "E:F"),
                (("update", "TbMerge", "--key", "1", "--lang", "日本", "--data", '{"Content": "x"}'), "E:F"),
                (("update", "TbMerge", "--key", "1", "--data", '{"Content": ["a", "b", "c"]}'), "超过"),
                (("update", "TbMerge", "0", "--data", '{"Content": ["a", "b", "c"]}'), "超过"),
                (("update", "TbMerge", "--key", "1", "--lang", "0", "--data", '{"ArgNum": 3}'), "--lang"),
                (("add", "TbMerge", "--data", '{"ID": 3, "Content": ["a", "b", "c"]}'), "超过"),
                (("add", "TbMerge", "--lang", "5", "--data", '{"ID": 3, "Content": "x"}'), "E:F")):
            code, output = self.run_helper(*args)
            self.assertNotEqual(code, 0, args)
            self.assertIn(message, output, args)
        self.assertEqual((self.data / "TbMerge.xlsx").read_bytes(), before)

    def test_row_add_compares_all_lang_columns(self):
        code, _ = self.run_helper("add", "TbMerge", "--data", '{"ID": 3, "Content": ["你好", "Hi"]}')
        self.assertEqual(code, 0)
        _, output = self.run_helper("get", "TbMerge", "--field", "ID", "--value", "3")
        self.assertEqual(json.loads(output)["Content"], ["你好", "Hi"])
        before = (self.data / "TbMerge.xlsx").read_bytes()

        code, output = self.run_helper("add", "TbMerge", "--data", '{"ID": 3, "Content": ["你好", "Hi"]}')
        self.assertEqual(code, 0)
        self.assertIn("跳过", output)
        code, output = self.run_helper("add", "TbMerge", "--lang", "1", "--data", '{"ID": 3, "Content": "Hi"}')
        self.assertEqual(code, 0)
        self.assertIn("跳过", output)
        code, output = self.run_helper("add", "TbMerge", "--data", '{"ID": 3, "Content": ["你好", "Hey"]}')
        self.assertNotEqual(code, 0)
        self.assertIn("Content[欧美]: 现有 'Hi' ≠ 给出 'Hey'", output)
        self.assertNotIn("Content[中国]", output)
        self.assertEqual((self.data / "TbMerge.xlsx").read_bytes(), before)

        # 短数组只写、只比给出的前几列，其余语言列不变
        code, output = self.run_helper("add", "TbMerge", "--data", '{"ID": 3, "Content": ["你好"]}')
        self.assertEqual(code, 0)
        self.assertIn("跳过", output)
        code, _ = self.run_helper("add", "TbMerge", "--data", '{"ID": 3, "Content": ["您好"]}', "--update")
        self.assertEqual(code, 0)
        code, _ = self.run_helper("update", "TbCommon", "--key", "1", "--data", '{"Content": ["日"]}')
        self.assertEqual(code, 0)
        _, output = self.run_helper("get", "TbMerge", "--field", "ID", "--value", "3")
        self.assertEqual(json.loads(output)["Content"], ["您好", "Hi"])
        _, output = self.run_helper("get", "TbCommon", "--field", "ID", "--value", "1")
        self.assertEqual(json.loads(output)["Content"], ["日", "Day", None])

    def test_list_export_query_keep_first_column(self):
        """row list / export / query 的数组字段仍输出首列字符串；export → import 往返不改表。"""
        _, output = self.run_helper("list", "TbMerge")
        self.assertEqual([row["Content"] for row in json.loads(output)], ["背包", "{0}个"])
        _, output = self.run_helper("query", "TbMerge", "--conditions", '{"ID": 1}')
        self.assertEqual(json.loads(output)[0]["Content"], "背包")
        exported = Path(self.tmp.name) / "merge.json"
        code, _ = self.run_helper("TbMerge", "--output", str(exported), command="export")
        self.assertEqual(code, 0)
        self.assertEqual([row["Content"] for row in json.loads(exported.read_text(encoding="utf-8"))["rows"]],
                         ["背包", "{0}个"])
        before = (self.data / "TbMerge.xlsx").read_bytes()
        code, output = self.run_helper("TbMerge", str(exported), command="import")
        self.assertEqual(code, 0)
        self.assertEqual(output.count("跳过"), 2)
        self.assertEqual((self.data / "TbMerge.xlsx").read_bytes(), before)

    def test_field_commands_after_merged_header(self):
        """表头 E1:K1–E4:K4 合并（项目文本表的写法）：field add 落在合并区之后，其余字段命令能找到它。"""
        path = self.data / "TbMerge.xlsx"
        workbook = openpyxl.load_workbook(path)
        for row in range(1, 5):
            workbook.active.merge_cells(start_row=row, start_column=5, end_row=row, end_column=11)
        workbook.save(path)
        workbook.close()

        def header():
            book = openpyxl.load_workbook(path)
            sheet = book.active
            result = ([sheet.cell(1, col).value for col in range(5, 13)], sorted(map(str, sheet.merged_cells.ranges)))
            book.close()
            return result

        merges = ["E1:K1", "E2:K2", "E3:K3", "E4:K4"]
        for args, name in ((("add", "TbMerge", "Extra", "--type", "int"), "Extra"),
                           (("update", "TbMerge", "Extra", "--comment", "新增"), "Extra"),
                           (("disable", "TbMerge", "Extra"), "##Extra"),
                           (("enable", "TbMerge", "Extra"), "Extra"),
                           (("delete", "TbMerge", "Extra", "--force"), None)):
            code, output = self.run_helper(*args, command="field")
            self.assertEqual(code, 0, args)
            self.assertNotIn("错误", output, args)
            self.assertEqual(header(), (["Content", *[None] * 6, name], merges), args)


class FieldStructureTests(RegistryTestCase):
    """横表字段增删改：表头合并区跟着列走，多列字段整块处理，保存前回读核对。"""

    COMMAND = "field"
    # 文本表版式：Content 占 E:K，只有前两列有语言名；其后还有一个单列字段
    TEXT = [("##var", "ID", "ArgNum", "##备注", "Content", *[None] * 6, "Tail"),
            ("##type", "int", "int", None, "array,string", *[None] * 6, "int"),
            ("##group",),
            ("##", "文本ID", "参数数量", None, "内容", *[None] * 6, "尾"),
            ("##", None, None, "备注", "中国", "欧美"),
            (None, 1, 0, "标题", "背包", "Backpack", *[None] * 5, 9)]
    # 引导表版式：两个相邻的多列字段，第二行 ##type 给子列类型
    GUIDE = [("##var", "Id", "Param", None, None, "Pos", None, "Name"),
             ("##type", "int", "GuideStepParam?", None, None, "Pos", None, "string"),
             ("##type", None, "int", "string", "string", "float", "float", None),
             ("##", "编号", "参数", "参数1", "参数2", "X", "Y", "名称"),
             ("##group", "c", "c", "c", "c", "c", "c", "c"),
             (None, 1, 0, "a", "b", 1.5, 2.5, "一")]
    PLAIN = [("##var", "Id", "Name", "Level"), ("##type", "int", "string", "int"),
             ("##group", "c", "c", "c"), ("##", "编号", "名称", "等级"), (None, 1, "一", 5)]

    def setUp(self):
        super().setUp()
        self.write_registry(*[(None, name, name[2:], True, f"{name}.xlsx", None, None, None, None, None, None)
                              for name in ("TbText", "TbGuide", "TbPlain")])
        self.write_merged("TbText", self.TEXT, [f"E{row}:K{row}" for row in range(1, 5)])
        self.write_merged("TbGuide", self.GUIDE, ["C1:E1", "C2:E2", "F1:G1", "F2:G2"])
        self.write_merged("TbPlain", self.PLAIN, [])

    def write_merged(self, table, rows, merges):
        path = self.write_sheet(f"{table}.xlsx", "表", rows)
        workbook = openpyxl.load_workbook(path)
        for area in merges:
            workbook.active.merge_cells(area)
        workbook.save(path)
        workbook.close()

    def edit_sheet_xml(self, table, pattern, replacement):
        """改工作表 XML，造出 openpyxl 自己写不出的内容（盖住字段名的合并区、带缓存值的公式）。"""
        path = self.data / f"{table}.xlsx"
        with zipfile.ZipFile(path) as source:
            parts = {name: source.read(name) for name in source.namelist()}
        text, count = re.subn(pattern, replacement, parts["xl/worksheets/sheet1.xml"].decode("utf-8"))
        self.assertEqual(count, 1)
        parts["xl/worksheets/sheet1.xml"] = text.encode("utf-8")
        with zipfile.ZipFile(path, "w") as target:
            for name, content in parts.items():
                target.writestr(name, content)
        return path

    def run_ok(self, *args, command=None):
        code, output = self.run_helper(*args, command=command)
        self.assertEqual(code, 0, output)
        self.assertNotIn("错误", output)
        return output

    def names(self, table):
        return [field["name"] for field in json.loads(self.run_ok("list", table))]

    def row(self, table, field, value):
        return json.loads(self.run_ok("get", table, "--field", field, "--value", str(value), command="row"))

    def merges(self, table):
        workbook = openpyxl.load_workbook(self.data / f"{table}.xlsx")
        areas = sorted(map(str, workbook.active.merged_cells.ranges))
        workbook.close()
        return areas

    def test_merged_header_follows_inserted_and_deleted_columns(self):
        self.run_ok("add", "TbText", "Zed", "--type", "int", "--position", "1")
        self.assertEqual(self.merges("TbText"), ["F1:L1", "F2:L2", "F3:L3", "F4:L4"])
        self.run_ok("add", "TbText", "--data", '{"ID": 2, "Zed": 7, "Content": ["你好", "Hi"], "Tail": 8}', command="row")
        self.assertEqual(self.names("TbText"), ["ID", "Zed", "ArgNum", "Content", "Tail"])

        self.run_ok("delete", "TbText", "Zed", "--force")
        self.run_ok("delete", "TbText", "ArgNum", "--force")
        self.assertEqual(self.merges("TbText"), ["D1:J1", "D2:J2", "D3:J3", "D4:J4"])
        self.run_ok("add", "TbText", "--data", '{"ID": 3, "Content": ["再见", "Bye"], "Tail": 7}', command="row")
        self.assertEqual(self.names("TbText"), ["ID", "Content", "Tail"])
        self.assertEqual([self.row("TbText", "ID", key) for key in (1, 2, 3)],
                         [{"ID": 1, "Content": ["背包", "Backpack"], "Tail": 9},
                          {"ID": 2, "Content": ["你好", "Hi"], "Tail": 8},
                          {"ID": 3, "Content": ["再见", "Bye"], "Tail": 7}])

    def test_delete_field_removes_its_whole_span(self):
        self.run_ok("delete", "TbText", "Content", "--force")
        self.assertEqual(self.merges("TbText"), [])
        self.assertEqual(self.cells("TbText.xlsx"), {
            (1, 1): "##var", (1, 2): "ID", (1, 3): "ArgNum", (1, 4): "##备注", (1, 5): "Tail",
            (2, 1): "##type", (2, 2): "int", (2, 3): "int", (2, 5): "int", (3, 1): "##group",
            (4, 1): "##", (4, 2): "文本ID", (4, 3): "参数数量", (4, 5): "尾", (5, 1): "##", (5, 4): "备注",
            (6, 2): 1, (6, 3): 0, (6, 4): "标题", (6, 5): 9})

        self.run_ok("delete", "TbGuide", "Param", "--force")
        self.assertEqual(self.merges("TbGuide"), ["C1:D1", "C2:D2"])
        self.assertEqual({key: value for key, value in self.cells("TbGuide.xlsx").items() if key[0] in (1, 3, 6)},
                         {(1, 1): "##var", (1, 2): "Id", (1, 3): "Pos", (1, 5): "Name", (3, 1): "##type",
                          (3, 3): "float", (3, 4): "float", (6, 2): 1, (6, 3): 1.5, (6, 4): 2.5, (6, 5): "一"})

    def test_position_counts_fields_not_columns(self):
        """第 N 个字段按 field list 数：备注列和多列字段的续列都不占序号。"""
        for position, name, expected in (
                ("3", "Third", ["ID", "ArgNum", "Content", "Third", "Tail"]),
                ("2", "Second", ["ID", "ArgNum", "Second", "Content", "Third", "Tail"]),
                ("6", "Last", ["ID", "ArgNum", "Second", "Content", "Third", "Tail", "Last"]),
                ("-1", "End", ["ID", "ArgNum", "Second", "Content", "Third", "Tail", "Last", "End"])):
            self.run_ok("add", "TbText", name, "--type", "int", "--position", position)
            self.assertEqual(self.names("TbText"), expected)
        self.assertEqual(self.merges("TbText"), ["F1:L1", "F2:L2", "F3:L3", "F4:L4"])
        self.assertEqual(self.row("TbText", "ID", 1),
                         {"ID": 1, "ArgNum": 0, "Second": None, "Content": ["背包", "Backpack"], "Third": None,
                          "Tail": 9, "Last": None, "End": None})

    def test_array_formula_area_moves_with_its_cell(self):
        """通用文本表的语言名行是数组公式，公式自带的区域留在原位会让文件在 Excel 里报损坏。"""
        path = self.data / "TbText.xlsx"
        workbook = openpyxl.load_workbook(path)
        workbook.active["F5"] = ArrayFormula("F5", "=UPPER($B$6)")
        workbook.save(path)
        workbook.close()
        for args, cell in ((("add", "TbText", "Zed", "--type", "int", "--position", "0"), "G5"),
                           (("delete", "TbText", "ID", "--force"), "F5")):
            self.run_ok(*args)
            workbook = openpyxl.load_workbook(path)
            self.assertEqual(workbook.active[cell].value.ref, cell)
            workbook.close()

    def test_variant_goes_after_the_whole_field(self):
        self.run_ok("add", "TbGuide", "Param", "zh", command="variant")
        self.assertEqual(self.merges("TbGuide"), ["C1:E1", "C2:E2", "G1:H1", "G2:H2"])
        self.assertEqual(self.names("TbGuide"), ["Id", "Param", "Param@zh", "Pos", "Name"])
        self.run_ok("TbGuide", "Pos", command="multirow")
        self.assertEqual(self.names("TbGuide"), ["Id", "Param", "Param@zh", "*Pos", "Name"])

    def test_empty_columns_left_of_a_merge_are_removed_with_it_shifted(self):
        self.write_merged("TbPlain", [("##var", "Id", None, "Pos", None), ("##type", "int", None, "Pos", None),
                                      ("##group",), ("##", "编号"), (None, 1, None, 2, 3)],
                          ["D1:E1", "D2:E2", "H1:I1"])  # H1:I1 是没有内容的格式合并区
        self.run_ok("add", "TbPlain", "Zed", "--type", "int")
        self.assertEqual(self.merges("TbPlain"), ["C1:D1", "C2:D2"])
        self.assertEqual(self.cells("TbPlain.xlsx")[(1, 5)], "Zed")
        self.assertEqual(self.names("TbPlain"), ["Id", "Pos", "Zed"])

    def test_structure_write_refuses_when_other_fields_change(self):
        """Level 的类型是公式，保存后缓存值丢失、读回为空：改别的字段时必须停下，不替换原文件。"""
        workbook = openpyxl.load_workbook(self.data / "TbPlain.xlsx")
        workbook.active["D2"] = "=B2"
        workbook.save(self.data / "TbPlain.xlsx")
        workbook.close()
        path = self.edit_sheet_xml("TbPlain", r'<c r="D2"[^>]*><f>B2</f><v ?/?>(</v>)?</c>',
                                   '<c r="D2" t="str"><f>B2</f><v>int</v></c>')
        self.assertEqual([field["type"] for field in json.loads(self.run_ok("list", "TbPlain"))],
                         ["int", "string", "int"])
        before = path.read_bytes()
        files = sorted(self.data.iterdir())
        for args, command in ((("add", "TbPlain", "Zed", "--type", "int"), "field"),
                              (("update", "TbPlain", "Name", "--group", "s"), "field"),
                              (("delete", "TbPlain", "Name", "--force"), "field"),
                              (("disable", "TbPlain", "Name"), "field"),
                              (("add", "TbPlain", "Name", "zh"), "variant"),
                              (("TbPlain", "Name"), "multirow"),
                              (("fields", "TbPlain", "--data", '[{"name": "Zed", "type": "int"}]'), "batch")):
            code, output = self.run_helper(*args, command=command)
            self.assertEqual(code, 1, args)
            self.assertIn("Level", output, args)
            self.assertNotIn("✓ 已", output, args)
            self.assertEqual(path.read_bytes(), before, args)
        self.assertEqual(sorted(self.data.iterdir()), files)  # 临时文件已清掉

    def test_covered_field_name_is_reported_and_blocks_writes(self):
        path = self.edit_sheet_xml("TbPlain", "</sheetData>",
                                   '</sheetData><mergeCells count="1"><mergeCell ref="C1:D1"/></mergeCells>')
        self.assertEqual(self.names("TbPlain"), ["Id", "Name", "Level"])
        report = json.loads(self.run_helper("TbPlain", command="validate")[1])
        self.assertFalse(report["valid"])
        self.assertIn("Level", " ".join(report["errors"]))

        before = path.read_bytes()
        row = '{"Id": 2, "Name": "二"}'
        source = Path(self.tmp.name) / "rows.json"
        source.write_text(f'{{"rows": [{row}]}}', encoding="utf-8")
        for args, command in ((("add", "TbPlain", "Zed", "--type", "int"), "field"),
                              (("update", "TbPlain", "Id", "--comment", "x"), "field"),
                              (("delete", "TbPlain", "Id", "--force"), "field"),
                              (("disable", "TbPlain", "Id"), "field"),
                              (("enable", "TbPlain", "Id"), "field"),
                              (("add", "TbPlain", "Name", "zh"), "variant"),
                              (("TbPlain", "Name"), "multirow"),
                              (("add", "TbPlain", "--data", row), "row"),
                              (("update", "TbPlain", "0", "--data", '{"Name": "改"}'), "row"),
                              (("update", "TbPlain", "--key", "1", "--data", '{"Name": "改"}'), "row"),
                              (("delete", "TbPlain", "0", "--force"), "row"),
                              (("delete", "TbPlain", "--key", "1", "--force"), "row"),
                              (("add", "TbPlain", "0", "dev"), "tag"),
                              (("fields", "TbPlain", "--data", '[{"name": "Zed", "type": "int"}]'), "batch"),
                              (("rows", "TbPlain", "--data", f"[{row}]"), "batch"),
                              (("TbPlain", str(source)), "import"),
                              (("blank-rows", "TbPlain", "--apply"), "cleanup"),
                              (("add", "TbNew", "--fields", "Id:int", "--input", "TbPlain.xlsx", "--sheet", "新"), "table")):
            code, output = self.run_helper(*args, command=command)
            self.assertNotEqual(code, 0, args)
            self.assertIn("Level", output, args)
            self.assertEqual(path.read_bytes(), before, args)
        self.assertNotIn("TbNew", [row[1] for row in self.registry_rows()])

    def test_validate_checks_every_location_of_the_table(self):
        """多文件表的缺省位置是最后一个文件，前面文件里盖住的字段名和写错的值也要报。"""
        self.write_registry((None, "TbMany", "Many", True, "甲/TbPlain.xlsx,甲/TbText.xlsx", *[None] * 6))
        self.write_merged("TbPlain", [*self.PLAIN, (None, "bad", "二", 6)], [])
        self.edit_sheet_xml("TbPlain", "</sheetData>",
                            '</sheetData><mergeCells count="1"><mergeCell ref="C1:D1"/></mergeCells>')
        self.write_sheet("TbText.xlsx", "好", self.PLAIN)
        for args in (("TbMany",), ("--all",)):
            code, output = self.run_helper(*args, command="validate")
            self.assertEqual(code, 1, output)
            self.assertIn("TbPlain.xlsx@表 的字段名 Level（D1）", output)
            self.assertIn("TbPlain.xlsx@表: 行 1，字段 'Id': 值 'bad'", output)
        code, output = self.run_helper("TbMany", "--sheet", "好", command="validate")  # 给了 --sheet 只查那一个
        self.assertEqual(code, 0, output)

    def test_comment_beyond_existing_rows_is_refused(self):
        path = self.data / "TbPlain.xlsx"
        before = path.read_bytes()
        for args, command in ((("add", "TbPlain", "Zed", "--type", "int", "--comment", "a|b"), "field"),
                              (("update", "TbPlain", "Name", "--comment", "a|b"), "field"),
                              (("fields", "TbPlain", "--data", '[{"name": "Zed", "type": "int", "comment": "a|b"}]'), "batch")):
            code, output = self.run_helper(*args, command=command)
            self.assertEqual(code, 1, args)
            self.assertIn("注释", output, args)
            self.assertEqual(path.read_bytes(), before, args)
        self.run_ok("add", "TbText", "Zed", "--type", "int", "--comment", "新|说明")
        self.assertEqual([self.cells("TbText.xlsx").get((row, 13)) for row in (1, 4, 5)], ["Zed", "新", "说明"])
        self.run_ok("update", "TbText", "Zed", "--comment", "|只写第二行")  # 空段占一行，不往前挪
        self.assertEqual([self.cells("TbText.xlsx").get((row, 13)) for row in (4, 5)], [None, "只写第二行"])

    def assert_refused(self, table, commands):
        """每条命令（命令名, 参数, 提示）都退出 1、说明原因、不改文件。"""
        path = self.data / f"{table}.xlsx"
        before = path.read_bytes()
        for command, args, notice in commands:
            with self.subTest(args=args, command=command):
                code, output = self.run_helper(*args, command=command)
                self.assertEqual(code, 1, output)
                self.assertIn(notice, output)
                self.assertEqual(path.read_bytes(), before)

    def test_rename_never_makes_two_fields_with_one_name(self):
        self.assert_refused("TbPlain", [("field", ("update", "TbPlain", "Level", "--new-name", "Name"), "'Name' 已存在"),
                                        ("batch", ("fields", "TbPlain", "--data",
                                                   '[{"name": "A", "type": "int"}, {"name": "A", "type": "int"}]'), "重复")])
        self.run_ok("update", "TbPlain", "Level", "--new-name", "Level", "--comment", "级")  # 改成原名不算重名

        self.run_ok("disable", "TbPlain", "Name")
        self.run_ok("add", "TbPlain", "Name", "--type", "string")
        self.assert_refused("TbPlain", [("field", ("enable", "TbPlain", "Name"), "'Name' 已存在"),
                                        ("field", ("enable", "TbPlain", "##Name"), "'Name' 已存在"),
                                        ("field", ("disable", "TbPlain", "Name"), "'##Name' 已存在")])
        self.assertEqual(self.names("TbPlain"), ["Id", "Level", "Name"])

    def test_field_commands_need_something_to_write(self):
        self.assert_refused("TbPlain", [("field", ("update", "TbPlain", "Name"), "没有指定"),
                                        ("field", ("update", "TbPlain", "Name", "--new-name", " "), "新字段名"),
                                        ("field", ("update", "TbPlain", "Name", "--type", ""), "缺少类型"),
                                        ("field", ("update", "TbPlain", "Name", "--type", "|int"), "缺少类型"),
                                        ("field", ("add", "TbPlain", "Zed"), "缺少类型"),
                                        ("field", ("add", "TbPlain", "Zed", "--type", " "), "缺少类型"),
                                        ("field", ("add", "TbPlain", " ", "--type", "int"), "缺少名字")])

    def test_variant_takes_the_group_of_its_field(self):
        """变体列跟着原字段的分组，之后加字段仍沿用全表一致的分组。"""
        self.assertIn("导出到: 客户端", self.run_ok("add", "TbPlain", "Name", "zh", command="variant"))
        self.assertIn("导出到: 客户端", self.run_ok("add", "TbPlain", "Zed", "--type", "int"))
        self.assertEqual({field["name"]: field["group"] for field in json.loads(self.run_ok("list", "TbPlain"))},
                         dict.fromkeys(("Id", "Name", "Name@zh", "Level", "Zed"), "c"))

    def test_update_group_says_where_the_field_goes(self):
        self.assertIn("导出到: 服务端", self.run_ok("update", "TbPlain", "Name", "--group", "s"))
        self.assertIn("导出到: 客户端和服务端", self.run_ok("update", "TbPlain", "Name", "--group", ""))
        self.assertNotIn("导出到", self.run_ok("update", "TbPlain", "Name", "--comment", "名"))

    def test_cell_inside_a_foreign_merge_is_refused_in_plain_words(self):
        """注释跨字段合并、数据格被合并区盖住时写不进去，说明是哪个格、哪个合并区。"""
        self.write_merged("TbPlain", [*self.PLAIN, (None, 2, "二", 6)], ["C4:D4", "C5:D5"])
        self.assert_refused("TbPlain", [
            ("field", ("add", "TbPlain", "Zed", "--type", "int", "--position", "2"), "D4 在从 C4 起的合并区里"),
            ("field", ("update", "TbPlain", "Level", "--comment", "级"), "D4 在从 C4 起的合并区里"),
            ("row", ("update", "TbPlain", "0", "--data", '{"Level": 6}'), "D5 在从 C5 起的合并区里"),
            ("row", ("update", "TbPlain", "--key", "1", "--data", '{"Level": 6}'), "D5 在从 C5 起的合并区里")])


class FieldArgumentTests(RegistryTestCase):
    """分组不猜：沿用全表一致的分组或留空，并说明导到哪一端；字段参数写坏时不写任何文件。"""

    COMMAND = None
    BOTH = "客户端和服务端"

    def groups(self, table):
        _, output = self.run_helper("field", "list", table)
        return {item["name"]: item["group"] for item in json.loads(output)}

    def files(self):
        return {path.relative_to(self.data).as_posix(): path.read_bytes()
                for path in self.data.rglob("*") if path.is_file()}

    def test_omitted_group_follows_the_table_or_stays_blank(self):
        tables = {"TbClient": ("c", "c"), "TbMixed": ("c", None), "TbBlank": (None, None)}
        self.write_registry(*[(None, name, name[2:], True, f"{name}.xlsx", *[None] * 6) for name in tables],
                            (None, "TbLimited", "Limited", True, "TbLimited.xlsx", None, None, "c", None, None, None),
                            (None, "TbUpright", "Upright", True, "TbUpright.xlsx", None, "one", *[None] * 4))
        for name, groups in {**tables, "TbLimited": (None, None)}.items():
            self.write_sheet(f"{name}.xlsx", "Sheet", [
                ("##var", "Id", "Name"), ("##type", "int", "string"), ("##group", *groups), ("##", "编号", "名称")])
        self.write_sheet("TbUpright.xlsx", "Sheet", [
            ("##column#var", "##type", None, "##group", "##"), ("Rate", "int", 1, "s", None), ("Time", "int", 2, "s", None)])

        # 名字里带 icon、level 也不影响分组；登记表只导客户端时，留空的字段也只到客户端
        for table, group, side in (("TbClient", "c", "客户端"), ("TbMixed", None, self.BOTH), ("TbBlank", None, self.BOTH),
                                   ("TbLimited", None, "客户端"), ("TbUpright", "s", "服务端")):
            code, output = self.run_helper("field", "add", table, "IconLevel", "--type", "int")
            self.assertEqual(code, 0, output)
            self.assertEqual(self.groups(table)["IconLevel"], group, table)
            self.assertRegex(output, rf"导出到: {side}(?!和)", table)

        # 批量加时按加之前的表决定；写了空串是明确留空，不沿用
        fields = [{"name": "A", "type": "int", "group": "s"}, {"name": "B", "type": "int"},
                  {"name": "C", "type": "int", "group": ""}]
        code, output = self.run_helper("batch", "fields", "TbClient", "--data", json.dumps(fields))
        self.assertEqual(code, 0, output)
        self.assertEqual([self.groups("TbClient")[name] for name in "ABC"], ["s", "c", None])
        self.assertEqual(re.findall(r"导出到: (\S+)", output), ["服务端", "客户端", self.BOTH])
        # null 等于没写：注释留空，分组沿用（此时各字段已不一致，所以留空）
        code, output = self.run_helper("batch", "fields", "TbClient", "--data",
                                       '[{"name": "D", "type": "int", "comment": null, "group": null}]')
        self.assertEqual(code, 0, output)
        self.assertIsNone(self.groups("TbClient")["D"])

        code, output = self.run_helper("table", "add", "TbNew", "--fields", "Id:int:编号,Icon:string:图标,Level:int:等级",
                                       "--input", "new.xlsx")
        self.assertEqual(code, 0, output)
        self.assertEqual(self.groups("TbNew"), {"Id": None, "Icon": None, "Level": None})
        self.assertIn(f"导出到: {self.BOTH}", output)

    def test_partial_client_group_keeps_the_table_on_both_sides(self):
        self.write_registry()
        for name, options in (("TbWide", ()), ("TbTall", ("--vertical",))):
            code, output = self.run_helper("table", "add", name, "--fields", "Id:int:编号,Path:string:路径:c",
                                           "--input", f"{name}.xlsx", *options)
            self.assertEqual(code, 0, output)
            self.assertIsNone(self.registry_rows()[-1][7], name)
            self.assertEqual(self.groups(name), {"Id": None, "Path": "c"})
            self.assertIn(f"{self.BOTH}（Id）", output)
            self.assertIn("客户端（Path）", output)

        # 登记到已有 Sheet 时，分组以 Sheet 里的字段为准
        code, output = self.run_helper("table", "add", "TbReuse", "--fields", "Id:int:编号:c,Path:string:路径:c",
                                       "--input", "TbWide.xlsx", "--sheet", "Sheet1")
        self.assertEqual(code, 0, output)
        self.assertIsNone(self.registry_rows()[-1][7])
        self.assertIn(f"{self.BOTH}（Id）", output)

    def test_broken_field_argument_writes_nothing(self):
        self.write_registry((None, "TbOld", "Old", True, "old.xlsx", *[None] * 6))
        self.write_sheet("old.xlsx", "Sheet", [("##var", "Id"), ("##type", "int"), ("##", "编号")])
        beans = openpyxl.Workbook()
        beans.active.append(("##var", "full_name", "parent", "valueType", "sep", "alias", "comment", "group", "tags",
                             "*fields"))
        beans.active.append(("##var", *[None] * 8, "name", "alias", "type", "group", "comment", "tags", "variants"))
        beans.active.append(("##", "全名"))
        beans.save(self.data / "Defines/__beans__.xlsx")
        beans.close()
        broken = {"JSON 写错": "[{bad", "不是数组": '{"name": "A", "type": "int"}', "零个字段": "",
                  "元素不是对象": '["A"]', "缺名字": '[{"name": "A", "type": "int"}, {"type": "int"}]',
                  "缺类型": '[{"name": "A", "type": "int"}, {"name": "B"}]', "名字为空": '[{"name": null, "type": "int"}]',
                  "注释不是文字": '[{"name": "A", "type": "int", "comment": 1}]',
                  "分组不是文字": '[{"name": "A", "type": "int", "group": ["c", 1]}]',
                  "字段重名": '[{"name": "A", "type": "int"}, {"name": "A ", "type": "int"}]'}
        shorthand = {"简写重名": "A:int,A:string", "简写缺名字": "A:int,:int", "简写缺类型": "A:int,B"}
        before = self.files()
        for command, option, cases in (
                (("table", "add", "TbNew", "--input", "new.xlsx"), "--fields", {**broken, "空数组": "[]", **shorthand}),
                (("bean", "add", "Gift"), "--fields", {**broken, **shorthand}),
                (("batch", "fields", "TbOld"), "--data", {**broken, "空数组": "[]"}),
                (("auto", "create", "#New"), "--fields", {**broken, "空数组": "[]", **shorthand})):
            for reason, value in cases.items():
                code, output = self.run_helper(*command, option, value)
                self.assertEqual(code, 1, (command, reason))
                self.assertIn("错误", output, (command, reason))
                self.assertEqual(self.files(), before, (command, reason))

        code, _ = self.run_helper("bean", "add", "Empty", "--fields", "[]")
        self.assertEqual(code, 0)
        self.assertEqual(json.loads(self.run_helper("bean", "get", "Empty")[1])["fields"], [])

    def test_group_without_a_group_marker_is_refused(self):
        """表头没有 ##group 时写不进分组，不当成改好了；不写分组照常。"""
        self.write_registry((None, "TbWide", "Wide", True, "wide.xlsx", *[None] * 6),
                            (None, "TbTall", "Tall", True, "tall.xlsx", None, "one", *[None] * 4))
        self.write_sheet("wide.xlsx", "Sheet", [("##var", "Id"), ("##type", "int"), ("##", "编号")])
        self.write_sheet("tall.xlsx", "Sheet", [("##column", "##type", None, "##"), ("Id", "int", 5, "编号")])
        before = self.files()
        for table in ("TbWide", "TbTall"):
            for args in (("add", table, "New", "--type", "int", "--group", "c"), ("update", table, "Id", "--group", "c")):
                code, output = self.run_helper("field", *args)
                self.assertEqual(code, 1, args)
                self.assertIn("##group", output, args)
                self.assertEqual(self.files(), before, args)
            code, output = self.run_helper("field", "add", table, "New", "--type", "int")
            self.assertEqual(code, 0, output)
            before = self.files()

    def test_auto_create_keeps_the_given_groups(self):
        code, output = self.run_helper("auto", "create", "#New", "--fields", "Id:int:编号,Path:string:路径:c")
        self.assertEqual(code, 0, output)
        self.assertEqual(self.groups("TbNew"), {"Id": None, "Path": "c"})
        self.assertIn("客户端（Path）", output)

    def test_auto_create_and_table_add_write_the_same_header(self):
        self.write_registry()
        fields = "Id:int:编号|从 1 开始:c,Name:string"
        for args in (("auto", "create", "#New-道具表"), ("table", "add", "TbSame", "--input", "same.xlsx")):
            code, output = self.run_helper(*args, "--fields", fields)
            self.assertEqual(code, 0, output)
        self.assertEqual(self.cells("#New-道具表.xlsx"), self.cells("same.xlsx"))
        self.assertEqual([self.cells("same.xlsx").get((row, 2)) for row in range(1, 6)],
                         ["Id", "int", "编号", "从 1 开始", "c"])


class ExitCodeTests(RegistryTestCase):
    """退出码：成功（含幂等跳过）0，失败和没找到 1，参数用法错误 2；失败都打印原因。"""

    COMMAND = None
    INTERNAL = "Traceback|object has no attribute|object is not|MergedCell|NoneType|EOF when|not a zip"

    def setUp(self):
        super().setUp()
        self.write_registry(*[(None, name, name[2:], True, f"{name}.xlsx", *[None] * 6)
                              for name in ("TbFirst", "TbItem", "TbOther", "TbLost")],
                            (None, "TbNoSheet", "NoSheet", True, "无此页@TbItem.xlsx", *[None] * 6))
        self.write_data("TbItem.xlsx", {"Sheet": [(1, "一"), (2, "二")]})
        self.write_data("TbOther.xlsx", {"Sheet": [(1, "一")]})
        self.write_data("#Auto.xlsx", {"Sheet": []})
        blank = (None,) * 6
        self.write_sheet("Defines/__enums__.xlsx", "通用", [
            ("##var", "full_name"), ("##var",), ("##", "全名"),
            (None, "EMode", False, True, None, "模式", None, "Manual", "手动", 1, None, None)])
        self.write_sheet("Defines/__beans__.xlsx", "Sheet", [
            ("##var", "full_name"), ("##var",), ("##", "全名"),
            (None, "Gift", None, 0, *blank[:5], "Mode", None, "EMode", None, None)])
        self.write_sheet("__constalias__.xlsx", "constalias", [("name", "value", "comment"), ("MAX", "100", None)])

    def write_json(self, name, value):
        path = Path(self.tmp.name) / name
        path.write_text(value if isinstance(value, str) else json.dumps(value, ensure_ascii=False), encoding="utf-8")
        return str(path)

    def files(self):
        return {path.relative_to(self.data).as_posix(): path.read_bytes()
                for path in self.data.rglob("*") if path.is_file()}

    def test_failed_commands_exit_nonzero(self):
        lost_file = str(Path(self.tmp.name) / "没有.json")
        conflict = '{"Id": 1, "Name": "改"}'
        cases = {
            "enum": [("get", "ENone"), ("add", "EMode", "--values", "A=1", "--sheet", "通用"),
                     ("add", "ENew", "--values", "A=1", "--sheet", "无此页"),
                     ("add", "ENew", "--values", "A=x", "--sheet", "通用"),
                     ("delete", "ENone"), ("delete", "EMode"), ("update", "ENone", "--comment", "x"),
                     ("update", "EMode"), ("add-item", "EMode", "Manual", "--value", "2")],
            "bean": [("get", "None"), ("add", "Gift", "--fields", "A:int"), ("add", "New", "--file", lost_file),
                     ("delete", "None"), ("update", "None", "--comment", "x"), ("update", "Gift")],
            "table": [("get", "TbNone"), ("get", "TbLost"), ("get", "TbNoSheet"),
                      ("add", "TbItem", "--fields", "Id:int"),
                      ("register", "TbItem", "--value-type", "Other", "--input", "x.xlsx"), ("unregister", "TbNone"),
                      ("delete", "TbNone"), ("update", "TbNone", "--comment", "x"), ("update", "TbItem"),
                      ("migrate-auto",)],
            "field": [("list", "TbNone"), ("list", "TbItem", "--sheet", "无此页"),
                      ("add", "TbNone", "A", "--type", "int"), ("add", "TbItem", "Name", "--type", "int"),
                      ("add", "TbItem", "NoType"),
                      ("update", "TbItem", "None", "--comment", "x"), ("delete", "TbItem", "None", "--force"),
                      ("disable", "TbItem", "None"), ("enable", "TbItem", "None")],
            "row": [("list", "TbNone"), ("list", "TbItem", "--sheet", "无此页"),
                    ("get", "TbNone", "--field", "Id", "--value", "1"), ("get", "TbItem", "--field", "Id", "--value", "9"),
                    ("query", "TbItem", "--conditions", '{"Id": 9}'), ("query", "TbItem", "--conditions", "{bad"),
                    ("add", "TbItem", "--data", conflict), ("add", "TbItem", "--data", "{bad"),
                    ("add", "TbItem", "--file", lost_file), ("update", "TbItem", "--file", lost_file, "--key", "1"),
                    ("delete", "TbItem", "--key", "9", "--force")],
            "tag": [("list", "TbNone"), ("list", "TbItem", "--sheet", "无此页"), ("add", "TbItem", "9", "T")],
            "variant": [("list", "TbNone", "Name"), ("list", "TbItem", "None"),
                        ("list", "TbItem", "Name", "--sheet", "无此页"),
                        ("add", "TbNone", "Name", "zh"), ("add", "TbItem", "None", "zh")],
            "multirow": [("TbNone", "Name"), ("TbItem", "None")],
            "batch": [("rows", "TbNone", "--data", "[]"), ("rows", "TbItem", "--data", "[]"),
                      ("rows", "TbItem", "--data", "{bad"), ("rows", "TbItem", "--data", f"[{conflict}]"),
                      ("fields", "TbNone", "--data", '[{"name": "A", "type": "int"}]'),
                      ("fields", "TbItem", "--data", '[{"name": "Name", "type": "int"}]')],
            "rename": [("TbNone", "TbNew"), ("TbLost", "TbNew", "--migrate-data")],
            "copy": [("TbNone", "TbNew"), ("TbItem", "TbOther"), ("TbLost", "TbNew", "--copy-data")],
            "template": [("create", "none", "TbNew")],
            "auto": [("create", "#Auto", "--fields", "Id:int")],
            "alias": [("add", "MAX", "1"), ("delete", "NONE"), ("resolve", "NONE")],
            "cleanup": [("blank-rows", "TbNone"), ("blank-rows", "TbItem", "--sheet", "无此页")],
            "xlsm": [("edit", lost_file, "--output", "x.xlsm", "--changes", "[]"),
                     ("edit", "没有.xlsm", "--output", "x.xlsm", "--changes", "{bad"),
                     ("edit", "没有.xlsm", "--output", "x.xlsm", "--file", lost_file)],
            "import": [("TbItem", lost_file), ("TbItem", self.write_json("empty.json", [])),
                       ("TbNone", self.write_json("row.json", [{"Id": 1}])),
                       ("TbItem", self.write_json("conflict.json", f"[{conflict}]"))],
            "export": [("TbNone",), ("TbItem", "--sheet", "无此页"), ("TbItem", "--output", str(Path(self.tmp.name)))],
            "diff": [("TbItem", "TbNone"), ("TbNone", "TbItem"), ("TbItem", lost_file, "--json")],
            "ref": [("None",)],
            "pref": [("get", "none")],
            "type": [("info", "None"), ("validate", "None"), ("search", "没有这个词")],
        }
        before = self.files()
        for command, commands in cases.items():
            for args in commands:
                with self.subTest(command=command, args=args), contextlib.redirect_stderr(io.StringIO()):
                    code, output = self.run_helper(*args, command=command)
                    self.assertEqual(code, 1, output)
                    self.assertRegex(output, "错误|未找到|警告|error")
                    self.assertNotRegex(output, self.INTERNAL)
                    self.assertEqual(self.files(), before)

    def test_failures_say_what_to_fix(self):
        """输入写坏、没有确认、文件打不开：点出原因，不露堆栈和内部错误文字，不写任何文件。"""
        (self.data / "TbLost.xlsx").write_text("不是工作簿", encoding="utf-8")
        bare_rows = self.write_json("bare.json", {"rows": 5})
        before = self.files()
        with mock.patch("builtins.input", side_effect=EOFError):  # 非交互运行，标准输入为空
            for notice, commands in {
                    "--force": [("row", "delete", "TbItem", "0"), ("row", "delete", "TbItem", "--key", "1"),
                                ("field", "delete", "TbItem", "Name"), ("bean", "field", "delete", "Gift", "Mode")],
                    "--data 要写成 JSON 对象，": [("row", "add", "TbItem", "--data", "5"),
                                            ("row", "update", "TbItem", "0", "--data", "[1]")],
                    "--conditions 要写成 JSON 对象，": [("row", "query", "TbItem", "--conditions", "[1]")],
                    "JSON 对象的数组": [("batch", "rows", "TbItem", "--data", value)
                                   for value in ('{"Id": 3}', "5", "[null]", "[1]")] + [("import", "TbItem", bare_rows)],
                    "fields": [("diff", "TbItem", self.write_json("list.json", [1]), "--json")],
                    ".xlsx 结尾": [("table", "add", "TbNew", "--fields", "Id:int", "--input", "t/p1.xlsx@nope")],
                    "打不开": [("field", "list", "TbLost"), ("field", "add", "TbLost", "A", "--type", "int"),
                            ("row", "list", "TbLost"), ("row", "update", "TbLost", "0", "--data", '{"Id": 2}')],
            }.items():
                for args in commands:
                    with self.subTest(args):
                        code, output = self.run_helper(*args)
                        self.assertEqual(code, 1, output)
                        self.assertIn(notice, output)
                        self.assertNotRegex(output, self.INTERNAL)
                        self.assertEqual(self.files(), before)
        self.assertFalse((self.data / "t").exists())

    def test_json_files_may_start_with_a_bom(self):
        """PowerShell 写出的 JSON 常带 BOM，读文件的命令都认。"""
        def write(name, value):
            return self.write_json(name, "\ufeff" + json.dumps(value, ensure_ascii=False))

        row = {"Id": 3, "Name": "三"}
        for args in (("bean", "add", "New", "--file", write("bean.json", [{"name": "A", "type": "int"}])),
                     ("import", "TbItem", write("rows.json", [row])),
                     ("row", "add", "TbOther", "--file", write("row.json", row)),
                     ("diff", "TbItem", write("diff.json", {"fields": []}), "--json")):
            with self.subTest(args):
                code, output = self.run_helper(*args)
                self.assertEqual(code, 0, output)

    def test_partial_batch_failure_exits_nonzero(self):
        """有一项失败就算失败，其余照写。"""
        rows = [{"Id": 1, "Name": "改"}, {"Id": 3, "Name": "三"}]
        code, output = self.run_helper("batch", "rows", "TbItem", "--data", json.dumps(rows))
        self.assertEqual(code, 1)
        self.assertRegex(output, "(?m)^批量添加完成: 1/2")
        self.assertEqual(self.data_rows("TbItem.xlsx"), [(1, "一"), (2, "二"), (3, "三")])
        code, output = self.run_helper("import", "TbOther", self.write_json("rows.json", rows))
        self.assertEqual(code, 1)
        self.assertRegex(output, "(?m)^导入完成: 1/2")
        self.assertEqual(self.data_rows("TbOther.xlsx"), [(1, "一"), (3, "三")])

    def test_creation_without_its_definition_file_writes_nothing(self):
        """登记表或 Bean 表不在时，建表命令不能只建出数据文件就报成功。"""
        (self.data / "Defines/__beans__.xlsx").unlink()
        before = self.files()
        code, output = self.run_helper("template", "create", "reward", "TbReward")
        self.assertEqual(code, 1)
        self.assertIn("__beans__.xlsx", output)
        self.assertEqual(self.files(), before)
        self.registry.unlink()
        before = self.files()
        code, output = self.run_helper("table", "add", "TbNew", "--fields", "Id:int")
        self.assertEqual(code, 1)
        self.assertIn("__tables__.xlsx", output)
        self.assertEqual(self.files(), before)

    def test_idempotent_skips_exit_zero(self):
        row = '{"Id": 1, "Name": "一"}'
        register = ("table", "register", "TbNew", "--value-type", "New", "--input", "new.xlsx")
        self.assertEqual(self.run_helper(*register)[0], 0)
        self.assertEqual(self.run_helper("field", "disable", "TbOther", "Name")[0], 0)
        before = self.files()
        for args, notice in ((register, "已登记，跳过"),
                             (("field", "disable", "TbOther", "Name"), "已被禁用"),
                             (("field", "disable", "TbOther", "##Name"), "已被禁用"),
                             (("field", "enable", "TbItem", "Name"), "未被禁用"),
                             (("row", "add", "TbItem", "--data", row), "跳过"),
                             (("batch", "rows", "TbItem", "--data", f"[{row}]"), "跳过"),
                             (("import", "TbItem", self.write_json("same.json", f"[{row}]")), "跳过")):
            with self.subTest(args):
                code, output = self.run_helper(*args)
                self.assertEqual(code, 0, output)
                self.assertIn(notice, output)
                self.assertEqual(self.files(), before)

    def test_reads_exit_zero_and_validate_reports_errors(self):
        for args in (("enum", "list"), ("enum", "get", "EMode"), ("bean", "list"), ("bean", "get", "Gift"),
                     ("table", "list"), ("table", "get", "TbItem"), ("table", "check-legacy"), ("pref", "list"),
                     ("pref", "get", "prefer_auto_import"), ("field", "list", "TbItem"), ("row", "list", "TbItem"),
                     ("row", "query", "TbItem", "--conditions", '{"Id": 1}'), ("export", "TbItem"), ("ref", "EMode"),
                     ("template", "list"), ("diff", "TbItem", "TbOther"), ("auto", "list"), ("alias", "list"),
                     ("alias", "resolve", "MAX"), ("tag", "list", "TbItem"), ("variant", "list", "TbItem", "Name"),
                     ("type", "list"), ("type", "info", "EMode"), ("type", "validate", "list,int"),
                     ("type", "suggest", "level"), ("type", "search", "Gift"), ("type", "guide"),
                     ("cleanup", "blank-rows", "TbItem"), ("cache", "build"), ("cache", "clear"),
                     ("validate", "TbItem")):
            with self.subTest(args), contextlib.redirect_stderr(io.StringIO()) as error:
                code, output = self.run_helper(*args)
                self.assertEqual(code, 0, output)
                if args[0] == "ref":  # 读不到的表没法检查引用，提醒但不算失败，也不混进 JSON
                    json.loads(output)
                    self.assertIn("未找到表 TbLost 的数据文件", error.getvalue())

        self.write_data("TbOther.xlsx", {"Sheet": [("bad", "一")]})
        for args in (("validate", "TbOther"), ("validate", "TbNone"), ("validate",), ("validate", "--all")):
            with self.subTest(args):
                code, output = self.run_helper(*args)
                self.assertEqual(code, 1)
                json.loads(output)

    def test_usage_errors_exit_two(self):
        rows = self.write_json("rows.json", [{"Id": 1}])
        for args in ((), ("enum",), ("type",), ("row", "add", "TbItem"), ("row", "update", "TbItem", "0"),
                     ("row", "update", "TbItem", "--data", "{}"), ("row", "delete", "TbItem", "0", "--key", "1"),
                     ("row", "list", "TbItem", "--limit", "-1"),
                     ("row", "query", "TbItem", "--conditions", "{}", "--limit", "-1"),
                     ("xlsm", "edit", "a.xlsm", "--output", "b.xlsm"), ("import", "TbItem", rows, "--mode", "replace")):
            with self.subTest(args), contextlib.redirect_stderr(io.StringIO()) as error:
                try:
                    code, output = self.run_helper(*args)
                except SystemExit as stop:  # argparse 自己以 2 结束
                    code, output = stop.code, ""
                self.assertEqual(code, 2)
                self.assertTrue(output + error.getvalue())


class SheetModelTests(RegistryTestCase):
    """横表读模型：多行表头的类型、`##` 注释行与空行不算数据，行索引与 row list 的 _index 同源。"""

    COMMAND = None
    HEADER = [("##var", "Id", "Name"), ("##type", "int", "string"), ("##group", "c", "c"), ("##", "编号", "名称")]
    BLANK = (None, None, None)

    def setUp(self):
        super().setUp()
        self.write_registry(*[(None, name, name[2:], True, f"{name}.xlsx", None, None, None, None, None, None)
                              for name in ("TbItem", "TbGuide", "TbCount")])

    def write_item(self, *rows):
        return self.write_sheet("TbItem.xlsx", "道具", [*self.HEADER, *rows])

    def item_rows(self, last=7):
        """TbItem.xlsx 第 5 行到第 last 行的 A–C 列。"""
        workbook = openpyxl.load_workbook(self.data / "TbItem.xlsx")
        rows = [tuple(row) for row in workbook.active.iter_rows(min_row=5, max_row=last, max_col=3, values_only=True)]
        workbook.close()
        return rows

    def json_output(self, *args):
        code, output = self.run_helper(*args)
        self.assertEqual(code, 0, output)
        return json.loads(output)

    def test_multi_header_types(self):
        """第二行 ##type 只给复合字段的子列类型，字段类型取父字段。"""
        self.write_sheet("TbGuide.xlsx", "步骤", [
            ("##var", "Id", "Param", None, None, "Pos", None, "Name"),
            ("##type", "int", "GuideStepParam?", None, None, "Pos", None, "string"),
            ("##type", None, "int", "string", "string", "float", "float", None),
            ("##", "编号", "参数", "参数1", "参数2", "X", "Y", "名称"),
            ("##group", "c", "c", "c", "c", "c", "c", "c"),
            (None, 1, 0, "a", "b", 1.5, 2.5, "一")])
        expected = [("Id", "int"), ("Param", "GuideStepParam?"), ("Pos", "Pos"), ("Name", "string")]

        fields = self.json_output("field", "list", "TbGuide")
        self.assertEqual([(field["name"], field["type"]) for field in fields], expected)
        exported = self.json_output("export", "TbGuide")
        self.assertEqual([(field["name"], field["type"]) for field in exported["fields"]], expected)
        self.assertEqual(exported["rows"], [{"_index": 0, "Id": 1, "Param": 0, "Pos": 1.5, "Name": "一"}])

    def test_comment_rows_skipped(self):
        self.write_item((None, 1, "一"), ("##", "道具的提示 从41开始", None), ("##", None, "分隔"), (None, 2, "二"))

        rows = self.json_output("row", "list", "TbItem")
        self.assertEqual(rows, [{"_index": 0, "Id": 1, "Name": "一"}, {"_index": 1, "Id": 2, "Name": "二"}])
        self.assertEqual(self.json_output("export", "TbItem")["rows"], rows)
        self.assertEqual(self.json_output("row", "get", "TbItem", "--field", "Id", "--value", "2"), {"Id": 2, "Name": "二"})
        for field, value in (("Id", "道具的提示 从41开始"), ("Name", "分隔")):
            _, output = self.run_helper("row", "get", "TbItem", "--field", field, "--value", value)
            self.assertIn("未找到", output)
            _, output = self.run_helper("row", "query", "TbItem", "--conditions", json.dumps({field: value}))
            self.assertIn("未找到", output)
        self.assertEqual(self.json_output("validate", "TbItem")["errors"], [])

    def test_blank_row_index(self):
        """数据行 1、空行、数据行 2：索引 1 命中 Id=2 所在行，空行不变。"""
        self.write_item((None, 1, "一"), self.BLANK, (None, 2, "二"))

        self.assertEqual([row["_index"] for row in self.json_output("row", "list", "TbItem") if row["Id"] == 2], [1])
        code, _ = self.run_helper("row", "update", "TbItem", "1", "--data", '{"Name": "二改"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.item_rows(), [(None, 1, "一"), self.BLANK, (None, 2, "二改")])

        code, _ = self.run_helper("tag", "add", "TbItem", "1", "T")
        self.assertEqual(code, 0)
        self.assertEqual(self.item_rows(), [(None, 1, "一"), self.BLANK, ("#T", 2, "二改")])
        self.assertEqual(self.json_output("tag", "list", "TbItem")["tagged_rows"], [{"row": 1, "tag": "T"}])
        code, _ = self.run_helper("tag", "remove", "TbItem", "1")
        self.assertEqual(code, 0)
        self.assertEqual(self.item_rows(), [(None, 1, "一"), self.BLANK, (None, 2, "二改")])

        code, _ = self.run_helper("row", "delete", "TbItem", "1", "--force")
        self.assertEqual(code, 0)
        self.assertEqual(self.item_rows(), [(None, 1, "一"), self.BLANK, self.BLANK])

    def test_formula_row_index(self):
        """字段列只有无缓存值的公式（openpyxl 写入、未经 Excel 重算）：读写两侧都算空行，索引 1 仍命中 Id=2。"""
        self.write_item((None, 1, "一"), (None, "=1+1", None), (None, 2, "二"))

        self.assertEqual([row["Id"] for row in self.json_output("row", "list", "TbItem")], [1, 2])
        code, _ = self.run_helper("row", "update", "TbItem", "1", "--data", '{"Name": "二改"}')
        self.assertEqual(code, 0)
        code, _ = self.run_helper("tag", "add", "TbItem", "1", "T")
        self.assertEqual(code, 0)
        self.assertEqual(self.item_rows(), [(None, 1, "一"), (None, "=1+1", None), ("#T", 2, "二改")])
        code, _ = self.run_helper("row", "delete", "TbItem", "1", "--force")
        self.assertEqual(code, 0)
        self.assertEqual(self.item_rows(), [(None, 1, "一"), (None, "=1+1", None), self.BLANK])

    def test_index_out_of_range(self):
        self.write_item((None, 1, "一"), self.BLANK, (None, 2, "二"))
        before = (self.data / "TbItem.xlsx").read_bytes()

        for index in ("2", "-1"):
            for args in (("row", "update", "TbItem", index, "--data", '{"Name": "x"}'),
                         ("row", "delete", "TbItem", index, "--force"),
                         ("tag", "add", "TbItem", index, "T"),
                         ("tag", "remove", "TbItem", index)):
                code, output = self.run_helper(*args)
                self.assertEqual(code, 1, args)
                self.assertIn("0..1", output, args)
        self.assertEqual((self.data / "TbItem.xlsx").read_bytes(), before)

    def test_tag_reports_missing_location(self):
        """tag add / remove 找不到表或 Sheet 时打印原因并以 1 结束。"""
        self.write_item((None, 1, "一"))
        for extra, reason in (((), "未找到表 TbNone 的数据文件"), (("--sheet", "无此页"), "Sheet '无此页' 不存在")):
            table = "TbNone" if not extra else "TbItem"
            for args in (("tag", "add", table, "0", "T", *extra), ("tag", "remove", table, "0", *extra)):
                code, output = self.run_helper(*args)
                self.assertEqual((code, output.strip()), (1, f"错误: {reason}"), args)

    def test_cleanup_validate_same_view(self):
        """中间空行、`##` 行（含表尾只有 A 列的 `##` 行）都保留，只清表尾空行；类型校验只看数据行。"""
        path = self.write_sheet("TbCount.xlsx", "计数", [
            ("##var", "Id", "Count"), ("##type", "int", "int"), ("##group", "c", "c"), ("##", "编号", "数量"),
            (None, 1, 5), self.BLANK, ("##", "说明", "x"), (None, 2, "bad"), ("##",)])
        workbook = openpyxl.load_workbook(path)
        for row_num in range(10, 14):
            workbook.active.cell(row_num, 2).font = openpyxl.styles.Font(bold=True)  # 表尾预格式化空白行
        workbook.save(path)
        workbook.close()

        self.assertEqual(json.loads(self.run_helper("validate", "TbCount")[1])["errors"],
                         ["行 1，字段 'Count': 值 'bad' 不是有效的整数"])
        report = self.json_output("cleanup", "blank-rows", "TbCount")
        self.assertEqual((report["last_data_row"], report["max_row"], report["trailing_blank_rows"]), (9, 13, 4))
        code, _ = self.run_helper("cleanup", "blank-rows", "TbCount", "--apply")
        self.assertEqual(code, 0)
        workbook = openpyxl.load_workbook(path)
        sheet = workbook.active
        rows = [tuple(row) for row in sheet.iter_rows(min_row=5, max_col=3, values_only=True)]
        max_row = sheet.max_row
        workbook.close()
        self.assertEqual(max_row, 9)
        self.assertEqual(rows, [(None, 1, 5), self.BLANK, ("##", "说明", "x"), (None, 2, "bad"), ("##", None, None)])


class DataLocationTests(RegistryTestCase):
    """数据位置：多文件表的 --sheet 在全部 input 文件里找，重名拒绝；每个进程只读一次表登记与自动导入扫描。"""

    COMMAND = None
    FILES = "通用/a.xlsx,二合/b.xlsx,二合/c.xlsx"

    def setUp(self):
        super().setUp()
        self.write_registry((None, "TbText", "Text", True, self.FILES, None, None, None, None, None, None))
        self.write_data("通用/a.xlsx", {"通用": [(1, "一")], "道具": [(2, "二")]})
        self.write_sheet("二合/b.xlsx", "棋子", [("##var", "Id", "Piece"), ("##type", "int", "string"),
                                                ("##", "编号", "棋子"), (None, 3, "三")])
        self.write_data("二合/c.xlsx", {"界面": [(4, "四")]})

    def test_sheet_across_files(self):
        code, output = self.run_helper("field", "list", "TbText", "--sheet", "棋子")
        self.assertEqual(code, 0, output)
        self.assertEqual([field["name"] for field in json.loads(output)], ["Id", "Piece"])
        code, output = self.run_helper("row", "list", "TbText", "--sheet", "棋子")
        self.assertEqual(code, 0, output)
        self.assertEqual(json.loads(output), [{"_index": 0, "Id": 3, "Piece": "三"}])
        code, output = self.run_helper("row", "list", "TbText", "--sheet", "道具")
        self.assertEqual(json.loads(output), [{"_index": 0, "Id": 2, "Name": "二"}])
        _, output = self.run_helper("row", "list", "TbText", "--sheet", "没有")
        self.assertIn("Sheet '没有' 不存在", output)

        self.write_data("二合/c.xlsx", {"界面": [(4, "四")], "棋子": [(5, "五")]})
        for args in (("field", "list"), ("row", "list"), ("row", "get", "--field", "Id", "--value", "3")):
            code, output = self.run_helper(*args[:2], "TbText", *args[2:], "--sheet", "棋子")
            self.assertEqual(code, 1, args)
            self.assertIn("重名", output)
            self.assertIn("二合/b.xlsx@棋子", output)
            self.assertIn("二合/c.xlsx@棋子", output)

    def test_batch_rows_writes_to_the_given_target(self):
        def files():
            return {name: (self.data / name).read_bytes() for name in self.FILES.split(",")}

        before = files()
        rows = '[{"Id": 5, "Name": "五"}, {"Id": 6, "Name": "六"}]'
        code, output = self.run_helper("batch", "rows", "TbText", "--data", rows, "--target", "通用/a.xlsx@道具")
        self.assertEqual(code, 0, output)
        self.assertNotIn("提示", output)
        self.assertEqual(self.data_rows("通用/a.xlsx", "道具"), [(2, "二"), (5, "五"), (6, "六")])
        self.assertEqual(self.data_rows("通用/a.xlsx", "通用"), [(1, "一")])
        after = files()
        self.assertEqual({name for name in after if after[name] != before[name]}, {"通用/a.xlsx"})

        # 位置不对或与 --sheet 同给时一行都不写
        code, output = self.run_helper("batch", "rows", "TbText", "--data", rows, "--target", "二合/没有.xlsx")
        self.assertEqual(code, 1)
        self.assertIn("二合/b.xlsx@棋子", output)
        for command in (("batch", "rows"), ("row", "add")):
            with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as stop:
                self.run_helper(*command, "TbText", "--data", rows, "--target", "通用/a.xlsx@道具", "--sheet", "道具")
            self.assertEqual(stop.exception.code, 2)
        self.assertEqual(files(), after)

    def test_truncated_rows_are_announced_outside_the_json(self):
        self.write_data("二合/c.xlsx", {"界面": [(1, "一"), (2, "二"), (3, "一"), (4, "一")]})
        condition = ("--conditions", '{"Name": "一"}')
        for args, count, notice in ((("list", "TbText", "--limit", "2"), 2, "共 4 行，只显示前 2 行"),
                                    (("list", "TbText", "--start", "1", "--limit", "2"), 2, "共 4 行，只显示从索引 1 起的 2 行"),
                                    (("list", "TbText", "--start", "2", "--limit", "2"), 2, None),
                                    (("list", "TbText", "--limit", "4"), 4, None),
                                    (("query", "TbText", *condition, "--limit", "2"), 2, "共 3 行，只显示前 2 行"),
                                    (("query", "TbText", *condition, "--limit", "3"), 3, None)):
            with self.subTest(args), contextlib.redirect_stderr(io.StringIO()) as error:
                _, output = self.run_helper(*args, command="row")
                self.assertEqual(len(json.loads(output)), count)
                if notice:
                    self.assertIn(notice, error.getvalue())
                else:
                    self.assertEqual(error.getvalue(), "")

    def test_loads_once(self):
        cls = self.module.LubanConfigHelper

        def counted(*args, **kwargs):
            with mock.patch.object(cls, "list_tables", autospec=True, side_effect=cls.list_tables) as tables, \
                    mock.patch.object(cls, "_scan_auto_import_tables", autospec=True,
                                      side_effect=cls._scan_auto_import_tables) as scans:
                code, output = self.run_helper(*args, **kwargs)
            self.assertEqual(code, 0, output)
            return tables.call_count, scans.call_count, output

        tables, scans, output = counted("row", "get", "TbText", "--field", "Id", "--value", "4")
        self.assertEqual((tables, scans), (1, 1))
        self.assertIn('"Name": "四"', output)

        rows = [{"Id": 100 + index, "Name": f"行{index}"} for index in range(20)]
        (self.data / "rows.json").write_text(json.dumps(rows, ensure_ascii=False), encoding="utf-8")
        tables, scans, output = counted("TbText", str(self.data / "rows.json"), command="import")
        self.assertEqual((tables, scans), (1, 1))
        self.assertIn("导入完成: 20/20", output)
        self.assertEqual(len(self.data_rows("二合/c.xlsx")), 21)


if __name__ == "__main__":
    unittest.main()
