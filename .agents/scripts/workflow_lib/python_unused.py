"""`python-unused`: unused imports and never-referenced module-level names in `.agents/**/*.py`.

An import is unused when its file never names it. A module-level constant, function or class is unused when no
file under `.agents/` names it outside its own definition, matching whole identifiers (names, attributes,
imported names), never substrings. Not reported: `main`, names listed in `__all__`, names starting with `__`,
`TestCase` subclasses (also through other test bases), `setUpModule` / `tearDownModule`, and definition lines
ending in `# unused-ok: <reason>`; an empty reason is still reported. Entry points called under
`if __name__ == "__main__"` and functions passed to a CLI registration or listed in a dispatch table are
references already.
"""

from __future__ import annotations

from collections import Counter
import ast
import io
import re
import time
import tokenize

from .core import WorkflowError

SKIPPED_PARTS = {"runs", "__pycache__"}
EXEMPT = {"main", "setUpModule", "tearDownModule"}
WAIVER = re.compile(r"#\s*unused-ok:(.*)$")
KINDS = {ast.FunctionDef: "函数", ast.AsyncFunctionDef: "函数", ast.ClassDef: "类"}


def sources(root):
    return sorted(path for path in root.rglob("*.py")
                  if not SKIPPED_PARTS.intersection(path.relative_to(root).parts))


def references(node):
    """Identifiers `node` names: loaded or deleted names, attributes and imported names."""
    found = Counter()
    for item in ast.walk(node):
        if isinstance(item, ast.Name) and not isinstance(item.ctx, ast.Store):
            found[item.id] += 1
        elif isinstance(item, ast.Attribute):
            found[item.attr] += 1
        elif isinstance(item, ast.ImportFrom):
            found.update(alias.name for alias in item.names)
    return found


def waivers(text):
    """Line number -> reason of each `# unused-ok:` comment (empty when the reason is missing)."""
    if "unused-ok" not in text:
        return {}
    found = {}
    for token in tokenize.generate_tokens(io.StringIO(text).readline):
        match = WAIVER.match(token.string) if token.type == tokenize.COMMENT else None
        if match:
            found[token.start[0]] = match[1].strip()
    return found


def exported(tree):
    names = set()
    for node in tree.body:
        if isinstance(node, ast.Assign) and any(isinstance(t, ast.Name) and t.id == "__all__" for t in node.targets):
            names.update(item.value for item in ast.walk(node.value)
                         if isinstance(item, ast.Constant) and isinstance(item.value, str))
    return names


def module_statements(body):
    """Module-level statements, including those nested in top-level if / try / with blocks."""
    for node in body:
        yield node
        if isinstance(node, (ast.If, ast.Try, ast.With)):
            for block in ("body", "orelse", "finalbody"):
                yield from module_statements(getattr(node, block, []))
            for handler in getattr(node, "handlers", []):
                yield from module_statements(handler.body)


def definitions(tree):
    """(name, line, kind, node) of module-level constants, functions and classes."""
    for node in module_statements(tree.body):
        if type(node) in KINDS:
            yield node.name, node.lineno, KINDS[type(node)], node
        elif isinstance(node, (ast.Assign, ast.AnnAssign)):
            for target in (node.targets if isinstance(node, ast.Assign) else [node.target]):
                for item in ast.walk(target):
                    if isinstance(item, ast.Name):
                        yield item.id, node.lineno, "常量", node


def imports(tree):
    """(bound name, line) of every import outside `from __future__` and `*`."""
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                yield alias.asname or alias.name.split(".")[0], node.lineno
        elif isinstance(node, ast.ImportFrom) and node.module != "__future__":
            for alias in node.names:
                if alias.name != "*":
                    yield alias.asname or alias.name, node.lineno


def test_cases(trees):
    """Classes deriving from `TestCase`, directly or through another such class in any scanned file."""
    bases = {node.name: {base.attr if isinstance(base, ast.Attribute) else getattr(base, "id", None)
                         for base in node.bases}
             for tree in trees for node in tree.body if isinstance(node, ast.ClassDef)}
    found, size = {"TestCase"}, 0
    while size != len(found):
        size = len(found)
        found.update(name for name, parents in bases.items() if parents & found)
    return found


def find(root, files=None):
    """'<path relative to root's parent>:<line> <name> <kind>' for each hit, sorted by file and line."""
    files = sources(root) if files is None else files
    texts = {path: path.read_text(encoding="utf-8-sig") for path in files}
    trees = {path: ast.parse(text, filename=str(path)) for path, text in texts.items()}
    everywhere = Counter()
    for tree in trees.values():
        everywhere.update(references(tree))
    tests = test_cases(trees.values())
    hits = []
    for path, tree in trees.items():
        waived, public = waivers(texts[path]), exported(tree)
        shown = path.relative_to(root.parent).as_posix()

        def report(name, line, kind):
            reason = waived.get(line)
            if not reason:
                note = "（unused-ok 缺原因）" if reason == "" else ""
                hits.append((shown, line, f"{shown}:{line} {name} {kind}{note}"))

        loaded = {item.id for item in ast.walk(tree) if isinstance(item, ast.Name) and not isinstance(item.ctx, ast.Store)}
        for name, line in imports(tree):
            if name not in loaded and name not in public:
                report(name, line, "导入")
        for name, line, kind, node in definitions(tree):
            if name in EXEMPT or name in public or name.startswith("__") or (kind == "类" and name in tests):
                continue
            own = references(node) if kind != "常量" else Counter()
            if everywhere[name] - own[name] <= 0:
                report(name, line, kind)
    return [text for *_, text in sorted(hits)]


def scan(context):
    started = time.perf_counter()
    root = context.scripts.parent
    files = sources(root)
    hits = find(root, files)
    if hits:
        raise WorkflowError("Unused Python names under .agents/ (删掉，或在定义行末加 `# unused-ok: <原因>`):\n"
                            + "\n".join(hits))
    return {"files": len(files), "seconds": round(time.perf_counter() - started, 3)}
