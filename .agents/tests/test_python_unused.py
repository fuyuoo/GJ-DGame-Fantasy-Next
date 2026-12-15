"""python-unused (UnusedPythonNames): unused imports and never-referenced module-level names in a temporary `.agents/`."""

from workflow_testing import TempProjectTestCase, write_files
from workflow_lib import python_unused
from workflow_lib.core import Context, WorkflowError

FILES = {
    "scripts/tool.py": (
        "import os\n"
        "import sys, json as j\n"
        "from pathlib import Path\n"
        "LIMIT = 3\n"
        "SHARED = 1\n"
        "IMPORTED = 2\n"
        "__all__ = ['PUBLIC']\n"
        "PUBLIC = 4\n"
        "__version__ = '1'\n"
        "KEPT = 5  # unused-ok: read by an external tool\n"
        "BLANK = 6  # unused-ok:\n"
        "\n"
        "def recurse(n):\n"
        "    return recurse(n - 1) if n else 0\n"
        "\n"
        "def handle(args):\n"
        "    return args\n"
        "\n"
        "def run_x():\n"
        "    return 1\n"
        "\n"
        "def start():\n"
        "    return 2\n"
        "\n"
        "def main():\n"
        "    parser.set_defaults(func=handle)\n"
        "    return {'x': run_x}[sys.argv[1]]()\n"
        "\n"
        "if __name__ == '__main__':\n"
        "    start()\n"),
    "scripts/other.py": (
        "import tool\n"
        "from tool import IMPORTED\n"
        "LIMITS = [tool.SHARED, IMPORTED]\n"),
    "tests/base.py": (
        "import unittest\n"
        "class ProjectTestCase(unittest.TestCase):\n"
        "    pass\n"),
    "tests/test_a.py": (
        "from base import ProjectTestCase\n"
        "def setUpModule():\n"
        "    pass\n"
        "class ATests(ProjectTestCase):\n"
        "    pass\n"
        "class Helper:\n"
        "    pass\n"),
    "runs/x/probe.py": "import os\nUNUSED = 1\n",
    "scripts/__pycache__/cached.py": "import os\n",
}


class UnusedPythonNamesTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.context = Context(self.project())
        self.root = self.context.scripts.parent

    def test_unused_imports_and_constants_are_reported_line_by_line(self):
        write_files(self.root, FILES)
        self.assertEqual(python_unused.find(self.root), [
            ".agents/scripts/other.py:3 LIMITS 常量",
            ".agents/scripts/tool.py:1 os 导入",
            ".agents/scripts/tool.py:2 j 导入",
            ".agents/scripts/tool.py:3 Path 导入",
            ".agents/scripts/tool.py:4 LIMIT 常量",
            ".agents/scripts/tool.py:11 BLANK 常量（unused-ok 缺原因）",
            ".agents/scripts/tool.py:13 recurse 函数",
            ".agents/tests/test_a.py:6 Helper 类",
        ])

    def test_scan_fails_with_the_hits_and_passes_when_clean(self):
        write_files(self.root, {"scripts/a.py": "import os\nprint(os.sep)\n"})
        self.assertEqual(python_unused.scan(self.context)["files"], 1)
        write_files(self.root, {"scripts/a.py": "import os\nLIMIT = 1\n"})
        with self.assertRaises(WorkflowError) as raised:
            python_unused.scan(self.context)
        self.assertIn(".agents/scripts/a.py:1 os 导入\n.agents/scripts/a.py:2 LIMIT 常量", str(raised.exception))
        self.assertIn("# unused-ok: <原因>", str(raised.exception))
