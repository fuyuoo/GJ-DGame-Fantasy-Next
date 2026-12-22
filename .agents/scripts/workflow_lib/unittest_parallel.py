"""Run `.agents/tests` with one `python -m unittest` process per test class, WORKERS at a time.

    python -X utf8 .agents/scripts/workflow_lib/unittest_parallel.py [tests directory]

Every test works in its own temporary directory and the online script picks free ports, so classes share nothing;
`setUpClass` / `setUpModule` fixtures stay inside one process. Prints each class's verbose output and exits 1 when
a class fails or the number of tests run differs from the number of `test_*` methods in the files.
"""

from __future__ import annotations

import ast
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import re
import subprocess
import sys
import time

WORKERS = 4  # 联机脚本用例按秒级期限断言，不占满 CPU
TESTS = Path(__file__).resolve().parents[2] / "tests"


def test_classes(directory):
    """(`module.Class`, number of its test methods) in file order."""
    found = []
    for path in sorted(directory.glob("test_*.py")):
        for node in ast.parse(path.read_text(encoding="utf-8-sig")).body:
            count = sum(isinstance(item, ast.FunctionDef) and item.name.startswith("test")
                        for item in node.body) if isinstance(node, ast.ClassDef) else 0
            if count:
                found.append((f"{path.stem}.{node.name}", count))
    return found


def run_class(directory, name):
    return subprocess.run([sys.executable, "-X", "utf8", "-m", "unittest", "-v", name], cwd=directory,
                          stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          text=True, encoding="utf-8", errors="replace")


def main(directory=TESTS):
    directory = Path(directory).resolve()
    classes = test_classes(directory)
    started, ran, failed = time.monotonic(), 0, []
    with ThreadPoolExecutor(WORKERS) as pool:
        for (name, _), result in zip(classes, pool.map(lambda item: run_class(directory, item[0]), classes)):
            print(f"== {name}\n{result.stdout}", flush=True)
            ran += sum(map(int, re.findall(r"^Ran (\d+) tests? in", result.stdout, re.M)))
            if result.returncode:
                failed.append(name)
    expected = sum(count for _, count in classes)
    print(f"== 共 {len(classes)} 个测试类、{ran}/{expected} 个用例，{time.monotonic() - started:.1f} 秒")
    if failed:
        print("未通过：" + "、".join(failed))
    return 1 if failed or ran != expected else 0


if __name__ == "__main__":
    sys.exit(main(*sys.argv[1:2]))
