"""Luban helper: table registration and field edits on Excel sources."""

import contextlib
import importlib.util
import io
import os
from pathlib import Path
import sys
import unittest
from unittest import mock

import openpyxl
import openpyxl.styles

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
        data.mkdir()
        workbook_path = data / "multi.xlsx"
        helper = self.luban_helper(data, Path(self.tmp.name) / "cache")
        helper._get_table_excel_path = lambda *_args: (workbook_path, None)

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
            self.assertFalse(helper.update_field("TbAudit", "StepParam", new_type="int|string|long"))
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

    def run_helper(self, *args):
        output = io.StringIO()
        argv = ["luban_helper.py", "--data-dir", str(self.data), self.COMMAND, *args]
        with mock.patch.object(sys, "argv", argv), contextlib.redirect_stdout(output):
            code = self.module.main() or 0
        return code, output.getvalue()

    def registry_rows(self):
        workbook = openpyxl.load_workbook(self.registry)
        rows = [list(row) for row in workbook.active.iter_rows(max_col=11, values_only=True)]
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
        workbook = openpyxl.load_workbook(self.data / relative)
        sheet = workbook[sheet_name] if sheet_name else workbook.active
        rows = [tuple(row[1:3]) for row in sheet.iter_rows(min_row=5, values_only=True) if any(row[1:3])]
        workbook.close()
        return rows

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

        code, _ = self.run_helper("update", "TbText", "--key", "3", "--data", '{"Name": "叁"}')
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("二合/b.xlsx"), [(3, "叁")])
        code, _ = self.run_helper("delete", "TbText", "--key", "1", "--force")
        self.assertEqual(code, 0)
        self.assertEqual(self.data_rows("通用/a.xlsx", "通用"), [])


if __name__ == "__main__":
    unittest.main()
