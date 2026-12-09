"""Offline checks for the DGame Unity CLI workflow."""

from __future__ import annotations

import json
import re
import shutil
import sys
import tomllib
import xml.etree.ElementTree as ET
from urllib.parse import unquote, urlsplit

from .core import WorkflowError, blocked, file_hash, read_json, require_success

# skill-creator is a bundled auxiliary skill used to maintain skills; it is not a
# DGame routing domain and is intentionally excluded from project skill discovery.
AUXILIARY_SKILLS = {"skill-creator"}

# 根目录 AGENTS.md「共享玩法红线」中可以机械判定的部分；排序、事件顺序和摘要覆盖仍靠评审。
REDLINES = (
    ("floating point or decimal", re.compile(
        r"\b(?:float|double|decimal|MathF)\b|\b\d+\.\d+|\b\d+[fFdDmM]\b"
        r"|\bMath\s*\.\s*(?!(?:Abs|Min|Max|Clamp|Sign|DivRem|BigMul)\b)\w+")),
    ("system time", re.compile(
        r"\bDateTime(?:Offset)?\s*\.\s*(?:Now|UtcNow|Today)\b|\bStopwatch\b|\bEnvironment\s*\.\s*TickCount")),
    ("system randomness or Guid", re.compile(
        r"\bSystem\s*\.\s*Random\b|\bnew\s+Random\b|\bRandom\s*\.\s*Shared\b|\bGuid\b")),
    ("Unity, Luban or Fantasy reference", re.compile(r"\b(?:UnityEngine|UnityEditor|Luban|Fantasy)\b")),
)
# 评审发现的两类问题：测试反射读私有字段（Unity 测试源码）、规则配置取值后用字面量或枚举常量兜底（共享玩法核心）。
TEST_REFLECTION = ("test reflection reads non-public field", re.compile(
    r"(?=.*\bBindingFlags\s*\.\s*NonPublic\b)\S.*?\bGetField\b"))
# `??` 左侧必须就是以 `Rules` 开头的取值链（成员、索引、调用）；右侧为字面量，或可带命名空间的枚举常量。
RULES_FALLBACK = ("rules hardcoded fallback", re.compile(
    r"(?<![\w.])Rules(?:\s*\??\.\s*\w+|\s*\??\[[^\]\n]*\]|\s*\([^()\n]*\))*\s*\?\?\s*"
    r"(?:[-+]?\d|(?:true|false|null|default)\b|[\"']"
    r"|(?!Rules\b)[A-Z]\w*(?:\s*\.\s*[A-Z]\w*)+\b(?!\s*[.(\[]))"))
# 只有上面两条可在行尾豁免，原因不能为空；四条共享玩法红线不可豁免。只认 `//` 注释本身，字符串和块注释里的不算。
REDLINE_WAIVER = re.compile(r"//\s*redline-ok:\s*\S")
TEST_ASSEMBLY = re.compile(r'"(?:TestAssemblies|UnityEngine\.TestRunner)"')
# C# 注释、字符串和字符字面量：扫描前换成空白，保留换行以便报告行号。
CSHARP_NON_CODE = re.compile(
    r'//[^\n]*|/\*.*?\*/|\$?@\$?"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\\n])*"|' r"'(?:\\.|[^'\\\n])+'", re.S)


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


def unit_tests(run):
    result = run.execute([sys.executable, "-m", "unittest", "discover", "-s",
                          run.context.repo / ".agents" / "tests", "-p", "test_*.py", "-v"],
                         cwd=run.context.repo, timeout=300)
    output = result.stdout + result.stderr
    require_success(result, "Workflow unit tests")
    skipped = re.search(r"(?:OK|FAILED)\s*\(.*skipped\s*=\s*(\d+)", output)
    if skipped and int(skipped.group(1)) > 0:
        blocked("Workflow unit suite contains skipped tests; coverage is incomplete.")
    match = re.search(r"Ran (\d+) tests?", output)
    if not match or int(match.group(1)) == 0:
        blocked("Workflow unit suite ran no tests.")
    count = int(match.group(1))
    # Verbose unittest emits one terminal '... ok' outcome per successful test,
    # including tests with multi-line docstrings. An exit code alone is insufficient.
    outcomes = re.findall(r"\.\.\. ok\s*$", output, re.M)
    if len(outcomes) != count or not re.search(r"^OK\s*$", output, re.M):
        raise WorkflowError("Workflow unit summary disagrees with individual successful outcomes.")
    return {"tests": count, "passed": len(outcomes), "skipped": 0, "runner": "unittest"}


def build(run):
    if not shutil.which("dotnet"):
        blocked(".NET SDK is missing.")
    inputs = solution_inputs(run.context)
    result = run.execute(["dotnet", "build", run.context.solution, "--nologo", "-v:q", "-clp:ErrorsOnly"], timeout=300)
    require_success(result, "Full DGame solution build")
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


def blank_non_code(match):
    """Comments become spaces; literals keep their quotes so a string fallback stays visible."""
    return re.sub(r"[^\n]" if match[0].startswith("/") else r"[^\n\"']", " ", match[0])


def scan_csharp(context, sources, rules, waivable=()):
    """Waivable rules skip lines whose `//` comment is `// redline-ok: <reason>`."""
    violations = []
    for path in sources:
        text = path.read_text(encoding="utf-8-sig")
        waived = {text.count("\n", 0, found.start()) + 1 for found in CSHARP_NON_CODE.finditer(text)
                  if REDLINE_WAIVER.match(found[0])}
        code = CSHARP_NON_CODE.sub(blank_non_code, text)
        for number, line in enumerate(code.split("\n"), 1):
            for label, pattern in (*rules, *(() if number in waived else waivable)):
                found = pattern.search(line)
                if found:
                    violations.append(f"{path.relative_to(context.repo).as_posix()}:{number}: {label}: {found[0]}")
    return violations


def unity_test_sources(context):
    """Sources of the Unity test assemblies under Assets (PlayMode, EditMode and Editor tests)."""
    return sorted({source for asmdef in (context.project / "Assets").rglob("*.asmdef")
                   if TEST_ASSEMBLY.search(asmdef.read_text(encoding="utf-8-sig"))
                   for source in asmdef.parent.rglob("*.cs")})


def scan_redlines(context):
    """Shared gameplay core: AGENTS.md red lines plus rules fallbacks. Unity test sources: reflection reads."""
    root = context.project / "Packages" / "com.dgame.shared-gameplay" / "Runtime"
    sources = sorted(root.rglob("*.cs"))
    if not sources:
        blocked(f"No shared gameplay sources under {root}")
    tests = unity_test_sources(context)
    violations = scan_csharp(context, sources, REDLINES, (RULES_FALLBACK,))
    violations += scan_csharp(context, tests, (), (TEST_REFLECTION,))
    if violations:
        raise WorkflowError("Red lines in shared gameplay core and Unity tests "
                            "(AGENTS.md, coding-standards.md):\n" + "\n".join(violations))
    return {"sharedFiles": len(sources), "testFiles": len(tests)}


def verify(run, profile):
    run.step("workflow-structure", lambda: structure(run.context))
    run.step("workflow-unit-tests", lambda: unit_tests(run))
    if profile == "pre-merge":
        run.step("shared-gameplay-redlines", lambda: scan_redlines(run.context))
        run.step("headless-replay", lambda: headless_replay(run))
    if profile == "code":
        run.step("solution-build", lambda: build(run))
