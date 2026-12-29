"""workflow.py csc: compile assemblies with Unity's own compiler and the arguments of their last Editor compile, without Unity.

The response file comes from Library/Bee; only the source list is brought up to date (the assembly definition's folders)
and the output goes to the report directory. References are what Unity compiled last, so a changed dependency is only
seen when it is named first in the same command: this is a quick check, not a replacement for the Unity compile.
"""

from __future__ import annotations

import os
from pathlib import Path
import re

from .core import WorkflowError, blocked, output_tail, read_json
from .editor_open import editor_candidates

EDITOR_DEFINE = "-define:UNITY_EDITOR"  # Player 构建也在 Library/Bee 留响应文件，只有 Editor 编译的带这个宏
SOURCE = re.compile(r'"([^"]+\.cs)"$')
OUTPUT = re.compile(r"[-/](?:out|refout):")
ERROR = re.compile(r"(?:^|: )error [A-Z]+\d+: ")
WARNING = re.compile(r"(?:^|: )warning [A-Z]+\d+: ")
ERRORS_SHOWN = 30
TIMEOUT = 160


def compile_assemblies(run, names):
    """Compile in the given order, stopping at the first failure; later assemblies reference the earlier ones' output."""
    summaries = []
    for index, name in enumerate(names):
        passed = run.step(f"csc {name}", lambda: compile_assembly(run, name, names[:index], summaries))["status"] == "passed"
        if not passed:
            break
    if summaries:
        run.data["summary"] = "\n".join([*summaries, "引用的是上次编译的产物，不代替 Unity 编译"])


def compile_assembly(run, name, built, summaries):
    project = run.context.project
    arguments, listed = response_file(project, name)
    for other in built:
        reference = re.compile(rf'-r:".*/{re.escape(other)}(?:\.ref)?\.dll"$')
        arguments = [f'-r:"{(run.path / f"{other}.dll").as_posix()}"' if reference.match(line) else line for line in arguments]
    dotnet, csc = unity_compiler(project)
    owners = folder_owners(project)
    sources = current_sources(project, name, listed, owners)
    added, removed = len(set(sources) - set(listed)), len(set(listed) - set(sources))
    # 输出保留原程序集名：InternalsVisibleTo 按名字匹配，改名会报一片 CS0122。
    response = run.path / f"{name}.rsp"
    response.write_text("\n".join([*arguments, f'-out:"{(run.path / f"{name}.dll").as_posix()}"',
                                   *(f'"{path}"' for path in sources), ""]), encoding="utf-8")
    completed = run.execute([dotnet, "exec", csc, "/nostdlib", "/noconfig", f"@{response}"], cwd=project, timeout=TIMEOUT)
    lines = dict.fromkeys(line.strip() for line in f"{completed.stdout}\n{completed.stderr}".splitlines())
    errors = [line for line in lines if ERROR.search(line)]
    warnings = sum(1 for line in lines if WARNING.search(line))
    summaries.append(f"{name}：错误 {len(errors)}，警告 {warnings}，源文件 {len(sources)}（比上次编译新增 {added}、"
                     f"去掉 {removed}{'' if name in owners.values() else '；没有 asmdef，新增的文件不会补上'}）")
    if completed.returncode:
        shown = errors[:ERRORS_SHOWN] or [f"csc 退出码 {completed.returncode}：\n{output_tail(completed)}"]
        if missing := new_references(project, name, arguments, owners):
            shown.append(f"asmdef 引用了 {'、'.join(missing)}，上次 Unity 编译时还没有：上面的错误可能是误报，先用 Unity 编译一次")
        raise WorkflowError("\n".join(shown))
    return {"assembly": name, "sources": len(sources), "added": added, "removed": removed, "warnings": warnings}


def response_file(project, name):
    """(arguments without outputs and sources, source paths) of the newest Editor compile of this assembly."""
    found = []
    for path in (project / "Library" / "Bee" / "artifacts").glob(f"*/{name}.rsp"):
        lines = path.read_text(encoding="utf-8-sig").splitlines()
        if EDITOR_DEFINE in lines:
            found.append((path.stat().st_mtime, lines))
    if not found:
        blocked(f"Library/Bee 里没有 {name} 的 Editor 编译参数：核对程序集名（asmdef 里的 name），没用 Unity 编译过就先编译一次")
    lines = max(found)[1]
    sources = [match[1].replace("\\", "/") for line in lines if (match := SOURCE.match(line))]
    return [line for line in lines if not SOURCE.match(line) and not OUTPUT.match(line)], sources


def new_references(project, name, arguments, owners):
    """Assemblies the definition references by name that the last Editor compile did not get."""
    compiled = {match[1] for line in arguments if (match := re.search(r'^-r:"(?:.*/)?([^/"]+?)(?:\.ref)?\.dll"$', line))}
    data = next((data for folder, owner in owners.items() if owner == name
                 for path in (project / folder).glob("*.asmdef") if (data := read_json(path))["name"] == name), {})
    return [item for item in data.get("references", []) if not item.startswith("GUID:") and item not in compiled]


def unity_compiler(project):
    for editor in editor_candidates(project):
        data = editor.parent / "Data"
        dotnet, csc = data / "NetCoreRuntime" / "dotnet.exe", data / "DotNetSdkRoslyn" / "csc.dll"
        if dotnet.is_file() and csc.is_file():
            return dotnet, csc
    blocked("没有安装本工程版本的 Unity，找不到它自带的 csc")


def folder_owners(project):
    """{folder relative to the project: assembly its scripts belong to}, None without a definition or for an .asmref by
    GUID. Unity ignores folders starting with `.` or ending with `~`."""
    owners = {}
    for top in ("Assets", "Packages"):
        for folder, folders, files in os.walk(project / top):
            folders[:] = [item for item in folders if not item.startswith(".") and not item.endswith("~")]
            marker = next((item for item in files if item.endswith((".asmdef", ".asmref"))), None)
            path = Path(folder).relative_to(project)
            if marker is None:
                owners[path.as_posix()] = owners.get(path.parent.as_posix())
                continue
            data = read_json(Path(folder, marker))
            owner = data["name"] if marker.endswith(".asmdef") else data["reference"]
            owners[path.as_posix()] = None if owner.startswith("GUID:") else owner
    return owners


def current_sources(project, name, listed, owners):
    """Every .cs file in the assembly's folders, plus listed ones no definition claims (e.g. in the package cache)."""
    owned = [f"{folder}/{path.name}" for folder, owner in owners.items() if owner == name
             for path in (project / folder).glob("*.cs") if not path.name.startswith(".")]
    kept = [path for path in listed if owners.get(path.rpartition("/")[0]) is None and (project / path).is_file()]
    return sorted({*owned, *kept})
