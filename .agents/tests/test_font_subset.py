"""Tools/FontSubset/subset.py：从 C# 源码里取玩家会看到的文字，跳过编辑器代码和上游副本。"""

import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest import mock

from workflow_testing import write_files

TOOL = Path(__file__).resolve().parents[2] / "Tools" / "FontSubset" / "subset.py"
spec = importlib.util.spec_from_file_location("font_subset", TOOL)
font_subset = importlib.util.module_from_spec(spec)
spec.loader.exec_module(font_subset)


class FontSubsetTests(unittest.TestCase):
    def test_format_part_of_an_interpolation_is_text_and_other_colons_are_code(self):
        for source, expected in (
            ('$"{day:M月d日}完"', "M月d日完"),
            ('$"{(late ? "晚" : "早")}安"', "晚早安"),
            ('$"{map[late ? a : b]:甲}{Name(x: "乙")}"', "甲乙"),
            ('$@"{day:yyyy年}""丙"', 'yyyy年""丙'),
            ('var x = late ? "丁" : "戊"; // 己', "丁戊"),
        ):
            with self.subTest(source=source):
                self.assertEqual(sorted("".join(font_subset.code_strings(source))), sorted(expected))

    def test_editor_code_and_the_upstream_copy_are_not_scanned(self):
        with tempfile.TemporaryDirectory() as folder:
            repo = Path(folder)
            write_files(repo, {"Hot/Game/A.cs": '"甲"', "Hot/Game/Editor/B.cs": '"乙"', "Hot/Fantasy-Next.Unity/C.cs": '"丙"'})
            with mock.patch.object(font_subset, "REPO", repo), \
                    mock.patch.object(font_subset, "SOURCES", (("Hot", "*.cs", font_subset.code_strings),)):
                self.assertEqual(font_subset.used_chars(), {"甲": ["Hot/Game/A.cs"]})


if __name__ == "__main__":
    unittest.main()
