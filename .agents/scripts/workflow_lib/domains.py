"""DGame-specific adapters for validated Luban operations."""

import contextlib
import importlib.util
import io
import sys

from . import luban
from .core import (WorkflowError, blocked, consume_approval, fingerprint, fingerprint_changes, make_plan,
                   validate_plan, write_json)


def _load_helper(path):
    spec = importlib.util.spec_from_file_location("dgame_workflow_luban_helper", path)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def luban_validate(run, mode="lazyload", target="all"):
    """Validate current registered tables without writing production outputs."""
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
    scripts = {side.name: str(luban.script(run.context, side, mode)) for side in luban.sides(target)}
    generated = luban.isolated_export(run, target, modes=(mode,), repeats=1)["modes"][0]
    helper_artifact = run.path / "luban-helper-diagnostic.json"
    write_json(helper_artifact, result)
    details = result.get("details", [])
    error_count = sum(len(item.get("errors", [])) for item in details)
    warning_count = sum(len(item.get("warnings", [])) for item in details)
    return {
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
        "_manifest": generated["manifest"],
        "helperScope": "Advisory only; helper results never replace Luban validation.",
    }


def luban_preview(run, mode, target):
    scope = luban.approval_scope(target)
    before = fingerprint(run.context.repo, scope)
    validation = luban_validate(run, mode, target)
    changes = fingerprint_changes(before, fingerprint(run.context.repo, scope))
    if changes:
        blocked("Luban inputs or outputs changed during preview; generate a fresh preview:\n" + "\n".join(changes))
    manifest = validation.pop("_manifest")
    return make_plan(
        run, "luban", "export", {"mode": mode, "target": target}, scope,
        preview={
            "mode": mode, "target": target, "validation": validation,
            "isolatedManifest": {"mode": mode, **validation["manifestValidation"], "manifest": manifest},
            "writes": luban.writes(target),
            "notes": "生产导表会清理并重建脚本和数据输出；代码与 Binary 必须来自同一次导表。"
                     "两端时先客户端后服务端，任一端失败即停止，不自动回滚或重试。",
        },
    )


def luban_apply(run, plan, approval_file):
    if plan.get("kind") != "luban" or plan.get("command") != "export":
        blocked("Not a supported DGame Luban export plan.")
    parameters = plan.get("parameters", {})
    mode, target = parameters.get("mode", ""), parameters.get("target", "")
    if target not in luban.TARGETS:
        blocked("Luban plan has no supported export target; run luban preview again.")
    sides = luban.sides(target)
    scripts = {side.name: luban.script(run.context, side, mode) for side in sides}
    validate_plan(run.context, plan)
    validation = luban_validate(run, mode, target)
    expected = validation.pop("_manifest")
    preview_manifest = plan.get("preview", {}).get("isolatedManifest", {}).get("manifest")
    if not preview_manifest or set(preview_manifest) != set(expected):
        blocked("Luban preview has no validated output manifest for this target; generate a fresh preview.")
    for side in sides:
        luban.validate_manifest(expected[side.name], preview_manifest[side.name])
    consume_approval(run, plan, approval_file)
    repo = run.context.repo
    written = []
    for side in sides:
        exported = False
        try:
            luban.run_script(run, scripts[side.name], f"DGame Luban {side.name} export", mutating=True)
            exported = True
            luban.validate_manifest(luban.manifest(repo, side, repo / "GameConfig"), expected[side.name])
        except Exception as exc:
            own = "本端已写入" if exported else "本端输出可能已被清理或部分写入"
            others = "".join(f"；{other.label}{'已写入' if other in written else '未写入'}"
                             for other in sides if other is not side)
            detail, status = (str(exc), exc.status) if isinstance(exc, WorkflowError) else (
                f"{type(exc).__name__}: {exc}", "failed")
            raise WorkflowError(f"{side.label}导表失败（{own}）{others}。不自动回滚或重试。\n{detail}", status) from exc
        written.append(side)
    return {"mode": mode, "target": target,
            "verifiedFiles": {side.name: len(expected[side.name]) for side in sides},
            "scope": "production export with isolated manifest comparison"}
