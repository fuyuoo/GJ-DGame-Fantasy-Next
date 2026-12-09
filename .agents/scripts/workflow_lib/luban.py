"""Isolated DGame Luban generation checks."""

from dataclasses import dataclass
import os
import shutil
import re

from .core import WorkflowError, blocked, file_hash, require_success


@dataclass(frozen=True)
class Side:
    """一端的导出清单：Luban 输出目录，以及从 GameConfig 模板复制的桥接文件（生产路径, 模板路径）。"""
    name: str
    label: str
    code: str
    binary: str
    json: str
    bridges: tuple

    @property
    def writes(self):
        return (self.code, *(path for path, _ in self.bridges), self.binary, self.json)


CLIENT = Side(
    "client", "客户端",
    code="GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig",
    binary="GameUnity/Assets/BundleAssets/Configs/Binary",
    json="GameUnity/Configs/Json",
    bridges=tuple((f"GameUnity/Assets/Scripts/HotFix/GameProto/{name}", f"CustomTemplate/Client/Bin/{name}")
                  for name in ("ConfigSystem.cs", "ExternalTypeUtil.cs")),
)
SERVER = Side(
    "server", "服务端",
    code="GameServer/Server/Entity/Generate/Config",
    binary="GameServer/Configs/Binary",
    json="GameServer/Configs/Json",
    bridges=(("GameServer/Server/Entity/Generate/ConfigSystem.cs", "CustomTemplate/Server/Bin/ConfigSystem.cs"),),
)
SIDES = {side.name: side for side in (CLIENT, SERVER)}
TARGETS = ("all", *SIDES)


def sides(target):
    """导出目标对应的端，按导出顺序：全部时先客户端后服务端。"""
    if target == "all":
        return tuple(SIDES.values())
    if target not in SIDES:
        raise WorkflowError(f"Unsupported DGame Luban export target: {target}")
    return (SIDES[target],)


def writes(target):
    return [path for side in sides(target) for path in side.writes]


def approval_scope(target):
    """Approval binds the export inputs and the production outputs the export rewrites."""
    return ("GameConfig", *writes(target))


def script(context, side, mode):
    """Production export script of one side; blocked when the script, tool or templates are missing."""
    if mode not in ("standard", "lazyload"):
        raise WorkflowError(f"Unsupported DGame Luban export mode: {mode}")
    config = context.repo / "GameConfig"
    suffix = "_lazyload" if mode == "lazyload" else ""
    extension = ".bat" if os.name == "nt" else ".sh"
    path = config / "GenerateTool_Binary" / f"gen_bin_{side.name}{suffix}{extension}"
    dll = config / "Tools" / "LubanTools" / "Luban" / "Luban.dll"
    if not path.is_file():
        blocked(f"DGame Luban export script is missing: {path}")
    if not dll.is_file():
        blocked(f"DGame Luban tool is missing: {dll}")
    missing = [str(config / template) for _, template in side.bridges if not (config / template).is_file()]
    if missing:
        blocked("DGame Luban template files are missing: " + ", ".join(missing))
    return path


def run_script(run, path, description, mutating=False):
    # 用绝对路径调用，不依赖 cmd 在当前目录查找可执行文件。
    args = ["cmd.exe", "/d", "/c", path] if os.name == "nt" else ["bash", path]
    env = {**os.environ, "AI_MODE": "1", "AUTO_CONTINUE": "1"}
    require_success(run.execute(args, cwd=path.parent, timeout=600, env=env, mutating=mutating), description)


def json_to_lf(root, target):
    """Luban 5.1.0 writes JSON with CRLF on Windows and has no option for it; rewrite line ends byte-wise."""
    (side,) = sides(target)
    for path in (root / side.json).rglob("*.json"):
        data = path.read_bytes()
        if b"\r\n" in data:
            path.write_bytes(data.replace(b"\r\n", b"\n"))


def manifest(root, target, config=None):
    """One side's outputs as repository-relative path -> hash, after checking the export is complete."""
    (side,) = sides(target)
    label = f"Luban {side.name} export"
    missing = [path for path, _ in side.bridges if not (root / path).is_file()]
    if missing:
        raise WorkflowError(f"{label} is missing required files: " + ", ".join(missing))
    output_dirs = [root / side.code, root / side.binary, root / side.json]
    missing_dirs = [path.relative_to(root).as_posix() for path in output_dirs if not path.is_dir()]
    if missing_dirs:
        raise WorkflowError(f"{label} is missing output directories: " + ", ".join(missing_dirs))
    empty_dirs = [path.relative_to(root).as_posix() for path in output_dirs
                  if not any(item.is_file() for item in path.rglob("*"))]
    if empty_dirs:
        raise WorkflowError(f"{label} has empty output directories: " + ", ".join(empty_dirs))
    # Unity owns .meta sidecars; they are not generator outputs.
    output_files = [path for directory in output_dirs for path in directory.rglob("*")
                    if path.is_file() and path.suffix != ".meta"]
    tables = output_dirs[0] / "Tables.cs"
    if not tables.is_file():
        raise WorkflowError(f"{label} is missing Tables.cs.")
    names = set(re.findall(r'm_defaultLoader\("([^"\\]+)"\)', tables.read_text(encoding="utf-8-sig")))
    if not names:
        raise WorkflowError(f"{label}: Tables.cs contains no DGame table loader entries.")
    for directory, suffix in ((output_dirs[1], ".bytes"), (output_dirs[2], ".json")):
        expected = {name + suffix for name in names}
        actual = {p.relative_to(directory).as_posix() for p in directory.rglob("*")
                  if p.is_file() and p.suffix != ".meta"}
        if expected != actual:
            raise WorkflowError(f"{label} table data set mismatch in {directory.relative_to(root).as_posix()}: "
                                f"missing={sorted(expected - actual)}, stale={sorted(actual - expected)}")
    if config is not None:
        for path, template in side.bridges:
            if file_hash(config / template) != file_hash(root / path):
                raise WorkflowError(f"Generated {path} does not match the DGame {side.name} template.")
    files = sorted([root / path for path, _ in side.bridges] + output_files)
    if any(path.stat().st_size == 0 for path in files):
        raise WorkflowError(f"{label} produced empty files.")
    return {path.relative_to(root).as_posix(): file_hash(path) for path in files}


def validate_manifest(actual, expected):
    if actual != expected:
        missing = sorted(set(expected) - set(actual))
        stale = sorted(set(actual) - set(expected))
        changed = sorted(key for key in set(actual) & set(expected) if actual[key] != expected[key])
        raise WorkflowError(f"Export manifest mismatch. Missing: {missing}; stale: {stale}; changed: {changed}")
    return {"verifiedFiles": len(expected)}


def isolated_export(run, target="all", modes=("standard", "lazyload"), repeats=2):
    """Each run exports every side of the target from one copy of GameConfig; repeated runs must agree."""
    results = []
    base = run.path / "luban-isolated"
    config = run.context.repo / "GameConfig"
    for mode in modes:
        scripts = {side.name: script(run.context, side, mode) for side in sides(target)}
        runs = []
        for index in range(1, repeats + 1):
            root = base / f"{mode}-run-{index}"
            shutil.copytree(config, root / "GameConfig", ignore=shutil.ignore_patterns(".git", "__pycache__", ".luban-cache"))
            manifests = {}
            for side in sides(target):
                for path, template in side.bridges:
                    (root / path).parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(root / "GameConfig" / template, root / path)
                isolated = root / "GameConfig" / scripts[side.name].relative_to(config)
                if os.name == "nt":
                    # The repository scripts use xcopy for interactive local use. Replace it in the
                    # isolated copy with file-only copy so missing file/directory prompts cannot pass.
                    text = isolated.read_text(encoding="utf-8-sig")
                    isolated.write_text(text.replace("xcopy /s /e /i /y", "copy /y"), encoding="utf-8")
                run_script(run, isolated, f"Isolated DGame Luban {side.name} {mode} export {index}")
                json_to_lf(root, side.name)
                manifests[side.name] = manifest(root, side.name, root / "GameConfig")
            runs.append(manifests)
        for manifests in runs[1:]:
            for name, files in manifests.items():
                validate_manifest(files, runs[0][name])
        results.append({"mode": mode, "runs": repeats,
                        "files": {name: len(files) for name, files in runs[0].items()}, "manifest": runs[0]})
    return {"target": target, "modes": results, "scope": "isolated"}
