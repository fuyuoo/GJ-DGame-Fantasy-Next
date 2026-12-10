"""Luban helper: table registration and field edits on Excel sources."""

import contextlib
import importlib.util
import io
from pathlib import Path
import unittest

import openpyxl

from workflow_testing import REPO, TempProjectTestCase


class LubanHelperTests(TempProjectTestCase):
    def luban_helper(self, data_dir, cache_dir):
        path = REPO / ".agents/skills/luban-dev/scripts/luban_helper.py"
        spec = importlib.util.spec_from_file_location("workflow_test_luban_helper", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module.LubanConfigHelper(str(data_dir), str(cache_dir))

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


if __name__ == "__main__":
    unittest.main()
