"""Offline checks for the DGame Unity CLI workflow."""

from __future__ import annotations

import json
from pathlib import Path
import re
import shutil
import sys
import tomllib
import xml.etree.ElementTree as ET
from urllib.parse import unquote, urlsplit

from . import python_unused, redlines
from .core import (WorkflowError, blocked, digest, everything_except, file_hash, list_worktrees, previous_reports,
                   read_json, reference, require_success, same_content, workspace_state)

# skill-creator is a bundled auxiliary skill used to maintain skills; it is not a
# DGame routing domain and is intentionally excluded from project skill discovery.
AUXILIARY_SKILLS = {"skill-creator"}
# OnlineMergeBoardTests.cs 的 PlayOnline 在没有夹具时给出的跳过原因，playmode 靠它认出联机用例；structure 核对两边一致
ONLINE_SKIP = "需启动隔离的 Fantasy 和 MongoDB，再运行联机验收。"


def project_skills(context):
    """Top-level skill directories under .agents/skills; Matt skills live one level deeper."""
    root = context.scripts.parent / "skills"
    return tuple(sorted(path.parent.name for path in root.glob("*/SKILL.md")
                        if path.parent.name not in AUXILIARY_SKILLS))


def expected_unity_cli_version(context):
    path = context.scripts / "tool-versions.json"
    if not path.is_file():
        blocked(f"Unity CLI version policy is missing: {path}")
    policy = read_json(path)
    version = policy.get("unityCli") if isinstance(policy, dict) else None
    if not isinstance(version, str) or not version.strip() or version != version.strip():
        raise WorkflowError(f"Invalid unityCli version in {path}")
    return version


def client_parity(context, skills):
    """Codex and Claude Code must see the same rules, MCP servers and invocation policy."""
    repo = context.repo
    errors = []
    claude = set(json.loads((repo / ".mcp.json").read_text(encoding="utf-8")).get("mcpServers", {}))
    codex = set(tomllib.loads((repo / ".codex/config.toml").read_text(encoding="utf-8")).get("mcp_servers", {}))
    if claude != codex:
        errors.append(f"MCP servers differ: .mcp.json {sorted(claude)} vs .codex/config.toml {sorted(codex)}")
    for agents in [repo / "AGENTS.md", *(repo / name / "AGENTS.md" for name in ("GameUnity", "GameServer"))]:
        claude_md = agents.with_name("CLAUDE.md")
        if not claude_md.is_file() or claude_md.read_text(encoding="utf-8-sig").strip() != "@AGENTS.md":
            errors.append(f"{claude_md} must contain only @AGENTS.md")
    for name in skills:
        directory = context.scripts.parent / "skills" / name
        manual = re.search(r"^disable-model-invocation:\s*true\s*$",
                           (directory / "SKILL.md").read_text(encoding="utf-8-sig"), re.M) is not None
        interface = directory / "agents" / "openai.yaml"
        # 没有 openai.yaml 时 Codex 默认允许自动调用。
        implicit = (re.search(r"allow_implicit_invocation:\s*true", interface.read_text(encoding="utf-8")) is not None
                    if interface.is_file() else True)
        if manual == implicit:
            errors.append(f"{name}: disable-model-invocation and allow_implicit_invocation disagree")
    return errors


def structure(context):
    root = context.scripts.parent
    expected_unity_cli_version(context)
    errors = []
    skills = project_skills(context)
    if not skills:
        errors.append(f"No project skills found under {root / 'skills'}")
    try:
        import yaml
    except ImportError:
        blocked("PyYAML is required for skill metadata validation.")
    for name in skills:
        directory = root / "skills" / name
        skill = directory / "SKILL.md"
        if not skill.is_file():
            errors.append(f"Missing skill: {skill}")
            continue
        text = skill.read_text(encoding="utf-8-sig")
        sections = text.split("---", 2)
        try:
            metadata = yaml.safe_load(sections[1]) if len(sections) == 3 and not sections[0].strip() else None
            if not isinstance(metadata, dict) or metadata.get("name") != name or not metadata.get("description"):
                errors.append(f"{name}: missing or invalid frontmatter")
            interface_path = directory / "agents" / "openai.yaml"
            interface = yaml.safe_load(interface_path.read_text(encoding="utf-8")) if interface_path.is_file() else None
            if not isinstance(interface, dict):
                errors.append(f"{name}: missing or invalid interface metadata: {interface_path}")
            else:
                values = interface.get("interface", {})
                if "$" + name not in values.get("default_prompt", ""):
                    errors.append(f"{name}: default_prompt must name the skill")
                if not 20 <= len(values.get("short_description", "")) <= 64:
                    errors.append(f"{name}: short_description must be 20-64 characters")
                if name == "luban-dev" and interface.get("policy", {}).get("allow_implicit_invocation") is not True:
                    errors.append("luban-dev: implicit invocation policy must be enabled")
        except (OSError, ValueError, yaml.YAMLError) as exc:
            errors.append(f"{name}: invalid metadata: {exc}")
    docs = [context.repo / "AGENTS.md", context.project / "AGENTS.md", context.repo / "README.md"]
    for name in skills:
        docs.extend((root / "skills" / name).rglob("*.md"))
    for path in docs:
        if not path.is_file():
            errors.append(f"Missing document: {path}")
            continue
        text = path.read_text(encoding="utf-8-sig")
        if path == context.repo / "README.md":
            # Validate only the AI workflow section; other product links are out of scope.
            match = re.search(r"^## .*AI.*(?:\n.*)*", text, re.M)
            text = match[0].split("\n## ", 1)[0] if match else ""
            if not text or "AGENTS.md" not in text:
                errors.append("README workflow entry is missing")
        if re.search(r"(?:^|\s)(?:[A-Za-z]:[\\/](?:Users|WorkSpace)[\\/]|/Users/[^\s/]+/)", text):
            errors.append(f"Machine-specific path in {path}")
        if re.search(r"\bsk-[A-Za-z0-9_-]{20,}\b", text):
            errors.append(f"Credential-like token in {path}")
        for target in re.findall(r"\]\(([^)]+)\)", text):
            target = target.strip().split(None, 1)[0].strip("<>")
            parts = urlsplit(target)
            if parts.scheme or parts.netloc:
                continue
            destination = (path.parent / unquote(parts.path)).resolve() if parts.path else path.resolve()
            if not destination.exists():
                errors.append(f"Broken reference: {path} -> {target}")
            if parts.fragment and destination.is_file():
                target_text = destination.read_text(encoding="utf-8-sig")
                headings = {
                    re.sub(r"[^\w\u4e00-\u9fff- ]", "", heading).strip().lower().replace(" ", "-")
                    for heading in re.findall(r"^#+\s+(.+)$", target_text, re.M)
                }
                fragment = unquote(parts.fragment).lower()
                if fragment not in headings and fragment.lstrip("-") not in headings:
                    errors.append(f"Broken anchor: {path} -> {target}")
    package = context.project / "Packages" / "com.unity.pipeline" / "package.json"
    if not package.is_file():
        errors.append(f"Missing embedded Unity Pipeline package: {package}")
    errors.extend(client_parity(context, skills))
    online = context.project / "Assets/Tests/PlayMode/OnlineMergeBoardTests.cs"
    if not online.is_file() or f'Assert.Ignore("{ONLINE_SKIP}");' not in online.read_text(encoding="utf-8-sig"):
        errors.append(f"跳过原因与 checks.ONLINE_SKIP 不一致：{online}")
    if errors:
        raise WorkflowError("\n".join(errors))
    return {"skills": list(skills), "package": str(package)}


def solution_inputs(context):
    if not context.solution.is_file():
        blocked(f"Generated solution missing: {context.solution}")
    projects = re.findall(r'Project\("[^"]+"\)\s*=\s*"[^"]+",\s*"([^"]+\.csproj)"',
                          context.solution.read_text(encoding="utf-8-sig"))
    if not projects:
        blocked("Solution contains no C# projects.")
    sources = set()
    for name in projects:
        path = context.project / name.replace("\\", "/")
        if not path.is_file():
            blocked(f"Generated project missing: {name}")
        for item in ET.parse(path).getroot().iter():
            if item.tag.rsplit("}", 1)[-1] == "Compile" and item.get("Include"):
                sources.add((path.parent / item.get("Include").replace("\\", "/")).resolve())
    # Unity 不导入以 ~ 结尾或以 . 开头的目录和文件，它们不会进工程文件。
    missing = [str(path.relative_to(context.project)) for path in (context.project / "Assets").rglob("*.cs")
               if path.resolve() not in sources
               and not any(part.endswith("~") or part.startswith(".")
                           for part in path.relative_to(context.project).parts)]
    if missing:
        more = f" (+{len(missing) - 30} more not shown)" if len(missing) > 30 else ""
        blocked(f"{len(missing)} sources absent from the generated solution; regenerate project files: "
                + ", ".join(missing[:30]) + more)
    return {"projects": len(projects), "sources": len(sources)}


UNIT_TESTS_STEP = "workflow-unit-tests"
# Python 回归不读的目录和文件（.agents/tests 里的 REPO 取用处核对）；其余路径，包括以后新增的目录，都算它的输入。
UNIT_TEST_UNRELATED = ("*.md", "Books/", "GameClientTests/", "GameHeadless/", "GameServer/", "GameShared/", "GameUnity/",
                       "docs/")
# 两组 git pathspec，合起来就是全部输入；后一组是上面目录里仍算输入的部分。
UNIT_TEST_INPUTS = (everything_except(UNIT_TEST_UNRELATED),
                    ["GameServer/Tests/MergeAuthority/", ":(exclude,icase)*.md"])
# 被 git 忽略、diff 看不到的输入：导表用例整份复制 GameConfig。
UNIT_TEST_LOCAL_INPUTS = ("GameConfig/Tools/LubanTools/**/*", "GameConfig/GenerateTool_Binary/path_define.*")


def unit_test_state(run):
    """What decides whether a run can be cited later: commit, no uncommitted input (`clean`), ignored inputs and the
    interpreter. Uncommitted files outside the inputs do not count."""
    repo = run.context.repo
    local = {path.relative_to(repo).as_posix(): file_hash(path)
             for pattern in UNIT_TEST_LOCAL_INPUTS for path in repo.glob(pattern) if path.is_file()}
    state = workspace_state(run)
    if state["commit"] and not state["clean"]:
        status = [run.execute(["git", "status", "--porcelain", "-uall", "--no-renames", "--", *paths], cwd=repo)
                  for paths in UNIT_TEST_INPUTS]
        state["clean"] = not any(part.returncode or part.stdout.strip() for part in status)
    return {**state, "local": digest({"python": sys.version, "files": local})}


def reusable_unit_tests(run, state):
    """Reference to the newest real run, in any worktree, whose inputs have the same content as this checkout's; None
    when that run did not pass or there is none."""
    if not state["clean"]:
        return None
    compared = set()
    for data in previous_reports(run, list_worktrees(run)):
        steps = data.get("steps")
        for step in steps if isinstance(steps, list) else ():
            result = step.get("result")
            result = result if isinstance(result, dict) else {}
            if step.get("name") != UNIT_TESTS_STEP or "reference" in result:
                continue
            inputs = result.get("inputs")
            if not isinstance(inputs, dict) or not inputs.get("clean") or inputs.get("local") != state["local"]:
                continue
            commit = inputs.get("commit")
            if commit in compared:
                continue
            compared.add(commit)
            # 别的线的输入可能和本线差很多，对不上就接着看更早的。
            if same_content(run, commit, state["commit"], *UNIT_TEST_INPUTS):
                return (reference(data["runId"], commit, Path(data["project"]).parent)
                        if step.get("status") == "passed" else None)
    return None


def unit_tests(run):
    state = unit_test_state(run)
    cited = reusable_unit_tests(run, state)
    if cited:
        return cited
    try:
        result = run_unit_tests(run)
    except WorkflowError as exc:
        # 没通过也记下输入：内容相同的更早一次通过不能盖过它。
        raise WorkflowError(str(exc), exc.status, {"inputs": state}) from exc
    # 运行期间改过文件的结果说不清属于哪个提交，不供引用。
    state["clean"] = state["clean"] and unit_test_state(run) == state
    return {**result, "inputs": state}


def run_unit_tests(run):
    result = run.execute([sys.executable, Path(__file__).with_name("unittest_parallel.py"),
                          run.context.repo / ".agents" / "tests"], cwd=run.context.repo, timeout=600)
    output = result.stdout + result.stderr
    require_success(result, "Workflow unit tests")
    skipped = re.search(r"(?:OK|FAILED)\s*\(.*skipped\s*=\s*(\d+)", output)
    if skipped and int(skipped.group(1)) > 0:
        blocked("Workflow unit suite contains skipped tests; coverage is incomplete.")
    count = sum(map(int, re.findall(r"^Ran (\d+) tests? in", output, re.M)))
    if count == 0:
        blocked("Workflow unit suite ran no tests.")
    # Verbose unittest emits one terminal '... ok' outcome per successful test,
    # including tests with multi-line docstrings. An exit code alone is insufficient.
    outcomes = re.findall(r"\.\.\. ok\s*$", output, re.M)
    if len(outcomes) != count or not re.search(r"^OK\s*$", output, re.M):
        raise WorkflowError("Workflow unit summary disagrees with individual successful outcomes.")
    return {"tests": count, "passed": len(outcomes), "skipped": 0, "runner": "unittest"}


def dotnet_build(run, target, description, cwd=None, timeout=300):
    """Quiet `dotnet build` that prints only errors; a non-zero exit fails with `description`."""
    require_success(run.execute(["dotnet", "build", target, "--nologo", "-v:q", "-clp:ErrorsOnly"],
                                cwd=cwd, timeout=timeout), description)


def build(run):
    if not shutil.which("dotnet"):
        blocked(".NET SDK is missing.")
    inputs = solution_inputs(run.context)
    dotnet_build(run, run.context.solution, "Full DGame solution build")
    return {"solution": str(run.context.solution), "inputs": inputs}


def headless_replay(run):
    repo = run.context.repo
    project = repo / "GameHeadless" / "GameHeadless.csproj"
    build_result = run.execute(["dotnet", "build", project, "--nologo"], cwd=repo, timeout=300)
    require_success(build_result, "Headless build")
    command = ["dotnet", "run", "--project", project, "--no-build"]
    initial = run.execute(command, cwd=repo)
    require_success(initial, "Headless fixed scenario")
    report = run.path / "headless.json"
    report.write_bytes(initial.stdout.encode("utf-8"))
    replay = run.execute([*command, "--", "--replay", report], cwd=repo)
    require_success(replay, "Headless replay")
    if replay.stdout != initial.stdout:
        raise WorkflowError("Headless replay report differs from the fixed scenario.")
    return {"report": str(report), "bytes": report.stat().st_size, "sha256": file_hash(report)}


def passed_count(run, project, description, *args):
    """Runs an already built console test project; its count from "N passed, 0 failed", failing without one or at zero."""
    result = run.execute(["dotnet", "run", "--project", project, "--no-build", *args], cwd=run.context.repo, timeout=300)
    require_success(result, description)
    match = re.search(r"^(\d+) passed, 0 failed\s*$", result.stdout, re.M)
    if not match or int(match.group(1)) == 0:
        raise WorkflowError(f"{description} reported no passing summary.")
    return int(match.group(1))


def merge_authority_project(run):
    return run.context.repo / "GameServer" / "Tests" / "MergeAuthority" / "MergeAuthority.csproj"


def merge_authority_build(run):
    # MergeAuthority links client source files; building it outside Unity catches Unity-only references.
    project = merge_authority_project(run)
    dotnet_build(run, project, "MergeAuthority build", cwd=run.context.repo)
    return {"project": str(project)}


def deployment_config_check(run, built):
    if not built:
        blocked("merge-authority-build 未通过，不用旧产物执行")
    project = merge_authority_project(run)
    passed = passed_count(run, project, "Deployment config check", "--", "--check-deployment-config")
    return {"project": str(project), "passed": passed}


def client_logic_tests(run):
    # GameClientTests links the merge board view logic and presentation queue; it builds and runs them outside Unity.
    project = run.context.repo / "GameClientTests" / "GameClientTests.csproj"
    dotnet_build(run, project, "Client logic tests build", cwd=run.context.repo)
    return {"project": str(project), "passed": passed_count(run, project, "Client logic tests")}


def verify(run, profile):
    run.step("workflow-structure", lambda: structure(run.context))
    if profile == "commit":
        # 提交前钩子用：不跑单测（约 5 分钟），单测留给 pre-push 的 pre-merge 与合并门槛。
        run.step("shared-gameplay-redlines", lambda: redlines.scan(run.context))
        run.step("python-unused", lambda: python_unused.scan(run.context))
        return
    run.step(UNIT_TESTS_STEP, lambda: unit_tests(run))
    if profile == "pre-merge":
        run.step("shared-gameplay-redlines", lambda: redlines.scan(run.context))
        run.step("python-unused", lambda: python_unused.scan(run.context))
        run.step("headless-replay", lambda: headless_replay(run))
        built = run.step("merge-authority-build", lambda: merge_authority_build(run))["status"] == "passed"
        run.step("deployment-config-check", lambda: deployment_config_check(run, built))
        run.step("client-logic-tests", lambda: client_logic_tests(run))
    if profile == "code":
        run.step("solution-build", lambda: build(run))
