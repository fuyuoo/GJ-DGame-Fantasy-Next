#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
luban_skill - Luban 配置编辑器辅助脚本
用于 AI 操作 Luban 配置表、枚举、Bean 等
"""

import os
import sys

# Windows 编码修复：必须在最开始执行
if sys.platform == 'win32':
    os.environ['PYTHONIOENCODING'] = 'utf-8'
    import io
    # 强制重新打开 stdout/stderr 使用 UTF-8
    if sys.stdout.encoding != 'utf-8':
        sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8', line_buffering=True)
    if sys.stderr.encoding != 'utf-8':
        sys.stderr = io.TextIOWrapper(sys.stderr.buffer, encoding='utf-8', line_buffering=True)

import argparse
import shutil
import json
import hashlib
import copy
from pathlib import Path
from typing import Optional, List, Dict, Any, Tuple
from dataclasses import dataclass, field

try:
    import openpyxl
    from openpyxl.utils import get_column_letter
    from openpyxl.worksheet.cell_range import CellRange
    from openpyxl.worksheet.formula import ArrayFormula
except ImportError:
    print("错误: 请先安装 openpyxl: pip install openpyxl")
    sys.exit(1)


@dataclass
class LubanSheetStructure:
    """横表模型：Luban xlsx 横表的字段、数据行与格式问题（_parse_luban_sheet 输出）"""
    var_row_num: int = 0                # ##var 行号（1-indexed）
    type_row_num: Optional[int] = None  # ##type 行号（None=缺失）
    var_row_nums: List[int] = field(default_factory=list)      # 全部 ##var 行号，首行放顶层字段
    type_row_nums: List[int] = field(default_factory=list)     # 全部 ##type 行号，首行放顶层类型
    group_row_num: Optional[int] = None # ##group 行号（None=缺失）
    comment_row_nums: List[int] = field(default_factory=list)  # ## 注释行号列表
    data_start_row: int = 0             # 数据起始行号（1-indexed）
    fields: List[Dict[str, Any]] = field(default_factory=list) # 标准化字段列表
    # ##var 行里 ## 开头的备注列（name 含 ##，如 "##备注"）：Luban 不读，只供写行数据，不进 fields，不影响导出与查询
    comment_fields: List[Dict[str, Any]] = field(default_factory=list)
    # 数据行 (Excel 行号, 原始行)：已排除 A 列以 ## 开头的注释行和字段列全空的行；
    # 下标即 row list 的 _index，按行索引的命令都取这里的第 index 条
    rows: List[Tuple[int, tuple]] = field(default_factory=list)
    last_row: int = 0                   # 最后一个非空行（含 ## 注释行），表尾空行从它之后算起
    var_row: Optional[List] = None      # 原始 ##var 行数据
    type_row: Optional[List] = None     # 原始 ##type 行数据
    group_row: Optional[List] = None    # 原始 ##group 行数据
    format_errors: List[str] = field(default_factory=list)   # 结构错误（阻止 Luban 生成）
    format_warnings: List[str] = field(default_factory=list) # 结构警告（不影响生成但应修复）

    @property
    def is_valid(self) -> bool:
        """结构是否有效（无 format_errors）"""
        return len(self.format_errors) == 0

    @property
    def writable_fields(self) -> List[Dict[str, Any]]:
        """写行数据时认识的列：字段在前，备注列在后。"""
        return self.fields + self.comment_fields


@dataclass(frozen=True)
class DataLocation:
    """数据位置：表的一个 (文件, Sheet)。sheet 是已解析的 Sheet 标题，target 是 --target 写法 <相对路径>@Sheet。"""
    path: Path
    sheet: str
    target: str
    vertical: bool = False

    def same(self, other: "DataLocation") -> bool:
        return self.sheet == other.sheet and self.path.resolve() == other.path.resolve()


@dataclass
class KeyHit:
    """主键命中：所在数据位置、Excel 行号、该行 {字段: 值}（含全部语言列）与该 Sheet 的字段。"""
    location: DataLocation
    row: int
    values: Dict[str, Any]
    fields: List[Dict[str, Any]]


@dataclass
class TableLocations:
    """一张表的位置解析结果（_locate 输出）。

    locations 是全部横表 / 竖表位置，缺省位置排第一；selected 是本次命令选中的位置，
    sheet / target 是命令给出的 --sheet / --target（没给为 None）。
    """
    name: str
    table: Optional[Dict[str, Any]]
    default: DataLocation
    locations: List[DataLocation]
    selected: DataLocation
    sheet: Optional[str] = None
    target: Optional[str] = None

    def scope(self) -> List[DataLocation]:
        """按主键查重的范围：选中位置排第一，其后是其余全部位置。"""
        return [self.selected] + [loc for loc in self.locations if not loc.same(self.selected)]


class UsageError(ValueError):
    """参数用法错误：选项互相冲突、取值不支持；命令打印后以退出码 2 结束。"""


class LocationError(Exception):
    """找不到表或 Sheet、--sheet 在多个文件重名、--target 无效（消息含候选清单）；命令打印后以退出码 1 结束。"""


class RowWriteError(Exception):
    """按主键 upsert 写不了：.xlsm、竖表、续列越界、主键重复或写文件失败；消息不含“错误: ”前缀，调用方打印。"""


@dataclass
class UpsertOutcome:
    """按主键 upsert 的结果（_upsert_row 输出，不打印）。

    kind：skipped 已存在跳过、conflict 冲突（diffs 为逐列差异）、updated 已覆盖（written 为写入的列）、
    appended 已追加。key_text 为 "字段=值, …"，无主键或主键没给全时为空；where 为命中位置 "<target> 第 n 行"。
    """
    kind: str
    key_text: str = ""
    where: str = ""
    diffs: List[Tuple[str, Any, Any]] = field(default_factory=list)
    written: List[str] = field(default_factory=list)


@dataclass
class BeanRows:
    """一个 Bean 在 __beans__.xlsx 里占的行：start 到 end，fields 是各字段所在行。"""
    full_name: str
    start: int
    end: int
    fields: List[int] = field(default_factory=list)


class SheetStructureError(ValueError):
    """横表表头不能按要求改：字段名已被合并区盖住、字段不存在、注释或类型段数超出、保存前回读不一致。"""


class FieldArgumentError(ValueError):
    """--fields / --data 里的字段定义写坏了；在写任何文件之前抛出，命令打印后以退出码 1 结束。"""


@dataclass(frozen=True)
class FieldSpan:
    """横表里的一个字段（含 ## 备注列）：名字、首列与列数。"""
    name: str
    column: int
    width: int

    @property
    def end(self) -> int:
        return self.column + self.width - 1


class FieldColumns:
    """横表的字段列：增删改字段的唯一入口，一个实例做一次改动。

    一个字段占的列是 ##var 行里盖住它的合并区，没有合并区就是一列。插列、删列时表头合并区跟着平移。
    save() 先写临时文件再读回：除本次改动的字段外，其余字段的名字、类型、分组、列数有任何变化就抛
    SheetStructureError，不动原文件。
    """

    def __init__(self, helper: "LubanConfigHelper", workbook, sheet, path):
        self._helper, self._workbook, self._sheet, self._path = helper, workbook, sheet, Path(path)
        self._structure = helper._parse_luban_sheet(sheet)
        if not self._structure.var_row_nums or not self._structure.type_row_nums:
            raise SheetStructureError("表缺少 ##var 或 ##type 行")
        # 本次改动的字段在改动前、改动后字段清单里的下标，回读时跳过
        self._changed_before: Optional[int] = None
        self._changed_after: Optional[int] = None

    # ---------- 查找 ----------

    @property
    def fields(self) -> List[FieldSpan]:
        """全部字段与 ## 备注列，按列排序。"""
        return self._layout(self._sheet, lambda row, column: self._sheet.cell(row=row, column=column).value,
                            self._sheet.max_column)

    def find(self, *names: str) -> FieldSpan:
        """按名字找字段，给多个名字时任一匹配；找不到抛 SheetStructureError。"""
        found = next((item for item in self.fields if item.name in names), None)
        if not found:
            raise SheetStructureError(f"未找到字段 '{names[0]}'")
        return found

    def has_data(self, item: FieldSpan) -> bool:
        return any(value is not None for row in self._sheet.iter_rows(
            min_row=self._structure.data_start_row, min_col=item.column, max_col=item.end, values_only=True)
            for value in row)

    # ---------- 改动 ----------

    def add(self, name: str, field_type: str = "", comment: str = "", group: str = "", position: int = -1) -> None:
        """插到 field list 的第 position 个字段之前；-1 或超出范围时追加到末尾。先压缩空列。"""
        if not name:
            raise SheetStructureError("字段缺少名字")
        if any(item.name == name for item in self.fields):
            raise SheetStructureError(f"字段 '{name}' 已存在")
        self._check_group_row(group)
        comments = self._comment_values(comment)
        column = self._compact() + 1
        listed = [item for item in self.fields if not item.name.startswith("##")]
        if 0 <= position < len(listed):
            column = listed[position].column
            self._shift(column, 1)
        self._insert(column, name, field_type)
        self._write_rows(self._structure.comment_row_nums, column, comments)
        if self._structure.group_row_num:
            self._write_rows([self._structure.group_row_num], column, [group])

    def add_after(self, item: FieldSpan, name: str) -> None:
        """在字段的全部列之后插一列，类型沿用该字段首行 ##type。"""
        field_type = self._sheet.cell(row=self._structure.type_row_nums[0], column=item.column).value
        self._shift(item.end + 1, 1)
        self._insert(item.end + 1, name, field_type)

    def update(self, item: FieldSpan, name: str = None, field_type: str = None,
               comment: str = None, group: str = None) -> None:
        """改字段首列的名字、类型、注释、分组，None 表示不改。类型和注释用 | 分行，没给到的行清空。"""
        type_rows = self._structure.type_row_nums
        types = None if field_type is None else [part.strip() for part in str(field_type).split("|")]
        if types and len(types) > len(type_rows):
            raise SheetStructureError(f"类型序列需要 {len(types)} 行 ##type，但当前只有 {len(type_rows)} 行")
        self._check_group_row(group)
        comments = None if comment is None else self._comment_values(comment)
        self._changed_before = self._changed_after = self.fields.index(item)
        if name:
            for row in self._structure.var_row_nums:
                if self._sheet.cell(row=row, column=item.column).value == item.name:
                    self._sheet.cell(row=row, column=item.column).value = name
        if types is not None:
            self._write_rows(type_rows, item.column, types)
        if comments is not None:
            self._write_rows(self._structure.comment_row_nums, item.column, comments)
        if group is not None and self._structure.group_row_num:
            self._write_rows([self._structure.group_row_num], item.column, [group])

    def delete(self, item: FieldSpan) -> None:
        """整块删除字段的全部列和它的合并区，再压缩空列。"""
        self._changed_before = self.fields.index(item)
        self._shift(item.column, -item.width)
        self._compact()

    def save(self) -> None:
        before = self._header(self._path)

        def check(saved: Path) -> None:
            after = self._header(saved)
            kept = [value for index, value in enumerate(before) if index != self._changed_before]
            read = [value for index, value in enumerate(after) if index != self._changed_after]
            if kept != read:
                lines = [f"  原有 {self._header_text(value)}" for value in kept if value not in read]
                lines += [f"  读回 {self._header_text(value)}" for value in read if value not in kept]
                raise SheetStructureError("\n".join(["保存前回读：其他字段会跟着变化，没有写入"]
                                                    + (lines or ["  字段顺序不同"])))

        self._helper._save_workbook(self._workbook, self._path, check)

    # ---------- 内部 ----------

    def _layout(self, sheet, value_at, max_column: int) -> List[FieldSpan]:
        result = []
        for column in range(2, max_column + 1):
            if result and column <= result[-1].end:
                continue
            row = next((row for row in self._structure.var_row_nums if value_at(row, column) not in (None, "")), None)
            if row is None:
                continue
            area = self._area_at(sheet, row, column)
            result.append(FieldSpan(str(value_at(row, column)), column, area.max_col - column + 1 if area else 1))
        return result

    @staticmethod
    def _area_at(sheet, row: int, column: int):
        return next((area for area in sheet.merged_cells.ranges
                     if area.min_row <= row <= area.max_row and area.min_col <= column <= area.max_col), None)

    def _header(self, path: Path) -> List[Tuple[str, int, tuple]]:
        """按只读方式读回字段清单：(名字, 列数, 全部 ##type 与 ##group 行在这些列上的值)。"""
        workbook = openpyxl.load_workbook(path)
        raw = openpyxl.load_workbook(path, read_only=True, data_only=True)
        try:
            sheet = workbook[self._sheet.title]  # 只读方式读不到合并区
            rows = list(raw[self._sheet.title].iter_rows(max_row=self._structure.data_start_row - 1, values_only=True))
        finally:
            raw.close()
            workbook.close()

        def value_at(row, column):
            values = rows[row - 1] if row <= len(rows) else ()
            return values[column - 1] if column <= len(values) else None

        def visible(row, column):
            """被合并区盖住的格不算内容。"""
            area = self._area_at(sheet, row, column)
            return None if area and (row, column) != (area.min_row, area.min_col) else value_at(row, column) or None

        detail_rows = [*self._structure.type_row_nums, *filter(None, [self._structure.group_row_num])]
        return [(item.name, item.width, tuple(tuple(visible(row, column) for column in range(item.column, item.end + 1))
                                              for row in detail_rows))
                for item in self._layout(sheet, value_at, max(map(len, rows), default=0))]

    @staticmethod
    def _header_text(value: Tuple[str, int, tuple]) -> str:
        name, width, details = value
        shown = [str(cell) for row in details for cell in row if cell is not None]
        return f"{name}（{width} 列；{'、'.join(shown) or '没有类型和分组'}）"

    def _check_group_row(self, group: Optional[str]) -> None:
        if group and not self._structure.group_row_num:
            raise SheetStructureError(f"表头没有 ##group 行，写不了分组 '{group}'")

    def _comment_values(self, comment: str) -> List[str]:
        parts = [part.strip() for part in comment.split("|") if part.strip()]
        count = len(self._structure.comment_row_nums)
        if len(parts) > count:
            raise SheetStructureError(f"注释有 {len(parts)} 段，表头只有 {count} 行 ## 注释")
        return parts

    def _write_rows(self, rows: List[int], column: int, values: List[Any]) -> None:
        for index, row in enumerate(rows):
            self._sheet.cell(row=row, column=column).value = (values[index] if index < len(values) else None) or None

    def _insert(self, column: int, name: str, field_type: Any) -> None:
        """把新字段的名字和类型写进已空出的列（第一组 ##var / ##type 行）。"""
        self._sheet.cell(row=self._structure.var_row_nums[0], column=column).value = name
        self._sheet.cell(row=self._structure.type_row_nums[0], column=column).value = field_type or None
        self._changed_after = next(index for index, item in enumerate(self.fields) if item.column == column)

    def _compact(self) -> int:
        """删掉没有内容的列，返回最后一个有内容的列号；被有内容的合并区盖住的列算有内容。"""
        used = {1}
        for row in self._sheet.iter_rows():
            used.update(cell.column for cell in row if cell.value not in (None, ""))
        for area in self._sheet.merged_cells.ranges:
            if self._sheet.cell(row=area.min_row, column=area.min_col).value not in (None, ""):
                used.update(range(area.min_col, area.max_col + 1))
        end = self._sheet.max_column
        for column in sorted(used, reverse=True):
            if column < end:
                self._shift(column + 1, column - end)
            end = column - 1
        return len(used)

    def _shift(self, column: int, count: int) -> None:
        """count 为正在 column 前插这么多空列，为负从 column 起删这么多列；合并区一起平移，删空的去掉。"""
        areas = [area.bounds for area in self._sheet.merged_cells.ranges if area.max_col >= column]
        for left, top, right, bottom in areas:
            self._sheet.unmerge_cells(start_row=top, start_column=left, end_row=bottom, end_column=right)
        if count > 0:
            self._sheet.insert_cols(column, count)
        else:
            self._sheet.delete_cols(column, -count)
        for row in self._sheet.iter_rows(min_col=column + max(count, 0)):
            for cell in row:
                if isinstance(cell.value, ArrayFormula):  # 数组公式自带所在区域，要和格子一起移
                    area = CellRange(cell.value.ref)
                    area.shift(col_shift=count)
                    cell.value.ref = area.coord

        def moved(value: int) -> int:
            """原来的列边界 value（它左侧的分隔线）移动后的位置。"""
            return value + count if count > 0 else value - min(max(value - column, 0), -count)

        for left, top, right, bottom in areas:
            new_left = moved(left) if count < 0 or left >= column else left
            new_right = moved(right + 1) - 1 if count < 0 else right + count
            if new_left < new_right or new_left == new_right and top < bottom:
                self._sheet.merge_cells(start_row=top, start_column=new_left, end_row=bottom, end_column=new_right)


class LubanConfigHelper:
    """Luban 配置辅助类"""

    # 竖表 A1 标记：三种都是 Luban 原生写法，工程现有竖表用 ##column#var
    VERTICAL_MARKERS = ("##column#var", "##column", "##vertical")
    # 工程现有竖表版式的前两行：表头与说明行
    VERTICAL_HEADER = (("##column#var", "##type", None, "##group", "##"),
                       (None, None, "具体参数", None, "描述"))

    @staticmethod
    def _cell(row: tuple, index: int, default: Any = "") -> Any:
        """从 xlsx 行元组安全取值，空单元格(None)规范化为 default。

        openpyxl 对空单元格返回 None，此方法统一处理：
        - 索引越界 → default
        - 值为 None → default
        - 其他值 → 原值
        """
        if index >= len(row):
            return default
        val = row[index]
        if val is None:
            return default
        return LubanConfigHelper._json_safe_value(val)

    @staticmethod
    def _json_safe_value(value: Any) -> Any:
        """Convert Excel scalar values to JSON-serializable values."""
        import datetime as datetime_module

        if isinstance(value, datetime_module.datetime):
            return value.isoformat(sep=" ")
        if isinstance(value, datetime_module.date):
            return value.isoformat()
        if isinstance(value, datetime_module.time):
            return value.isoformat()
        return value

    @classmethod
    def _json_safe_data(cls, value: Any) -> Any:
        if isinstance(value, dict):
            return {key: cls._json_safe_data(item) for key, item in value.items()}
        if isinstance(value, list):
            return [cls._json_safe_data(item) for item in value]
        if isinstance(value, tuple):
            return [cls._json_safe_data(item) for item in value]
        return cls._json_safe_value(value)

    def __init__(self, data_dir: str, cache_dir: str = ".luban_cache"):
        requested_data_dir = Path(data_dir)
        self.schema_dir = self._resolve_schema_dir(requested_data_dir)
        self.data_dir = self._resolve_data_dir(requested_data_dir, self.schema_dir)
        self.cache_dir = Path(cache_dir)
        self.cache_dir.mkdir(parents=True, exist_ok=True)
        self.USER_PREFERENCES = dict(type(self).USER_PREFERENCES)
        preference_file = self.cache_dir / "preferences.json"
        if preference_file.is_file():
            self.USER_PREFERENCES.update(json.loads(preference_file.read_text(encoding="utf-8")))

        # 定义文件路径
        self.enums_file = self.schema_dir / "__enums__.xlsx"
        self.beans_file = self.schema_dir / "__beans__.xlsx"
        self.tables_file = self.schema_dir / "__tables__.xlsx"
        # 进程内缓存：表登记与自动导入扫描、各工作簿的 Sheet 清单；写入对应文件后失效（见 _save_workbook）
        self._table_cache: Optional[List[Dict[str, Any]]] = None
        self._books: Dict[Path, Tuple[List[Tuple[str, Any]], str]] = {}

    @staticmethod
    def _has_schema_files(path: Path) -> bool:
        return any((path / name).exists() for name in ("__enums__.xlsx", "__beans__.xlsx", "__tables__.xlsx"))

    @classmethod
    def _resolve_schema_dir(cls, data_dir: Path) -> Path:
        """Resolve DGame schema directory while keeping data files rooted at data_dir."""
        if cls._has_schema_files(data_dir):
            return data_dir

        defines_dir = data_dir / "Defines"
        if cls._has_schema_files(defines_dir):
            return defines_dir

        return data_dir

    @classmethod
    def _resolve_data_dir(cls, requested_data_dir: Path, schema_dir: Path) -> Path:
        """Allow --data-dir to point at Datas or Datas/Defines."""
        if requested_data_dir.name.lower() == "defines" and schema_dir == requested_data_dir:
            parent_dir = requested_data_dir.parent
            if parent_dir.exists() and any(parent_dir.glob("*.xlsx")):
                return parent_dir

        return requested_data_dir

    @staticmethod
    def _guard_workbook_write(path):
        if Path(path).suffix.lower() == ".xlsm":
            raise ValueError(".xlsm 只能使用 xlsm edit 的 Excel COM 副本流程，禁止普通工作簿写入")

    @classmethod
    def _load_writable_workbook(cls, path):
        """可写打开；任一 Sheet 有字段名被合并区盖住时抛 SheetStructureError（openpyxl 一保存就会删掉它）。"""
        cls._guard_workbook_write(path)
        workbook = openpyxl.load_workbook(path)
        covered = cls._covered_fields(workbook, path)
        if covered:
            workbook.close()
            raise SheetStructureError("；".join(covered) + "。写入会把它从文件里删掉，先改好合并区再写")
        return workbook

    @staticmethod
    def _covered_fields(workbook, path) -> List[str]:
        """只读能读到、可写读不到的字段名：##var 行里被合并区盖住、但文件里仍有值的格，逐个写成说明。"""
        suspects = {}
        for sheet in workbook.worksheets:
            for row in range(1, sheet.max_row + 1):
                marker = str(sheet.cell(row=row, column=1).value or "")
                if not marker.startswith("##"):
                    break
                if marker == "##var":
                    areas = [area for area in sheet.merged_cells.ranges if area.min_row <= row <= area.max_row]
                    suspects.setdefault(sheet.title, []).extend((row, area) for area in areas)
        if not any(suspects.values()):
            return []
        covered = []
        raw = openpyxl.load_workbook(path, read_only=True, data_only=True)
        try:
            for title, items in suspects.items():
                for row, area in items:
                    values = next(raw[title].iter_rows(min_row=row, max_row=row, min_col=area.min_col,
                                                       max_col=area.max_col, values_only=True), ())
                    covered += [f"{Path(path).name}@{title} 的字段名 {value}（{get_column_letter(column)}{row}）"
                                f"被表头合并区 {area.coord} 盖住"
                                for column, value in enumerate(values, area.min_col)
                                if value not in (None, "") and (row, column) != (area.min_row, area.min_col)]
        finally:
            raw.close()
        return covered

    def _save_workbook(self, workbook, path, check=None):
        """保存工作簿；给了 check 时先存成同目录临时文件，check(临时文件) 不抛异常才替换原文件。"""
        self._guard_workbook_write(path)
        path = Path(path)
        if check:
            saved = path.with_name(f"~{os.getpid()}-{path.name}")
            try:
                workbook.save(saved)
                check(saved)
                os.replace(saved, path)
            finally:
                saved.unlink(missing_ok=True)
        else:
            workbook.save(path)
        self._books.pop(path.resolve(), None)
        if path.name.startswith("#") or path.resolve() == self.tables_file.resolve():
            self._table_cache = None

    @staticmethod
    def _normalize_group(value):
        if isinstance(value, (list, tuple)):
            return ",".join(value)
        value = str(value or "").strip()
        return "c,s" if value == "cs" else value

    @classmethod
    def _shared_group(cls, fields: List[Dict[str, Any]]) -> str:
        """全部字段的分组相同就返回它，不一致、没写或没有字段时返回空串。"""
        groups = {cls._normalize_group(item.get("group")) for item in fields}
        return groups.pop() if len(groups) == 1 else ""

    @classmethod
    def _print_export_sides(cls, fields: List[Dict[str, Any]], table_group: str = "") -> None:
        """打印字段实际导到哪一端：分组留空两端都导，再受表登记的分组限制；各字段不同时逐端列出字段。"""
        def limits(group):
            return {part.strip() for part in cls._normalize_group(group).split(",")} - {""} or {"c", "s"}

        sides = {}
        for item in fields:
            reached = limits(item.get("group")) & limits(table_group)
            side = "和".join(name for part, name in (("c", "客户端"), ("s", "服务端")) if part in reached)
            sides.setdefault(side or "两端都不导", []).append(item["name"])
        if len(sides) == 1:
            print(f"  导出到: {next(iter(sides))}")
        elif sides:
            print("  导出到: " + "；".join(f"{side}（{'、'.join(names)}）" for side, names in sides.items()))

    def _format_input_path(self, path, sheet_name=None):
        relative = Path(path).resolve().relative_to(self.data_dir.resolve())
        if not sheet_name:
            return relative.as_posix()
        prefix = relative.parent.as_posix()
        return (prefix + "/" if prefix != "." else "") + sheet_name + "@" + relative.name

    # ==================== 枚举操作 ====================

    def list_enums(self) -> List[Dict[str, Any]]:
        """列出所有枚举，支持 __enums__.xlsx 多 sheet。"""
        if not self.enums_file.exists():
            return []

        wb = openpyxl.load_workbook(self.enums_file, data_only=True)
        enums = []

        for sheet in wb.worksheets:
            current_enum = None
            for row in sheet.iter_rows(min_row=4, values_only=True):
                full_name = self._cell(row, 1, None)

                if full_name:
                    if current_enum:
                        enums.append(current_enum)
                    current_enum = {
                        "full_name": full_name,
                        "flags": self._cell(row, 2, False),
                        "unique": self._cell(row, 3, True),
                        "comment": self._cell(row, 5),  # F 列 comment；G 列是 tags
                        "sheet": sheet.title,
                        "items": []
                    }

                    first_item_name = self._cell(row, 7, None)
                    if first_item_name:
                        current_enum["items"].append({
                            "name": first_item_name,
                            "alias": self._cell(row, 8),
                            "value": self._cell(row, 9, None),
                            "comment": self._cell(row, 10)
                        })
                elif current_enum:
                    item_name = self._cell(row, 7, None)
                    if item_name:
                        current_enum["items"].append({
                            "name": item_name,
                            "alias": self._cell(row, 8),
                            "value": self._cell(row, 9, None),
                            "comment": self._cell(row, 10)
                        })

            if current_enum:
                enums.append(current_enum)

        wb.close()
        return enums

    def get_enum(self, enum_name: str) -> Optional[Dict[str, Any]]:
        """获取指定枚举"""
        enums = self.list_enums()
        for enum in enums:
            if enum["full_name"] == enum_name or enum["full_name"].endswith("." + enum_name):
                return enum
        return None

    def add_enum(self, full_name: str, items: List[Dict], sheet_name: str, flags: bool = False,
                 unique: bool = True, comment: str = "") -> bool:
        """新增枚举，写到 __enums__.xlsx 的指定页。"""
        if not self.enums_file.exists():
            print(f"错误: 文件不存在 {self.enums_file}")
            return False

        # 检查是否已存在
        existing = self.get_enum(full_name)
        if existing:
            print(f"错误: 枚举 {full_name} 已存在")
            return False

        wb = self._load_writable_workbook(self.enums_file)
        if sheet_name not in wb.sheetnames:
            print(f"错误: 枚举页 {sheet_name} 不存在，可选: {', '.join(wb.sheetnames)}")
            wb.close()
            return False
        sheet = wb[sheet_name]

        # 找到最后一行
        last_row = sheet.max_row

        # 添加枚举定义行
        row_num = last_row + 1
        sheet.cell(row=row_num, column=2, value=full_name)  # full_name
        sheet.cell(row=row_num, column=3, value=flags)       # flags
        sheet.cell(row=row_num, column=4, value=unique)      # unique
        sheet.cell(row=row_num, column=6, value=comment)     # F 列 comment

        # 添加第一个枚举项
        if items:
            item = items[0]
            sheet.cell(row=row_num, column=8, value=item.get("name"))
            sheet.cell(row=row_num, column=9, value=item.get("alias", ""))
            sheet.cell(row=row_num, column=10, value=item.get("value"))
            sheet.cell(row=row_num, column=11, value=item.get("comment", ""))

        # 添加剩余枚举项
        for i, item in enumerate(items[1:], start=1):
            row_num = last_row + 1 + i
            sheet.cell(row=row_num, column=8, value=item.get("name"))
            sheet.cell(row=row_num, column=9, value=item.get("alias", ""))
            sheet.cell(row=row_num, column=10, value=item.get("value"))
            sheet.cell(row=row_num, column=11, value=item.get("comment", ""))

        self._save_workbook(wb, self.enums_file)
        wb.close()

        print(f"✓ 已添加枚举: {full_name}（页 {sheet_name}）")
        return True

    def _find_enum_range(self, wb, enum_name: str) -> Optional[Tuple[Any, int, int]]:
        """Find enum definition sheet and row range across all enum sheets."""
        for sheet in wb.worksheets:
            start_row = None
            end_row = None
            for i, row in enumerate(sheet.iter_rows(min_row=4, values_only=True), start=4):
                full_name = row[1] if len(row) > 1 else None

                if full_name == enum_name or (full_name and str(full_name).endswith("." + enum_name)):
                    start_row = i
                elif start_row and full_name:
                    end_row = i - 1
                    break

            if start_row:
                if not end_row:
                    end_row = sheet.max_row
                return sheet, start_row, end_row

        return None

    def delete_enum(self, enum_name: str) -> bool:
        """删除枚举，支持 __enums__.xlsx 多 sheet。"""
        if not self.enums_file.exists():
            print(f"错误: 文件不存在 {self.enums_file}")
            return False

        wb = self._load_writable_workbook(self.enums_file)
        found = self._find_enum_range(wb, enum_name)

        if not found:
            print(f"错误: 未找到枚举 {enum_name}")
            wb.close()
            return False

        sheet, start_row, end_row = found
        for row_num in range(end_row, start_row - 1, -1):
            sheet.delete_rows(row_num)

        self._save_workbook(wb, self.enums_file)
        wb.close()

        print(f"✓ 已删除枚举: {enum_name}")
        return True

    def update_enum(self, enum_name: str, comment: str = None, flags: bool = None) -> bool:
        """更新枚举属性，支持 __enums__.xlsx 多 sheet。

        Args:
            enum_name: 枚举名称
            comment: 注释
            flags: 是否为标志枚举
        """
        if not self.enums_file.exists():
            print(f"错误: 文件不存在 {self.enums_file}")
            return False

        wb = self._load_writable_workbook(self.enums_file)
        found = self._find_enum_range(wb, enum_name)

        if not found:
            print(f"错误: 未找到枚举 {enum_name}")
            wb.close()
            return False

        sheet, target_row, _ = found
        updated = []
        if comment is not None:
            sheet.cell(row=target_row, column=6, value=comment)  # F列 = comment
            updated.append(f"comment={comment}")
        if flags is not None:
            sheet.cell(row=target_row, column=3, value=flags)  # C列 = flags
            updated.append(f"flags={flags}")

        if not updated:
            print("警告: 没有指定要更新的属性")
            wb.close()
            return False

        self._save_workbook(wb, self.enums_file)
        wb.close()

        print(f"✓ 已更新枚举: {enum_name}")
        print(f"  更新属性: {', '.join(updated)}")
        return True

    def add_enum_item(self, enum_name: str, item_name: str, value: int, alias: str = None, comment: str = None) -> bool:
        """给已有枚举加一项：插在它最后一项之后，其余行的内容与顺序不变。"""
        if not self.enums_file.exists():
            print(f"错误: 文件不存在 {self.enums_file}")
            return False

        wb = self._load_writable_workbook(self.enums_file)
        try:
            found = self._find_enum_range(wb, enum_name)
            if not found:
                print(f"错误: 未找到枚举 {enum_name}")
                return False

            sheet, start_row, end_row = found
            last_row = start_row
            for row_num in range(start_row, end_row + 1):
                name = sheet.cell(row_num, 8).value
                if not name or str(sheet.cell(row_num, 1).value or "").startswith("##"):
                    continue
                if name == item_name:
                    print(f"错误: 枚举项 {item_name} 已存在（第 {row_num} 行）")
                    return False
                if sheet.cell(row_num, 10).value == value:
                    print(f"错误: 值 {value} 已被 {name} 使用（第 {row_num} 行）")
                    return False
                last_row = row_num

            if sheet.cell(last_row, 8).value:  # 还没有任何项的枚举，第一项写在定义行
                sheet.insert_rows(last_row + 1)
                for column in range(1, sheet.max_column + 1):
                    sheet.cell(last_row + 1, column)._style = copy.copy(sheet.cell(last_row, column)._style)
                last_row += 1
            for column, cell in ((8, item_name), (9, alias), (10, value), (11, comment)):
                sheet.cell(last_row, column).value = cell
            self._save_workbook(wb, self.enums_file)
        finally:
            wb.close()

        print(f"✓ 已添加枚举项: {enum_name}.{item_name} = {value}（第 {last_row} 行）")
        return True

    # ==================== Bean 操作 ====================

    # __beans__.xlsx 的列号（1 基），读写共用；键同 bean get 的输出
    BEAN_COLUMNS = {"full_name": 2, "parent": 3, "value_type": 4, "sep": 5, "alias": 6, "comment": 7, "group": 8}
    BEAN_FIELD_COLUMNS = {"name": 10, "alias": 11, "type": 12, "group": 13, "comment": 14}

    def list_beans(self) -> List[Dict[str, Any]]:
        """列出所有 Bean"""
        if not self.beans_file.exists():
            return []

        wb = openpyxl.load_workbook(self.beans_file)
        try:
            return [self._read_bean(wb.active, rows) for rows in self._bean_rows(wb.active)]
        finally:
            wb.close()

    @classmethod
    def _bean_rows(cls, sheet) -> List[BeanRows]:
        """Bean 表里每个 Bean 占的行；A 列以 ## 开头的标题行和注释行不算定义，也不算字段。"""
        beans = []
        for row_num in range(1, sheet.max_row + 1):
            if str(sheet.cell(row_num, 1).value or "").startswith("##"):
                continue
            full_name = sheet.cell(row_num, cls.BEAN_COLUMNS["full_name"]).value
            if full_name:
                if beans:
                    beans[-1].end = row_num - 1
                beans.append(BeanRows(str(full_name), row_num, sheet.max_row))
            if beans and sheet.cell(row_num, cls.BEAN_FIELD_COLUMNS["name"]).value:
                beans[-1].fields.append(row_num)
        return beans

    @classmethod
    def _find_bean(cls, sheet, bean_name: str) -> Optional[BeanRows]:
        """按全名或省去模块名的写法找 Bean，同 get_bean；找不到时打印并返回 None。"""
        for bean in cls._bean_rows(sheet):
            if bean.full_name == bean_name or bean.full_name.endswith("." + bean_name):
                return bean
        print(f"错误: 未找到 Bean {bean_name}")
        return None

    @classmethod
    def _read_bean(cls, sheet, rows: BeanRows) -> Dict[str, Any]:
        return {**cls._read_bean_cells(sheet, rows.start, cls.BEAN_COLUMNS),
                "fields": [cls._read_bean_cells(sheet, row, cls.BEAN_FIELD_COLUMNS) for row in rows.fields]}

    @staticmethod
    def _read_bean_cells(sheet, row: int, columns: Dict[str, int]) -> Dict[str, Any]:
        values = {key: sheet.cell(row, column).value for key, column in columns.items()}
        return {key: "" if value is None else value for key, value in values.items()}

    @classmethod
    def _write_bean_cells(cls, sheet, row: int, columns: Dict[str, int], values: Dict[str, Any]) -> None:
        """按列名写给出的几项，空串清空该格；分组统一成 c,s 写法。"""
        for key, column in columns.items():
            if key in values:
                value = cls._normalize_group(values[key]) if key == "group" else values[key]
                sheet.cell(row, column).value = None if value == "" else value

    def _open_beans(self):
        """可写打开 Bean 表；文件不存在时打印并返回 None。"""
        if not self.beans_file.exists():
            print(f"错误: 文件不存在 {self.beans_file}")
            return None
        return self._load_writable_workbook(self.beans_file)

    def get_bean(self, bean_name: str) -> Optional[Dict[str, Any]]:
        """获取指定 Bean"""
        beans = self.list_beans()
        for bean in beans:
            if bean["full_name"] == bean_name or bean["full_name"].endswith("." + bean_name):
                return bean
        return None

    def add_bean(self, full_name: str, fields: List[Dict], parent: str = "",
                 comment: str = "", alias: str = "", value_type: int = 0,
                 sep: str = "", group: str = "") -> bool:
        """新增 Bean

        Args:
            full_name: Bean 全名
            fields: 字段列表
            parent: 父类名称
            comment: 注释
            alias: 别名
            value_type: 是否为值类型（0=普通类，1=值类型/struct），用于 list,Bean 中的 Bean 必须设为1
            sep: 分隔符（用于 list 类型元素分隔）
            group: Bean 的分组，空串表示两端都导
        """
        if not self.beans_file.exists():
            print(f"错误: 文件不存在 {self.beans_file}")
            return False

        # 检查是否已存在
        existing = self.get_bean(full_name)
        if existing:
            print(f"错误: Bean {full_name} 已存在")
            return False

        wb = self._load_writable_workbook(self.beans_file)
        sheet = wb.active

        # 定义行接在最后一行之后，字段从定义行起逐行写
        first_row = sheet.max_row + 1
        self._write_bean_cells(sheet, first_row, self.BEAN_COLUMNS,
                               {"full_name": full_name, "parent": parent, "value_type": value_type, "sep": sep,
                                "alias": alias, "comment": comment, "group": group})
        for row_num, field in enumerate(fields, first_row):
            self._write_bean_cells(sheet, row_num, self.BEAN_FIELD_COLUMNS, field)

        self._save_workbook(wb, self.beans_file)
        wb.close()

        print(f"✓ 已添加 Bean: {full_name}")
        self._print_export_sides(fields or [{"name": full_name}], group)
        return True

    def delete_bean(self, bean_name: str) -> bool:
        """删除 Bean"""
        wb = self._open_beans()
        if not wb:
            return False
        try:
            bean = self._find_bean(wb.active, bean_name)
            if not bean:
                return False
            wb.active.delete_rows(bean.start, bean.end - bean.start + 1)
            self._save_workbook(wb, self.beans_file)
        finally:
            wb.close()

        print(f"✓ 已删除 Bean: {bean_name}")
        return True

    def update_bean(self, bean_name: str, sep: str = None, comment: str = None,
                    alias: str = None, parent: str = None, value_type: int = None, group: str = None) -> bool:
        """更新 Bean 属性

        Args:
            bean_name: Bean 名称
            sep: 分隔符（用于 list 类型的元素分隔）
            comment: 注释
            alias: 别名
            parent: 父类
            value_type: 是否为值类型（0=普通类，1=值类型/struct）
            group: 分组，空串表示两端都导
        """
        changes = {key: value for key, value in (("sep", sep), ("comment", comment), ("alias", alias),
                                                 ("parent", parent), ("value_type", value_type), ("group", group))
                   if value is not None}
        wb = self._open_beans()
        if not wb:
            return False
        try:
            rows = self._find_bean(wb.active, bean_name)
            if not rows:
                return False
            if not changes:
                print("警告: 没有指定要更新的属性")
                return False
            self._write_bean_cells(wb.active, rows.start, self.BEAN_COLUMNS, changes)
            bean = self._read_bean(wb.active, rows)
            self._save_workbook(wb, self.beans_file)
        finally:
            wb.close()

        print(f"✓ 已更新 Bean: {bean_name}")
        print(f"  更新属性: {', '.join(f'{key}={value}' for key, value in changes.items())}")
        if group is not None:
            self._print_export_sides(bean["fields"] or [{"name": bean_name}], bean["group"])
        return True

    def add_bean_field(self, bean_name: str, field_name: str, field_type: str, comment: str = "",
                       group: str = None, alias: str = "") -> bool:
        """给 Bean 加一个字段，写在它最后一个字段之后；其余行的内容与顺序不变。

        group 为 None 时沿用该 Bean 全部字段一致的分组，不一致就留空；空串表示明确留空。
        """
        item = {"name": field_name.strip(), "type": field_type.strip(), "comment": comment, "alias": alias}
        _checked_fields([item])
        wb = self._open_beans()
        if not wb:
            return False
        try:
            sheet = wb.active
            rows = self._find_bean(sheet, bean_name)
            if not rows:
                return False
            bean = self._read_bean(sheet, rows)
            if any(known["name"] == item["name"] for known in bean["fields"]):
                print(f"错误: Bean {bean_name} 的字段 '{item['name']}' 已存在")
                return False
            item["group"] = self._shared_group(bean["fields"]) if group is None else group

            row_num = rows.start  # 还没有字段时写在定义行
            if rows.fields:
                row_num = rows.fields[-1] + 1
                sheet.insert_rows(row_num)
                for column in range(1, sheet.max_column + 1):
                    sheet.cell(row_num, column)._style = copy.copy(sheet.cell(row_num - 1, column)._style)
            self._write_bean_cells(sheet, row_num, self.BEAN_FIELD_COLUMNS, item)
            self._save_workbook(wb, self.beans_file)
        finally:
            wb.close()

        print(f"✓ 已添加 Bean 字段: {bean_name}.{item['name']} ({item['type']})（第 {row_num} 行）")
        self._print_export_sides([item], bean["group"])
        return True

    def update_bean_field(self, bean_name: str, field_name: str, new_name: str = None, new_type: str = None,
                          comment: str = None, group: str = None) -> bool:
        """改 Bean 的一个字段，只写给出的几项；comment、group 给空串表示清空。"""
        changes = {key: value for key, value in (("name", new_name and new_name.strip()),
                                                 ("type", new_type and new_type.strip()),
                                                 ("comment", comment), ("group", group)) if value is not None}
        wb = self._open_beans()
        if not wb:
            return False
        try:
            found = self._find_bean_field(wb.active, bean_name, field_name)
            if not found:
                return False
            rows, index = found
            if not changes:
                print("警告: 没有指定要更新的属性")
                return False
            bean = self._read_bean(wb.active, rows)
            item = {**bean["fields"][index], **changes}
            _checked_fields([item])
            if any(known["name"] == item["name"] for known in bean["fields"][:index] + bean["fields"][index + 1:]):
                print(f"错误: Bean {bean_name} 的字段 '{item['name']}' 已存在")
                return False
            self._write_bean_cells(wb.active, rows.fields[index], self.BEAN_FIELD_COLUMNS, changes)
            self._save_workbook(wb, self.beans_file)
        finally:
            wb.close()

        print(f"✓ 已修改 Bean 字段: {bean_name}.{field_name}")
        print(f"  更新属性: {', '.join(f'{key}={value}' for key, value in changes.items())}")
        if group is not None:
            self._print_export_sides([item], bean["group"])
        return True

    def delete_bean_field(self, bean_name: str, field_name: str, force: bool = False) -> bool:
        """删除 Bean 的一个字段；删的是定义行上的首个字段时，由下一个字段顶上。"""
        wb = self._open_beans()
        if not wb:
            return False
        try:
            sheet = wb.active
            found = self._find_bean_field(sheet, bean_name, field_name)
            if not found:
                return False
            if not force:
                try:
                    confirmed = input(f"确认删除 Bean 字段 '{bean_name}.{field_name}'? (yes/N): ").lower() == "yes"
                except EOFError:
                    confirmed = False
                if not confirmed:
                    print("错误: 没有确认，已取消；要跳过确认请加 --force")
                    return False

            rows, index = found
            surplus = rows.fields[index]
            if surplus == rows.start:
                surplus = rows.fields[1] if len(rows.fields) > 1 else None
                for column in range(self.BEAN_FIELD_COLUMNS["name"], sheet.max_column + 1):
                    target = sheet.cell(rows.start, column)
                    target.value = None
                    if surplus:
                        source = sheet.cell(surplus, column)
                        target.value, target._style = source.value, copy.copy(source._style)
            if surplus:
                sheet.delete_rows(surplus)
            self._save_workbook(wb, self.beans_file)
        finally:
            wb.close()

        print(f"✓ 已删除 Bean 字段: {bean_name}.{field_name}")
        return True

    def _find_bean_field(self, sheet, bean_name: str, field_name: str) -> Optional[Tuple[BeanRows, int]]:
        """返回 (Bean 占的行, 字段序号)；Bean 或字段找不到时打印并返回 None。"""
        rows = self._find_bean(sheet, bean_name)
        if not rows:
            return None
        names = [sheet.cell(row, self.BEAN_FIELD_COLUMNS["name"]).value for row in rows.fields]
        if field_name not in names:
            print(f"错误: Bean {bean_name} 未找到字段 '{field_name}'")
            return None
        return rows, names.index(field_name)

    # ==================== 表操作 ====================

    def list_tables(self) -> List[Dict[str, Any]]:
        """列出所有表（包括 __tables__.xlsx 中的表和自动导入表）"""
        tables = []
        existing_names = set()

        # 1. 从 __tables__.xlsx 读取传统表定义
        if self.tables_file.exists():
            wb = openpyxl.load_workbook(self.tables_file)
            sheet = wb.active

            for row in sheet.iter_rows(values_only=True):  # ## 标题行由 _is_registry_row 排除
                full_name = row[1]  # B列
                if isinstance(full_name, str) and self._is_registry_row(row):
                    values = self._registry_values(row, "")
                    tables.append({"full_name": full_name,
                                   **{name: values[name] for name in self.LISTED_REGISTRY_COLUMNS},
                                   "source": "__tables__.xlsx"})
                    existing_names.add(full_name)

            wb.close()

        # 2. 扫描自动导入表（# 开头的文件）
        auto_tables = self._scan_auto_import_tables()
        for table in auto_tables:
            if table["full_name"] not in existing_names:
                tables.append(table)

        return tables

    def _scan_auto_import_tables(self) -> List[Dict[str, Any]]:
        """扫描自动导入表（# 开头的文件和 DGame # sheet）

        命名规则：
        - #ItemConfig.xlsx -> 表名 TbItemConfig，类型 ItemConfig
        - #ItemConfig-道具表.xlsx -> 表名 TbItemConfig，注释 道具表
        - reward/#Reward.xlsx -> 表名 reward.TbReward
        - 任意业务表中的 sheet "#ItemConfig-道具表" -> DGame split_sheets.py 临时拆表后自动导入
        """
        tables = []

        def scan_directory(directory: Path, module_prefix: str = ""):
            for item in directory.iterdir():
                if item.is_dir() and not item.name.startswith("."):
                    # 子目录，递归扫描
                    new_prefix = f"{module_prefix}.{item.name}" if module_prefix else item.name
                    scan_directory(item, new_prefix)
                elif item.is_file() and item.name.startswith("#") and item.suffix == ".xlsx":
                    # 跳过特殊文件
                    if item.name.startswith("##"):
                        continue

                    # 解析文件名
                    name_part = item.name[1:-5]  # 去掉 # 和 .xlsx
                    parts = name_part.split("-", 1)
                    base_name = parts[0]
                    comment = parts[1] if len(parts) > 1 else ""

                    # 构造表名
                    value_type = base_name
                    table_name = f"Tb{base_name}"
                    if module_prefix:
                        full_name = f"{module_prefix}.{table_name}"
                    else:
                        full_name = table_name

                    tables.append({
                        "full_name": full_name,
                        "value_type": value_type,
                        "input": item.relative_to(self.data_dir).as_posix(),
                        "index": "",  # 自动从表头读取
                        "mode": "",
                        "comment": comment,
                        "source": "auto-import"
                    })

        if self.data_dir.exists():
            scan_directory(self.data_dir)
            self._scan_auto_import_sheets(tables)

        return tables

    def _scan_auto_import_sheets(self, tables: List[Dict[str, Any]]) -> None:
        """扫描 DGame sheet 级自动导入表。"""
        schema_files = {"__tables__", "__beans__", "__enums__"}
        for path in self.data_dir.rglob("*.xlsx"):
            if path.name.startswith("~$") or path.stem in schema_files:
                continue
            try:
                wb = openpyxl.load_workbook(path, read_only=True)
            except Exception:
                continue
            for sheet_name in wb.sheetnames:
                if not sheet_name.startswith("#") or sheet_name.startswith("##"):
                    continue
                name_part = sheet_name[1:]
                parts = name_part.split("-", 1)
                base_name = parts[0].strip()
                if not base_name:
                    continue
                comment = parts[1].strip() if len(parts) > 1 else ""
                tables.append({
                    "full_name": f"Tb{base_name}",
                    "value_type": base_name,
                    "input": path.relative_to(self.data_dir).as_posix(),
                    "sheet": sheet_name,
                    "index": "",
                    "mode": "",
                    "comment": comment,
                    "source": "auto-import-sheet-split"
                })
            wb.close()

    def _tables(self) -> List[Dict[str, Any]]:
        """list_tables 的进程内缓存：每个进程只读一次登记表并扫描一次自动导入；写 __tables__.xlsx 或 # 文件后重读。"""
        if self._table_cache is None:
            self._table_cache = self.list_tables()
        return self._table_cache

    def get_table(self, table_name: str) -> Optional[Dict[str, Any]]:
        """获取指定表的定义"""
        tables = self._tables()
        for table in tables:
            if table["full_name"] == table_name or table["full_name"].endswith("." + table_name):
                return table
        return None

    # 用户偏好设置
    USER_PREFERENCES = {
        "prefer_auto_import": False  # DGame 默认推荐 __tables__.xlsx 显式注册；# 自动导入支持但不默认推荐
    }

    def set_preference(self, key: str, value: Any) -> None:
        self.USER_PREFERENCES[key] = value
        (self.cache_dir / "preferences.json").write_text(json.dumps(self.USER_PREFERENCES, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"✓ 已保存偏好设置: {key} = {value}")

    def get_preference(self, key: str, default: Any = None) -> Any:
        """获取用户偏好"""
        return self.USER_PREFERENCES.get(key, default)

    def add_table(self, full_name: str, fields: List[Dict], value_type: str = "",
                  input_file: str = "", sheet_name: str = "", mode: str = "",
                  comment: str = "", index: str = "", groups: List[str] = None,
                  auto_import: bool = None, vertical: bool = False,
                  read_schema_from_file: Optional[bool] = None, output: str = "") -> bool:
        """新增配置表

        Args:
            full_name: 表全名 (如 TbItemConfig)
            fields: 字段列表，格式 [{"name": "id", "type": "int", "comment": "ID", "group": "c"}]
            value_type: 值类型 (如 TbItemConfig)
            input_file: 输入文件名 (如 item.xlsx)
            sheet_name: Sheet名称（可选，默认使用表名）
            mode: 模式
            comment: 表注释
            index: 主键定义 (如 "id" 或 "id1+id2")
            groups: 分组列表 (如 ["c", "s"])
            auto_import: 是否使用自动导入格式（None 时使用用户偏好，默认 False 即在 __tables__.xlsx 注册）
            vertical: 是否使用纵表模式（适合单例表）
            read_schema_from_file: 是否从业务 Excel 的标记行读取 schema；不传时根据现有文件或新建表结构明确推断
            output: 登记行 K 列输出文件名（可选）
        """
        # 分组没给时取 groups，groups 也没给就留空（两端都导）
        fields = [{**field, "group": self._normalize_group(field.get("group") or groups)} for field in fields]
        # 决定是否使用自动导入格式（DGame 默认在 __tables__.xlsx 显式注册）
        use_auto_import = auto_import if auto_import is not None else self.get_preference("prefer_auto_import", False)

        # 提取表名（去掉模块前缀）
        table_short_name = full_name.split(".")[-1] if "." in full_name else full_name
        # 去掉 Tb 前缀获取 value_type
        if table_short_name.startswith("Tb"):
            record_type = table_short_name[2:]
        else:
            record_type = table_short_name

        if use_auto_import:
            # 自动导入格式：#表名-注释.xlsx
            if not comment:
                comment = table_short_name  # 默认用表名作为注释
            auto_file_name = f"#{record_type}-{comment}.xlsx"
            # 处理模块前缀，创建子目录
            if "." in full_name:
                module_name = full_name.split(".")[0]
                target_dir = self.data_dir / module_name
                # 确保子目录存在
                target_dir.mkdir(parents=True, exist_ok=True)
                excel_path = target_dir / auto_file_name
            else:
                excel_path = self.data_dir / auto_file_name

            # 检查文件是否已存在
            if excel_path.exists():
                print(f"错误: 自动导入文件已存在 {auto_file_name}")
                return False

            # 创建自动导入格式的 Excel 文件
            self._create_table_excel(excel_path, fields,
                                     self._vertical_sheet_name(excel_path) if vertical else "Sheet1", vertical)

            print(f"✓ 已创建自动导入表: {auto_file_name}")
            print(f"  表名: {table_short_name}")
            print(f"  记录类型: {record_type}")
            print(f"  注释: {comment}")
            self._print_export_sides(fields)
            if vertical:
                print(f"  模式: 纵表")
            return True

        # 传统方式：在 __tables__.xlsx 中注册
        # 检查是否已存在
        existing = self.get_table(full_name)
        if existing:
            print(f"错误: 表 {full_name} 已存在；只改登记请用 table register {full_name} --update")
            return False

        if not value_type:
            value_type = record_type
        if not input_file:
            if "." in full_name:
                module = full_name.split(".")[0]
                input_file = f"{module}/{record_type.lower()}.xlsx"
            else:
                input_file = f"{record_type.lower()}.xlsx"

        if "@" in input_file:
            data_file, input_sheet = self._resolve_input_path(input_file)
            sheet_name = sheet_name or input_sheet or ""
        else:
            data_file = self.data_dir / input_file
        self._guard_workbook_write(data_file)
        if vertical:
            mode = mode or "one"
        if read_schema_from_file is None:
            read_schema_from_file = True
            if data_file.is_file():
                source_wb = None
                try:
                    source_wb = openpyxl.load_workbook(data_file, read_only=True, data_only=True)
                    source_sheet = (
                        source_wb[sheet_name]
                        if sheet_name and sheet_name in source_wb.sheetnames
                        else source_wb.active
                    )
                    read_schema_from_file = any(
                        source_sheet.cell(row=row, column=1).value in ("##var", "##type", *self.VERTICAL_MARKERS)
                        for row in range(1, min(source_sheet.max_row, 30) + 1)
                    )
                except Exception:
                    read_schema_from_file = False
                finally:
                    if source_wb is not None:
                        source_wb.close()

        excel_path = data_file
        # 新建的竖表独占文件时登记 input 只写文件
        own_vertical_file = vertical and not sheet_name and not excel_path.exists()
        if not sheet_name:
            sheet_name = self._vertical_sheet_name(excel_path) if own_vertical_file else \
                full_name.split(".")[-1] if excel_path.exists() else "Sheet1"
        reuse_existing_sheet = False
        if excel_path.exists():
            existing_wb = openpyxl.load_workbook(excel_path, read_only=True, data_only=True)
            try:
                if sheet_name in existing_wb.sheetnames:
                    existing_sheet = existing_wb[sheet_name]
                    markers = {
                        existing_sheet.cell(row=row, column=1).value
                        for row in range(1, min(existing_sheet.max_row, 30) + 1)
                    }
                    if markers & {"##var", "##type", *self.VERTICAL_MARKERS}:
                        reuse_existing_sheet = True
                    else:
                        print(f"错误: Sheet '{sheet_name}' 已存在且没有 Luban 表头，拒绝覆盖已有数据")
                        return False
            finally:
                existing_wb.close()
            if not reuse_existing_sheet:
                self._load_writable_workbook(excel_path).close()  # 文件写不了时在登记之前就停下

        # 1. 在 __tables__.xlsx 中注册表定义（与 table register 同一写入）
        # 全部字段的分组都写了且相同才登记成表的分组；登记到已有 Sheet 时以 Sheet 里的字段为准
        if reuse_existing_sheet:
            fields = self._sheet_data(excel_path, sheet_name)["fields"]
        table_group = self._shared_group(fields)
        if not self.register_table(full_name, {
            "value_type": value_type,
            "read_schema_from_file": bool(read_schema_from_file),
            "input": self._format_input_path(data_file, None if own_vertical_file else sheet_name),
            "index": index,
            "mode": mode,
            "group": table_group,
            "comment": comment,
            "output": output,
        }):
            return False

        # 2. 创建数据表 Excel 文件（或添加 sheet）
        # --input 缺省时自动推导路径
        if not input_file:
            # 从 full_name 推导: Map.TbItemConfig → 道具配置表.xlsx
            # 从 record_type 推导: Item → item.xlsx
            if "." in full_name:
                module = full_name.split(".")[0]
                input_file = f"{module}/{record_type.lower()}.xlsx"
            else:
                input_file = f"{record_type.lower()}.xlsx"

        if not reuse_existing_sheet:
            self._create_table_excel(excel_path, fields, sheet_name, vertical)

        # 3. 自动 validate 创建的 xlsx
        validate_result = self.validate_table(full_name)
        if not validate_result["valid"]:
            print(f"  ⚠ 创建后验证发现问题:")
            for err in validate_result["errors"]:
                print(f"    ✗ {err}")
            for warn in validate_result.get("warnings", []):
                print(f"    ⚠ {warn}")

        print(f"✓ 已添加表: {full_name}")
        print(f"  数据文件: {excel_path}")
        print(f"  Sheet: {sheet_name}")
        self._print_export_sides(fields, table_group)
        if vertical:
            print(f"  模式: 纵表")
        return True

    @staticmethod
    def _vertical_sheet_name(excel_path: Path) -> str:
        """新建竖表的 Sheet 名等于文件名（不含扩展名），与工程现有竖表一致。"""
        return excel_path.stem

    def check_legacy_tables(self) -> List[Dict[str, Any]]:
        """列出显式注册表，并给出可选自动导入文件名。

        DGame 不把显式注册表视为 legacy；该命令只用于审视当前表来源。
        """
        legacy_tables = []

        # 检查 __tables__.xlsx 中的表
        tables = self._tables()
        for table in tables:
            input_file = table.get("input", "")
            if input_file and not input_file.startswith("#"):
                # 非自动导入格式
                table_name = table["full_name"]
                comment = table.get("comment", "")
                short_name = table_name.split(".")[-1]

                # 生成建议的自动导入文件名
                if short_name.startswith("Tb"):
                    record_type = short_name[2:]
                else:
                    record_type = short_name

                suggested_name = f"#{record_type}-{comment if comment else short_name}.xlsx"

                legacy_tables.append({
                    "current_name": table_name,
                    "current_file": input_file,
                    "suggested_file": suggested_name,
                    "comment": comment
                })

        return legacy_tables

    def suggest_auto_import_migration(self) -> None:
        """展示显式注册表和可选自动导入文件名，不建议迁移。"""
        legacy_tables = self.check_legacy_tables()

        if not legacy_tables:
            print("✓ 未发现可展示的显式注册表")
            return

        print(f"发现 {len(legacy_tables)} 个 __tables__.xlsx 显式注册表：")
        print()
        for t in legacy_tables:
            print(f"  • {t['current_name']}")
            print(f"    当前文件: {t['current_file']}")
            print(f"    可选自动导入文件名: {t['suggested_file']}")
            print()

        print("DGame 默认仍推荐 __tables__.xlsx 显式注册；不要为了自动导入而迁移。")

    def migrate_to_auto_import(self, table_name: str = None) -> bool:
        """将表迁移到自动导入格式

        Args:
            table_name: 要迁移的表名（None 表示迁移所有）
        """
        print("错误: DGame luban_helper 禁止自动迁移到 # 自动导入格式。")
        print("原因: 当前项目默认推荐 __tables__.xlsx 显式注册；如确需迁移，请人工评估后手动处理。")
        return False
        # DGame 版本保留命令入口，但不执行自动迁移。
        legacy_tables = self.check_legacy_tables()

        if not legacy_tables:
            print("✓ 没有需要迁移的表")
            return True

        if table_name:
            # 迁移指定表
            legacy_tables = [t for t in legacy_tables if t["current_name"] == table_name or t["current_name"].endswith("." + table_name)]
            if not legacy_tables:
                print(f"错误: 表 {table_name} 不是老格式或不存在")
                return False

        import shutil

        for t in legacy_tables:
            old_path = self.data_dir / t["current_file"]
            new_path = self.data_dir / t["suggested_file"]

            if old_path.exists():
                # 重命名文件
                shutil.move(str(old_path), str(new_path))
                print(f"✓ 迁移: {t['current_file']} -> {t['suggested_file']}")
            else:
                print(f"⚠ 文件不存在: {t['current_file']}")

        # 从 __tables__.xlsx 中删除这些表的定义
        if self.tables_file.exists():
            wb = self._load_writable_workbook(self.tables_file)
            sheet = wb.active

            rows_to_delete = []
            for row in range(4, sheet.max_row + 1):
                name = sheet.cell(row=row, column=2).value
                if name:
                    for t in legacy_tables:
                        if name == t["current_name"]:
                            rows_to_delete.append(row)
                            break

            for row in sorted(rows_to_delete, reverse=True):
                sheet.delete_rows(row)

            self._save_workbook(wb, self.tables_file)
            wb.close()

        print()
        print(f"✓ 已迁移 {len(legacy_tables)} 个表到自动导入格式")
        return True

    def _create_table_excel(self, excel_path: Path, fields: List[Dict],
                            sheet_name: str = "Sheet1", vertical: bool = False):
        """创建数据表 Excel 文件或添加 sheet

        Excel 结构:
        横表（默认）:
        行1: ##var | field1 | field2 | ...
        行2: ##type | type1 | type2 | ...
        行3+: ## | comment1 | comment2 | ... (可多行，用 | 分隔)
        行N: ##group | group1 | group2 | ... (没写分组的格留空)
        行N+1+: 数据行

        纵表（与工程现有竖表一致）:
        行1: ##column#var | ##type | (空) | ##group | ##
        行2: 说明行（具体参数 / 描述）
        行3+: 字段名 | 类型 | 值 | 分组 | 注释
        """
        # 检查文件是否已存在
        if excel_path.exists():
            # 打开已有文件，添加新 sheet
            wb = self._load_writable_workbook(excel_path)
            # 检查 sheet 是否已存在
            if sheet_name in wb.sheetnames:
                print(f"  警告: Sheet '{sheet_name}' 已存在，将覆盖")
                # 删除已有 sheet
                del wb[sheet_name]
            # 创建新 sheet
            sheet = wb.create_sheet(title=sheet_name)
        else:
            # 创建新文件
            wb = openpyxl.Workbook()
            sheet = wb.active
            sheet.title = sheet_name

        if vertical:
            for row in self.VERTICAL_HEADER:
                sheet.append(row)
            for field in fields:
                kind = field.get("type", "")
                base = kind.split("#")[0]
                default = field.get("default", False if base == "bool" else 0 if base in ("byte", "short", "int", "long", "float", "double") else None)
                sheet.append((field.get("name", ""), kind, default, field.get("group") or None, field.get("comment") or None))
        else:
            # 横表模式（默认）
            # 行1: ##var 行 (字段名)
            sheet.cell(row=1, column=1, value="##var")
            for i, field in enumerate(fields, start=2):
                sheet.cell(row=1, column=i, value=field.get("name", ""))

            # 行2: ##type 行 (类型)
            sheet.cell(row=2, column=1, value="##type")
            for i, field in enumerate(fields, start=2):
                sheet.cell(row=2, column=i, value=field.get("type", ""))

            # 行3+: ## 行 (注释，支持多行，用 | 分隔)
            # 找出最大注释行数
            max_comment_rows = 1
            comment_rows = []  # 存储每个字段的多行注释列表
            for field in fields:
                comment = field.get("comment", "")
                # 用 | 分隔多行注释
                comments = [c.strip() for c in comment.split("|") if c.strip()]
                if not comments:
                    comments = [""]  # 至少有一行（空）
                comment_rows.append(comments)
                max_comment_rows = max(max_comment_rows, len(comments))

            # 写入多行注释
            for row_idx in range(max_comment_rows):
                row_num = 3 + row_idx
                sheet.cell(row=row_num, column=1, value="##")
                for i, comments in enumerate(comment_rows, start=2):
                    comment = comments[row_idx] if row_idx < len(comments) else ""
                    sheet.cell(row=row_num, column=i, value=comment)

            # ##group 行：分组全空也留着这一行，之后加字段才写得进分组
            group_row = 3 + max_comment_rows
            sheet.cell(row=group_row, column=1, value="##group")
            for i, field in enumerate(fields, start=2):
                sheet.cell(row=group_row, column=i, value=field.get("group") or None)

        # 保存文件
        excel_path.parent.mkdir(parents=True, exist_ok=True)
        self._save_workbook(wb, excel_path)
        wb.close()

    def delete_table(self, table_name: str, delete_data: bool = False) -> bool:
        """删除配置表

        Args:
            table_name: 表名称
            delete_data: 是否同时删除数据文件
        """
        if not self.tables_file.exists():
            print(f"错误: 文件不存在 {self.tables_file}")
            return False

        wb = self._load_writable_workbook(self.tables_file)
        sheet = wb.active

        target_row = self._find_registry_row(sheet, table_name, short=True)
        if not target_row:
            print(f"错误: 未找到表 {table_name}")
            wb.close()
            return False
        target_full_name = sheet.cell(target_row, 2).value
        target_input = sheet.cell(target_row, self._registry_column("input")).value

        # 删除表定义行
        sheet.delete_rows(target_row)
        self._save_workbook(wb, self.tables_file)
        wb.close()

        # 可选：删除数据文件
        if delete_data and target_input:
            data_files = {}
            for data_file, _ in self._resolve_input_paths(str(target_input)):
                data_files[str(data_file.resolve())] = data_file
            other_tables = [table for table in self._tables()
                            if table.get("full_name") != target_full_name]
            for data_file in data_files.values():
                if not data_file.exists():
                    continue
                shared_tables = []
                resolved_data_file = data_file.resolve()
                for table in other_tables:
                    input_value = table.get("input")
                    if not isinstance(input_value, str) or not input_value:
                        continue
                    try:
                        candidates = self._resolve_input_paths(input_value)
                        if any(candidate.resolve() == resolved_data_file for candidate, _ in candidates):
                            shared_tables.append(table.get("full_name", "<unknown>"))
                    except (OSError, ValueError):
                        continue

                if shared_tables:
                    print(f"⚠ 数据文件被其他表共享，保留文件: {data_file}；共享表: {', '.join(shared_tables)}")
                else:
                    data_file.unlink()
                    print(f"✓ 已删除数据文件: {data_file}")

        print(f"✓ 已删除表: {table_name}")
        return True

    def update_table(self, table_name: str, comment: str = None, input_file: str = None,
                     mode: str = None, value_type: str = None) -> bool:
        """更新表属性

        Args:
            table_name: 表名称
            comment: 注释
            input_file: 输入文件名
            mode: 模式
            value_type: 值类型
        """
        if not self.tables_file.exists():
            print(f"错误: 文件不存在 {self.tables_file}")
            return False

        wb = self._load_writable_workbook(self.tables_file)
        sheet = wb.active

        target_row = self._find_registry_row(sheet, table_name, short=True)
        if not target_row:
            print(f"错误: 未找到表 {table_name}")
            wb.close()
            return False

        # 更新属性
        # 列索引：B=2 full_name, C=3 value, E=5 input, F=6 index, G=7 mode, I=9 comment
        updated = []
        if comment is not None:
            sheet.cell(row=target_row, column=9, value=comment)
            updated.append(f"comment={comment}")
        if input_file is not None:
            sheet.cell(row=target_row, column=5, value=input_file)
            updated.append(f"input={input_file}")
        if mode is not None:
            sheet.cell(row=target_row, column=7, value=mode)
            updated.append(f"mode={mode}")
        if value_type is not None:
            sheet.cell(row=target_row, column=3, value=value_type)
            updated.append(f"value_type={value_type}")

        if not updated:
            print("警告: 没有指定要更新的属性")
            wb.close()
            return False

        self._save_workbook(wb, self.tables_file)
        wb.close()

        print(f"✓ 已更新表: {table_name}")
        print(f"  更新属性: {', '.join(updated)}")
        return True

    # __tables__.xlsx 的 C–K 列 {列名: 说明}，B 列为 full_name；table register 的选项也由它生成
    REGISTRY_COLUMNS = {"value_type": "记录类名", "read_schema_from_file": "是否从 Excel 读取定义",
                        "input": "文件列表", "index": "主键", "mode": "模式", "group": "分组 (如 c 或 c,s)",
                        "comment": "注释", "tags": "标签", "output": "输出文件名"}
    REGISTRY_LAST_COL = 2 + len(REGISTRY_COLUMNS)  # K 列
    # list_tables 输出的登记列（顺序即输出顺序）
    LISTED_REGISTRY_COLUMNS = ("value_type", "input", "index", "mode", "group", "comment")

    @classmethod
    def _registry_values(cls, row: tuple, default: Any = None) -> Dict[str, Any]:
        """登记行按 REGISTRY_COLUMNS 取 C–K 列的值；空格与缺列取 default。"""
        return {name: cls._cell(row, 2 + offset, default) for offset, name in enumerate(cls.REGISTRY_COLUMNS)}

    @classmethod
    def _registry_column(cls, name: str) -> int:
        """登记列名对应的 1 基列号。"""
        return 3 + list(cls.REGISTRY_COLUMNS).index(name)

    @staticmethod
    def _cell_text(value: Any) -> str:
        """单元格值规范成可比较的文本：None 为空串，布尔为 true / false，其余去首尾空白。"""
        if isinstance(value, bool):
            return "true" if value else "false"
        return "" if value is None else str(value).strip()

    @classmethod
    def _is_registry_row(cls, row: tuple) -> bool:
        """登记行：A 列不是 ## 标记、B 列有表名且 C–K 至少一列有值；只有 B 列有值的是分区标题行。"""
        if cls._cell_text(row[0]).startswith("##") or not cls._cell_text(row[1]):
            return False
        return any(cls._cell_text(value) for value in row[2:cls.REGISTRY_LAST_COL])

    def _find_registry_row(self, sheet, table_name: str, short: bool = False) -> Optional[int]:
        """按表名找登记行，与标题占几行无关；short 时也接受省去模块名的写法，同 get_table。"""
        for row_num, row in enumerate(sheet.iter_rows(max_col=self.REGISTRY_LAST_COL, values_only=True), start=1):
            if self._is_registry_row(row):
                full_name = self._cell_text(row[1])
                if full_name == table_name or (short and full_name.endswith("." + table_name)):
                    return row_num
        return None

    def register_table(self, full_name: str, columns: Dict[str, Any], update: bool = False) -> bool:
        """只写 __tables__.xlsx 的登记行，不建、不改源表。

        columns 只含命令给出的列；比较“同内容”时没给出的列按空值算。
        同名同内容跳过，同名不同内容报错并逐列列出差异，update=True 时只覆盖给出的列。
        """
        if not self.tables_file.exists():
            print(f"错误: 文件不存在 {self.tables_file}")
            return False
        if "group" in columns:
            columns = {**columns, "group": self._normalize_group(columns["group"])}

        wb = self._load_writable_workbook(self.tables_file)
        try:
            sheet = wb.active
            row_num = self._find_registry_row(sheet, full_name)
            if row_num:
                existing = self._registry_values(next(sheet.iter_rows(
                    min_row=row_num, max_row=row_num, max_col=self.REGISTRY_LAST_COL, values_only=True)))
                diffs = [(name, self._cell_text(existing[name]), self._cell_text(columns.get(name)))
                         for name in self.REGISTRY_COLUMNS
                         if self._cell_text(existing[name]) != self._cell_text(columns.get(name))]
                if not diffs:
                    print(f"✓ 已登记，跳过: {full_name}")
                    return True
                if not update:
                    self._print_conflict(f"表 {full_name} 已登记", f"第 {row_num} 行", diffs)
                    return False
                changed = [name for name in columns
                           if self._cell_text(existing[name]) != self._cell_text(columns[name])]
                if not changed:
                    print(f"✓ 给出的列与现有登记一致，无需覆盖: {full_name}")
                    return True
            else:
                missing = [name for name in ("value_type", "input") if not self._cell_text(columns.get(name))]
                if missing:
                    print(f"错误: 新登记必须给出 {', '.join('--' + name.replace('_', '-') for name in missing)}")
                    return False
                row_num = next((num for num in range(sheet.max_row, 0, -1)
                                if any(self._cell_text(sheet.cell(num, col).value)
                                       for col in range(1, self.REGISTRY_LAST_COL + 1))), 0) + 1
                sheet.cell(row=row_num, column=2, value=full_name)
                changed = list(columns)

            for name in changed:
                value = columns[name]
                if not isinstance(value, bool):
                    value = self._cell_text(value) or None
                # .value 赋值才能清空格；cell(value=None) 不赋值
                sheet.cell(row=row_num, column=self._registry_column(name)).value = value
            self._save_workbook(wb, self.tables_file)
        finally:
            wb.close()

        print(f"✓ 已登记: {full_name}（第 {row_num} 行，写入 {', '.join(changed)}）")
        return True

    def unregister_table(self, full_name: str) -> bool:
        """只删 __tables__.xlsx 的登记行，不动源表。"""
        if not self.tables_file.exists():
            print(f"错误: 文件不存在 {self.tables_file}")
            return False
        wb = self._load_writable_workbook(self.tables_file)
        try:
            row_num = self._find_registry_row(wb.active, full_name)
            if not row_num:
                print(f"错误: 未登记表 {full_name}")
                return False
            wb.active.delete_rows(row_num)
            self._save_workbook(wb, self.tables_file)
        finally:
            wb.close()
        print(f"✓ 已注销登记: {full_name}（源表未改动）")
        return True

    # ==================== 字段操作 ====================

    def _resolve_input_path(self, input_val: str) -> Tuple[Path, Optional[str]]:
        """解析 Luban input 字段为 (excel_path, sheet_name)。

        Luban input 语法:
          - 单文件: "Map/map.xlsx" → (data_dir/Map/map.xlsx, None)
          - 多 sheet @ 语法: "战斗/技能基础@技能配置表.xlsx"
            → (data_dir/战斗/技能配置表.xlsx, "技能基础")
            即: @ 之前是 目录/sheet名，@ 之后是 文件名

        Args:
            input_val: __tables__.xlsx 中 input 列的值

        Returns:
            (Path, Optional[str]): (绝对路径, sheet名或None)
        """
        input_str = str(input_val).strip()
        if "@" in input_str:
            # Luban @ 语法: "目录/sheet名@文件名.xlsx"
            # @ 之前 = 目录/sheet名, @ 之后 = 文件名
            before_at, after_at = input_str.split("@", 1)
            # before_at 的最后一段是 sheet 名，前面是目录
            before_parts = before_at.rstrip("/").rsplit("/", 1)
            if len(before_parts) == 2:
                directory = before_parts[0]
                sheet_name = before_parts[1]
            else:
                directory = ""
                sheet_name = before_parts[0]
            # after_at 是文件名
            file_name = after_at.strip()
            if directory:
                excel_path = self.data_dir / directory / file_name
            else:
                excel_path = self.data_dir / file_name
            return (excel_path, sheet_name)
        else:
            # 无 @ 语法: 直接作为相对路径
            return (self.data_dir / input_str, None)

    def _resolve_input_paths(self, input_val: str) -> List[Tuple[Path, Optional[str]]]:
        """解析单文件或逗号分隔的多个 Luban input 文件。"""
        return [
            self._resolve_input_path(part.strip())
            for part in str(input_val or "").split(",")
            if part.strip()
        ]

    # ---------- 数据位置 ----------

    def _existing_file(self, path: Path) -> Optional[Path]:
        """input 解析出的文件；不存在时按文件名在数据目录下查找第一个同名文件，找不到返回 None。"""
        if path.exists():
            return path
        return next(iter(self.data_dir.glob(f"**/{path.name}")), None)

    def _book(self, path: Path) -> Tuple[List[Tuple[str, Any]], str]:
        """工作簿的 [(Sheet 标题, A1 值)] 与活动 Sheet 标题；每个文件每个进程只读一次，写入后失效。"""
        key = Path(path).resolve()
        if key not in self._books:
            wb = openpyxl.load_workbook(path, read_only=True)
            try:
                self._books[key] = ([(ws.title, ws.cell(row=1, column=1).value) for ws in wb.worksheets],
                                    wb.active.title)
            finally:
                wb.close()
        return self._books[key]

    def _location(self, path: Path, sheet_name: Optional[str] = None) -> DataLocation:
        """文件里的一个 Sheet（不给时取活动 Sheet）；Sheet 不存在时照样返回，读取时再报“Sheet 不存在”。"""
        sheets, active = self._book(path)
        title = sheet_name or active
        return DataLocation(path, title, self._format_target(path, title),
                            dict(sheets).get(title) in self.VERTICAL_MARKERS)

    def _find_table(self, table_name: str) -> Optional[Dict[str, Any]]:
        """按全名或末段找登记表；找不到时按记录类型名找 # 自动导入文件（TbItem 与 Item 都能找到 #Item-*.xlsx）。"""
        table = self.get_table(table_name)
        if table:
            return table
        short_name = table_name.split(".")[-1]
        record_type = short_name[2:] if short_name.startswith("Tb") else short_name
        return next((item for item in self._tables()
                     if item["source"] == "auto-import" and item["value_type"] == record_type), None)

    def _locate(self, table_name: str, sheet_name: str = None, target: str = None) -> Optional[TableLocations]:
        """数据位置的唯一解析入口：所有带表名的命令都经过这里。

        - 缺省位置：input 整列按一个路径解析，文件不存在时按文件名查找（多文件表因此落在最后一个文件）；
          Sheet 取 input 的 @Sheet，没有时取活动 Sheet。
        - 全部位置：缺省位置，加登记表 input 逗号分隔的每个文件：带 @ 只取该 Sheet，否则取文件里全部
          Luban 横表 / 竖表 Sheet（A1 以 ## 开头；# 开头的 Sheet 是另一张自动导入表，不算）。
        - --sheet：在缺省文件与全部 input 文件的全部 Sheet 里查找；多个文件重名时抛 LocationError 并列出候选；
          都没有时仍指向缺省文件，读取时报“Sheet 不存在”。
        - --target：<相对路径>[@Sheet]，也接受 input 列的 Sheet@<相对路径>（以 .xlsx / .xlsm 结尾的一侧是文件），
          必须恰好对应全部位置中的一个，否则抛 LocationError 并列出全部位置。

        表或数据文件找不到时返回 None，由调用方按各自原有文案报错。
        """
        table = self._find_table(table_name)
        if not table or not table.get("input") or isinstance(table.get("input"), bool):
            return None
        default_path, default_sheet = self._resolve_input_path(table["input"])
        default_path = self._existing_file(default_path)
        if not default_path:
            return None
        default = self._location(default_path, default_sheet)

        parts = []
        if table.get("source") == "__tables__.xlsx":
            for path, sheet in self._resolve_input_paths(table["input"]):
                path = self._existing_file(path)
                if path:
                    parts.append((path, sheet))
        locations = [default]
        for path, sheet in parts:
            sheets, _ = self._book(path)
            names = [sheet] if sheet else [title for title, a1 in sheets
                                           if not title.startswith("#") and str(a1 or "").startswith("##")]
            for name in names:
                location = self._location(path, name)
                if name in dict(sheets) and not any(location.same(known) for known in locations):
                    locations.append(location)

        if target:
            if sheet_name:
                raise LocationError("--target 已含 Sheet，不能同时给出 --sheet")
            rel, _, target_sheet = (part.strip() for part in target.partition("@"))
            if target_sheet.lower().endswith((".xlsx", ".xlsm")):
                rel, target_sheet = target_sheet, rel
            target_path = (self.data_dir / rel).resolve()
            candidates = [loc for loc in locations if loc.path.resolve() == target_path
                          and (not target_sheet or loc.sheet == target_sheet)]
            if len(candidates) != 1:
                reason = "所在文件有多个 Sheet，请写成 <相对路径>@Sheet" if candidates else f"不是表 {table_name} 的数据位置"
                raise LocationError("\n".join([f"--target {target} {reason}；可选:",
                                               *(f"  {loc.target}" for loc in locations)]))
            selected = candidates[0]
        elif sheet_name:
            paths = []
            for path in [default_path, *(path for path, _ in parts)]:
                if not any(path.resolve() == known.resolve() for known in paths):
                    paths.append(path)
            hits = [path for path in paths if sheet_name in dict(self._book(path)[0])]
            if len(hits) > 1:
                raise LocationError("\n".join([
                    f"Sheet '{sheet_name}' 在表 {table_name} 的 {len(hits)} 个文件里重名，无法确定位置；"
                    "候选（--target 写法）:", *(f"  {self._format_target(path, sheet_name)}" for path in hits)]))
            selected = self._location(hits[0] if hits else default_path, sheet_name)
        else:
            selected = default
        return TableLocations(table_name, table, default, locations, selected, sheet_name, target)

    def _locate_or_report(self, table_name: str, sheet_name: str = None,
                          target: str = None) -> Optional[TableLocations]:
        """_locate；表或数据文件找不到时打印“未找到表”并返回 None。"""
        located = self._locate(table_name, sheet_name, target)
        if not located:
            print(f"错误: 未找到表 {table_name} 的数据文件")
        return located

    def _locate_or_raise(self, table_name: str, sheet_name: str = None) -> TableLocations:
        """_locate；直接返回内容、不返回成败的读函数用它，表或数据文件找不到时抛 LocationError。"""
        located = self._locate(table_name, sheet_name)
        if not located:
            raise LocationError(f"未找到表 {table_name} 的数据文件")
        return located

    def _open_sheet(self, location: DataLocation):
        """可写打开位置所在的工作簿，返回 (工作簿, Sheet)；Sheet 不存在时打印、关闭工作簿并返回 None。"""
        wb = self._load_writable_workbook(location.path)
        if location.sheet not in wb.sheetnames:
            print(f"错误: Sheet '{location.sheet}' 不存在")
            wb.close()
            return None
        return wb, wb[location.sheet]

    def list_fields(self, table_name: str, sheet_name: str = None) -> List[Dict[str, Any]]:
        """列出表的所有字段；找不到表、数据文件或 Sheet 时抛 LocationError。"""
        located = self._locate_or_raise(table_name, sheet_name)
        return self._sheet_data(located.selected.path, located.selected.sheet)["fields"]

    def add_field(self, table_name: str, field_name: str, field_type: str = "",
                  field_comment: str = "", field_group: Optional[str] = None,
                  sheet_name: str = None, position: int = -1) -> bool:
        """添加字段到表

        横表写入前会删掉没有内容的列；所有原有 `##var`/`##type`/`##group`/`##` 行及其顺序保持不变。
        新增字段写入第一组 `##var`/`##type`，注释写入表头已有的 `##` 注释行，不增加行。

        Args:
            table_name: 表名称
            field_name: 字段名
            field_type: 字段类型
            field_comment: 字段注释（用 | 分到多行 ## 注释，段数超过现有注释行数时拒绝）
            field_group: 字段分组；None 时沿用该 Sheet 全部字段一致的分组，不一致就留空，空串表示明确留空
            sheet_name: Sheet名（多 sheet 文件需要指定）
            position: 插到第几个字段之前（从 0 开始，同 field list 的顺序；-1 或超出范围表示末尾）
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path
        table_group = (located.table or {}).get("group", "")

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened
            if field_group is None:
                field_group = self._shared_group(self._sheet_data(excel_path, located.selected.sheet)["fields"])
            field_group = self._normalize_group(field_group)

            if self._is_vertical_sheet(sheet):
                # 竖表一字段一行：追加或插到第 position 个字段前，值列留空，用 row update --key 填
                columns = self._vertical_columns(next(sheet.iter_rows(max_row=1, values_only=True), ()))
                fields = self._parse_vertical_data(sheet, excel_path)["fields"]
                if any(field["name"] == field_name for field in fields):
                    print(f"错误: 字段 '{field_name}' 已存在")
                    wb.close()
                    return False
                if field_group and "group" not in columns:
                    print("错误: 竖表第 1 行没有 ##group 列")
                    wb.close()
                    return False
                if 0 <= position < len(fields):
                    row = fields[position]["row"]
                    sheet.insert_rows(row)
                else:
                    row = max((num for num, values in enumerate(sheet.iter_rows(values_only=True), 1)
                               if any(value is not None for value in values)), default=1) + 1
                sheet.cell(row=row, column=1).value = field_name
                sheet.cell(row=row, column=columns["type"] + 1).value = field_type
                if "group" in columns:
                    sheet.cell(row=row, column=columns["group"] + 1).value = field_group or None
                if "comment" in columns:
                    sheet.cell(row=row, column=columns["comment"] + 1).value = field_comment or None
                self._save_workbook(wb, excel_path)
                wb.close()
                print(f"✓ 已添加竖表字段: {field_name} ({field_type})，值用 row update --key {field_name} 填写")
                self._print_export_sides([{"name": field_name, "group": field_group}], table_group)
                return True

            columns = FieldColumns(self, wb, sheet, excel_path)
            columns.add(field_name, field_type, field_comment, field_group, position)
            columns.save()
            wb.close()

            print(f"✓ 已添加字段: {field_name} ({field_type})")
            self._print_export_sides([{"name": field_name, "group": field_group}], table_group)
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    def update_field(self, table_name: str, field_name: str,
                     new_name: str = None, new_type: str = None,
                     new_comment: str = None, new_group: str = None,
                     sheet_name: str = None) -> bool:
        """修改字段。

        `new_type` 使用 `|` 为多行 `##type` 提供逐行类型。提供单个类型时，
        第一条 `##type` 写入该类型，剩余续行明确清空；提供的类型数量超过
        当前 `##type` 行数时拒绝修改，避免静默截断。

        Args:
            table_name: 表名称
            field_name: 原字段名
            new_name: 新字段名（可选）
            new_type: 新类型（可选）
            new_comment: 新注释（可选，支持多行，用 | 分隔）
            new_group: 新分组（可选）
            sheet_name: Sheet名（多 sheet 文件需要指定）
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened

            if self._is_vertical_sheet(sheet):
                # 竖表一字段一行：改该行的字段名、类型、注释、分组；空字符串清空单元格
                columns = {"name": 0, **self._vertical_columns(next(sheet.iter_rows(max_row=1, values_only=True), ()))}
                field = next((item for item in self._parse_vertical_data(sheet, excel_path)["fields"]
                              if item["name"] == field_name), None)
                changes = {key: value for key, value in (("name", new_name or None), ("type", new_type),
                                                         ("comment", new_comment), ("group", new_group))
                           if value is not None}
                absent = [marker for key, marker in (("comment", "##"), ("group", "##group"))
                          if key in changes and key not in columns]
                if not field or absent:
                    print(f"错误: 竖表第 1 行没有 {'、'.join(absent)} 列" if field else f"错误: 未找到字段 '{field_name}'")
                    wb.close()
                    return False
                for key, value in changes.items():
                    sheet.cell(row=field["row"], column=columns[key] + 1).value = value or None
                self._save_workbook(wb, excel_path)
                wb.close()
                print(f"✓ 已修改竖表字段: {field_name}")
                return True

            columns = FieldColumns(self, wb, sheet, excel_path)
            columns.update(columns.find(field_name), new_name, new_type, new_comment, new_group)
            columns.save()
            wb.close()

            print(f"✓ 已修改字段: {field_name}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    def delete_field(self, table_name: str, field_name: str,
                     sheet_name: str = None, force: bool = False) -> bool:
        """删除字段（危险操作）

        Args:
            table_name: 表名称
            field_name: 字段名
            sheet_name: Sheet名（多 sheet 文件需要指定）
            force: 强制删除，跳过确认
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened

            if self._is_vertical_sheet(sheet):
                # 竖表一字段一行：删除该字段所在行
                field = next((item for item in self._parse_vertical_data(sheet, excel_path)["fields"]
                              if item["name"] == field_name), None)
                if not field:
                    print(f"错误: 未找到字段 '{field_name}'")
                    wb.close()
                    return False
                if not force and input(f"确认删除竖表字段 '{field_name}'（值 {field['value']!r}）? (yes/N): ").lower() != "yes":
                    print("操作已取消")
                    wb.close()
                    return False
                sheet.delete_rows(field["row"])
                self._save_workbook(wb, excel_path)
                wb.close()
                print(f"✓ 已删除竖表字段: {field_name}")
                return True

            columns = FieldColumns(self, wb, sheet, excel_path)
            item = columns.find(field_name)

            # 危险操作确认
            if not force:
                if columns.has_data(item):
                    print(f"⚠️  警告: 字段 '{field_name}' 包含数据，删除后数据将丢失！")
                confirm = input(f"确认删除字段 '{field_name}'? (yes/N): ")
                if confirm.lower() != "yes":
                    print("操作已取消")
                    wb.close()
                    return False

            columns.delete(item)
            columns.save()
            wb.close()

            print(f"✓ 已删除字段: {field_name}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    def disable_field(self, table_name: str, field_name: str, sheet_name: str = None) -> bool:
        """禁用字段（注释列，不导出但保留数据）

        通过在字段名前添加 ## 前缀来实现，Luban 会忽略以 ## 开头的字段

        Args:
            table_name: 表名称
            field_name: 字段名
            sheet_name: Sheet名（多 sheet 文件需要指定）
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened

            columns = FieldColumns(self, wb, sheet, excel_path)
            item = columns.find(field_name)
            if item.name.startswith("##"):
                print(f"字段 '{field_name}' 已被禁用")
                wb.close()
                return True

            columns.update(item, name=f"##{field_name}")
            columns.save()
            wb.close()

            print(f"✓ 已禁用字段: {field_name} (导表时将被忽略)")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    def enable_field(self, table_name: str, field_name: str, sheet_name: str = None) -> bool:
        """启用字段（取消注释列）

        移除字段名前的 ## 前缀

        Args:
            table_name: 表名称
            field_name: 字段名（可以带 ## 前缀或不带）
            sheet_name: Sheet名（多 sheet 文件需要指定）
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened

            columns = FieldColumns(self, wb, sheet, excel_path)
            item = columns.find(field_name, f"##{field_name}")
            if not item.name.startswith("##"):
                print(f"字段 '{field_name}' 未被禁用")
                wb.close()
                return True

            new_name = item.name[2:]
            columns.update(item, name=new_name)
            columns.save()
            wb.close()

            print(f"✓ 已启用字段: {new_name}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    # ==================== 数据行操作 ====================

    # ---------- 数组横向续列 ----------

    @staticmethod
    def _is_array_type(field_type: Any) -> bool:
        """`array,string`、`(array#sep=;),int`、`list,int` 之类的数组或列表类型。"""
        head = str(field_type or "").strip().lstrip("(").split(",")[0].split("#")[0]
        return head.strip() in ("array", "list")

    @staticmethod
    def _is_int_text(value: Any) -> bool:
        if isinstance(value, float):
            return value.is_integer()
        return isinstance(value, int) or str(value).strip().lstrip("-").isdigit()

    def _with_array_columns(self, field: Dict[str, Any], var_row: List, header_rows: List[Tuple[Any, List]]) -> Dict[str, Any]:
        """数组字段的横向续列：给字段补 columns（如 "E:F"）与 langs（每列语言名）。

        列范围从字段名所在列起，到下一个非空 ##var 名之前，且不超过首个 ##var 之后各 ## 标题行
        在这一区间内最后一个非空列（max_column 里的空格式列不算）。语言名取第一行 `##`（字段注释行）
        之后、在该范围有值的最后一行 `##`；它全是整数（序号行）或不存在时按索引 0..n-1。
        只占一列的字段原样返回。
        """
        if not self._is_array_type(field["type"]):
            return field
        col = field["column"]

        def filled(row, index):
            return index < len(row) and row[index] is not None and str(row[index]).strip() != ""

        var_rows = [var_row] + [row for marker, row in header_rows if marker == "##var"]
        limit = max(len(row) for row in var_rows + [row for _, row in header_rows])
        stop = next((index for index in range(col + 1, limit) if any(filled(row, index) for row in var_rows)), limit)
        end = max([col] + [index for _, row in header_rows for index in range(col, stop) if filled(row, index)])
        if end == col:
            return field
        span = range(col, end + 1)
        names = next((row for row in reversed([row for marker, row in header_rows if marker == "##"][1:])
                      if any(filled(row, index) for index in span)), None)
        if names is not None and all(self._is_int_text(names[index]) for index in span if filled(names, index)):
            names = None
        return {**field,
                "columns": f"{get_column_letter(col + 1)}:{get_column_letter(end + 1)}",
                "langs": [str(names[index]).strip() if names is not None and filled(names, index) else str(index - col)
                          for index in span]}

    def _field_value(self, row: tuple, field: Dict[str, Any]) -> Any:
        """一行里字段的值；有横向续列的数组字段返回全部语言列的列表。"""
        col = field["column"]
        if field.get("langs"):
            return [self._json_safe_value(row[index]) if index < len(row) else None
                    for index in range(col, col + len(field["langs"]))]
        return self._json_safe_value(row[col]) if col < len(row) else None

    @classmethod
    def _lang_index(cls, field: Dict[str, Any], lang: Any) -> int:
        langs = field["langs"]
        text = str(lang).strip()
        index = int(text) if cls._is_int_text(text) else langs.index(text) if text in langs else -1
        if not 0 <= index < len(langs):
            raise ValueError(f"--lang {lang} 不在 {field['name']} 的续列 {field['columns']} 内；"
                             f"可选索引 0..{len(langs) - 1} 或语言名 {', '.join(langs)}")
        return index

    @staticmethod
    def _check_row_keys(fields: List[Dict[str, Any]], data: Dict[str, Any]) -> None:
        """行数据的键都得是字段名或备注列名，否则抛 ValueError。"""
        names = [str(field["name"]) for field in fields]
        unknown = [str(key) for key in data if key not in names]
        if unknown:
            raise ValueError(f"不认识的键: {', '.join(unknown)}，没有写入；可用: {', '.join(names)}")

    def _row_cells(self, fields: List[Dict[str, Any]], data: Dict[str, Any], lang: Any = None,
                   clear_null: bool = False) -> List[Tuple[int, Any]]:
        """把行数据换成要写的 (Excel 列号, 值)，先整体校验，有不认识的键、越界或超长时抛 ValueError、不写任何格。

        fields 取 writable_fields，备注列用它在 ##var 行里的名字（含 ##）作键。
        有横向续列的数组字段：JSON 数组只写给出的前几列（其余列不变），--lang 只写那一列，单值只写首列。
        值为 null 的字段默认不写；clear_null=True（按主键覆盖已有行）时清空该格，与幂等比较的口径一致。
        """
        self._check_row_keys(fields, data)
        cells = []
        targeted = False
        for field in fields:
            if field["name"] not in data:
                continue
            value, col, langs = data[field["name"]], field["column"] + 1, field.get("langs")
            if langs and lang is not None:
                if isinstance(value, list):
                    raise ValueError(f"--lang 只写一列，{field['name']} 请给单个值")
                cells.append((col + self._lang_index(field, lang), value))
                targeted = True
            elif langs and isinstance(value, list):
                if len(value) > len(langs):
                    raise ValueError(f"{field['name']} 给出 {len(value)} 项，超过续列 {field['columns']} 的 {len(langs)} 列")
                cells += [(col + index, item) for index, item in enumerate(value)]
            elif value is not None or clear_null:
                cells.append((col, value))
        if lang is not None and not targeted:
            raise ValueError("--lang 只用于有横向续列的数组字段，--data 里没有这类字段")
        return cells

    def _parse_luban_sheet(self, sheet) -> LubanSheetStructure:
        """横表模型的唯一构建处：读命令经 _read_sheet 调用，写命令传入已打开的可写 Sheet。

        扫描标题行（##var/##type/##group/##），提取字段定义；多行 ##var / ##type 只补前一行的空位，
        子列没有类型时沿用父字段。标题之后的行里，A 列以 ## 开头的注释行和字段列（含数组续列）全空的行
        不算数据行。检测结构错误（缺失行、列不对齐、数据行 A 列非空等）。竖表不走这里。

        Args:
            sheet: openpyxl worksheet 对象

        Returns:
            LubanSheetStructure 横表模型
        """
        result = LubanSheetStructure()

        # Phase 1: 扫描标题行
        var_row = None
        type_row = None
        group_row = None
        comment_rows = []
        header_rows = []  # 首个 ##var 之后的标题行 (标记, 行)，用于数组横向续列
        last_header_row = 0
        sheet_rows = enumerate(sheet.iter_rows(values_only=True), 1)
        body = []  # 标题之后的首行，其余行在 Phase 5 接着读

        for i, row in sheet_rows:
            cell_a = row[0] if row else None
            if cell_a and str(cell_a).startswith("##"):
                if var_row is not None:
                    header_rows.append((cell_a, list(row)))
                if cell_a == "##var":
                    if var_row is not None:
                        # DGame/Luban 允许多行 ##var 表达复合字段列，不作为结构问题。
                        pass
                    result.var_row_num = i
                    result.var_row_nums.append(i)
                    if var_row is None:
                        var_row = list(row)
                    else:
                        current = list(row)
                        for col, value in enumerate(current):
                            if col == 0:
                                continue
                            if value and (col >= len(var_row) or not var_row[col]):
                                while col >= len(var_row):
                                    var_row.append(None)
                                var_row[col] = value
                elif cell_a == "##type":
                    result.type_row_num = i
                    result.type_row_nums.append(i)
                    current = list(row)
                    if type_row is None:
                        type_row = current
                    else:
                        # Luban 允许多行 ##type：后续行补充复合字段的子列类型，
                        # 不能覆盖第一行，否则会把主字段误判为缺少类型。
                        for col, value in enumerate(current):
                            if col == 0:
                                continue
                            if value and (col >= len(type_row) or not type_row[col]):
                                while col >= len(type_row):
                                    type_row.append(None)
                                type_row[col] = value
                elif cell_a == "##group":
                    result.group_row_num = i
                    group_row = list(row)
                elif cell_a == "##":
                    comment_rows.append(list(row))
                    result.comment_row_nums.append(i)
                else:
                    # 未知 ## 标记（如 ##column 纵表）
                    result.format_warnings.append(f"第 {i} 行: 未知标题标记 '{cell_a}'")
                last_header_row = i
            else:
                # 第一个非 ## 行 = 数据起始
                result.data_start_row = i
                body.append((i, row))
                break

        if result.data_start_row == 0:
            result.data_start_row = last_header_row + 1

        # Phase 2: 结构完整性检查
        if result.var_row_num == 0:
            result.format_errors.append("缺少 ##var 行（Luban 必需）")
        if result.type_row_num is None:
            result.format_errors.append("缺少 ##type 行（Luban 必需，字段类型定义）")
        if result.group_row_num is None:
            result.format_warnings.append("缺少 ##group 行（建议添加，Luban 分组策略可能需要）")
        if not comment_rows:
            result.format_warnings.append("缺少 ## 注释行（建议添加，提升可读性）")

        # Phase 3: 列对齐检查
        if var_row and type_row:
            var_count = len([v for v in var_row[1:] if v and not str(v).startswith("##")])
            type_count = len(type_row) - 1  # 减去 ##type 标记列
            if var_count > type_count:
                result.format_errors.append(
                    f"##var 有 {var_count} 个字段，##type 只有 {type_count} 列，"
                    f"缺少 {var_count - type_count} 个字段类型定义"
                )

        # Phase 4: 提取字段定义
        if var_row and type_row:
            active_parent_type = None
            for j in range(1, len(var_row)):
                field_name = var_row[j] if j < len(var_row) else None
                field_type = type_row[j] if j < len(type_row) else None

                if field_name:
                    if str(field_name).startswith("##"):
                        result.comment_fields.append({"column": j, "name": str(field_name), "type": ""})
                        continue
                    if field_type:
                        active_parent_type = field_type
                    elif active_parent_type:
                        field_type = active_parent_type
                    # 检查字段类型是否为空
                    if not field_type:
                        result.format_errors.append(f"字段 '{field_name}' 缺少类型定义（##type 行第 {j+1} 列为空）")

                    # 合并注释行
                    comments = []
                    for desc_row in comment_rows:
                        if j < len(desc_row) and desc_row[j]:
                            comments.append(str(desc_row[j]))

                    # 提取分组
                    field_group = None
                    if group_row and j < len(group_row):
                        field_group = group_row[j]

                    result.fields.append(self._with_array_columns({
                        "index": len(result.fields),
                        "column": j,
                        "name": field_name,
                        "type": field_type or "",
                        "comment": " ".join(comments) if comments else "",
                        "group": field_group
                    }, var_row, header_rows))

        # Phase 5: 数据行与 A 列检查
        field_columns = [column for item in result.fields
                         for column in range(item["column"], item["column"] + len(item.get("langs") or [None]))]
        result.last_row = result.data_start_row - 1
        for i, row in body + list(sheet_rows):
            if any(value is not None for value in row):
                result.last_row = i
            if not row or str(row[0] or "").startswith("##"):
                continue  # Luban 注释行
            if all((row[column] if column < len(row) else None) is None for column in field_columns):
                continue  # 空行
            result.rows.append((i, row))
        # A 列只能是数据标签（#tag），只报第一个
        bad_tag = next((row[0] for _, row in result.rows if row[0] is not None and not str(row[0]).startswith("#")), None)
        if bad_tag is not None:
            result.format_errors.append(f"数据行 A 列应为空，实际值为 '{bad_tag}'（Luban 要求字段值从 B 列开始）")

        # 保存原始行数据供后续使用
        result.var_row = var_row
        result.type_row = type_row
        result.group_row = group_row

        return result

    def _read_sheet(self, path: Path, sheet_name: str):
        """读入口：横表返回横表模型，竖表返回竖表数据（dict，见 _parse_vertical_data），Sheet 不存在返回 None。"""
        wb = openpyxl.load_workbook(path, read_only=True, data_only=True)
        try:
            if sheet_name not in wb.sheetnames:
                return None
            sheet = wb[sheet_name]
            if self._is_vertical_sheet(sheet):
                return self._parse_vertical_data(sheet, path)
            return self._parse_luban_sheet(sheet)
        finally:
            wb.close()

    def _sheet_data(self, path: Path, sheet_name: str, all_langs: bool = False) -> Dict[str, Any]:
        """横表模型的投影 {"file", "fields", "rows"}；竖表原样返回竖表数据；Sheet 不存在时抛 LocationError。

        有横向续列的数组字段在 fields 里带 columns / langs；行值默认只取首列（row list、export、query、
        table get），all_langs=True（row get）时取全部语言列的列表。
        """
        model = self._read_sheet(path, sheet_name)
        if model is None:
            raise LocationError(f"Sheet '{sheet_name}' 不存在")
        if isinstance(model, dict):
            return model
        row_fields = model.fields if all_langs else [{**item, "langs": None} for item in model.fields]
        return {"file": str(path), "fields": model.fields,
                "rows": [{item["name"]: self._field_value(row, item) for item in row_fields} for _, row in model.rows]}

    def _data_row_num(self, location: DataLocation, row_index: int) -> Optional[int]:
        """行索引（row list 的 _index）对应的 Excel 行号；越界时打印有效范围并返回 None。

        与读命令一样经 _read_sheet（缓存值）建模，字段列只有无缓存值的公式时两侧都算空行；竖表没有数据行。
        """
        model = self._read_sheet(location.path, location.sheet)
        rows = model.rows if isinstance(model, LubanSheetStructure) else []
        count = len(rows)
        if 0 <= row_index < count:
            return rows[row_index][0]
        valid = f"有效范围 0..{count - 1}（同 row list 的 _index）" if count else "表没有数据行"
        print(f"错误: 行索引 {row_index} 超出范围，{valid}")
        return None

    # ---------- 按主键定位与多文件表 ----------

    def _format_target(self, path: Path, sheet_name: str) -> str:
        return f"{Path(path).resolve().relative_to(self.data_dir.resolve()).as_posix()}@{sheet_name}"

    @staticmethod
    def _duplicates_text(key_text: str, hits: List[KeyHit]) -> str:
        return "\n".join([f"{key_text} 出现在 {len(hits)} 处，请先修正重复主键:",
                          *(f"  {hit.location.target} 第 {hit.row} 行" for hit in hits)])

    @staticmethod
    def _print_conflict(label: str, where: str, diffs) -> None:
        print(f"错误: {label}且内容不同（{where}），确认覆盖请加 --update")
        for name, old, new in diffs:
            print(f"  {name}: 现有 {old!r} ≠ 给出 {new!r}")

    @staticmethod
    def _key_fields(table, fields: List[Dict[str, Any]]) -> Tuple[List[str], str]:
        """登记的 index 字段：缺省为首个字段；a+b 为联合主键，a,b 为多主键；mode=one 或无 index 的 list 表无主键。"""
        table = table or {}
        mode = str(table.get("mode") or "").strip().lower()
        index = str(table.get("index") or "").strip()
        if mode in ("one", "singleton") or (mode == "list" and not index):
            return [], "none"
        if not index:
            return ([fields[0]["name"]] if fields else []), "single"
        for sep, kind in (("+", "joint"), (",", "multi")):
            if sep in index:
                return [part.strip() for part in index.split(sep) if part.strip()], kind
        return [index], "single"

    def _scan_sheet_rows(self, path: Path, sheet_name: str):
        """读一个横表 Sheet：返回 (字段与备注列, [(Excel 行号, {名字: 值})])，值含全部语言列；竖表或 Sheet 不存在返回 None。"""
        model = self._read_sheet(path, sheet_name)
        if not isinstance(model, LubanSheetStructure):
            return None
        fields = model.writable_fields
        return fields, [(row_num, {field["name"]: self._field_value(row, field) for field in fields})
                        for row_num, row in model.rows]

    def _find_key_rows(self, locations: List[DataLocation], key_fields: List[str], kind: str,
                       key_values: Dict[str, Any]) -> List[KeyHit]:
        """在给出的位置按主键找行：联合主键各列都相等，多主键任一列相等。"""
        hits = []
        for location in locations:
            scanned = self._scan_sheet_rows(location.path, location.sheet)
            if not scanned:
                continue
            fields, rows = scanned
            names = {field["name"] for field in fields}
            if not all(name in names for name in key_fields):
                continue
            check = any if kind == "multi" else all
            for row_num, values in rows:
                if check(self._compare_value(values.get(name), key_values[name]) for name in key_fields):
                    hits.append(KeyHit(location, row_num, values, fields))
        return hits

    def _locate_key_row(self, located: TableLocations, key: Any) -> Optional[KeyHit]:
        """row update / delete 的 --key：给了 --sheet 只在选中位置找，否则找全部位置；找不到或重复返回 None（已打印原因）。"""
        locations = [located.selected] if located.sheet else located.locations
        scanned = self._scan_sheet_rows(locations[0].path, locations[0].sheet)
        if not scanned:
            print(f"错误: {locations[0].target} 不是横表或 Sheet 不存在，不支持 --key")
            return None
        table = located.table
        key_fields, kind = self._key_fields(table, scanned[0])
        if kind != "single":
            print(f"错误: 表 {located.name} 的主键不是单字段（index={table.get('index') if table else ''!r}），"
                  "不支持 --key，请用行索引")
            return None
        hits = self._find_key_rows(locations, key_fields, kind, {key_fields[0]: key})
        if not hits:
            print(f"错误: 未找到 {key_fields[0]}={key} 的行")
            return None
        if len(hits) > 1:
            print(f"错误: {self._duplicates_text(f'{key_fields[0]}={key}', hits)}")
            return None
        return hits[0]

    def _row_diffs(self, fields, existing: Dict[str, Any], data: Dict[str, Any],
                   lang: Any = None) -> List[Tuple[str, Any, Any]]:
        """逐字段比较已有行与给出的数据；没给出的字段按空值算，没给出的备注列不比较。

        有横向续列的数组字段与写入口径一致：JSON 数组只比给出的前几列，给了 lang 只比那一列，
        单值只比首列，没给出时全部语言列按空值比较。
        """
        def same(a, b):
            ta, tb = self._cell_text(a), self._cell_text(b)
            return ta == tb or bool(ta and tb and self._compare_value(a, b))
        self._row_cells(fields, data, lang)  # 与写入同样校验续列，越界或超长抛 ValueError
        pairs = []
        for field in fields:
            name, old, new = field["name"], existing.get(field["name"]), data.get(field["name"])
            if name not in data and str(name).startswith("##"):
                continue
            langs = field.get("langs")
            if not langs:
                pairs.append((name, old, new))
                continue
            if name not in data:
                values = dict.fromkeys(range(len(langs)))
            elif isinstance(new, list):
                values = dict(enumerate(new))
            else:
                values = {self._lang_index(field, lang) if lang is not None else 0: new}
            pairs += [(f"{name}[{langs[index]}]", old[index], value) for index, value in values.items()]
        return [pair for pair in pairs if not same(pair[1], pair[2])]

    def _write_row_cells(self, path: Path, sheet_name: str, row_num: int, data: Dict[str, Any],
                         lang: Any = None) -> List[str]:
        """按主键覆盖已有行：把给出的字段写进指定 Excel 行（null 清空该格），返回写入的字段名；
        有不认识的键或续列校验失败抛 ValueError 且不写。"""
        wb = self._load_writable_workbook(path)
        try:
            sheet = wb[sheet_name]
            fields = self._parse_luban_sheet(sheet).writable_fields
            written = [field["name"] for field in fields if field["name"] in data]
            for column, value in self._row_cells(fields, data, lang, clear_null=True):
                sheet.cell(row=row_num, column=column).value = value
            if written:
                self._save_workbook(wb, path)
            return written
        finally:
            wb.close()

    @staticmethod
    def _warn_truncated(total: int, limit: int, start: int = 0):
        """写到 stderr，标准输出仍是完整的 JSON。"""
        shown = f"从索引 {start} 起的 {limit} 行" if start else f"前 {limit} 行"
        print(f"已截断：共 {total} 行，只显示{shown}（用 --limit 调大）", file=sys.stderr)

    def list_rows(self, table_name: str, sheet_name: str = None,
                  start: int = 0, limit: int = 100) -> Optional[List[Dict[str, Any]]]:
        """列出表的数据行，按真实 Excel 列号映射字段和值。"""
        if limit < 0 or start < 0:
            raise UsageError("分页参数不能为负数")
        if limit == 0:
            return []
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return None

        try:
            data = self._sheet_data(located.selected.path, located.selected.sheet)
            parsed_rows = data.get("rows", [])
            rows = [{"_index": index, **row} for index, row in enumerate(parsed_rows[start:start + limit], start)]
            if start + limit < len(parsed_rows):
                self._warn_truncated(len(parsed_rows), limit, start)
            return rows

        except Exception as e:
            print(f"错误: {e}")
            return None

    def get_row(self, table_name: str, field: str, value: Any,
                sheet_name: str = None) -> Optional[Dict[str, Any]]:
        """按字段值查询数据行。"""
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return None

        selected = located.selected
        try:
            if selected.sheet not in dict(self._book(selected.path)[0]):
                print(f"错误: Sheet '{selected.sheet}' 不存在")
                return None
            if selected.vertical:
                return self._get_vertical_table_value(selected.path, selected.sheet, field)

            # 未指定 Sheet 时遍历表的全部文件和 Sheet，缺省位置排第一
            locations = [selected] if sheet_name else located.locations
            fields = []
            for location in locations:
                data = self._sheet_data(location.path, location.sheet, all_langs=True)
                if data.get("vertical"):
                    continue
                fields += [f["name"] for f in data.get("fields", []) if f["name"] not in fields]
                for row_data in data.get("rows", []):
                    if self._compare_value(row_data.get(field), value):
                        return row_data

            if field not in fields:
                print(f"错误: 字段 '{field}' 不存在")
                print(f"可用字段: {', '.join(fields)}")
                return None

            print(f"未找到 {field}={value} 的记录")
            return None

        except Exception as e:
            print(f"错误: {e}")
            return None

    def _get_vertical_table_value(self, excel_path: Path, sheet_name: str,
                                  field_name: str) -> Optional[Dict[str, Any]]:
        """从竖表取一个字段的类型、注释、分组和值（版式见 ``_parse_vertical_data``）。"""
        fields = self._sheet_data(excel_path, sheet_name)["fields"]
        for field in fields:
            if field["name"] == field_name:
                return {key: field[key] for key in ("name", "type", "comment", "group", "value")}
        print(f"错误: 字段 '{field_name}' 不存在")
        print(f"可用字段: {', '.join(field['name'] for field in fields)}")
        return None

    def _compare_value(self, cell_value: Any, search_value: Any) -> bool:
        """比较单元格值和搜索值"""
        if cell_value is None:
            return False

        # 直接比较
        if cell_value == search_value:
            return True

        # 字符串比较
        str_cell = str(cell_value).strip()
        str_search = str(search_value).strip()
        if str_cell == str_search:
            return True

        # 数字比较
        try:
            if float(cell_value) == float(search_value):
                return True
        except (ValueError, TypeError):
            pass

        return False

    def query_rows(self, table_name: str, conditions: Dict[str, Any],
                   sheet_name: str = None, limit: int = 100) -> Optional[List[Dict[str, Any]]]:
        """按多条件查询数据行；出错或没有符合的行时打印原因并返回 None。"""
        if limit < 0:
            raise UsageError("分页参数不能为负数")
        if limit == 0:
            return []
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return None

        try:
            data = self._sheet_data(located.selected.path, located.selected.sheet)
            fields = [f["name"] for f in data.get("fields", [])]

            for cond_field in conditions.keys():
                if cond_field not in fields:
                    print(f"错误: 字段 '{cond_field}' 不存在")
                    print(f"可用字段: {', '.join(fields)}")
                    return None

            rows = []
            for row_data in data.get("rows", []):
                match = True
                for cond_field, cond_value in conditions.items():
                    if not self._compare_value(row_data.get(cond_field), cond_value):
                        match = False
                        break

                if match:
                    rows.append(row_data)

            if not rows:
                print(f"未找到符合 {json.dumps(conditions, ensure_ascii=False)} 的记录")
                return None
            if len(rows) > limit:
                self._warn_truncated(len(rows), limit)
            return rows[:limit]

        except Exception as e:
            print(f"错误: {e}")
            return None

    ID_FIELD = "id"  # 智能插入按这个字段名（不分大小写）排序
    VERTICAL_ROW_HINT = "竖表（单例表）没有数据行：加字段用 field add，删字段用 field delete，改值用 row update --key <字段名>"

    def add_row(self, table_name: str, data: Dict[str, Any], sheet_name: str = None,
                smart_insert: bool = True, update: bool = False, target: str = None,
                lang: Any = None) -> bool:
        """row add：按主键幂等添加一行（规则见 _upsert_row）并打印结果。

        target 为 "<相对路径>[@Sheet]"，也接受 __tables__.xlsx input 列的 "Sheet@<相对路径>"；
        缺省写入 helper 解析到的位置，多位置表打印一次提示。
        """
        located = self._locate_or_report(table_name, sheet_name, target)
        if not located:
            return False
        self._print_location_hint(located)
        return self._report_upsert(located, data, smart_insert, update, lang)

    def _row_write_refusal(self, location: DataLocation) -> Optional[str]:
        """写数据行前的位置检查：.xlsm 与竖表不能写，返回原因；能写返回 None。"""
        if location.path.suffix.lower() == ".xlsm":
            return "不允许用 openpyxl 的 row add 修改 .xlsm；请使用 xlsm edit 通过 Excel COM 在副本上操作"
        if location.vertical:
            return self.VERTICAL_ROW_HINT
        return None

    def _print_location_hint(self, located: TableLocations) -> None:
        """多位置表且没给 --target 时提示本次写入位置；row add、batch rows、import 各打一次，写不了的位置不提示。"""
        count = len(located.scope())
        if not located.target and count > 1 and self._row_write_refusal(located.selected) is None:
            print(f"提示: 表 {located.name} 有 {count} 个数据位置，本次写入 "
                  f"{located.selected.target}；row add、batch rows 可用 --target <相对路径>[@Sheet] 指定")

    def _report_upsert(self, located: TableLocations, data: Dict[str, Any], smart_insert: bool = True,
                       update: bool = False, lang: Any = None) -> bool:
        """row add、batch rows、import 的逐行写入：调 _upsert_row 并打印结果；跳过、覆盖、追加返回 True。"""
        try:
            outcome = self._upsert_row(located, data, update, lang, smart_insert)
        except RowWriteError as error:
            print(f"错误: {error}")
            return False
        if outcome.kind == "conflict":
            self._print_conflict(f"{outcome.key_text} 已存在", outcome.where, outcome.diffs)
            return False
        if outcome.kind == "skipped":
            print(f"✓ 已存在，跳过: {outcome.key_text}（{outcome.where}）")
        elif outcome.kind == "updated":
            print(f"✓ 已覆盖: {outcome.key_text}（{outcome.where}，写入 {', '.join(outcome.written)}）")
        else:
            id_key = self._id_key(data)
            print(f"✓ 已添加数据行（ID: {data[id_key]}）" if smart_insert and id_key is not None else "✓ 已添加数据行")
        return True

    def _upsert_row(self, located: TableLocations, data: Dict[str, Any], update: bool = False,
                    lang: Any = None, smart_insert: bool = True) -> UpsertOutcome:
        """按主键 upsert 一行，不打印；单行与批量共用。

        主键查重覆盖 located.scope()（选中位置排第一）：同主键同内容跳过；内容不同时 update=False 返回冲突和
        逐列差异，update=True 只覆盖给出的字段（null 清空）。没有主键、主键没给全或没命中时在选中位置追加。
        有横向续列的数组字段：JSON 数组写、比给出的前几列，lang 只写、只比那一列，单值同首列。
        写不了（.xlsm、竖表、续列越界、主键重复、写文件失败）时抛 RowWriteError，不写任何格。
        """
        selected = located.selected
        refusal = self._row_write_refusal(selected)
        if refusal:
            raise RowWriteError(refusal)
        scanned = self._scan_sheet_rows(selected.path, selected.sheet)
        if scanned:
            fields = scanned[0]
            try:  # 先校验续列写入，越界或超长时不写任何格
                self._row_cells(fields, data, lang)
            except ValueError as error:
                raise RowWriteError(str(error)) from None
            key_fields, kind = self._key_fields(located.table, fields)
            if key_fields and all(data.get(name) is not None for name in key_fields):
                key_text = ", ".join(f"{name}={data[name]}" for name in key_fields)
                hits = self._find_key_rows(located.scope(), key_fields, kind, data)
                if len(hits) > 1:
                    raise RowWriteError(self._duplicates_text(key_text, hits))
                if hits:
                    hit = hits[0]
                    where = f"{hit.location.target} 第 {hit.row} 行"
                    try:  # 匹配位置的续列可能与写入位置不同
                        diffs = self._row_diffs(hit.fields, hit.values, data, lang)
                        if not diffs:
                            return UpsertOutcome("skipped", key_text, where)
                        if not update:
                            return UpsertOutcome("conflict", key_text, where, diffs=diffs)
                        written = self._write_row_cells(hit.location.path, hit.location.sheet, hit.row, data, lang)
                    except ValueError as error:
                        raise RowWriteError(str(error)) from None
                    return UpsertOutcome("updated", key_text, where, written=written)
        self._append_row(selected, data, smart_insert, lang)
        return UpsertOutcome("appended")

    def _append_row(self, location: DataLocation, data: Dict[str, Any],
                    smart_insert: bool = True, lang: Any = None) -> None:
        """在指定位置加一行（不查重），失败抛 RowWriteError。

        位置取自横表模型：smart_insert 且给了整数 id 时插在第一个 id 更大的数据行之前，否则写在最后一个
        非空行之后（表尾预格式化的空白行不算）。
        """
        excel_path = location.path
        try:
            wb = self._load_writable_workbook(excel_path)
        except Exception as error:
            raise RowWriteError(str(error)) from None
        try:
            if location.sheet not in wb.sheetnames:
                raise RowWriteError(f"Sheet '{location.sheet}' 不存在")
            sheet = wb[location.sheet]
            structure = self._parse_luban_sheet(sheet)
            cells = self._row_cells(structure.writable_fields, data, lang)

            insert_row = self._id_insert_row(structure, data) if smart_insert else None
            if insert_row:
                sheet.insert_rows(insert_row)
            else:
                insert_row = structure.last_row + 1

            # 只复制上一行的样式，避免新增空白行破坏表格视觉结构。
            if insert_row > structure.data_start_row:
                for col in range(1, sheet.max_column + 1):
                    source_cell = sheet.cell(row=insert_row - 1, column=col)
                    target_cell = sheet.cell(row=insert_row, column=col)
                    if source_cell.has_style:
                        target_cell._style = copy.copy(source_cell._style)
                    if source_cell.number_format:
                        target_cell.number_format = source_cell.number_format

            for column, value in cells:
                sheet.cell(row=insert_row, column=column).value = value
            self._save_workbook(wb, excel_path)
        except RowWriteError:
            raise
        except Exception as error:
            raise RowWriteError(str(error)) from None
        finally:
            wb.close()

    @classmethod
    def _id_key(cls, names) -> Optional[Any]:
        """名字里不分大小写等于 id 的第一个（智能插入与“已添加数据行（ID: …）”按它取 id）。"""
        return next((name for name in names if str(name).lower() == cls.ID_FIELD), None)

    @classmethod
    def _id_insert_row(cls, structure: LubanSheetStructure, data: Dict[str, Any]) -> Optional[int]:
        """按 id 有序插入的 Excel 行号：第一个 id 大于给出 id 的数据行；表没有 id 字段、没给整数 id
        或给出的 id 不小于全部已有 id 时返回 None（追加到表尾）。"""
        id_field = {str(item["name"]).lower(): item for item in structure.fields}.get(cls.ID_FIELD)
        id_key = cls._id_key(data)
        if id_field is None or id_key is None:
            return None
        try:
            new_id = int(data[id_key])
        except (ValueError, TypeError):
            return None
        column = id_field["column"]
        for row_num, row in structure.rows:
            try:
                if column < len(row) and row[column] is not None and new_id < int(row[column]):
                    return row_num
            except (ValueError, TypeError):
                continue
        return None

    def update_row(self, table_name: str, row_index: Optional[int], data: Dict[str, Any],
                   sheet_name: str = None, key: Any = None, lang: Any = None) -> bool:
        """更新数据行：row_index 为数据区行索引，key 按主键在全部文件和 Sheet 中定位，二者只给一个。

        竖表上 key 是字段名，只改值列。有横向续列的数组字段：JSON 数组整组写，lang 只写一列，单值只写首列。
        """
        if (row_index is None) == (key is None):
            raise UsageError("行索引与 --key 必须且只能给出一个")
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        selected = located.selected
        if selected.vertical:
            if key is None:
                print("错误: 竖表（单例表）按字段名改值：row update <表> --key <字段名> --data '{\"value\": 值}'")
                return False
            return self._update_vertical_value(selected.path, selected.sheet, str(key), data)
        if key is not None:
            hit = self._locate_key_row(located, key)
            if not hit:
                return False
            try:
                written = self._write_row_cells(hit.location.path, hit.location.sheet, hit.row, data, lang)
            except ValueError as error:
                print(f"错误: {error}")
                return False
            if not written:
                print("错误: 没有给出要更新的字段")
                return False
            print(f"✓ 已更新 {hit.location.target} 第 {hit.row} 行（主键 {key}，写入 {', '.join(written)}）")
            return True

        excel_path = selected.path

        try:
            opened = self._open_sheet(selected)
            if not opened:
                return False
            wb, sheet = opened

            structure = self._parse_luban_sheet(sheet)
            target_row = self._data_row_num(selected, row_index)
            if target_row is None:
                wb.close()
                return False

            if not data:
                print("错误: 没有给出要更新的字段")
                wb.close()
                return False

            for column, value in self._row_cells(structure.writable_fields, data, lang):
                sheet.cell(row=target_row, column=column).value = value

            self._save_workbook(wb, excel_path)
            wb.close()

            print(f"✓ 已更新行 {row_index}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    def _update_vertical_value(self, path: Path, sheet_name: str, field_name: str,
                               data: Dict[str, Any]) -> bool:
        """竖表按字段名只改值列；--data 写 {"value": 值} 或 {"<字段名>": 值}。"""
        if not isinstance(data, dict) or len(data) != 1 or next(iter(data)) not in ("value", field_name):
            print(f"错误: 竖表只改值列，--data 写成 {{\"value\": 值}} 或 {{\"{field_name}\": 值}}")
            return False
        try:
            wb = self._load_writable_workbook(path)
        except ValueError as error:
            print(f"错误: {error}")
            return False
        try:
            sheet = wb[sheet_name]
            fields = self._parse_vertical_data(sheet, path)["fields"]
            field = next((item for item in fields if item["name"] == field_name), None)
            if not field:
                print(f"错误: 竖表没有字段 '{field_name}'；可用字段: {', '.join(item['name'] for item in fields)}")
                return False
            sheet.cell(row=field["row"], column=field["column"] + 1).value = next(iter(data.values()))
            self._save_workbook(wb, path)
        finally:
            wb.close()
        print(f"✓ 已更新竖表 {self._format_target(path, sheet.title)} 字段 {field_name} 的值")
        return True

    def delete_row(self, table_name: str, row_index: Optional[int],
                   sheet_name: str = None, force: bool = False, key: Any = None) -> bool:
        """删除数据行

        Args:
            table_name: 表名称
            row_index: 行索引（从0开始）；与 key 只给一个
            sheet_name: Sheet名
            force: 强制删除，跳过确认
            key: 主键值，在全部文件和 Sheet 中定位
        """
        if (row_index is None) == (key is None):
            raise UsageError("行索引与 --key 必须且只能给出一个")
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        if located.selected.vertical:
            print(f"错误: {self.VERTICAL_ROW_HINT}")
            return False
        if key is not None:
            hit = self._locate_key_row(located, key)
            if not hit:
                return False
            where = f"{hit.location.target} 第 {hit.row} 行"
            if not force and input(f"确认删除 {where}（主键 {key}）？(y/n): ").lower() != "y":
                print("已取消")
                return False
            try:
                wb = self._load_writable_workbook(hit.location.path)
            except ValueError as error:
                print(f"错误: {error}")
                return False
            try:
                wb[hit.location.sheet].delete_rows(hit.row)
                self._save_workbook(wb, hit.location.path)
            finally:
                wb.close()
            print(f"✓ 已删除 {where}（主键 {key}）")
            return True

        excel_path = located.selected.path

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened

            target_row = self._data_row_num(located.selected, row_index)
            if target_row is None:
                wb.close()
                return False

            # 确认删除
            if not force:
                confirm = input(f"确认删除行 {row_index}？(y/n): ")
                if confirm.lower() != 'y':
                    print("已取消")
                    wb.close()
                    return False

            # 删除行
            sheet.delete_rows(target_row)

            self._save_workbook(wb, excel_path)
            wb.close()

            print(f"✓ 已删除行 {row_index}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    # ==================== 批量操作 ====================

    def batch_add_fields(self, table_name: str, fields: List[Dict[str, Any]],
                         sheet_name: str = None) -> bool:
        """批量添加字段

        Args:
            table_name: 表名称
            fields: 字段列表，格式 [{"name": "field1", "type": "int", "comment": "注释"}, ...]
            sheet_name: Sheet名
        """
        if not self._locate_or_report(table_name, sheet_name):
            return False
        # 没写分组的字段都按加之前的表决定，不受本批其他字段影响
        shared_group = self._shared_group(self.list_fields(table_name, sheet_name))

        success_count = 0
        for field in fields:
            field_name = field.get("name", "")
            field_type = field.get("type", "")
            field_comment = field.get("comment", "")
            field_group = shared_group if field.get("group") is None else field["group"]

            if self.add_field(table_name, field_name, field_type, field_comment,
                             field_group, sheet_name):
                success_count += 1

        done = success_count == len(fields)
        print(f"{'✓ ' if done else ''}批量添加完成: {success_count}/{len(fields)} 个字段")
        return done

    def _report_row_keys(self, located: TableLocations, rows: List[Dict[str, Any]]) -> bool:
        """批量写之前先核对全部行的键：任一行有不认识的键就打印并返回 False，一行都不写。"""
        scanned = self._scan_sheet_rows(located.selected.path, located.selected.sheet)
        valid = True
        for index, data in enumerate(rows if scanned else []):
            try:
                self._check_row_keys(scanned[0], data)
            except ValueError as error:
                print(f"错误: 第 {index + 1} 行{error}")
                valid = False
        return valid

    def batch_add_rows(self, table_name: str, rows: List[Dict[str, Any]],
                       sheet_name: str = None, target: str = None) -> bool:
        """批量添加数据行

        Args:
            table_name: 表名称
            rows: 数据行列表
            sheet_name: Sheet名
            target: 写入位置，同 add_row
        """
        located = self._locate_or_report(table_name, sheet_name, target)
        if not located:
            return False

        if not rows:
            print("错误: 没有给出数据行")
            return False
        self._print_location_hint(located)
        if not self._report_row_keys(located, rows):
            return False
        success_count = 0
        for data in rows:
            if self._report_upsert(located, data):
                success_count += 1

        done = success_count == len(rows)
        print(f"{'✓ ' if done else ''}批量添加完成: {success_count}/{len(rows)} 行数据")
        return done

    # ==================== 导入导出 ====================

    def export_json(self, table_name: str, output_file: str = None,
                    sheet_name: str = None) -> bool:
        """导出表数据为 JSON

        Args:
            table_name: 表名称
            output_file: 输出文件路径（默认打印到控制台）
            sheet_name: Sheet名
        """
        rows = self.list_rows(table_name, sheet_name, limit=10000)
        if rows is None:
            return False

        # 获取字段信息
        fields_info = self.list_fields(table_name, sheet_name)

        export_data = {
            "table": table_name,
            "fields": fields_info,
            "rows": rows
        }

        json_str = json.dumps(export_data, ensure_ascii=False, indent=2)

        if output_file:
            with open(output_file, 'w', encoding='utf-8') as f:
                f.write(json_str)
            print(f"✓ 已导出到: {output_file}")
        else:
            print(json_str)

        return True

    def import_json(self, table_name: str, input_file: str,
                    sheet_name: str = None, mode: str = "append") -> bool:
        """从 JSON 导入数据。支持 export 产物对象或裸 rows 数组。"""
        if mode == "replace":
            raise UsageError("replace 模式未实现；拒绝悄悄追加。请先确认明确的逐行修改范围。")
        try:
            with open(input_file, 'r', encoding='utf-8') as f:
                import_data = json.load(f)
        except Exception as e:
            print(f"错误: 读取文件失败 - {e}")
            return False

        if isinstance(import_data, list):
            rows = import_data
        elif isinstance(import_data, dict):
            rows = import_data.get("rows", [])
        else:
            print("错误: JSON 格式无效，应为数组或包含 rows 的对象")
            return False

        if not rows:
            print("警告: 没有数据需要导入")
            return False

        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False

        self._print_location_hint(located)
        items = []
        for row in rows:
            if not isinstance(row, dict):
                print(f"警告: 跳过非对象行: {row}")
                continue
            items.append({k: v for k, v in row.items() if not str(k).startswith("_")})
        if not self._report_row_keys(located, items):
            return False
        success_count = 0
        for data in items:
            if self._report_upsert(located, data):
                success_count += 1

        done = success_count == len(rows)
        print(f"{'✓ ' if done else ''}导入完成: {success_count}/{len(rows)} 行")
        return done

    # ==================== 验证功能 ====================

    def validate_table(self, table_name: str, sheet_name: str = None) -> Dict[str, Any]:
        """验证表数据（基于 _parse_luban_sheet 统一解析器）

        Args:
            table_name: 表名称
            sheet_name: Sheet名

        Returns:
            验证结果 {"valid": bool, "errors": [], "warnings": []}
        """
        result = {
            "valid": True,
            "errors": [],
            "warnings": []
        }

        # 检查表是否存在
        located = self._locate(table_name, sheet_name)
        if not located:
            result["valid"] = False
            result["errors"].append(f"表 {table_name} 不存在或没有对应的数据文件")
            return result

        excel_path, actual_sheet = located.selected.path, located.selected.sheet

        try:
            structure = self._read_sheet(excel_path, actual_sheet)
            if structure is None:
                result["valid"] = False
                result["errors"].append(f"Sheet '{actual_sheet}' 不存在")
                return result

            if isinstance(structure, dict):  # 竖表
                fields = structure["fields"]
                if not fields:
                    result["warnings"].append("表没有定义字段")
                for field in fields:
                    error = self._validate_value(field["value"], field["type"], field["name"], 0) \
                        if field["value"] is not None else None
                    if error:
                        result["errors"].append(error)
                result["valid"] = not result["errors"]
                return result

            # 只读方式看不到合并区，再按可写方式打开一次，找被合并区盖住的字段名
            workbook = openpyxl.load_workbook(excel_path)
            result["errors"].extend(self._covered_fields(workbook, excel_path))
            workbook.close()

            # 将结构错误/警告合并到结果
            result["errors"].extend(structure.format_errors)
            result["warnings"].extend(structure.format_warnings)

            # 字段级检查
            if not structure.fields:
                result["warnings"].append("表没有定义字段")

            # 数据行值类型校验：行号同 row list 的 _index
            for row_idx, (_, row) in enumerate(structure.rows):
                for field in structure.fields:
                    value = row[field["column"]] if field["column"] < len(row) else None
                    if value is not None:
                        error = self._validate_value(value, field["type"], field["name"], row_idx)
                        if error:
                            result["errors"].append(error)

        except Exception as e:
            result["valid"] = False
            result["errors"].append(f"读取表失败: {e}")

        if result["errors"]:
            result["valid"] = False

        return result

    def _validate_value(self, value: Any, field_type: str, field_name: str, row_idx: int) -> Optional[str]:
        """验证单个值"""
        field_type_lower = field_type.lower() if field_type else ""

        # 跳过复杂类型验证
        if any(t in field_type_lower for t in ["list", "map", "vector", "array"]):
            return None

        # int 类型验证
        if field_type_lower == "int":
            if isinstance(value, str) and not value.lstrip('-').isdigit():
                return f"行 {row_idx}，字段 '{field_name}': 值 '{value}' 不是有效的整数"

        # float 类型验证
        if field_type_lower == "float":
            if isinstance(value, str):
                try:
                    float(value)
                except ValueError:
                    return f"行 {row_idx}，字段 '{field_name}': 值 '{value}' 不是有效的浮点数"

        # bool 类型验证
        if field_type_lower == "bool":
            if isinstance(value, str) and value.lower() not in ["true", "false", "1", "0", "yes", "no", "y", "n"]:
                return f"行 {row_idx}，字段 '{field_name}': 值 '{value}' 不是有效的布尔值"

        return None

    def validate_all(self) -> Dict[str, Any]:
        """验证所有表"""
        tables = self._tables()
        results = {
            "total": len(tables),
            "valid": 0,
            "invalid": 0,
            "details": []
        }

        for table in tables:
            table_name = table["full_name"]
            result = self.validate_table(table_name)

            if result["valid"]:
                results["valid"] += 1
            else:
                results["invalid"] += 1

            results["details"].append({
                "table": table_name,
                "valid": result["valid"],
                "errors": result["errors"],
                "warnings": result["warnings"]
            })

        return results

    def cleanup_trailing_blank_rows(self, table_name: str, sheet_name: str = None,
                                    apply: bool = False) -> bool:
        """只删表尾空行：最后一个非空行（数据行、## 注释行或任何有值的行）之后、各列都为空的行。"""
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path
        if excel_path.suffix.lower() == ".xlsm":
            print("错误: .xlsm 必须使用 Excel COM 流程清理，不能用 openpyxl 删除行")
            return False
        try:
            wb = self._load_writable_workbook(excel_path)
            sheet = wb[located.selected.sheet]
            last_data = self._parse_luban_sheet(sheet).last_row
            remove_count = max(0, sheet.max_row - last_data)
            print(json.dumps({"table": table_name, "sheet": sheet.title,
                              "last_data_row": last_data,
                              "max_row": sheet.max_row,
                              "trailing_blank_rows": remove_count,
                              "apply": apply}, ensure_ascii=False, indent=2))
            if apply and remove_count:
                sheet.delete_rows(last_data + 1, remove_count)
                self._save_workbook(wb, excel_path)
                print(f"✓ 已删除末尾连续空白行: {remove_count}")
            wb.close()
            return True
        except Exception as exc:
            print(f"错误: 清理空白行失败 - {exc}")
            return False

    # ==================== 引用完整性检查 ====================

    def _build_type_index(self) -> Dict[str, List[str]]:
        """构建类型引用索引

        Returns:
            {被引用类型: [引用者列表]}
        """
        index = {}

        # 索引枚举
        enums = self.list_enums()
        for enum in enums:
            enum_name = enum["full_name"]
            index[enum_name] = []

        # 索引 Bean
        beans = self.list_beans()
        for bean in beans:
            bean_name = bean["full_name"]
            index[bean_name] = []

            # 检查字段类型引用
            for field in bean.get("fields", []):
                field_type = field.get("type", "")
                refs = self._extract_type_refs(field_type)
                for ref in refs:
                    if ref in index:
                        index[ref].append(f"{bean_name}.{field['name']}")

        # 索引表 — 优先通过 value_type 关联到已索引的 Bean，避免解析数据文件
        tables = self._tables()
        for table in tables:
            table_name = table["full_name"]
            value_type = table.get("value_type", "")
            if value_type and value_type in index:
                # 表的记录类型已通过 Bean 索引，无需重复解析数据文件
                continue
            # value_type 未在 Bean 中注册（如自动推导类型），尝试解析数据文件
            try:
                fields = self.list_fields(table_name)
            except LocationError as error:
                print(f"警告: {error}，没有检查 {table_name} 的引用", file=sys.stderr)
                continue
            for field in fields:
                field_type = field.get("type", "")
                refs = self._extract_type_refs(field_type)
                for ref in refs:
                    if ref in index:
                        index[ref].append(f"{table_name}.{field['name']}")

        return index

    def _extract_type_refs(self, type_str: str) -> List[str]:
        """从类型字符串中提取引用的类型名"""
        refs = []

        # 移除容器类型
        type_str = type_str.strip()

        # 处理 list/array 容器（兼容旧的尖括号写法）
        import re
        container_match = re.match(r'(list|array|vector)<(.+)>', type_str, re.IGNORECASE)
        if container_match:
            inner = container_match.group(2)
            refs.extend(self._extract_type_refs(inner))

        # 处理 map<k,v>
        map_match = re.match(r'map<(.+),\s*(.+)>', type_str, re.IGNORECASE)
        if map_match:
            refs.extend(self._extract_type_refs(map_match.group(1)))
            refs.extend(self._extract_type_refs(map_match.group(2)))

        # 检查是否是自定义类型（包含点或大写开头）
        if '.' in type_str or (type_str and type_str[0].isupper() and '<' not in type_str):
            # 不是基本类型
            basic_types = ['int', 'string', 'bool', 'float', 'long', 'double', 'byte', 'short']
            if type_str.lower() not in basic_types:
                refs.append(type_str)

        return refs

    def check_references(self, type_name: str) -> Dict[str, Any]:
        """检查类型的引用情况

        Args:
            type_name: 类型名称（枚举或Bean）

        Returns:
            {"type": "类型名", "referenced_by": ["引用者列表"], "can_delete": bool}
        """
        index = self._build_type_index()

        # 查找匹配的类型
        matched_type = None
        for t in index:
            if t == type_name or t.endswith("." + type_name):
                matched_type = t
                break

        if not matched_type:
            return {
                "type": type_name,
                "found": False,
                "referenced_by": [],
                "can_delete": False,
                "error": f"类型 {type_name} 不存在"
            }

        refs = index.get(matched_type, [])

        return {
            "type": matched_type,
            "found": True,
            "referenced_by": refs,
            "can_delete": len(refs) == 0
        }

    def delete_bean_safe(self, bean_name: str, force: bool = False) -> bool:
        """安全删除 Bean（检查引用）

        Args:
            bean_name: Bean 名称
            force: 强制删除
        """
        ref_check = self.check_references(bean_name)

        if not ref_check["found"]:
            print(f"错误: {ref_check['error']}")
            return False

        if ref_check["referenced_by"]:
            print(f"警告: Bean {bean_name} 被以下位置引用:")
            for ref in ref_check["referenced_by"]:
                print(f"  - {ref}")

            if not force:
                print("\n使用 --force 强制删除")
                return False

        return self.delete_bean(bean_name)

    def delete_enum_safe(self, enum_name: str, force: bool = False) -> bool:
        """安全删除枚举（检查引用）

        Args:
            enum_name: 枚举名称
            force: 强制删除
        """
        ref_check = self.check_references(enum_name)

        if not ref_check["found"]:
            print(f"错误: {ref_check['error']}")
            return False

        if ref_check["referenced_by"]:
            print(f"警告: 枚举 {enum_name} 被以下位置引用:")
            for ref in ref_check["referenced_by"]:
                print(f"  - {ref}")

            if not force:
                print("\n使用 --force 强制删除")
                return False

        return self.delete_enum(enum_name)

    # ==================== 配置模板 ====================

    TEMPLATES = {
        "item": {
            "name": "道具表",
            "fields": [
                {"name": "id", "type": "int", "comment": "道具ID", "group": "c,s"},
                {"name": "name", "type": "string", "comment": "道具名称", "group": "c"},
                {"name": "type", "type": "int", "comment": "道具类型", "group": "c"},
                {"name": "quality", "type": "int", "comment": "品质(1-5)", "group": "c"},
                {"name": "max_stack", "type": "int", "comment": "最大堆叠", "group": "c"},
                {"name": "price", "type": "int", "comment": "出售价格", "group": "s"},
                {"name": "description", "type": "string", "comment": "描述", "group": "c"},
            ]
        },
        "skill": {
            "name": "技能表",
            "fields": [
                {"name": "id", "type": "int", "comment": "技能ID", "group": "c,s"},
                {"name": "name", "type": "string", "comment": "技能名称", "group": "c"},
                {"name": "type", "type": "int", "comment": "技能类型", "group": "c"},
                {"name": "target_type", "type": "int", "comment": "目标类型", "group": "s"},
                {"name": "cooldown", "type": "int", "comment": "冷却时间(秒)", "group": "s"},
                {"name": "mp_cost", "type": "int", "comment": "法力消耗", "group": "s"},
                {"name": "description", "type": "string", "comment": "描述", "group": "c"},
            ]
        },
        "hero": {
            "name": "英雄表",
            "fields": [
                {"name": "id", "type": "int", "comment": "英雄ID", "group": "c,s"},
                {"name": "name", "type": "string", "comment": "英雄名称", "group": "c"},
                {"name": "quality", "type": "int", "comment": "品质", "group": "c"},
                {"name": "hp", "type": "int", "comment": "生命值", "group": "s"},
                {"name": "attack", "type": "int", "comment": "攻击力", "group": "s"},
                {"name": "defense", "type": "int", "comment": "防御力", "group": "s"},
                {"name": "speed", "type": "int", "comment": "速度", "group": "s"},
                {"name": "skill_ids", "type": "list,int", "comment": "技能列表", "group": "s"},
                {"name": "description", "type": "string", "comment": "描述", "group": "c"},
            ]
        },
        "reward": {
            "name": "奖励表",
            "fields": [
                {"name": "id", "type": "int", "comment": "奖励ID", "group": "c,s"},
                {"name": "name", "type": "string", "comment": "奖励名称", "group": "c"},
                {"name": "items", "type": "list,test.RewardItem", "comment": "奖励列表", "group": "s"},
            ]
        },
        "level": {
            "name": "等级表",
            "fields": [
                {"name": "level", "type": "int", "comment": "等级", "group": "c,s"},
                {"name": "exp", "type": "int", "comment": "所需经验", "group": "s"},
                {"name": "reward_id", "type": "int", "comment": "升级奖励", "group": "s"},
            ]
        },
    }

    def list_templates(self) -> List[Dict[str, Any]]:
        """列出所有可用模板"""
        return [
            {"name": name, "description": data["name"], "field_count": len(data["fields"])}
            for name, data in self.TEMPLATES.items()
        ]

    def create_from_template(self, template_name: str, table_name: str,
                             input_file: str = None, module: str = "test") -> bool:
        """从模板创建表

        Args:
            template_name: 模板名称
            table_name: 表名称（不含模块）
            input_file: 输入文件名
            module: 模块名
        """
        if template_name not in self.TEMPLATES:
            print(f"错误: 模板 '{template_name}' 不存在")
            print(f"可用模板: {', '.join(self.TEMPLATES.keys())}")
            return False

        template = self.TEMPLATES[template_name]
        if template_name == "reward":
            bean_name = f"{module}.RewardItem"
            if self.get_bean(bean_name) is None and not self.add_bean(bean_name, [
                    {"name": "id", "type": "int", "group": "c,s"}, {"name": "num", "type": "int", "group": "c,s"}]):
                return False
            template = {**template, "fields": [{**field, "type": field["type"].replace("test.RewardItem", bean_name)} for field in template["fields"]]}
        full_name = f"{module}.{table_name}"

        if not input_file:
            input_file = f"{table_name.lower()}.xlsx"

        # 调用 add_table
        print(f"从模板 '{template_name}' 创建表 {full_name}")
        return self.add_table(
            full_name=full_name,
            fields=template["fields"],
            input_file=input_file,
            comment=template["name"],
            index=template["fields"][0]["name"],  # 第一个字段作为主键
            auto_import=False
        )

    # ==================== 数据迁移 ====================

    def rename_table(self, old_name: str, new_name: str,
                     migrate_data: bool = False) -> bool:
        """重命名表

        Args:
            old_name: 原表名
            new_name: 新表名
            migrate_data: 是否迁移数据文件
        """
        if not self.tables_file.exists():
            print(f"错误: 文件不存在 {self.tables_file}")
            return False

        import shutil

        wb = self._load_writable_workbook(self.tables_file)
        sheet = wb.active
        target_row = self._find_registry_row(sheet, old_name, short=True)
        if not target_row:
            print(f"错误: 未找到表 {old_name}")
            wb.close()
            return False

        old_input = sheet.cell(row=target_row, column=5).value
        source_path = source_sheet = None
        destination_path = None
        moved = False
        try:
            if migrate_data:
                if not old_input or not isinstance(old_input, str):
                    raise ValueError("表没有可迁移的 input 文件")
                source_path, source_sheet = self._resolve_input_path(old_input)
                source_path = source_path.resolve()
                data_root = self.data_dir.resolve()
                source_path.relative_to(data_root)
                if not source_path.is_file():
                    raise FileNotFoundError(f"数据文件不存在: {old_input}")

                old_short = old_name.split(".")[-1]
                new_short = new_name.split(".")[-1]
                stem = source_path.stem
                new_stem = stem.replace(old_short, new_short) if old_short in stem else f"{stem}_{new_short}"
                destination_path = source_path.with_name(new_stem + source_path.suffix)
                destination_path.relative_to(data_root)
                if destination_path.exists():
                    raise FileExistsError(f"目标数据文件已存在: {destination_path}")

                # 先迁移物理文件，再一次性更新所有共享该文件的 input，保留各自 Sheet 选择器。
                destination_path.parent.mkdir(parents=True, exist_ok=True)
                shutil.move(str(source_path), str(destination_path))
                moved = True
                for row, values in enumerate(sheet.iter_rows(max_col=self.REGISTRY_LAST_COL, values_only=True), 1):
                    input_value = values[4]
                    if not self._is_registry_row(values) or not isinstance(input_value, str) or not input_value:
                        continue
                    try:
                        candidate_path, candidate_sheet = self._resolve_input_path(input_value)
                        if candidate_path.resolve() == source_path:
                            sheet.cell(row=row, column=5, value=self._format_input_path(destination_path, candidate_sheet))
                    except (OSError, ValueError):
                        continue

                print(f"✓ 已迁移数据文件: {source_path} -> {destination_path}")

            sheet.cell(row=target_row, column=2, value=new_name)
            self._save_workbook(wb, self.tables_file)
            wb.close()
            print(f"✓ 已重命名表: {old_name} -> {new_name}")
            return True
        except Exception as exc:
            wb.close()
            if moved and destination_path is not None and not source_path.exists() and destination_path.exists():
                shutil.move(str(destination_path), str(source_path))
            print(f"错误: 重命名失败: {exc}")
            return False

    def copy_table(self, source_name: str, target_name: str,
                   copy_data: bool = False) -> bool:
        """复制表。"""
        source_table = self.get_table(source_name)
        if not source_table:
            print(f"错误: 源表 {source_name} 不存在")
            return False

        if self.get_table(target_name):
            print(f"错误: 表 {target_name} 已存在")
            return False

        import shutil
        source_input = source_table.get("input", "")
        target_input = source_input
        copied_path = None
        copied_path_preexisting = False

        try:
            if copy_data:
                if not isinstance(source_input, str) or not source_input:
                    raise ValueError("源表没有可复制的 input 文件")
                source_path, source_sheet = self._resolve_input_path(source_input)
                source_path = source_path.resolve()
                source_path.relative_to(self.data_dir.resolve())
                if not source_path.is_file():
                    raise FileNotFoundError(f"数据文件不存在: {source_input}")
                source_short = source_name.split(".")[-1]
                target_short = target_name.split(".")[-1]
                stem = source_path.stem
                target_stem = stem.replace(source_short, target_short) if source_short in stem else f"{stem}_{target_short}"
                copied_path = source_path.with_name(target_stem + source_path.suffix)
                copied_path.relative_to(self.data_dir.resolve())
                copied_path_preexisting = copied_path.exists()
                if copied_path_preexisting:
                    raise FileExistsError(f"目标数据文件已存在: {copied_path}")
                copied_path.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(str(source_path), str(copied_path))
                target_input = self._format_input_path(copied_path, source_sheet)
                print(f"✓ 已复制数据文件: {source_input} -> {target_input}")

            wb = self._load_writable_workbook(self.tables_file)
            sheet = wb.active

            source_row = self._find_registry_row(sheet, source_name, short=True)
            if not source_row:
                wb.close()
                raise ValueError(f"未找到表 {source_name}")
            new_row = sheet.max_row + 1
            for col in range(1, sheet.max_column + 1):
                value = sheet.cell(row=source_row, column=col).value
                if col == 2:
                    value = target_name
                if col == 5 and copy_data:
                    value = target_input
                sheet.cell(row=new_row, column=col, value=value)

            self._save_workbook(wb, self.tables_file)
            wb.close()
            print(f"✓ 已复制表定义: {source_name} -> {target_name}")
            return True
        except Exception as exc:
            try:
                wb.close()
            except UnboundLocalError:
                pass
            if copied_path is not None and not copied_path_preexisting and copied_path.exists():
                copied_path.unlink()
            print(f"错误: 复制失败: {exc}")
            return False

    # ==================== 差异对比 ====================

    def diff_tables(self, table1_name: str, table2_name: str) -> Dict[str, Any]:
        """对比两个表的差异

        Args:
            table1_name: 表1名称
            table2_name: 表2名称
        """
        fields1 = self.list_fields(table1_name)
        fields2 = self.list_fields(table2_name)

        fields1_map = {f["name"]: f for f in fields1}
        fields2_map = {f["name"]: f for f in fields2}

        result = {
            "table1": table1_name,
            "table2": table2_name,
            "added_fields": [],      # 表2新增的字段
            "removed_fields": [],    # 表2删除的字段
            "modified_fields": [],   # 类型或注释变更的字段
            "identical_fields": []   # 相同的字段
        }

        # 检查表1的字段
        for name, f1 in fields1_map.items():
            if name not in fields2_map:
                result["removed_fields"].append(name)
            else:
                f2 = fields2_map[name]
                changes = []
                if f1.get("type") != f2.get("type"):
                    changes.append(f"type: {f1.get('type')} -> {f2.get('type')}")
                if f1.get("comment") != f2.get("comment"):
                    changes.append(f"comment changed")
                if f1.get("group") != f2.get("group"):
                    changes.append(f"group: {f1.get('group')} -> {f2.get('group')}")

                if changes:
                    result["modified_fields"].append({
                        "name": name,
                        "changes": changes
                    })
                else:
                    result["identical_fields"].append(name)

        # 检查表2新增的字段
        for name in fields2_map:
            if name not in fields1_map:
                result["added_fields"].append(name)

        return result

    def diff_with_json(self, table_name: str, json_file: str) -> Dict[str, Any]:
        """对比表与 JSON 文件的差异

        Args:
            table_name: 表名称
            json_file: JSON 文件路径
        """
        import json as json_module

        try:
            with open(json_file, 'r', encoding='utf-8') as f:
                json_data = json_module.load(f)
        except Exception as e:
            return {"error": f"读取 JSON 文件失败: {e}"}

        json_fields = json_data.get("fields", [])
        current_fields = self.list_fields(table_name)

        json_map = {f["name"]: f for f in json_fields}
        current_map = {f["name"]: f for f in current_fields}

        result = {
            "table": table_name,
            "json_file": json_file,
            "added_fields": [],
            "removed_fields": [],
            "modified_fields": [],
            "identical_fields": []
        }

        for name, cf in current_map.items():
            if name not in json_map:
                result["removed_fields"].append(name)
            else:
                jf = json_map[name]
                changes = []
                if cf.get("type") != jf.get("type"):
                    changes.append(f"type: {cf.get('type')} -> {jf.get('type')}")
                if cf.get("comment") != jf.get("comment"):
                    changes.append("comment changed")

                if changes:
                    result["modified_fields"].append({"name": name, "changes": changes})
                else:
                    result["identical_fields"].append(name)

        for name in json_map:
            if name not in current_map:
                result["added_fields"].append(name)

        return result

    # ==================== 自动导入表 ====================

    def list_auto_import_tables(self) -> List[Dict[str, Any]]:
        """列出所有自动导入的表（文件名以 # 开头）"""
        auto_tables = []

        # 扫描数据目录下所有以 # 开头的 Excel 文件
        for file_path in self.data_dir.rglob('#*'):
            if file_path.suffix.lower() in ['.xlsx', '.xls', '.csv']:
                # 解析表名
                file_stem = file_path.stem  # 文件名（不含扩展名）

                # 解析格式: #TableName 或 #TableName-表注释
                if '-' in file_stem:
                    parts = file_stem[1:].split('-', 1)
                    value_type = parts[0]
                    comment = parts[1] if len(parts) > 1 else ""
                else:
                    value_type = file_stem[1:]
                    comment = ""

                # 计算命名空间（子目录）
                rel_path = file_path.relative_to(self.data_dir)
                if len(rel_path.parts) > 1:
                    # 有子目录，作为命名空间
                    namespace = '.'.join(rel_path.parts[:-1])
                    full_name = f"{namespace}.Tb{value_type}"
                    full_value_type = f"{namespace}.{value_type}"
                else:
                    full_name = f"Tb{value_type}"
                    full_value_type = value_type

                auto_tables.append({
                    "file": file_path.relative_to(self.data_dir).as_posix(),
                    "full_name": full_name,
                    "value_type": full_value_type,
                    "comment": comment,
                    "mode": "map"
                })

        return auto_tables

    def create_auto_import_table(self, file_name: str, fields: List[Dict[str, Any]]) -> bool:
        """创建自动导入表（创建 # 前缀的 Excel 文件）

        Args:
            file_name: 文件名（如 #ItemConfig 或 #ItemConfig-道具表）
            fields: 字段列表，格式同 add_table
        """
        # 解析文件名
        if not file_name.startswith('#'):
            file_name = '#' + file_name

        if '-' in file_name:
            parts = file_name.split('-', 1)
            value_type = parts[0][1:]  # 去掉 #
            comment = parts[1]
        else:
            value_type = file_name[1:]
            comment = ""

        # 创建 Excel 文件
        excel_path = self.data_dir / f"{file_name}.xlsx"

        if excel_path.exists():
            print(f"错误: 文件已存在 {excel_path}")
            return False

        wb = openpyxl.Workbook()
        sheet = wb.active
        sheet.title = "Sheet1"

        # 写入头部
        sheet.cell(row=1, column=1, value="##var")
        sheet.cell(row=2, column=1, value="##type")
        sheet.cell(row=3, column=1, value="##")
        sheet.cell(row=4, column=1, value="##group")

        for col, field in enumerate(fields, start=2):
            sheet.cell(row=1, column=col, value=field["name"])
            sheet.cell(row=2, column=col, value=field["type"])
            sheet.cell(row=3, column=col, value=field.get("comment"))
            sheet.cell(row=4, column=col, value=self._normalize_group(field.get("group")) or None)

        # 写入注释行
        if comment:
            sheet.cell(row=3, column=1, value=f"## {comment}")

        self._save_workbook(wb, excel_path)
        wb.close()

        print(f"✓ 已创建自动导入表: {excel_path}")
        print(f"  表名: Tb{value_type}")
        print(f"  记录类型: {value_type}")
        self._print_export_sides(fields)
        return True

    # ==================== 常量别名 ====================

    def list_constalias(self) -> List[Dict[str, Any]]:
        """列出所有常量别名"""
        # 常量别名存储在 __enums__.xlsx 或单独的 __constalias__.xlsx
        constalias_file = self.data_dir / "__constalias__.xlsx"

        if not constalias_file.exists():
            return []

        wb = openpyxl.load_workbook(constalias_file)
        sheet = wb.active

        aliases = []
        for row in sheet.iter_rows(min_row=2, values_only=True):
            if row[0]:  # name
                aliases.append({
                    "name": row[0],
                    "value": self._cell(row, 1),
                    "comment": self._cell(row, 2)
                })

        wb.close()
        return aliases

    def add_constalias(self, name: str, value: str, comment: str = "") -> bool:
        """添加常量别名"""
        constalias_file = self.data_dir / "__constalias__.xlsx"

        # 如果文件不存在，创建
        if not constalias_file.exists():
            wb = openpyxl.Workbook()
            sheet = wb.active
            sheet.title = "constalias"
            sheet.cell(row=1, column=1, value="name")
            sheet.cell(row=1, column=2, value="value")
            sheet.cell(row=1, column=3, value="comment")
        else:
            wb = self._load_writable_workbook(constalias_file)
            sheet = wb.active

        # 检查是否已存在
        for row in sheet.iter_rows(min_row=2, values_only=True):
            if row[0] == name:
                print(f"错误: 常量别名 '{name}' 已存在")
                wb.close()
                return False

        # 添加新行
        new_row = sheet.max_row + 1
        sheet.cell(row=new_row, column=1, value=name)
        sheet.cell(row=new_row, column=2, value=value)
        sheet.cell(row=new_row, column=3, value=comment)

        self._save_workbook(wb, constalias_file)
        wb.close()

        print(f"✓ 已添加常量别名: {name} = {value}")
        return True

    def delete_constalias(self, name: str) -> bool:
        """删除常量别名"""
        constalias_file = self.data_dir / "__constalias__.xlsx"

        if not constalias_file.exists():
            print(f"错误: 常量别名文件不存在")
            return False

        wb = self._load_writable_workbook(constalias_file)
        sheet = wb.active

        # 查找并删除
        for i, row in enumerate(sheet.iter_rows(min_row=2, values_only=True), start=2):
            if row[0] == name:
                sheet.delete_rows(i)
                self._save_workbook(wb, constalias_file)
                wb.close()
                print(f"✓ 已删除常量别名: {name}")
                return True

        wb.close()
        print(f"错误: 未找到常量别名 '{name}'")
        return False

    def resolve_constalias(self, name: str) -> Optional[str]:
        """解析常量别名的值"""
        aliases = self.list_constalias()
        for alias in aliases:
            if alias["name"] == name:
                return alias["value"]
        return None

    # ==================== 数据标签过滤 ====================

    def list_data_tags(self, table_name: str, sheet_name: str = None) -> Dict[str, Any]:
        """列出表中所有使用的数据标签：{"table", "tags", "tagged_rows"}；找不到表或 Sheet 时抛 LocationError。"""
        located = self._locate_or_raise(table_name, sheet_name)
        model = self._read_sheet(located.selected.path, located.selected.sheet)
        if model is None:
            raise LocationError(f"Sheet '{located.selected.sheet}' 不存在")
        tags = set()
        tagged_rows = []

        # 数据行 A 列的 #tag 是数据标签（## 注释行不在数据行里）；row 与 row list 的 _index 同源
        for index, (_, row) in enumerate(model.rows if isinstance(model, LubanSheetStructure) else []):
            first_cell = row[0]
            if isinstance(first_cell, str) and first_cell.startswith("#"):
                tag = first_cell[1:]  # 去掉 #
                tags.add(tag)
                tagged_rows.append({"row": index, "tag": tag})

        return {
            "table": table_name,
            "tags": sorted(tags),
            "tagged_rows": tagged_rows
        }

    def tag_row(self, table_name: str, row_index: int, tag: str,
                sheet_name: str = None) -> bool:
        """给数据行添加标签

        Args:
            table_name: 表名称
            row_index: 行索引
            tag: 标签名（不含 #）
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path
        opened = self._open_sheet(located.selected)
        if not opened:
            return False
        wb, sheet = opened

        target_row = self._data_row_num(located.selected, row_index)
        if target_row is None:
            wb.close()
            return False

        # 在第一列添加标签
        current_value = sheet.cell(row=target_row, column=1).value
        if current_value is None or current_value == "":
            sheet.cell(row=target_row, column=1, value=f"#{tag}")
        elif isinstance(current_value, str) and current_value.startswith("#"):
            # 已有标签，追加
            sheet.cell(row=target_row, column=1, value=f"{current_value},{tag}")
        else:
            sheet.cell(row=target_row, column=1, value=f"#{tag}")

        self._save_workbook(wb, excel_path)
        wb.close()

        print(f"✓ 已为行 {row_index} 添加标签: {tag}")
        return True

    def untag_row(self, table_name: str, row_index: int,
                  sheet_name: str = None) -> bool:
        """移除数据行的标签"""
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False
        excel_path = located.selected.path
        opened = self._open_sheet(located.selected)
        if not opened:
            return False
        wb, sheet = opened

        target_row = self._data_row_num(located.selected, row_index)
        if target_row is None:
            wb.close()
            return False

        # 清除标签（cell(..., value=None) 不会写入，要直接赋值）
        sheet.cell(row=target_row, column=1).value = None

        self._save_workbook(wb, excel_path)
        wb.close()

        print(f"✓ 已移除行 {row_index} 的标签")
        return True

    # ==================== 字段变体 ====================

    def list_field_variants(self, table_name: str, field_name: str,
                            sheet_name: str = None) -> Optional[Dict[str, Any]]:
        """列出字段的变体；表里没有这个字段时返回 None，找不到表或 Sheet 时抛 LocationError。"""
        located = self._locate_or_raise(table_name, sheet_name)
        wb = openpyxl.load_workbook(located.selected.path, read_only=True, data_only=True)
        if located.selected.sheet not in wb.sheetnames:
            wb.close()
            raise LocationError(f"Sheet '{located.selected.sheet}' 不存在")
        sheet = wb[located.selected.sheet]

        # 在标题行查找变体字段
        var_row = list(sheet.iter_rows(min_row=1, max_row=1, values_only=True))[0]

        variants = []
        base_col = None

        for i, cell in enumerate(var_row[1:], start=2):
            if cell == field_name:
                base_col = i
            elif isinstance(cell, str) and cell.startswith(f"{field_name}@"):
                variant = cell.split('@')[1]
                variants.append(variant)

        wb.close()
        if base_col is None and not variants:
            return None

        return {
            "field": field_name,
            "base_column": base_col,
            "variants": variants
        }

    def add_field_variant(self, table_name: str, field_name: str, variant: str,
                          sheet_name: str = None) -> bool:
        """添加字段变体

        Args:
            table_name: 表名称
            field_name: 字段名
            variant: 变体名（如 zh, en）
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened
            columns = FieldColumns(self, wb, sheet, located.selected.path)
            item = columns.find(field_name)
            variant_name = f"{field_name}@{variant}"
            if any(known.name == variant_name for known in columns.fields):
                print(f"错误: 变体 '{variant}' 已存在")
                wb.close()
                return False

            columns.add_after(item, variant_name)
            columns.save()
            wb.close()

            print(f"✓ 已添加字段变体: {variant_name}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    # ==================== 多行结构列表 ====================

    def set_multi_row_field(self, table_name: str, field_name: str,
                            enable: bool = True, sheet_name: str = None) -> bool:
        """设置字段为多行结构列表

        Args:
            table_name: 表名称
            field_name: 字段名
            enable: True 添加 * 前缀，False 移除
        """
        located = self._locate_or_report(table_name, sheet_name)
        if not located:
            return False

        try:
            opened = self._open_sheet(located.selected)
            if not opened:
                return False
            wb, sheet = opened
            columns = FieldColumns(self, wb, sheet, located.selected.path)
            base_name = field_name.lstrip("*")
            new_name = f"*{base_name}" if enable else base_name
            columns.update(columns.find(field_name, f"*{field_name}"), name=new_name)
            columns.save()
            wb.close()

            status = "启用" if enable else "禁用"
            print(f"✓ 已{status}多行结构: {new_name}")
            return True

        except Exception as e:
            print(f"错误: {e}")
            return False

    # ==================== 可空类型支持 ====================

    def is_nullable_type(self, type_str: str) -> bool:
        """检查类型是否为可空类型"""
        return type_str.endswith('?')

    def get_base_type(self, type_str: str) -> str:
        """获取可空类型的基础类型"""
        if type_str.endswith('?'):
            return type_str[:-1]
        return type_str

    def validate_nullable_value(self, value: Any, type_str: str) -> bool:
        """验证可空类型的值"""
        if value is None or value == "":
            return True  # 可空类型允许空值

        base_type = self.get_base_type(type_str)
        return self._validate_value(value, base_type, "", 0) is None

    # ==================== 容器类型支持 ====================

    CONTAINER_TYPES = ['array', 'list', 'set', 'map']

    def parse_container_type(self, type_str: str) -> Dict[str, Any]:
        """解析容器类型

        Returns:
            {"container": "list", "element_type": "int"} 或
            {"container": "map", "key_type": "int", "value_type": "string"}
        """
        import re

        # Luban 原生容器类型使用逗号；兼容旧的尖括号输入并解析为同一结构。
        match = re.match(r'(array|list|set)<(.+)>', type_str, re.IGNORECASE)
        if match:
            return {
                "container": match.group(1).lower(),
                "element_type": match.group(2)
            }

        match = re.match(r'(array|list|set),(.+)', type_str, re.IGNORECASE)
        if match:
            return {
                "container": match.group(1).lower(),
                "element_type": match.group(2).strip()
            }

        # 匹配 map<int,string>
        match = re.match(r'map<(.+),\s*(.+)>', type_str, re.IGNORECASE)
        if match:
            return {
                "container": "map",
                "key_type": match.group(1),
                "value_type": match.group(2)
            }

        match = re.match(r'map,([^,]+),(.+)', type_str, re.IGNORECASE)
        if match:
            return {
                "container": "map",
                "key_type": match.group(1).strip(),
                "value_type": match.group(2).strip()
            }

        return {"container": None, "type": type_str}

    def get_type_info(self, type_str: str) -> Dict[str, Any]:
        """获取类型的完整信息"""
        info = {
            "original": type_str,
            "is_nullable": self.is_nullable_type(type_str),
            "is_container": False,
            "is_enum": False,
            "is_bean": False,
            "base_type": None,
            "container_info": None
        }

        # 处理可空
        base = self.get_base_type(type_str)
        info["base_type"] = base

        # 检查容器类型
        container_info = self.parse_container_type(base)
        if container_info["container"]:
            info["is_container"] = True
            info["container_info"] = container_info
            return info

        # 检查基本类型
        basic_types = ['bool', 'byte', 'short', 'int', 'long', 'float', 'double', 'string', 'text', 'datetime']
        if base.lower() in basic_types:
            return info

        # 检查枚举
        enums = self.list_enums()
        for enum in enums:
            if enum["full_name"] == base or enum["full_name"].endswith("." + base):
                info["is_enum"] = True
                return info

        # 检查 Bean
        beans = self.list_beans()
        for bean in beans:
            if bean["full_name"] == base or bean["full_name"].endswith("." + base):
                info["is_bean"] = True
                return info

        return info

    def list_all_types(self, category: str = "all") -> Dict[str, Any]:
        """列出所有可用类型

        Args:
            category: 类型类别筛选 - basic(基本类型), container(容器类型), enum(枚举), bean(Bean), all(全部)

        Returns:
            包含各类型的详细信息
        """
        result = {
            "category": category,
            "types": []
        }

        # 基本类型
        basic_types = [
            {"name": "bool", "description": "布尔值", "example": "true/false"},
            {"name": "byte", "description": "8位无符号整数", "example": "0 ~ 255"},
            {"name": "short", "description": "16位有符号整数", "example": "-32768 ~ 32767"},
            {"name": "int", "description": "32位有符号整数", "example": "常用数字类型"},
            {"name": "long", "description": "64位有符号整数", "example": "大整数"},
            {"name": "float", "description": "32位浮点数", "example": "3.14"},
            {"name": "double", "description": "64位浮点数", "example": "高精度小数"},
            {"name": "string", "description": "字符串", "example": "文本内容"},
            {"name": "text", "description": "长文本", "example": "大段文字"},
            {"name": "datetime", "description": "日期时间", "example": "2024-01-01 12:00:00"}
        ]

        # 容器类型模板
        container_templates = [
            {"name": "array,T", "description": "定长数组", "example": "array,int"},
            {"name": "list,T", "description": "变长列表", "example": "list,string"},
            {"name": "set,T", "description": "集合（去重）", "example": "set,int"},
            {"name": "map,K,V", "description": "键值对映射", "example": "map,int,string"}
        ]

        if category in ["basic", "all"]:
            for t in basic_types:
                result["types"].append({
                    "category": "basic",
                    "name": t["name"],
                    "description": t["description"],
                    "example": t["example"],
                    "nullable_version": f"{t['name']}?"
                })

        if category in ["container", "all"]:
            for t in container_templates:
                result["types"].append({
                    "category": "container",
                    "name": t["name"],
                    "description": t["description"],
                    "example": t["example"],
                    "note": "T/K/V 可以是任何基本类型、枚举或Bean"
                })

        if category in ["enum", "all"]:
            enums = self.list_enums()
            for enum in enums:
                result["types"].append({
                    "category": "enum",
                    "name": enum["full_name"],
                    "description": enum.get("comment", ""),
                    "items_count": len(enum.get("items", [])),
                    "items": [{"name": item["name"], "value": item["value"], "alias": item.get("alias", "")}
                             for item in enum.get("items", [])[:5]]  # 最多显示5个
                })

        if category in ["bean", "all"]:
            beans = self.list_beans()
            for bean in beans:
                result["types"].append({
                    "category": "bean",
                    "name": bean["full_name"],
                    "description": bean.get("comment", ""),
                    "parent": bean.get("parent", ""),
                    "fields_count": len(bean.get("fields", []))
                })

        return result

    def validate_type(self, type_str: str) -> Dict[str, Any]:
        """验证类型字符串是否有效

        Args:
            type_str: 类型字符串，如 "list,int", "test.EQuality"

        Returns:
            验证结果，包含 is_valid 和详细信息
        """
        if not type_str or not type_str.strip():
            return {"is_valid": False, "error": "类型字符串为空"}

        type_str = type_str.strip()
        info = self.get_type_info(type_str)

        result = {
            "type": type_str,
            "is_valid": True,
            "info": info
        }

        # 检查是否为已知类型
        is_known = (
            info.get("is_container") or
            (info.get("base_type") and info.get("base_type").lower() in [
                'bool', 'byte', 'short', 'int', 'long', 'float', 'double', 'string', 'text', 'datetime'
            ]) or
            info.get("is_enum") or
            info.get("is_bean")
        )

        if not is_known:
            result["is_valid"] = False
            result["error"] = f"未知类型: {type_str}"
            result["suggestions"] = self._get_type_suggestions(type_str)

        return result

    def _get_type_suggestions(self, type_str: str) -> List[str]:
        """获取类型建议（当类型无效时）"""
        suggestions = []

        # 检查是否是缺少模块名的枚举/Bean
        enums = self.list_enums()
        beans = self.list_beans()

        # 查找相似名称
        for enum in enums:
            if type_str.lower() in enum["full_name"].lower() or enum["full_name"].lower().endswith(type_str.lower()):
                suggestions.append(enum["full_name"])

        for bean in beans:
            if type_str.lower() in bean["full_name"].lower() or bean["full_name"].lower().endswith(type_str.lower()):
                suggestions.append(bean["full_name"])

        return suggestions[:5]  # 最多返回5个建议

    def suggest_type_for_field(self, field_name: str, context: str = "general") -> Dict[str, Any]:
        """根据字段名建议类型

        Args:
            field_name: 字段名，如 'item_id', 'name', 'quality'
            context: 上下文类型 - item(道具), skill(技能), monster(怪物), quest(任务), general(通用)

        Returns:
            建议的类型列表，按匹配度排序
        """
        field_name_lower = field_name.lower()
        suggestions = []

        # 通用模式匹配
        patterns = {
            # ID 相关
            r".*_?id$": ["int", "long", "string"],
            r"^id$": ["int", "long"],

            # 名称相关
            r".*name.*": ["string"],
            r".*desc.*": ["string", "text"],
            r".*title.*": ["string"],

            # 数量/数值
            r".*count$": ["int", "short"],
            r".*num$": ["int", "short"],
            r".*amount$": ["int", "long"],
            r".*max$": ["int", "short"],
            r".*min$": ["int", "short"],

            # 品质/等级
            r".*quality$": ["int"],
            r".*level$": ["int", "short"],
            r".*grade$": ["int", "short"],
            r".*rank$": ["int", "short"],
            r".*tier$": ["int", "short"],

            # 价格/货币
            r".*price$": ["int", "long"],
            r".*cost$": ["int", "long"],
            r".*gold$": ["int", "long"],
            r".*diamond$": ["int", "long"],

            # 概率/比率
            r".*rate$": ["float", "double"],
            r".*ratio$": ["float", "double"],
            r".*prob$": ["float", "double"],
            r".*chance$": ["float", "double"],

            # 时间
            r".*time$": ["int", "long", "datetime"],
            r".*duration$": ["int", "long"],
            r".*cd$": ["int", "float"],
            r".*cooldown$": ["int", "float"],

            # 布尔标志
            r"is_.*": ["bool"],
            r"has_.*": ["bool"],
            r"can_.*": ["bool"],
            r"enable.*": ["bool"],
            r".*_flag$": ["bool"],

            # 资源路径
            r".*icon$": ["string"],
            r".*image$": ["string"],
            r".*model$": ["string"],
            r".*prefab$": ["string"],
            r".*asset$": ["string"],
            r".*path$": ["string"],
            r".*url$": ["string"],

            # 列表/数组（复数形式）
            r".*s$": ["list,int", "array,int"],
            r".*_list$": ["list,int", "list,string"],
            r".*_ids$": ["list,int", "list,long"],
            r".*drops$": ["list,int", "list,DropItem"],
            r".*rewards$": ["list,RewardItem", "list,int"],

            # 坐标/位置
            r".*pos.*": ["float", "double"],
            r".*coord.*": ["float", "double"],
            r".*x$": ["float", "int"],
            r".*y$": ["float", "int"],
            r".*z$": ["float", "int"],
        }

        import re
        for pattern, types in patterns.items():
            if re.match(pattern, field_name_lower):
                for t in types:
                    suggestions.append({
                        "type": t,
                        "confidence": "high",
                        "reason": f"字段名 '{field_name}' 匹配模式 '{pattern}'"
                    })

        # 根据上下文调整建议
        context_adjustments = {
            "item": {
                "type": ["int", "EItemType"],
                "quality": ["int", "EQuality"],
                "bind": ["bool"],
                "stackable": ["bool"],
            },
            "skill": {
                "type": ["int", "ESkillType"],
                "target": ["int", "ETargetType"],
                "damage": ["int", "float"],
                "mp_cost": ["int"],
                "cd": ["float", "int"],
            },
            "monster": {
                "type": ["int", "EMonsterType"],
                "race": ["int", "ERace"],
                "hp": ["int", "long"],
                "atk": ["int"],
                "def": ["int"],
                "drops": ["list,int", "list,DropItem"],
            },
            "quest": {
                "type": ["int", "EQuestType"],
                "status": ["int", "EQuestStatus"],
                "npc_id": ["int"],
                "reward": ["list,int", "list,RewardItem"],
            }
        }

        if context in context_adjustments:
            for key, types in context_adjustments[context].items():
                if key in field_name_lower:
                    for t in types:
                        suggestions.insert(0, {
                            "type": t,
                            "confidence": "very_high",
                            "reason": f"{context} 上下文中的 '{key}' 字段"
                        })

        # 如果没有匹配，返回通用建议
        if not suggestions:
            suggestions = [
                {"type": "int", "confidence": "medium", "reason": "通用数字类型"},
                {"type": "string", "confidence": "medium", "reason": "通用文本类型"},
                {"type": "bool", "confidence": "low", "reason": "通用布尔类型"}
            ]

        # 去重
        seen = set()
        unique_suggestions = []
        for s in suggestions:
            if s["type"] not in seen:
                seen.add(s["type"])
                unique_suggestions.append(s)

        return {
            "field_name": field_name,
            "context": context,
            "suggestions": unique_suggestions[:5]  # 最多返回5个建议
        }

    def search_types(self, keyword: str, category: str = "all") -> Dict[str, Any]:
        """搜索类型

        Args:
            keyword: 搜索关键词
            category: 搜索类别 - enum(枚举), bean(Bean), all(全部)

        Returns:
            匹配的类型列表
        """
        keyword_lower = keyword.lower()
        results = []

        if category in ["enum", "all"]:
            enums = self.list_enums()
            for enum in enums:
                match_score = 0
                enum_comment = enum.get("comment") or ""
                if keyword_lower in enum["full_name"].lower():
                    match_score += 3
                if keyword_lower in enum_comment.lower():
                    match_score += 2
                for item in enum.get("items", []):
                    if keyword_lower in item.get("name", "").lower():
                        match_score += 1
                        break

                if match_score > 0:
                    results.append({
                        "category": "enum",
                        "name": enum["full_name"],
                        "comment": enum_comment,
                        "match_score": match_score
                    })

        if category in ["bean", "all"]:
            beans = self.list_beans()
            for bean in beans:
                match_score = 0
                bean_comment = bean.get("comment") or ""
                bean_parent = bean.get("parent") or ""
                if keyword_lower in bean["full_name"].lower():
                    match_score += 3
                if keyword_lower in bean_comment.lower():
                    match_score += 2
                for field in bean.get("fields", []):
                    if keyword_lower in field.get("name", "").lower():
                        match_score += 1

                if match_score > 0:
                    results.append({
                        "category": "bean",
                        "name": bean["full_name"],
                        "comment": bean_comment,
                        "match_score": match_score
                    })

        # 按匹配度排序
        results.sort(key=lambda x: x["match_score"], reverse=True)

        return {
            "keyword": keyword,
            "category": category,
            "count": len(results),
            "results": results[:20]  # 最多返回20个
        }

    def get_type_guide(self, topic: str = "all") -> Dict[str, Any]:
        """获取类型使用指南

        Args:
            topic: 指南主题 - basic(基本类型), container(容器类型), nullable(可空类型),
                   enum(枚举), bean(Bean), all(全部)

        Returns:
            类型使用指南
        """
        guides = {
            "basic": {
                "title": "基本类型指南",
                "description": "Luban 支持的基本数据类型",
                "types": [
                    {"type": "bool", "usage": "true/false", "note": "布尔值"},
                    {"type": "byte", "usage": "0 ~ 255", "note": "8位无符号整数"},
                    {"type": "short", "usage": "-32768 ~ 32767", "note": "短整数"},
                    {"type": "int", "usage": "常用数字", "note": "32位整数，最常用"},
                    {"type": "long", "usage": "大整数", "note": "64位整数"},
                    {"type": "float", "usage": "3.14", "note": "单精度浮点数"},
                    {"type": "double", "usage": "高精度小数", "note": "双精度浮点数"},
                    {"type": "string", "usage": "文本内容", "note": "字符串"},
                    {"type": "text", "usage": "长文本", "note": "多行文本"},
                    {"type": "datetime", "usage": "2024-01-01", "note": "日期时间"}
                ]
            },
            "container": {
                "title": "容器类型指南",
                "description": "用于存储多个元素的数据结构",
                "types": [
                    {"type": "array<T>", "usage": "array<int>", "note": "定长数组，大小固定"},
                    {"type": "list,T", "usage": "list,string", "note": "变长列表，最常用"},
                    {"type": "set,T", "usage": "set,int", "note": "元素不重复"},
                    {"type": "map,K,V", "usage": "map,int,string", "note": "键值对映射"}
                ],
                "examples": [
                    {"scenario": "道具ID列表", "type": "list,int", "data_example": "1001,1002,1003"},
                    {"scenario": "技能等级伤害", "type": "map<int,int>", "data_example": "1:100,2:200,3:300"},
                    {"scenario": "标签集合", "type": "set<string>", "data_example": "tag1,tag2,tag3"}
                ]
            },
            "nullable": {
                "title": "可空类型指南",
                "description": "在类型后加 ? 表示该字段可为空",
                "syntax": "Type? 或 基本类型?",
                "examples": [
                    {"type": "int?", "meaning": "整数或空", "use_case": "可选数值"},
                    {"type": "string?", "meaning": "字符串或空", "use_case": "可选描述"},
                    {"type": "list,int?", "meaning": "列表或空", "use_case": "可选列表"}
                ],
                "note": "可空类型在数据表中可以留空，Luban 会将其解析为 null"
            },
            "enum": {
                "title": "枚举类型指南",
                "description": "枚举用于定义有限个命名常量",
                "definition": "在 __enums__.xlsx 中定义",
                "usage": [
                    {"step": 1, "action": "使用 enum list 查看所有枚举"},
                    {"step": 2, "action": "使用 enum get <name> 查看枚举详情"},
                    {"step": 3, "action": "在字段类型中使用枚举全名"}
                ],
                "example": {
                    "enum_name": "test.EQuality",
                    "values": "WHITE=0(白), GREEN=1(绿), BLUE=2(蓝)",
                    "field_usage": "quality:test.EQuality"
                }
            },
            "bean": {
                "title": "Bean 类型指南",
                "description": "Bean 是自定义数据结构，可以包含多个字段",
                "definition": "在 __beans__.xlsx 中定义",
                "usage": [
                    {"step": 1, "action": "使用 bean list 查看所有 Bean"},
                    {"step": 2, "action": "使用 bean get <name> 查看 Bean 详情"},
                    {"step": 3, "action": "在字段类型中使用 Bean 全名"}
                ],
                "example": {
                    "bean_name": "test.RewardItem",
                    "fields": "id:int, count:int",
                    "field_usage": "rewards:list,test.RewardItem"
                }
            }
        }

        if topic == "all":
            return {
                "title": "Luban 类型系统完整指南",
                "topics": list(guides.keys()),
                "guides": guides
            }
        elif topic in guides:
            return guides[topic]
        else:
            return {"error": f"未知主题: {topic}", "available_topics": list(guides.keys())}

    def get_table_data(self, table_name: str) -> Dict[str, Any]:
        located = self._locate_or_raise(table_name)
        return self._sheet_data(located.selected.path, located.selected.sheet)

    @classmethod
    def _is_vertical_sheet(cls, sheet) -> bool:
        return sheet.cell(row=1, column=1).value in cls.VERTICAL_MARKERS

    @staticmethod
    def _vertical_columns(header: tuple) -> Dict[str, int]:
        """竖表各列的 0 基列号，按行 1 的标记定位：##type 类型、##group 分组、## 注释，
        其余第一个空标记列是值。"""
        header = [str(value).strip() if value is not None else "" for value in header]
        if "##type" not in header:
            raise ValueError("竖表第 1 行缺少 ##type 标记，版式见 excel-format.md「纵表」")
        columns = {"type": header.index("##type")}
        for key, marker in (("group", "##group"), ("comment", "##")):
            if marker in header:
                columns[key] = header.index(marker)
        columns["value"] = next((index for index in range(1, len(header) + 1)
                                 if index >= len(header) or not header[index]), len(header))
        return columns

    def _parse_vertical_data(self, sheet, excel_file: Path) -> Dict[str, Any]:
        """解析 Luban 竖表（单例表）。

        A1 为 ``##column#var``（工程现有版式）、``##column`` 或 ``##vertical``（都是 Luban 原生写法），其后每行一个字段，
        A 列为字段名，类型、值、分组、注释所在列按行 1 的标记确定（见 ``_vertical_columns``）。
        A 列为空的说明行和 ``#`` 开头的行跳过。Luban 读取时会转置该布局，这里按源文件布局读取。
        """
        data = {"file": str(excel_file), "fields": [], "rows": [], "vertical": True}
        rows = sheet.iter_rows(values_only=True)
        columns = self._vertical_columns(next(rows, ()))
        for row_index, row in enumerate(rows, 2):
            field_name = row[0] if row else None
            if not field_name or str(field_name).startswith("#"):
                continue
            data["fields"].append({
                "index": len(data["fields"]),
                "column": columns["value"],
                "row": row_index,
                "name": str(field_name),
                "type": self._cell(row, columns["type"], ""),
                "comment": self._cell(row, columns["comment"], "") if "comment" in columns else "",
                "group": self._cell(row, columns["group"], None) if "group" in columns else None,
                "value": self._cell(row, columns["value"], None),
            })

        if data["fields"]:
            data["rows"].append({field["name"]: field["value"] for field in data["fields"]})
        return data

    # ==================== 缓存操作 ====================

    def get_file_hash(self, file_path: Path) -> str:
        """计算文件哈希"""
        if not file_path.exists():
            return ""

        with open(file_path, "rb") as f:
            return hashlib.md5(f.read()).hexdigest()

    def build_cache(self) -> bool:
        """构建缓存"""
        cache_file = self.cache_dir / "config_cache.json"

        cache_data = {
            "enums": self.list_enums(),
            "beans": self.list_beans(),
            "tables": self._tables(),
            "hashes": {
                "enums": self.get_file_hash(self.enums_file),
                "beans": self.get_file_hash(self.beans_file),
                "tables": self.get_file_hash(self.tables_file)
            }
        }

        with open(cache_file, "w", encoding="utf-8") as f:
            json.dump(cache_data, f, ensure_ascii=False, indent=2)

        print(f"✓ 已构建缓存: {cache_file}")
        return True

    def clear_cache(self) -> bool:
        # Preferences are persistent project state, not disposable generated cache.
        (self.cache_dir / "config_cache.json").unlink(missing_ok=True)
        print("✓ 已清除缓存")
        return True


def _parse_fields_json(fields_str: str, allow_empty: bool = False) -> List[Dict[str, Any]]:
    """解析 JSON 数组形式的字段定义；写坏时抛 FieldArgumentError，空数组只在 allow_empty 时接受。"""
    try:
        fields = json.loads(fields_str)
    except json.JSONDecodeError as e:
        raise FieldArgumentError(f"字段定义 JSON 解析失败: {e}") from e
    if not isinstance(fields, list):
        raise FieldArgumentError("字段定义要写成 JSON 数组")
    if not fields and allow_empty:
        return []
    return _checked_fields(fields)


def _checked_fields(fields: List[Any]) -> List[Dict[str, Any]]:
    """至少一个字段、每个都有名字和类型时原样返回，否则抛 FieldArgumentError。"""
    if not fields:
        raise FieldArgumentError("没有解析出任何字段")
    for number, item in enumerate(fields, 1):
        if not isinstance(item, dict):
            raise FieldArgumentError(f"第 {number} 个字段不是 JSON 对象: {item}")
        for key, label in (("name", "名字"), ("type", "类型")):
            if not isinstance(item.get(key), str) or not item[key].strip():
                raise FieldArgumentError(f"第 {number} 个字段缺少{label}: {item}")
        for key in ("comment", "alias", "group"):
            if not isinstance(item.get(key) or "", (str, list) if key == "group" else str):
                raise FieldArgumentError(f"第 {number} 个字段的 {key} 不是文字: {item}")
    return fields


def _parse_fields_arg(fields_str: str, allow_empty: bool = False) -> List[Dict[str, Any]]:
    """解析字段定义字符串，支持两种格式:
    1. JSON 数组: [{"name":"Id","type":"int","comment":"ID"}, ...]
    2. CSV 简写: name1:type1:comment1:group1,name2:type2:comment2:group2（comment、group 可省）

    自动检测: 以 '[' 或 '{' 开头按 JSON 解析，否则按 CSV 解析。写坏时抛 FieldArgumentError。
    """
    fields_str = fields_str.strip()
    if fields_str.startswith(("[", "{")):
        return _parse_fields_json(fields_str, allow_empty)
    if not fields_str:
        raise FieldArgumentError("没有给出字段定义")

    # CSV 简写格式: name:type:comment,name:type:comment；只在方括号、圆括号外的逗号处切分，
    # 类型里的 #range=[0,255]、(list#sep=,) 保持完整
    items, depth, start = [], 0, 0
    for index, char in enumerate(fields_str):
        if char in "[(":
            depth += 1
        elif char in "])":
            depth = max(depth - 1, 0)
        elif char == "," and depth == 0:
            items.append(fields_str[start:index])
            start = index + 1
    items.append(fields_str[start:])
    fields = []
    for field_str in items:
        parts = field_str.split(":")
        fields.append({
            "name": parts[0].strip(),
            "type": parts[1].strip() if len(parts) > 1 else "",
            "comment": parts[2].strip() if len(parts) > 2 else "",
            "group": parts[3].strip() if len(parts) > 3 else ""
        })
    return _checked_fields(fields)


def _excel_values_equal(actual, expected):
    if expected is None:
        return actual is None
    if isinstance(expected, bool):
        return isinstance(actual, bool) and actual == expected
    if isinstance(expected, (int, float)) and not isinstance(expected, bool):
        return isinstance(actual, (int, float)) and not isinstance(actual, bool) and actual == expected
    return type(actual) is type(expected) and actual == expected


def edit_xlsm_with_excel(source: str, output: str, changes: list) -> bool:
    """Use native Excel COM to edit an XLSM copy without openpyxl reserialization.

    changes: [{"sheet": "Card", "cell": "C197", "value": "测试数据"}]
    The source is never written. Macros are disabled while opening the workbook.
    """
    if os.name != "nt":
        print("错误: xlsm 安全写入需要 Windows Excel COM")
        return False
    source_path = Path(source).resolve()
    output_path = Path(output).resolve()
    if source_path.suffix.lower() != ".xlsm" or output_path.suffix.lower() != ".xlsm":
        print("错误: xlsm edit 的输入和输出都必须是 .xlsm")
        return False
    if not source_path.exists():
        print(f"错误: 文件不存在 {source_path}")
        return False
    if source_path == output_path:
        print("错误: xlsm 安全写入必须输出到副本，不能覆盖原文件")
        return False
    if not isinstance(changes, list) or not changes:
        print("错误: changes 必须是非空 JSON 数组")
        return False

    shutil.copy2(source_path, output_path)
    excel = workbook = check = None
    try:
        import win32com.client
        excel = win32com.client.DispatchEx("Excel.Application")
        excel.Visible = False
        excel.DisplayAlerts = False
        # msoAutomationSecurityForceDisable = 3
        excel.AutomationSecurity = 3
        workbook = excel.Workbooks.Open(str(output_path), UpdateLinks=0, ReadOnly=False)
        for change in changes:
            sheet_name = change.get("sheet")
            cell = change.get("cell")
            if not sheet_name or not cell:
                raise ValueError("每条修改必须包含 sheet 和 cell")
            sheet = workbook.Worksheets.Item(sheet_name)
            target = sheet.Range(cell)
            if change.get("value") is None:
                target.ClearContents()
            else:
                target.Value2 = change["value"]
        workbook.Save()
        workbook.Close(SaveChanges=True)
        workbook = None

        # Reopen read-only to verify that Excel can parse the result and values stuck.
        check = excel.Workbooks.Open(str(output_path), UpdateLinks=0, ReadOnly=True)
        verified = []
        for change in changes:
            actual = check.Worksheets.Item(change["sheet"]).Range(change["cell"]).Value2
            expected = change.get("value")
            verified.append({"sheet": change["sheet"], "cell": change["cell"],
                             "expected": expected, "actual": actual,
                             "matched": _excel_values_equal(actual, expected)})
        check.Close(SaveChanges=False)
        check = None
        if not all(item["matched"] for item in verified):
            print(json.dumps({"success": False, "output": str(output_path), "verified": verified}, ensure_ascii=False, indent=2))
            return False
        print(json.dumps({"success": True, "output": str(output_path), "verified": verified}, ensure_ascii=False, indent=2))
        return True
    except Exception as exc:
        print(f"错误: Excel COM 写入失败: {exc}")
        return False
    finally:
        for book in (check, workbook):
            if book is not None:
                try:
                    book.Close(SaveChanges=False)
                except Exception:
                    pass
        if excel is not None:
            try:
                excel.Quit()
            except Exception:
                pass


def _print_json(value: Any) -> bool:
    """打印 JSON，返回 True（命令成功）。"""
    print(json.dumps(value, ensure_ascii=False, indent=2))
    return True


def _print_found(value: Any, missing: str) -> bool:
    """查询结果：有就打印 JSON 返回 True，没有就打印 missing 返回 False。"""
    if value:
        return _print_json(value)
    print(missing)
    return False


def _load_json(label: str, text: Optional[str], file: Optional[str] = None) -> Any:
    """解析命令行里的 JSON，给了 file 时从文件读；写坏时抛 ValueError。"""
    if file:
        text = Path(file).read_text(encoding="utf-8-sig")
    try:
        return json.loads(text)
    except json.JSONDecodeError as error:
        raise ValueError(f"{label} JSON 格式无效 - {error}") from None


def main() -> int:
    """命令行入口，也是唯一映射退出码的地方：成功 0，失败 1，参数用法错误 2（argparse 发现的由它自己以 2 结束）。"""
    try:
        return 0 if _run() else 1
    except (LocationError, ValueError, OSError) as error:
        print(f"错误: {error}")
        return 2 if isinstance(error, UsageError) else 1


def _run() -> bool:
    """解析参数并执行一个子命令，返回成败；失败的原因已经打印，或以异常交给 main 打印。"""
    parser = argparse.ArgumentParser(description="DGame Luban 配置编辑器辅助脚本")
    parser.add_argument("--data-dir", default="GameConfig/Datas", help="DGame 数据目录路径")

    subparsers = parser.add_subparsers(dest="command", help="命令")

    # 枚举命令
    enum_parser = subparsers.add_parser("enum", help="枚举操作")
    enum_subparsers = enum_parser.add_subparsers(dest="enum_command")

    enum_list = enum_subparsers.add_parser("list", help="列出所有枚举")
    enum_get = enum_subparsers.add_parser("get", help="获取枚举详情")
    enum_get.add_argument("name", metavar="NAME", help="枚举名称")
    enum_add = enum_subparsers.add_parser("add", help="新增枚举")
    enum_add.add_argument("name", metavar="NAME", help="枚举全名 (如 test.EWeaponType)")
    enum_add.add_argument("--values", required=True, help="枚举值，格式: name1=value1:alias1,name2=value2:alias2")
    enum_add.add_argument("--sheet", required=True, help="写入 __enums__.xlsx 的哪一页（如 二合）")
    enum_add.add_argument("--comment", default="", help="枚举注释")
    enum_add.add_argument("--flags", action="store_true", help="是否为标志枚举")
    enum_delete = enum_subparsers.add_parser("delete", help="删除枚举")
    enum_delete.add_argument("name", metavar="NAME", help="枚举名称")
    enum_delete.add_argument("--force", action="store_true", help="强制删除，忽略引用检查")

    # 更新枚举命令
    enum_update = enum_subparsers.add_parser("update", help="更新枚举属性")
    enum_update.add_argument("name", metavar="NAME", help="枚举名称")
    enum_update.add_argument("--comment", default=None, help="注释")
    enum_update.add_argument("--flags", default=None, action="store_true", help="是否为标志枚举")

    # 给已有枚举加一项
    enum_add_item = enum_subparsers.add_parser("add-item", help="给已有枚举加一项")
    enum_add_item.add_argument("name", metavar="NAME", help="枚举名称")
    enum_add_item.add_argument("item", metavar="ITEM", help="枚举项名称")
    enum_add_item.add_argument("--value", type=int, required=True, help="枚举项的值")
    enum_add_item.add_argument("--alias", default=None, help="别名")
    enum_add_item.add_argument("--comment", default=None, help="枚举项注释")

    # Bean 命令
    bean_parser = subparsers.add_parser("bean", help="Bean 操作")
    bean_subparsers = bean_parser.add_subparsers(dest="bean_command")

    bean_list = bean_subparsers.add_parser("list", help="列出所有 Bean")
    bean_get = bean_subparsers.add_parser("get", help="获取 Bean 详情")
    bean_get.add_argument("name", metavar="NAME", help="Bean 名称")
    bean_add = bean_subparsers.add_parser("add", help="新增 Bean")
    bean_add.add_argument("name", metavar="NAME", help="Bean 全名")
    bean_add.add_argument("--fields", default="", help="字段定义，格式: name1:type1:comment1:group1,name2:type2:comment2 或 JSON 数组；"
                               "要建空 Bean 时写 \"[]\"")
    bean_add.add_argument("--file", default="", help="从 JSON 文件读取字段定义")
    bean_add.add_argument("--parent", default="", help="父类名称")
    bean_add.add_argument("--comment", default="", help="Bean 注释")
    bean_add.add_argument("--value-type", type=int, default=0, dest="value_type", help="是否为值类型（0=普通类，1=值类型/struct），用于 list,Bean 中的 Bean 必须设为1")
    bean_add.add_argument("--sep", default="", help="分隔符（用于 list 类型元素分隔）")
    bean_add.add_argument("--group", default="", help="Bean 的分组 (如 c 或 c,s)；不填时两端都导")
    bean_delete = bean_subparsers.add_parser("delete", help="删除 Bean")
    bean_delete.add_argument("name", metavar="NAME", help="Bean 名称")
    bean_delete.add_argument("--force", action="store_true", help="强制删除，忽略引用检查")

    # 更新 Bean 命令
    bean_update = bean_subparsers.add_parser("update", help="更新 Bean 属性")
    bean_update.add_argument("name", metavar="NAME", help="Bean 名称")
    bean_update.add_argument("--sep", default=None, help="分隔符（用于 list 类型元素分隔，如 '|' 或 '#'")
    bean_update.add_argument("--comment", default=None, help="注释")
    bean_update.add_argument("--alias", default=None, help="别名")
    bean_update.add_argument("--parent", default=None, help="父类名称")
    bean_update.add_argument("--value-type", type=int, default=None, dest="value_type", help="是否为值类型（0=普通类，1=值类型/struct）")
    bean_update.add_argument("--group", default=None, help="分组 (如 c 或 c,s)；\"\" 表示两端都导")

    # Bean 字段命令
    bean_field_parser = bean_subparsers.add_parser("field", help="Bean 字段的增改删")
    bean_field_subparsers = bean_field_parser.add_subparsers(dest="bean_field_command", required=True)
    bean_field_add = bean_field_subparsers.add_parser("add", help="在最后一个字段之后加一个字段")
    bean_field_add.add_argument("bean", metavar="BEAN", help="Bean 名称")
    bean_field_add.add_argument("name", metavar="NAME", help="字段名")
    bean_field_add.add_argument("type", metavar="TYPE", help="字段类型")
    bean_field_add.add_argument("--comment", default="", help="字段注释")
    bean_field_add.add_argument("--alias", default="", help="字段别名")
    bean_field_add.add_argument("--group", default=None, help="字段分组；不填时沿用该 Bean 全部字段一致的分组，"
                                                              "不一致就留空，\"\" 表示明确留空")
    bean_field_update = bean_field_subparsers.add_parser("update", help="修改字段，只改给出的几项")
    bean_field_update.add_argument("bean", metavar="BEAN", help="Bean 名称")
    bean_field_update.add_argument("name", metavar="NAME", help="原字段名")
    bean_field_update.add_argument("--new-name", default=None, help="新字段名")
    bean_field_update.add_argument("--type", default=None, help="新类型")
    bean_field_update.add_argument("--comment", default=None, help="新注释，\"\" 表示清空")
    bean_field_update.add_argument("--group", default=None, help="新分组，\"\" 表示清空")
    bean_field_delete = bean_field_subparsers.add_parser("delete", help="删除字段")
    bean_field_delete.add_argument("bean", metavar="BEAN", help="Bean 名称")
    bean_field_delete.add_argument("name", metavar="NAME", help="字段名")
    bean_field_delete.add_argument("--force", action="store_true", help="跳过确认")

    # 表命令
    table_parser = subparsers.add_parser("table", help="表操作")
    table_subparsers = table_parser.add_subparsers(dest="table_command")
    table_list = table_subparsers.add_parser("list", help="列出所有表")
    table_get = table_subparsers.add_parser("get", help="获取表数据")
    table_get.add_argument("name", metavar="NAME", help="表名称")

    # 新增表命令
    table_add = table_subparsers.add_parser("add", help="新增配置表")
    table_add.add_argument("name", metavar="NAME", help="表全名 (如 TbItemConfig)")
    table_add.add_argument("--fields", required=True,
                          help="字段定义，格式: name1:type1:comment1:group1,name2:type2:comment2:group2")
    table_add.add_argument("--value-type", default="", help="值类型")
    table_add.add_argument("--input", default="", help="输入文件名 (如 item.xlsx)")
    table_add.add_argument("--sheet", default="", help="Sheet名称（默认使用表名）")
    table_add.add_argument("--mode", default="", help="模式")
    table_add.add_argument("--comment", default="", help="表注释")
    table_add.add_argument("--index", default="", help="主键定义 (如 id 或 id1+id2)")
    table_add.add_argument("--groups", default="", help="没写分组的字段统一用的分组 (如 c,s)；不填就留空，两端都导")
    table_add.add_argument("--auto-import", action="store_true", help="使用 # 前缀自动导入格式（DGame 支持但不默认推荐）")
    table_add.add_argument("--vertical", action="store_true", help="使用纵表模式（适合单例表）")
    schema_group = table_add.add_mutually_exclusive_group()
    schema_group.add_argument("--read-schema-from-file", dest="read_schema_from_file", action="store_true",
                              help="明确从业务 Excel 的 ##var/##type 标记行读取 schema")
    schema_group.add_argument("--schema-in-defines", dest="read_schema_from_file", action="store_false",
                              help="明确使用 Defines/schema，不从业务 Excel 读取 schema")
    table_add.set_defaults(read_schema_from_file=None)
    table_add.add_argument("--output", default="", help="登记行 K 列输出文件名")

    # 登记表命令：只写 __tables__.xlsx 一行，不建源表
    table_register = table_subparsers.add_parser(
        "register", help="只登记表（不建源表）；同名同内容跳过，不同内容报错，--update 覆盖给出的列")
    table_register.add_argument("name", metavar="NAME", help="表全名 (如 TbItemConfig)")
    # C–K 列各一个选项，由 REGISTRY_COLUMNS 生成，dest 即列名（--value-type → value_type）
    for offset, (column, label) in enumerate(LubanConfigHelper.REGISTRY_COLUMNS.items()):
        table_register.add_argument(f"--{column.replace('_', '-')}", dest=column,
                                    choices=["true", "false", ""] if column == "read_schema_from_file" else None,
                                    help=f"{get_column_letter(3 + offset)} 列 {label}")
    table_register.add_argument("--update", action="store_true", help="同名不同内容时覆盖给出的列")
    table_unregister = table_subparsers.add_parser("unregister", help="只删登记行，不动源表")
    table_unregister.add_argument("name", metavar="NAME", help="表全名")

    # 删除表命令
    table_delete = table_subparsers.add_parser("delete", help="删除配置表")
    table_delete.add_argument("name", metavar="NAME", help="表名称")
    table_delete.add_argument("--delete-data", action="store_true", help="同时删除数据文件")

    # 更新表命令
    table_update = table_subparsers.add_parser("update", help="更新表属性")
    table_update.add_argument("name", metavar="NAME", help="表名称")
    table_update.add_argument("--comment", default=None, help="注释")
    table_update.add_argument("--input", default=None, help="输入文件名")
    table_update.add_argument("--mode", default=None, help="模式")
    table_update.add_argument("--value-type", default=None, help="值类型")

    # 检查老表命令
    table_check_legacy = table_subparsers.add_parser("check-legacy", help="列出显式注册表及可选自动导入文件名")

    # 迁移到自动导入格式命令
    table_migrate = table_subparsers.add_parser("migrate-auto", help="禁用：DGame 默认不迁移到自动导入格式")
    table_migrate.add_argument("name", metavar="NAME", nargs="?", default=None, help="表名称（不指定则迁移所有）")

    # 设置偏好命令
    pref_parser = subparsers.add_parser("pref", help="用户偏好设置")
    pref_subparsers = pref_parser.add_subparsers(dest="pref_command")

    pref_set = pref_subparsers.add_parser("set", help="设置偏好")
    pref_set.add_argument("key", metavar="KEY", help="偏好键名")
    pref_set.add_argument("value", metavar="VALUE", help="偏好值")

    pref_get = pref_subparsers.add_parser("get", help="获取偏好")
    pref_get.add_argument("key", metavar="KEY", help="偏好键名")

    pref_list = pref_subparsers.add_parser("list", help="列出所有偏好")

    # 字段操作命令
    field_parser = subparsers.add_parser("field", help="字段操作")
    field_subparsers = field_parser.add_subparsers(dest="field_command")

    # 列出字段
    field_list = field_subparsers.add_parser("list", help="列出表的所有字段")
    field_list.add_argument("table", metavar="TABLE", help="表名称")
    field_list.add_argument("--sheet", default="", help="Sheet名称（多 sheet 文件需要指定）")

    # 添加字段
    field_add = field_subparsers.add_parser("add", help="添加字段")
    field_add.add_argument("table", metavar="TABLE", help="表名称")
    field_add.add_argument("name", metavar="NAME", help="字段名")
    field_add.add_argument("--type", default="", help="字段类型")
    field_add.add_argument("--comment", default="", help="字段注释")
    field_add.add_argument("--group", default=None, help="字段分组；不填时沿用全表一致的分组，不一致就留空，"
                                                         "\"\" 表示明确留空")
    field_add.add_argument("--sheet", default="", help="Sheet名称（多 sheet 文件需要指定）")
    field_add.add_argument("--position", type=int, default=-1, help="插入位置（从0开始，-1表示末尾）")

    # 修改字段
    field_update = field_subparsers.add_parser("update", help="修改字段")
    field_update.add_argument("table", metavar="TABLE", help="表名称")
    field_update.add_argument("name", metavar="NAME", help="原字段名")
    field_update.add_argument("--new-name", default=None, help="新字段名")
    field_update.add_argument("--type", default=None, help="新类型；多行复合类型按 ##type 行使用 | 分隔")
    field_update.add_argument("--comment", default=None, help="新注释")
    field_update.add_argument("--group", default=None, help="新分组")
    field_update.add_argument("--sheet", default="", help="Sheet名称（多 sheet 文件需要指定）")

    # 删除字段
    field_delete = field_subparsers.add_parser("delete", help="删除字段（危险操作）")
    field_delete.add_argument("table", metavar="TABLE", help="表名称")
    field_delete.add_argument("name", metavar="NAME", help="字段名")
    field_delete.add_argument("--sheet", default="", help="Sheet名称（多 sheet 文件需要指定）")
    field_delete.add_argument("--force", action="store_true", help="强制删除，跳过确认")

    # 禁用字段
    field_disable = field_subparsers.add_parser("disable", help="禁用字段（注释列，不导出但保留数据）")
    field_disable.add_argument("table", metavar="TABLE", help="表名称")
    field_disable.add_argument("name", metavar="NAME", help="字段名")
    field_disable.add_argument("--sheet", default="", help="Sheet名称（多 sheet 文件需要指定）")

    # 启用字段
    field_enable = field_subparsers.add_parser("enable", help="启用字段（取消注释列）")
    field_enable.add_argument("table", metavar="TABLE", help="表名称")
    field_enable.add_argument("name", metavar="NAME", help="字段名")
    field_enable.add_argument("--sheet", default="", help="Sheet名称（多 sheet 文件需要指定）")

    # 数据行操作命令
    row_parser = subparsers.add_parser("row", help="数据行操作")
    row_subparsers = row_parser.add_subparsers(dest="row_command")

    # 列出数据行
    row_list = row_subparsers.add_parser("list", help="列出数据行")
    row_list.add_argument("table", metavar="TABLE", help="表名称")
    row_list.add_argument("--sheet", default="", help="Sheet名称")
    row_list.add_argument("--start", type=int, default=0, help="起始行索引（从0开始）")
    row_list.add_argument("--limit", type=int, default=100, help="返回行数限制")

    # 添加数据行
    row_add = row_subparsers.add_parser("add", help="添加数据行")
    row_add.add_argument("table", metavar="TABLE", help="表名称")
    row_add_data = row_add.add_mutually_exclusive_group(required=True)
    row_add_data.add_argument("--data", help="数据JSON格式，如 '{\"id\":1,\"name\":\"test\"}'")
    row_add_data.add_argument("--file", help="从JSON文件读取数据（推荐用于PowerShell）")
    row_add.add_argument("--update", action="store_true", help="同主键不同内容时覆盖给出的字段")
    row_add_place = row_add.add_mutually_exclusive_group()
    row_add_place.add_argument("--sheet", default="", help="Sheet名称")
    target_help = ("写入位置 <相对路径>[@Sheet]，也接受登记表 input 列的 Sheet@<相对路径>；"
                   "多文件或多 Sheet 表缺省写 helper 解析到的位置")
    row_add_place.add_argument("--target", help=target_help)
    row_add.add_argument("--lang", help="数组横向续列只写一列：索引或语言名（见 field list 的 langs）")

    # 更新数据行
    row_update = row_subparsers.add_parser("update", help="更新数据行")
    row_update.add_argument("table", metavar="TABLE", help="表名称")
    row_update.add_argument("index", metavar="INDEX", type=int, nargs="?", help="行索引（从0开始）；与 --key 只给一个")
    row_update.add_argument("--key", help="按主键值定位（遍历表的全部文件和 Sheet）；竖表为字段名，只改值列")
    row_update.add_argument("--lang", help="数组横向续列只写一列：索引或语言名（见 field list 的 langs）")
    row_update_data = row_update.add_mutually_exclusive_group(required=True)
    row_update_data.add_argument("--data", help="更新数据JSON格式")
    row_update_data.add_argument("--file", help="从JSON文件读取数据（推荐用于PowerShell）")
    row_update.add_argument("--sheet", default="", help="Sheet名称")

    # 删除数据行
    row_delete = row_subparsers.add_parser("delete", help="删除数据行")
    row_delete.add_argument("table", metavar="TABLE", help="表名称")
    row_delete.add_argument("index", metavar="INDEX", type=int, nargs="?", help="行索引（从0开始）；与 --key 只给一个")
    row_delete.add_argument("--key", help="按主键值定位（遍历表的全部文件和 Sheet）")
    row_delete.add_argument("--sheet", default="", help="Sheet名称")
    row_delete.add_argument("--force", action="store_true", help="强制删除，跳过确认")

    # 查询单行（按字段值）
    row_get = row_subparsers.add_parser("get", help="按字段值查询数据行")
    row_get.add_argument("table", metavar="TABLE", help="表名称")
    row_get.add_argument("--field", required=True, help="字段名")
    row_get.add_argument("--value", required=True, help="字段值")
    row_get.add_argument("--sheet", default="", help="Sheet名称")

    # 多条件查询
    row_query = row_subparsers.add_parser("query", help="按多条件查询数据行")
    row_query.add_argument("table", metavar="TABLE", help="表名称")
    row_query.add_argument("--conditions", required=True, help="查询条件JSON，如 '{\"type\":\"Weapon\",\"quality\":5}'")
    row_query.add_argument("--sheet", default="", help="Sheet名称")
    row_query.add_argument("--limit", type=int, default=100, help="返回行数限制")

    # 批量操作命令
    batch_parser = subparsers.add_parser("batch", help="批量操作")
    batch_subparsers = batch_parser.add_subparsers(dest="batch_command")

    # 批量添加字段
    batch_fields = batch_subparsers.add_parser("fields", help="批量添加字段")
    batch_fields.add_argument("table", metavar="TABLE", help="表名称")
    batch_fields.add_argument("--data", required=True, help="字段JSON数组，如 '[{\"name\":\"f1\",\"type\":\"int\"}]'")
    batch_fields.add_argument("--sheet", default="", help="Sheet名称")

    # 批量添加数据行
    batch_rows = batch_subparsers.add_parser("rows", help="批量添加数据行")
    batch_rows.add_argument("table", metavar="TABLE", help="表名称")
    batch_rows.add_argument("--data", required=True, help="数据行JSON数组")
    batch_rows_place = batch_rows.add_mutually_exclusive_group()
    batch_rows_place.add_argument("--sheet", default="", help="Sheet名称")
    batch_rows_place.add_argument("--target", help=target_help)

    # 导入导出命令
    export_parser = subparsers.add_parser("export", help="导出表数据为JSON")
    export_parser.add_argument("table", metavar="TABLE", help="表名称")
    export_parser.add_argument("--output", default=None, help="输出文件路径（默认打印到控制台）")
    export_parser.add_argument("--sheet", default="", help="Sheet名称")

    import_parser = subparsers.add_parser("import", help="从JSON导入数据")
    import_parser.add_argument("table", metavar="TABLE", help="表名称")
    import_parser.add_argument("file", metavar="FILE", help="输入JSON文件路径")
    import_parser.add_argument("--sheet", default="", help="Sheet名称")
    import_parser.add_argument(
        "--mode", default="append", choices=["append", "replace"],
        help="导入模式；当前仅实现 append，replace 会明确拒绝"
    )

    # 验证命令
    validate_parser = subparsers.add_parser("validate", help="验证表数据")
    validate_parser.add_argument("table", metavar="TABLE", nargs="?", default=None, help="表名称（不指定则验证所有表）")
    validate_parser.add_argument("--sheet", default="", help="Sheet名称")
    validate_parser.add_argument("--all", action="store_true", help="验证所有表")

    # XLSM 安全写入（必须通过 Excel COM，禁止 openpyxl 重存宏工作簿）
    xlsm_parser = subparsers.add_parser("xlsm", help="带宏 Excel 配置表操作")
    xlsm_subparsers = xlsm_parser.add_subparsers(dest="xlsm_command")
    xlsm_edit = xlsm_subparsers.add_parser("edit", help="在副本中修改 XLSM 单元格")
    xlsm_edit.add_argument("source", metavar="SOURCE", help="源 .xlsm 文件")
    xlsm_edit.add_argument("--output", required=True, help="输出 .xlsm 副本，不能覆盖源文件")
    xlsm_changes = xlsm_edit.add_mutually_exclusive_group(required=True)
    xlsm_changes.add_argument("--changes", help="修改 JSON 数组，或使用 --file")
    xlsm_changes.add_argument("--file", help="从 JSON 文件读取修改数组")

    cleanup_parser = subparsers.add_parser("cleanup", help="清理配置表安全冗余数据")
    cleanup_subparsers = cleanup_parser.add_subparsers(dest="cleanup_command")
    cleanup_blank = cleanup_subparsers.add_parser("blank-rows", help="清理表尾连续空白行")
    cleanup_blank.add_argument("table", metavar="TABLE", help="表名称")
    cleanup_blank.add_argument("--sheet", default="", help="Sheet名称")
    cleanup_blank.add_argument("--apply", action="store_true", help="确认删除；默认只报告不修改")

    # 引用检查命令
    ref_parser = subparsers.add_parser("ref", help="引用完整性检查")
    ref_parser.add_argument("type", metavar="TYPE", help="类型名称（枚举或Bean）")

    # 模板命令
    template_parser = subparsers.add_parser("template", help="配置模板操作")
    template_subparsers = template_parser.add_subparsers(dest="template_command")

    template_list = template_subparsers.add_parser("list", help="列出所有模板")
    template_create = template_subparsers.add_parser("create", help="从模板创建表")
    template_create.add_argument("template", metavar="TEMPLATE", help="模板名称")
    template_create.add_argument("table", metavar="TABLE", help="表名称（不含模块）")
    template_create.add_argument("--module", default="test", help="模块名")
    template_create.add_argument("--input", default=None, help="输入文件名")

    # 迁移命令
    rename_parser = subparsers.add_parser("rename", help="重命名表")
    rename_parser.add_argument("old_name", metavar="OLD_NAME", help="原表名")
    rename_parser.add_argument("new_name", metavar="NEW_NAME", help="新表名")
    rename_parser.add_argument("--migrate-data", action="store_true", help="迁移数据文件")

    copy_parser = subparsers.add_parser("copy", help="复制表")
    copy_parser.add_argument("source", metavar="SOURCE", help="源表名")
    copy_parser.add_argument("target", metavar="TARGET", help="目标表名")
    copy_parser.add_argument("--copy-data", action="store_true", help="复制数据文件")

    # 差异对比命令
    diff_parser = subparsers.add_parser("diff", help="差异对比")
    diff_parser.add_argument("table1", metavar="TABLE1", help="表1名称")
    diff_parser.add_argument("table2", metavar="TABLE2", help="表2名称或JSON文件")
    diff_parser.add_argument("--json", action="store_true", help="table2 是 JSON 文件路径")

    # 自动导入表命令
    auto_parser = subparsers.add_parser("auto", help="自动导入表操作")
    auto_subparsers = auto_parser.add_subparsers(dest="auto_command")

    auto_list = auto_subparsers.add_parser("list", help="列出自动导入的表")
    auto_create = auto_subparsers.add_parser("create", help="创建自动导入表")
    auto_create.add_argument("name", metavar="NAME", help="表名（如 #ItemConfig 或 #ItemConfig-道具表）")
    auto_create.add_argument("--fields", default="", help="字段定义（必填），格式 name:type:comment:group 或 JSON 数组")

    # 常量别名命令
    alias_parser = subparsers.add_parser("alias", help="常量别名操作")
    alias_subparsers = alias_parser.add_subparsers(dest="alias_command")

    alias_list = alias_subparsers.add_parser("list", help="列出所有常量别名")
    alias_add = alias_subparsers.add_parser("add", help="添加常量别名")
    alias_add.add_argument("name", metavar="NAME", help="别名名")
    alias_add.add_argument("value", metavar="VALUE", help="别名值")
    alias_add.add_argument("--comment", default="", help="注释")
    alias_delete = alias_subparsers.add_parser("delete", help="删除常量别名")
    alias_delete.add_argument("name", metavar="NAME", help="别名名")
    alias_resolve = alias_subparsers.add_parser("resolve", help="解析常量别名")
    alias_resolve.add_argument("name", metavar="NAME", help="别名名")

    # 数据标签命令
    tag_parser = subparsers.add_parser("tag", help="数据标签操作")
    tag_subparsers = tag_parser.add_subparsers(dest="tag_command")

    tag_list = tag_subparsers.add_parser("list", help="列出表的数据标签")
    tag_list.add_argument("table", metavar="TABLE", help="表名称")
    tag_list.add_argument("--sheet", default="", help="Sheet名称")

    tag_add = tag_subparsers.add_parser("add", help="给数据行添加标签")
    tag_add.add_argument("table", metavar="TABLE", help="表名称")
    tag_add.add_argument("index", metavar="INDEX", type=int, help="行索引")
    tag_add.add_argument("tag", metavar="TAG", help="标签名")
    tag_add.add_argument("--sheet", default="", help="Sheet名称")

    tag_remove = tag_subparsers.add_parser("remove", help="移除数据行标签")
    tag_remove.add_argument("table", metavar="TABLE", help="表名称")
    tag_remove.add_argument("index", metavar="INDEX", type=int, help="行索引")
    tag_remove.add_argument("--sheet", default="", help="Sheet名称")

    # 字段变体命令
    variant_parser = subparsers.add_parser("variant", help="字段变体操作")
    variant_subparsers = variant_parser.add_subparsers(dest="variant_command")

    variant_list = variant_subparsers.add_parser("list", help="列出字段变体")
    variant_list.add_argument("table", metavar="TABLE", help="表名称")
    variant_list.add_argument("field", metavar="FIELD", help="字段名")
    variant_list.add_argument("--sheet", default="", help="Sheet名称")

    variant_add = variant_subparsers.add_parser("add", help="添加字段变体")
    variant_add.add_argument("table", metavar="TABLE", help="表名称")
    variant_add.add_argument("field", metavar="FIELD", help="字段名")
    variant_add.add_argument("variant", metavar="VARIANT", help="变体名（如 zh, en）")
    variant_add.add_argument("--sheet", default="", help="Sheet名称")

    # 多行结构命令
    multirow_parser = subparsers.add_parser("multirow", help="多行结构列表操作")
    multirow_parser.add_argument("table", metavar="TABLE", help="表名称")
    multirow_parser.add_argument("field", metavar="FIELD", help="字段名")
    multirow_parser.add_argument("--disable", action="store_true", help="禁用多行结构")
    multirow_parser.add_argument("--sheet", default="", help="Sheet名称")

    # 类型信息命令
    type_parser = subparsers.add_parser("type", help="类型系统操作")
    type_subparsers = type_parser.add_subparsers(dest="type_command")

    # type info - 查询单个类型详情
    type_info = type_subparsers.add_parser("info", help="查询类型详情")
    type_info.add_argument("name", metavar="NAME", help="类型名，如 'int', 'list,int', 'test.EQuality'")

    # type list - 列出所有可用类型
    type_list = type_subparsers.add_parser("list", help="列出所有可用类型")
    type_list.add_argument("--category", choices=["basic", "container", "enum", "bean", "all"],
                          default="all", help="类型类别筛选")

    # type validate - 验证类型是否有效
    type_validate = type_subparsers.add_parser("validate", help="验证类型字符串是否有效")
    type_validate.add_argument("name", metavar="NAME", help="类型名字符串")

    # type suggest - 根据字段名建议类型
    type_suggest = type_subparsers.add_parser("suggest", help="根据字段名建议类型")
    type_suggest.add_argument("field_name", metavar="FIELD_NAME", help="字段名，如 'item_id', 'name', 'quality'")
    type_suggest.add_argument("--context", choices=["item", "skill", "monster", "quest", "general"],
                             default="general", help="上下文类型")

    # type search - 搜索类型
    type_search = type_subparsers.add_parser("search", help="搜索类型")
    type_search.add_argument("keyword", metavar="KEYWORD", help="搜索关键词")
    type_search.add_argument("--category", choices=["enum", "bean", "all"],
                            default="all", help="搜索类别")

    # type guide - 显示类型使用指南
    type_guide = type_subparsers.add_parser("guide", help="显示类型使用指南")
    type_guide.add_argument("--topic", choices=["basic", "container", "nullable", "enum", "bean", "all"],
                           default="all", help="指南主题")

    # 缓存命令
    cache_parser = subparsers.add_parser("cache", help="缓存操作")
    cache_subparsers = cache_parser.add_subparsers(dest="cache_command")
    cache_build = cache_subparsers.add_parser("build", help="构建缓存")
    cache_clear = cache_subparsers.add_parser("clear", help="清除缓存")

    args = parser.parse_args()

    if not args.command or getattr(args, f"{args.command}_command", "") is None:
        parser.error(f"没有给出子命令，见 {args.command or ''} --help")

    helper = LubanConfigHelper(args.data_dir)

    # 枚举操作
    if args.command == "enum":
        if args.enum_command == "list":
            return _print_json(helper.list_enums())
        elif args.enum_command == "get":
            return _print_found(helper.get_enum(args.name), f"未找到枚举: {args.name}")
        elif args.enum_command == "add":
            # 解析枚举值
            items = []
            for item_str in args.values.split(","):
                parts = item_str.split("=")
                name = parts[0]
                value_alias = parts[1].split(":") if len(parts) > 1 else ["", ""]
                value = int(value_alias[0]) if value_alias[0] else None
                alias = value_alias[1] if len(value_alias) > 1 else ""
                if value is None:
                    value = len(items) + 1
                items.append({"name": name, "value": int(value), "alias": alias})
            return helper.add_enum(args.name, items, args.sheet, args.flags, True, args.comment)
        elif args.enum_command == "delete":
            return helper.delete_enum_safe(args.name, args.force)
        elif args.enum_command == "update":
            return helper.update_enum(
                enum_name=args.name,
                comment=args.comment,
                flags=args.flags
            )
        elif args.enum_command == "add-item":
            return helper.add_enum_item(args.name, args.item, args.value, args.alias, args.comment)

    # Bean 操作
    elif args.command == "bean":
        if args.bean_command == "list":
            return _print_json(helper.list_beans())
        elif args.bean_command == "get":
            return _print_found(helper.get_bean(args.name), f"未找到 Bean: {args.name}")
        elif args.bean_command == "add":
            # 解析字段: 支持 --fields (CSV或JSON) 或 --file (JSON文件)
            fields_str = args.fields
            if args.file:
                with open(args.file, "r", encoding="utf-8") as f:
                    fields_str = f.read().strip()
            fields = _parse_fields_arg(fields_str, allow_empty=True)
            return helper.add_bean(args.name, fields, args.parent, args.comment,
                                   value_type=args.value_type, sep=args.sep, group=args.group)
        elif args.bean_command == "delete":
            return helper.delete_bean_safe(args.name, args.force)
        elif args.bean_command == "update":
            return helper.update_bean(
                bean_name=args.name,
                sep=args.sep,
                comment=args.comment,
                alias=args.alias,
                parent=args.parent,
                value_type=args.value_type,
                group=args.group
            )
        elif args.bean_command == "field":
            if args.bean_field_command == "add":
                return helper.add_bean_field(args.bean, args.name, args.type, args.comment, args.group, args.alias)
            elif args.bean_field_command == "update":
                return helper.update_bean_field(args.bean, args.name, args.new_name, args.type, args.comment, args.group)
            elif args.bean_field_command == "delete":
                return helper.delete_bean_field(args.bean, args.name, args.force)

    # 表操作
    elif args.command == "table":
        if args.table_command == "list":
            return _print_json(helper.list_tables())
        elif args.table_command == "get":
            return _print_json(helper.get_table_data(args.name))
        elif args.table_command == "add":
            # 解析字段: 支持 JSON 数组或 CSV 简写
            fields = [{key: item.get(key) or "" for key in ("name", "type", "comment", "group")}
                      for item in _parse_fields_arg(args.fields)]

            # 解析分组
            groups = args.groups.split(",") if args.groups else None

            # 判断是否使用自动导入格式
            auto_import = args.auto_import if hasattr(args, 'auto_import') else None
            vertical = args.vertical if hasattr(args, 'vertical') else False

            return helper.add_table(
                full_name=args.name,
                fields=fields,
                value_type=args.value_type,
                input_file=args.input,
                sheet_name=args.sheet,
                mode=args.mode,
                comment=args.comment,
                index=args.index,
                groups=groups,
                auto_import=auto_import,
                vertical=vertical,
                read_schema_from_file=args.read_schema_from_file,
                output=args.output
            )
        elif args.table_command == "register":
            columns = {name: getattr(args, name) for name in helper.REGISTRY_COLUMNS
                       if getattr(args, name) is not None}
            if columns.get("read_schema_from_file"):
                columns["read_schema_from_file"] = columns["read_schema_from_file"] == "true"
            return helper.register_table(args.name, columns, args.update)
        elif args.table_command == "unregister":
            return helper.unregister_table(args.name)
        elif args.table_command == "delete":
            return helper.delete_table(args.name, args.delete_data)
        elif args.table_command == "update":
            return helper.update_table(
                table_name=args.name,
                comment=args.comment,
                input_file=args.input,
                mode=args.mode,
                value_type=args.value_type
            )
        elif args.table_command == "check-legacy":
            helper.suggest_auto_import_migration()
            return True
        elif args.table_command == "migrate-auto":
            return helper.migrate_to_auto_import(args.name if hasattr(args, 'name') else None)

    # 偏好设置操作
    elif args.command == "pref":
        if args.pref_command == "set":
            # 解析值类型
            value = args.value
            if value.lower() == "true":
                value = True
            elif value.lower() == "false":
                value = False
            helper.set_preference(args.key, value)
            return True
        elif args.pref_command == "get":
            if args.key not in helper.USER_PREFERENCES:
                print(f"未找到偏好: {args.key}")
                return False
            print(f"{args.key} = {helper.get_preference(args.key)}")
            return True
        elif args.pref_command == "list":
            return _print_json(helper.USER_PREFERENCES)

    # 字段操作
    elif args.command == "field":
        sheet_name = args.sheet if args.sheet else None

        if args.field_command == "list":
            return _print_json(helper.list_fields(args.table, sheet_name))

        elif args.field_command == "add":
            return helper.add_field(
                table_name=args.table,
                field_name=args.name,
                field_type=args.type,
                field_comment=args.comment,
                field_group=args.group,
                sheet_name=sheet_name,
                position=args.position
            )

        elif args.field_command == "update":
            return helper.update_field(
                table_name=args.table,
                field_name=args.name,
                new_name=args.new_name,
                new_type=args.type,
                new_comment=args.comment,
                new_group=args.group,
                sheet_name=sheet_name
            )

        elif args.field_command == "delete":
            return helper.delete_field(
                table_name=args.table,
                field_name=args.name,
                sheet_name=sheet_name,
                force=args.force
            )

        elif args.field_command == "disable":
            return helper.disable_field(
                table_name=args.table,
                field_name=args.name,
                sheet_name=sheet_name
            )

        elif args.field_command == "enable":
            return helper.enable_field(
                table_name=args.table,
                field_name=args.name,
                sheet_name=sheet_name
            )

    # 数据行操作
    elif args.command == "row":
        sheet_name = args.sheet if args.sheet else None

        if args.row_command == "list":
            rows = helper.list_rows(
                table_name=args.table,
                sheet_name=sheet_name,
                start=args.start,
                limit=args.limit
            )
            return rows is not None and _print_json(rows)

        elif args.row_command == "add":
            return helper.add_row(
                table_name=args.table,
                data=_load_json("--data", args.data, args.file),
                sheet_name=sheet_name,
                update=args.update,
                target=args.target,
                lang=args.lang
            )

        elif args.row_command == "update":
            return helper.update_row(
                table_name=args.table,
                row_index=args.index,
                data=_load_json("--data", args.data, args.file),
                sheet_name=sheet_name,
                key=args.key,
                lang=args.lang
            )

        elif args.row_command == "delete":
            return helper.delete_row(
                table_name=args.table,
                row_index=args.index,
                sheet_name=sheet_name,
                force=args.force,
                key=args.key
            )
        elif args.row_command == "get":
            row = helper.get_row(
                table_name=args.table,
                field=args.field,
                value=args.value,
                sheet_name=sheet_name
            )
            return row is not None and _print_json(row)
        elif args.row_command == "query":
            rows = helper.query_rows(
                table_name=args.table,
                conditions=_load_json("--conditions", args.conditions),
                sheet_name=sheet_name,
                limit=args.limit
            )
            return rows is not None and _print_json(rows)

    # 批量操作
    elif args.command == "batch":
        sheet_name = args.sheet if args.sheet else None

        if args.batch_command == "fields":
            return helper.batch_add_fields(
                table_name=args.table,
                fields=_parse_fields_json(args.data),
                sheet_name=sheet_name
            )

        elif args.batch_command == "rows":
            return helper.batch_add_rows(
                table_name=args.table,
                rows=_load_json("--data", args.data),
                sheet_name=sheet_name,
                target=args.target
            )

    # 导入导出操作
    elif args.command == "export":
        sheet_name = args.sheet if args.sheet else None
        return helper.export_json(
            table_name=args.table,
            output_file=args.output,
            sheet_name=sheet_name
        )

    elif args.command == "import":
        sheet_name = args.sheet if args.sheet else None
        return helper.import_json(
            table_name=args.table,
            input_file=args.file,
            sheet_name=sheet_name,
            mode=args.mode
        )

    # 验证操作
    elif args.command == "validate":
        if args.all or not args.table:
            # 验证所有表
            results = helper.validate_all()
            return _print_json(results) and not results["invalid"]
        else:
            # 验证单个表
            sheet_name = args.sheet if args.sheet else None
            result = helper.validate_table(args.table, sheet_name)
            return _print_json(result) and result["valid"]

    # XLSM 安全写入操作
    elif args.command == "xlsm":
        if args.xlsm_command == "edit":
            return edit_xlsm_with_excel(args.source, args.output, _load_json("--changes", args.changes, args.file))

    elif args.command == "cleanup":
        if args.cleanup_command == "blank-rows":
            return helper.cleanup_trailing_blank_rows(
                args.table, args.sheet if args.sheet else None, args.apply)

    # 引用检查操作
    elif args.command == "ref":
        result = helper.check_references(args.type)
        return _print_json(result) and result["found"]

    # 模板操作
    elif args.command == "template":
        if args.template_command == "list":
            return _print_json(helper.list_templates())
        elif args.template_command == "create":
            return helper.create_from_template(
                template_name=args.template,
                table_name=args.table,
                input_file=args.input,
                module=args.module
            )

    # 迁移操作
    elif args.command == "rename":
        return helper.rename_table(
            old_name=args.old_name,
            new_name=args.new_name,
            migrate_data=args.migrate_data
        )

    elif args.command == "copy":
        return helper.copy_table(
            source_name=args.source,
            target_name=args.target,
            copy_data=args.copy_data
        )

    # 差异对比操作：有差异也算成功，表或 JSON 文件读不到才算失败
    elif args.command == "diff":
        if args.json:
            result = helper.diff_with_json(args.table1, args.table2)
        else:
            result = helper.diff_tables(args.table1, args.table2)
        return _print_json(result) and "error" not in result

    # 自动导入表操作
    elif args.command == "auto":
        if args.auto_command == "list":
            return _print_json(helper.list_auto_import_tables())
        elif args.auto_command == "create":
            return helper.create_auto_import_table(args.name, _parse_fields_arg(args.fields))

    # 常量别名操作
    elif args.command == "alias":
        if args.alias_command == "list":
            return _print_json(helper.list_constalias())
        elif args.alias_command == "add":
            return helper.add_constalias(args.name, args.value, args.comment)
        elif args.alias_command == "delete":
            return helper.delete_constalias(args.name)
        elif args.alias_command == "resolve":
            value = helper.resolve_constalias(args.name)
            print(f"未找到常量别名: {args.name}" if value is None else f"{args.name} = {value}")
            return value is not None

    # 数据标签操作
    elif args.command == "tag":
        sheet_name = args.sheet if hasattr(args, 'sheet') and args.sheet else None

        if args.tag_command == "list":
            return _print_json(helper.list_data_tags(args.table, sheet_name))
        elif args.tag_command == "add":
            return helper.tag_row(args.table, args.index, args.tag, sheet_name)
        elif args.tag_command == "remove":
            return helper.untag_row(args.table, args.index, sheet_name)

    # 字段变体操作
    elif args.command == "variant":
        sheet_name = args.sheet if hasattr(args, 'sheet') and args.sheet else None

        if args.variant_command == "list":
            return _print_found(helper.list_field_variants(args.table, args.field, sheet_name),
                                f"未找到字段 '{args.field}'")
        elif args.variant_command == "add":
            return helper.add_field_variant(args.table, args.field, args.variant, sheet_name)

    # 多行结构操作
    elif args.command == "multirow":
        sheet_name = args.sheet if args.sheet else None
        enable = not args.disable
        return helper.set_multi_row_field(args.table, args.field, enable, sheet_name)

    # 类型信息操作
    elif args.command == "type":
        if args.type_command == "info":
            result = helper.validate_type(args.name)
            return _print_found(result["is_valid"] and result["info"], f"未找到类型: {args.name}")
        elif args.type_command == "list":
            return _print_json(helper.list_all_types(args.category))
        elif args.type_command == "validate":
            result = helper.validate_type(args.name)
            return _print_json(result) and result["is_valid"]
        elif args.type_command == "suggest":
            return _print_json(helper.suggest_type_for_field(args.field_name, args.context))
        elif args.type_command == "search":
            result = helper.search_types(args.keyword, args.category)
            return _print_found(result["count"] and result, f"未找到匹配的类型: {args.keyword}")
        elif args.type_command == "guide":
            return _print_json(helper.get_type_guide(args.topic))

    # 缓存操作
    elif args.command == "cache":
        if args.cache_command == "build":
            return helper.build_cache()
        elif args.cache_command == "clear":
            return helper.clear_cache()

    raise AssertionError(f"子命令没有返回成败: {args}")


if __name__ == "__main__":
    raise SystemExit(main())
