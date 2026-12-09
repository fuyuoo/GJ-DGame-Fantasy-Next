"""DGame Luban export: validate, isolated test, preview and approved apply.

Entries: validate (`luban validate`), isolated_export (`luban test`), preview, apply.
"""

import contextlib
from dataclasses import dataclass
import importlib.util
import io
import os
import shutil
import re
import sys

from .core import (WorkflowError, blocked, consume_approval, file_hash, fingerprint, fingerprint_changes, make_plan,
                   require_success, validate_plan, write_json)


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


def manifest(root, side, config=None):
    """One side's outputs as repository-relative path -> hash, after checking the export is complete.
    With `config`, the bridge files must also equal their GameConfig templates."""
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
                # 路径定义取已跟踪的相对路径模板，本机 path_define.* 写了绝对路径也不会写到隔离目录之外。
                shutil.copy2(isolated.with_name("path_define_tmp" + isolated.suffix),
                             isolated.with_name("path_define" + isolated.suffix))
                if os.name == "nt":
                    # The repository scripts use xcopy for interactive local use. Replace it in the
                    # isolated copy with file-only copy so missing file/directory prompts cannot pass.
                    text = isolated.read_text(encoding="utf-8-sig")
                    isolated.write_text(text.replace("xcopy /s /e /i /y", "copy /y"), encoding="utf-8")
                run_script(run, isolated, f"Isolated DGame Luban {side.name} {mode} export {index}")
                manifests[side.name] = manifest(root, side, root / "GameConfig")
            runs.append(manifests)
        for manifests in runs[1:]:
            for name, files in manifests.items():
                validate_manifest(files, runs[0][name])
        results.append({"mode": mode, "runs": repeats,
                        "files": {name: len(files) for name, files in runs[0].items()}, "manifest": runs[0]})
    return {"target": target, "modes": results, "scope": "isolated"}


def _load_helper(path):
    spec = importlib.util.spec_from_file_location("dgame_workflow_luban_helper", path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def _validate(run, mode, target):
    """Validation report and the isolated output manifest of every side, without writing production outputs."""
    source = run.context.repo / "GameConfig" / "Datas"
    helper_path = run.context.repo / ".agents/skills/luban-dev/scripts/luban_helper.py"
    if not (source / "Defines" / "__tables__.xlsx").is_file():
        blocked(f"Missing table registry: {source / 'Defines' / '__tables__.xlsx'}")
    if not helper_path.is_file():
        blocked(f"Missing Luban helper: {helper_path}")
    module = _load_helper(helper_path)
    with contextlib.redirect_stdout(io.StringIO()):
        helper = module.LubanConfigHelper(str(source), str(run.path / "luban-cache"))
        result = helper.validate_all()
    scripts = {side.name: str(script(run.context, side, mode)) for side in sides(target)}
    generated = isolated_export(run, target, modes=(mode,), repeats=1)["modes"][0]
    helper_artifact = run.path / "luban-helper-diagnostic.json"
    write_json(helper_artifact, result)
    details = result.get("details", [])
    error_count = sum(len(item.get("errors", [])) for item in details)
    warning_count = sum(len(item.get("warnings", [])) for item in details)
    report = {
        "mode": mode,
        "target": target,
        "scripts": scripts,
        "helperDiagnostic": {
            "total": result.get("total", 0),
            "valid": result.get("valid", 0),
            "invalid": result.get("invalid", 0),
            "errorCount": error_count,
            "warningCount": warning_count,
            "artifact": str(helper_artifact),
        },
        "lubanValidation": {"status": "passed", "mode": mode, "target": target},
        "manifestValidation": {"status": "passed", "files": generated["files"]},
        "helperScope": "Advisory only; helper results never replace Luban validation.",
    }
    return report, generated["manifest"]


def validate(run, mode="lazyload", target="all"):
    """Validate current registered tables without writing production outputs."""
    report, manifest = _validate(run, mode, target)
    return {**report, "_manifest": manifest}


def preview(run, mode, target):
    scope = approval_scope(target)
    before = fingerprint(run.context.repo, scope)
    validation, manifest = _validate(run, mode, target)
    changes = fingerprint_changes(before, fingerprint(run.context.repo, scope))
    if changes:
        blocked("Luban inputs or outputs changed during preview; generate a fresh preview:\n" + "\n".join(changes))
    return make_plan(
        run, "luban", "export", {"mode": mode, "target": target}, scope,
        preview={
            "mode": mode, "target": target, "validation": validation,
            "isolatedManifest": {"mode": mode, **validation["manifestValidation"], "manifest": manifest},
            "writes": writes(target),
            "notes": "生产导表会清理并重建脚本和数据输出；代码与 Binary 必须来自同一次导表。"
                     "两端时先客户端后服务端，任一端失败即停止，不自动回滚或重试。",
        },
    )


def export_side(run, side, path):
    """Run one side's production export script; the seam apply's tests replace."""
    run_script(run, path, f"DGame Luban {side.name} export", mutating=True)


def apply(run, plan, approval_file, export=export_side):
    if plan.get("kind") != "luban" or plan.get("command") != "export":
        blocked("Not a supported DGame Luban export plan.")
    parameters = plan.get("parameters", {})
    mode, target = parameters.get("mode", ""), parameters.get("target", "")
    if target not in TARGETS:
        blocked("Luban plan has no supported export target; run luban preview again.")
    export_sides = sides(target)
    scripts = {side.name: script(run.context, side, mode) for side in export_sides}
    validate_plan(run.context, plan)
    _, expected = _validate(run, mode, target)
    preview_manifest = plan.get("preview", {}).get("isolatedManifest", {}).get("manifest")
    if not preview_manifest or set(preview_manifest) != set(expected):
        blocked("Luban preview has no validated output manifest for this target; generate a fresh preview.")
    for side in export_sides:
        validate_manifest(expected[side.name], preview_manifest[side.name])
    consume_approval(run, plan, approval_file)
    repo = run.context.repo
    written = []
    for side in export_sides:
        exported = False
        try:
            export(run, side, scripts[side.name])
            exported = True
            validate_manifest(manifest(repo, side, repo / "GameConfig"), expected[side.name])
        except Exception as exc:
            own = "本端已写入" if exported else "本端输出可能已被清理或部分写入"
            others = "".join(f"；{other.label}{'已写入' if other in written else '未写入'}"
                             for other in export_sides if other is not side)
            detail, status = (str(exc), exc.status) if isinstance(exc, WorkflowError) else (
                f"{type(exc).__name__}: {exc}", "failed")
            raise WorkflowError(f"{side.label}导表失败（{own}）{others}。不自动回滚或重试。\n{detail}", status) from exc
        written.append(side)
    return {"mode": mode, "target": target,
            "verifiedFiles": {side.name: len(expected[side.name]) for side in export_sides},
            "scope": "production export with isolated manifest comparison"}
