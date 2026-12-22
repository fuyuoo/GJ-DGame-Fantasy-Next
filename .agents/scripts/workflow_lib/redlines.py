"""pre-merge red-line scan. RULES is the only place that describes each rule; the docs link here.

The rules are the mechanically checkable parts of docs/agents/shared-gameplay.md, the UI binding rule in
GameUnity/AGENTS.md and the test rules in docs/agents/coding-standards.md; ordering, event order and digest
coverage stay with review.
"""

from dataclasses import dataclass
import re

from .core import WorkflowError, blocked

SHARED = "GameUnity/Packages/com.dgame.shared-gameplay/Runtime 下的 *.cs"
TESTS = "Unity 测试程序集（asmdef 引用 TestAssemblies 或 UnityEngine.TestRunner）目录下的 *.cs"
UI = "GameUnity/Assets/Scripts/HotFix/GameLogic/UI 与 GameUnity/Assets/Tests/PlayMode 下的 *.cs"
UI_ROOTS = ("Assets/Scripts/HotFix/GameLogic/UI", "Assets/Tests/PlayMode")
# 放在 `\.Find` 前：排除静态 Array.Find、System.Array.Find 本身（前面不接标识符或成员访问）；
# MyArray.Find、obj.Array.Find、obj.System.Array.Find 照常匹配，参数里的节点查找另行匹配。
NOT_STATIC_ARRAY = r"(?:(?<!Array)|(?<=[\w.]Array))(?:(?<!System\.Array)|(?<=[\w.]System\.Array))"
PRODUCTION = "GameUnity/Assets 下、Unity 测试程序集目录以外的 *.cs"
# 放在方法名前：前面是“返回类型 + 空格”（以标识符、]、泛型的 > 或可空的 ? 结尾）的是定义；`=> `、`?? ` 后面的是调用。
NOT_DEFINITION = r"(?<![\w\]]\s)(?<![^=\s]>\s)(?<![\w>\]]\?\s)"


@dataclass(frozen=True)
class Rule:
    id: str
    description: str
    waivable: bool  # 能否在命中行尾用 `// redline-ok: <原因>` 豁免
    scope: str
    pattern: re.Pattern


RULES = (
    Rule("floating point or decimal",
         "共享核心不用 float、double、decimal、MathF、小数或带 f/d/m 后缀的数字字面量；Math 只允许 Abs、Min、Max、"
         "Clamp、Sign、DivRem、BigMul。比例和概率用整数万分比。",
         False, SHARED, re.compile(
             r"\b(?:float|double|decimal|MathF)\b|\b\d+\.\d+|\b\d+[fFdDmM]\b"
             r"|\bMath\s*\.\s*(?!(?:Abs|Min|Max|Clamp|Sign|DivRem|BigMul)\b)\w+")),
    Rule("system time",
         "共享核心不读系统时间（DateTime/DateTimeOffset 的 Now、UtcNow、Today，Stopwatch，Environment.TickCount），"
         "只用指令携带的逻辑时间。",
         False, SHARED, re.compile(
             r"\bDateTime(?:Offset)?\s*\.\s*(?:Now|UtcNow|Today)\b|\bStopwatch\b|\bEnvironment\s*\.\s*TickCount")),
    Rule("system randomness or Guid",
         "共享核心不用 System.Random、new Random、Random.Shared 或 Guid；随机只用存档种子与指令序号派生的整数 PRNG。",
         False, SHARED, re.compile(
             r"\bSystem\s*\.\s*Random\b|\bnew\s+Random\b|\bRandom\s*\.\s*Shared\b|\bGuid\b")),
    Rule("Unity, Luban or Fantasy reference",
         "共享核心不引用 UnityEngine、UnityEditor、Luban 或 Fantasy。",
         False, SHARED, re.compile(r"\b(?:UnityEngine|UnityEditor|Luban|Fantasy)\b")),
    Rule("rules hardcoded fallback",
         "规则配置取值后不用硬编码兜底：`??` 左侧是以 Rules 开头的取值链（成员、索引、调用），右侧是字面量或可带命名空间的"
         "枚举常量。",
         True, SHARED, re.compile(
             r"(?<![\w.])Rules(?:\s*\??\.\s*\w+|\s*\??\[[^\]\n]*\]|\s*\([^()\n]*\))*\s*\?\?\s*"
             r"(?:[-+]?\d|(?:true|false|null|default)\b|[\"']"
             r"|(?!Rules\b)[A-Z]\w*(?:\s*\.\s*[A-Z]\w*)+\b(?!\s*[.(\[]))")),
    Rule("test reflection reads non-public member",
         "测试不用反射读私有成员（取得被测对象、注入或重置夹具除外）：同一行出现 BindingFlags.NonPublic 与 GetField、"
         "GetProperty、GetMethod 任一；只读公开成员的反射和 GameHeadless/ 不扫，靠评审。",
         True, TESTS, re.compile(r"(?=.*\bBindingFlags\s*\.\s*NonPublic\b)\S.*?\bGet(?:Field|Property|Method)\b")),
    Rule("ui node lookup by path",
         "业务界面与 PlayMode 测试不按路径、名字或子节点序号查找节点：匹配 FindChild、FindChildComponent、"
         "FindChildByName、Transform.Find 与 GameObject.Find（第一个参数是 lambda 的 List.Find 和静态 Array.Find、"
         "System.Array.Find 调用本身不算，其余方法组谓词会被报出，参数里和同一行其他位置的节点查找照常报出）、"
         "GetChild，以及参数里带字符串字面量的 CreateWidget。界面节点引用只来自生成的 _Gen.g.cs + UIBindComponent，"
         "改 Prefab 后用 UIScriptGenerator.GenerateBindings 重新生成；测试用按唯一节点名的 Find / Exists 辅助。"
         "按类型取组件（GetComponent、GetComponentsInChildren）不算。查不出、靠评审：foreach 遍历子节点、"
         "按 .name == 比较找节点、transform.parent 链。按配置名找任意窗口节点这类合法用法逐行豁免并写明原因。",
         True, UI, re.compile(
             r"\bFindChild(?:Component|ByName)?\b|" + NOT_STATIC_ARRAY + r"\.Find\s*\((?!\s*(?:\w+|\([^()]*\))\s*=>)"
             r"|\.GetChild\s*\("
             r'|\bCreateWidget\s*<.+?>\s*\([^)]*"')),
    Rule("config test override outside tests",
         "配置管理器的 OverrideForTests 只给测试换受控配置，测试程序集目录以外不得使用：限定名、裸调用（含 using static）"
         "和方法组引用都算，定义本身不算。",
         False, PRODUCTION, re.compile(
             r"\b(?:return|await|else|do|in)\s+OverrideForTests\b|" + NOT_DEFINITION + r"\bOverrideForTests\b")),
)

# 豁免原因不能为空；只认 `//` 注释本身，字符串和块注释里的不算。
WAIVER = re.compile(r"//\s*redline-ok:\s*\S")
TEST_ASSEMBLY = re.compile(r'"(?:TestAssemblies|UnityEngine\.TestRunner)"')
# C# 注释、字符串和字符字面量：扫描前换成空白，保留换行以便报告行号。
CSHARP_NON_CODE = re.compile(
    r'//[^\n]*|/\*.*?\*/|\$?@\$?"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\\n])*"|' r"'(?:\\.|[^'\\\n])+'", re.S)


def blank_non_code(match):
    """Comments become spaces; literals keep their quotes so a string fallback stays visible."""
    return re.sub(r"[^\n]" if match[0].startswith("/") else r"[^\n\"']", " ", match[0])


def scan_csharp(context, sources, rules):
    """'<path>:<line>: <rule id>: <match>' per hit; waivable rules skip lines ending in `// redline-ok: <reason>`."""
    violations = []
    for path in sources:
        text = path.read_text(encoding="utf-8-sig")
        waived = {text.count("\n", 0, found.start()) + 1 for found in CSHARP_NON_CODE.finditer(text)
                  if WAIVER.match(found[0])}
        code = CSHARP_NON_CODE.sub(blank_non_code, text)
        for number, line in enumerate(code.split("\n"), 1):
            for rule in rules:
                found = None if rule.waivable and number in waived else rule.pattern.search(line)
                if found:
                    location = f"{path.relative_to(context.repo).as_posix()}:{number}"
                    violations.append((rule, f"{location}: {rule.id}: {found[0]}"))
    return violations


def unity_test_sources(context):
    """Sources of the Unity test assemblies under Assets (PlayMode, EditMode and Editor tests)."""
    return sorted({source for asmdef in (context.project / "Assets").rglob("*.asmdef")
                   if TEST_ASSEMBLY.search(asmdef.read_text(encoding="utf-8-sig"))
                   for source in asmdef.parent.rglob("*.cs")})


def scan(context):
    root = context.project / "Packages" / "com.dgame.shared-gameplay" / "Runtime"
    sources = {SHARED: sorted(root.rglob("*.cs")), TESTS: unity_test_sources(context),
               UI: sorted(source for ui_root in UI_ROOTS for source in (context.project / ui_root).rglob("*.cs"))}
    production = set((context.project / "Assets").rglob("*.cs")) - set(sources[TESTS])
    # 一千多个文件逐个去注释要数秒：先按字节挑出提到这个名字的。
    sources[PRODUCTION] = sorted(path for path in production if b"OverrideForTests" in path.read_bytes())
    if not sources[SHARED]:
        blocked(f"No shared gameplay sources under {root}")
    violations = [violation for scope, files in sources.items()
                  for violation in scan_csharp(context, files, [rule for rule in RULES if rule.scope == scope])]
    if violations:
        hit = {rule for rule, _ in violations}
        notes = [f"- {rule.id}：{rule.description}"
                 + ("可在行尾加 `// redline-ok: <原因>` 豁免。" if rule.waivable else "不可豁免。")
                 for rule in RULES if rule in hit]
        raise WorkflowError("Red lines in shared gameplay core, Unity scripts and Unity tests "
                            "(docs/agents/shared-gameplay.md, GameUnity/AGENTS.md, coding-standards.md):\n"
                            + "\n".join(line for _, line in violations)
                            + "\n\n规则说明：\n" + "\n".join(notes))
    return {"sharedFiles": len(sources[SHARED]), "testFiles": len(sources[TESTS]), "uiFiles": len(sources[UI]),
            "productionFiles": len(production)}
