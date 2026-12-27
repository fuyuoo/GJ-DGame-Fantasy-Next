"""DGame Luban export: validate, isolated test, preview and approved apply.

Entries: validate (`luban validate`), isolated_export (`luban test`), preview, apply.
"""

from dataclasses import dataclass
import os
import shutil
import re

from .approval import consume_approval, fingerprint, fingerprint_changes, make_plan, validate_plan
from .core import WorkflowError, blocked, file_hash, require_success

LUBAN_ERROR = re.compile(r"\|(ERROR|FATAL)\|")  # Luban 日志格式：<时间>|<级别>|<内容>
ERROR_LINES = 20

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


def export_command(context, side, mode):
    """One side's production export: the parameterized script and its arguments (side, mode);
    blocked when the script, tool or templates are missing."""
    if mode not in ("standard", "lazyload"):
        raise WorkflowError(f"Unsupported DGame Luban export mode: {mode}")
    config = context.repo / "GameConfig"
    path = config / "GenerateTool_Binary" / ("gen_bin.bat" if os.name == "nt" else "gen_bin.sh")
    dll = config / "Tools" / "LubanTools" / "Luban" / "Luban.dll"
    if not path.is_file():
        blocked(f"DGame Luban export script is missing: {path}")
    if not dll.is_file():
        blocked(f"DGame Luban tool is missing: {dll}")
    missing = [str(config / template) for _, template in side.bridges if not (config / template).is_file()]
    if missing:
        blocked("DGame Luban template files are missing: " + ", ".join(missing))
    return path, side.name, mode


def run_script(run, command, description, mutating=False):
    # 用绝对路径调用，不依赖 cmd 在当前目录查找可执行文件。
    path, *arguments = command
    args = (["cmd.exe", "/d", "/c", path] if os.name == "nt" else ["bash", path]) + arguments
    env = {**os.environ, "AI_MODE": "1", "AUTO_CONTINUE": "1"}
    completed = run.execute(args, cwd=path.parent, timeout=600, env=env, mutating=mutating)
    try:
        require_success(completed, description)
    except WorkflowError as error:
        # 出错字段在 ERROR 行里，后面跟着大量生成文件的 INFO 行，只看末尾看不到。
        errors = [line for line in f"{completed.stdout}\n{completed.stderr}".splitlines() if LUBAN_ERROR.search(line)]
        if not errors:
            raise
        more = [f"[还有 {len(errors) - ERROR_LINES} 条 ERROR，见 report.json]"] if len(errors) > ERROR_LINES else []
        raise WorkflowError("\n".join([*errors[:ERROR_LINES], *more, str(error)])) from error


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
    """Each run exports every side of the target from one copy of GameConfig with the production script text;
    only path_define is swapped. Outputs, bridge files included, must land on the `Side` paths; repeated runs must agree."""
    results = []
    base = run.path / "luban-isolated"
    config = run.context.repo / "GameConfig"
    for mode in modes:
        commands = {side.name: export_command(run.context, side, mode) for side in sides(target)}
        runs = []
        for index in range(1, repeats + 1):
            root = base / f"{mode}-run-{index}"
            shutil.copytree(config, root / "GameConfig", ignore=shutil.ignore_patterns(".git", "__pycache__", ".luban-cache"))
            manifests = {}
            for side in sides(target):
                path, *arguments = commands[side.name]
                isolated = root / "GameConfig" / path.relative_to(config)
                # 路径定义取已跟踪的相对路径模板，本机 path_define.* 写了绝对路径也不会写到隔离目录之外。
                shutil.copy2(isolated.with_name("path_define_tmp" + isolated.suffix),
                             isolated.with_name("path_define" + isolated.suffix))
                run_script(run, (isolated, *arguments), f"Isolated DGame Luban {side.name} {mode} export {index}")
                manifests[side.name] = manifest(root, side, root / "GameConfig")
            runs.append(manifests)
        for manifests in runs[1:]:
            for name, files in manifests.items():
                validate_manifest(files, runs[0][name])
        results.append({"mode": mode, "runs": repeats,
                        "files": {name: len(files) for name, files in runs[0].items()}, "manifest": runs[0]})
    return {"target": target, "modes": results, "scope": "isolated"}


def validate(run, mode="lazyload", target="all"):
    """One isolated export of every side of the target, without writing production outputs:
    the export commands, file counts and each side's output manifest."""
    registry = run.context.repo / "GameConfig" / "Datas" / "Defines" / "__tables__.xlsx"
    if not registry.is_file():
        blocked(f"Missing table registry: {registry}")
    scripts = {side.name: " ".join(str(part) for part in export_command(run.context, side, mode))
               for side in sides(target)}
    generated = isolated_export(run, target, modes=(mode,), repeats=1)["modes"][0]
    return {"mode": mode, "target": target, "scripts": scripts,
            "files": generated["files"], "manifest": generated["manifest"]}


def file_diff(current, side, isolated):
    """生产目录现有文件（指纹里该端输出路径下的条目，已跳过 .meta）与隔离导出清单的文件级差异。
    生产输出缺失或为空时没有条目，隔离清单全部记新增。"""
    production = {path: value for path, value in current.items()
                  if any(path == root or path.startswith(root + "/") for root in side.writes)}
    return {
        "added": sorted(isolated.keys() - production.keys()),
        "modified": sorted(path for path in isolated.keys() & production.keys() if isolated[path] != production[path]),
        "deleted": sorted(production.keys() - isolated.keys()),
    }


DIFF_LABELS = {"added": "新增", "modified": "修改", "deleted": "删除"}


def diff_summary(diff, limit=20):
    """终端摘要：每端三类计数和前 `limit` 条路径，完整列表在 report.json。"""
    lines = ["生产目录文件差异（完整列表见 report.json 的 fileDiff）："]
    for name, changes in diff.items():
        lines.append(f"  {SIDES[name].label}：" + "，".join(f"{DIFF_LABELS[kind]} {len(changes[kind])}"
                                                           for kind in ("added", "modified", "deleted")))
        # 修改与删除先列，新增风险最低放最后。
        entries = [f"    {DIFF_LABELS[kind]} {path}" for kind in ("modified", "deleted", "added")
                   for path in changes[kind]]
        lines += entries[:limit]
        if len(entries) > limit:
            lines.append(f"    还有 {len(entries) - limit} 条未列出")
    return "\n".join(lines)


def preview(run, mode, target):
    scope = approval_scope(target)
    before = fingerprint(run.context.repo, scope)
    validation = validate(run, mode, target)
    manifest = validation.pop("manifest")
    changes = fingerprint_changes(before, fingerprint(run.context.repo, scope))
    if changes:
        blocked("Luban inputs or outputs changed during preview; generate a fresh preview:\n" + "\n".join(changes))
    diff = {side.name: file_diff(before, side, manifest[side.name]) for side in sides(target)}
    run.data["summary"] = diff_summary(diff)
    # 文件差异只进 preview 结果与 report.json，不进 plan：审批指纹、plan 格式与 apply 不变。
    return {**make_plan(
        run, {"mode": mode, "target": target}, scope,
        preview={
            "mode": mode, "target": target, "validation": validation,
            "isolatedManifest": {"mode": mode, "manifest": manifest},
            "writes": writes(target),
            "notes": "生产导表会清理并重建脚本和数据输出；代码与 Binary 必须来自同一次导表。"
                     "两端时先客户端后服务端，任一端失败即停止，不自动回滚或重试。",
        },
    ), "fileDiff": diff}


def export_side(run, side, command):
    """Run one side's production export script; the seam apply's tests replace."""
    run_script(run, command, f"DGame Luban {side.name} export", mutating=True)


def apply(run, plan, approval_file, export=export_side):
    parameters = plan.get("parameters", {})
    mode, target = parameters.get("mode", ""), parameters.get("target", "")
    if target not in TARGETS:
        blocked("Luban plan has no supported export target; run luban preview again.")
    export_sides = sides(target)
    commands = {side.name: export_command(run.context, side, mode) for side in export_sides}
    validate_plan(run.context, plan)
    expected = validate(run, mode, target)["manifest"]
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
            export(run, side, commands[side.name])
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
