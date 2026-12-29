#!/usr/bin/env python3
"""界面字体裁字。

build  从 Source/ 里的完整字体生成工程里的 HanChanYunMoHei-Bold.ttf，并写 charset.txt；同样输入的结果逐字节相同。
       需要 requirements.txt 里写死版本的 fonttools。
check  不写文件，只用标准库：报出工程里用到、字表里没有的字，并核对工程里的字体就是 build 的产物。
用法：python -X utf8 Tools/FontSubset/subset.py <build|check>
"""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import re
import sys
import unicodedata

TOOL = Path(__file__).resolve().parent
REPO = TOOL.parents[1]
SOURCE = TOOL / "Source" / "HanChanYunMoHei-Bold.ttf"
CHARSET = TOOL / "charset.txt"
FONT = REPO / "GameUnity/Assets/BundleAssets/Fonts/HanChanYunMoHei-Bold.ttf"
BUILD = "python -X utf8 Tools/FontSubset/subset.py build"

FAMILY = "DGame UI Sans"
# 保留字体名（Source、ChillYunmoGothic）不能用在改过的字体上；版权（0）和许可（13、14）原样保留。
NAMES = {1: FAMILY, 3: f"{FAMILY} Bold:Version 2.000", 4: f"{FAMILY} Bold", 6: "DGameUISans-Bold"}

# 拉丁字母、常用标点、货币符号、中日标点、全角符号
RANGES = ((0x20, 0x24F), (0x2000, 0x206F), (0x20A0, 0x20CF), (0x3000, 0x303F), (0xFF00, 0xFFEF))

HASH_TITLE, KEPT_TITLE, MISSING_TITLE = "[字体 SHA-256]", "[保留的字]", "[源字体也没有的字，用系统字体显示]"


def visible(char: str) -> bool:
    """换行这类控制符不算；零宽符要算，源字体里有的得留着，不然会换成系统字体。"""
    return unicodedata.category(char) not in ("Cc", "Cs")


def base_chars() -> set[str]:
    chars = {chr(code) for first, last in RANGES for code in range(first, last + 1)}
    for high in range(0xA1, 0xF8):
        for low in range(0xA1, 0xFF):
            try:
                chars.add(bytes((high, low)).decode("gb2312"))
            except UnicodeDecodeError:
                pass
    return {char for char in chars if visible(char) and unicodedata.category(char) != "Cn"}


# ---- 工程里实际出现的字 ----

ESCAPE = re.compile(r"\\(?:u([0-9A-Fa-f]{4})|U([0-9A-Fa-f]{8})|x([0-9A-Fa-f]{1,4})|(.))", re.S)


def unescape(text: str) -> str:
    text = ESCAPE.sub(lambda m: m[4] if m[4] else chr(int(m[1] or m[2] or m[3], 16)), text)
    return text.encode("utf-16-le", "surrogatepass").decode("utf-16-le", "replace")


def json_strings(value):
    if isinstance(value, str):
        yield value
    elif isinstance(value, (list, dict)):
        for item in value.values() if isinstance(value, dict) else value:
            yield from json_strings(item)


# Text、TMP 的文字，以及嵌套 Prefab 对它们的覆盖。
PREFAB_TEXT = re.compile(
    r"""^(?P<indent>[ -]*)(?:m_[Tt]ext:|propertyPath:[ ]\S*m_[Tt]ext\n[ ]*value:)[ ]
        (?:"(?P<double>(?:[^"\\]|\\.)*)"|'(?P<single>(?:[^']|'')*)'|(?P<plain>[^\n]*(?:\n(?P=indent)[ ]+[^\n]*)*))""",
    re.M | re.S | re.X)


def prefab_strings(text: str):
    for match in PREFAB_TEXT.finditer(text):
        yield unescape(match["double"]) if match["double"] is not None else match["single"] or match["plain"] or ""


CODE_TOKEN = re.compile(
    r"""(?P<skip>//[^\n]*|/\*.*?\*/|^[ \t]*\#[^\n]*)
        |(?P<hole>\$@"|@\$"|\$")
        |@"(?P<verbatim>(?:[^"]|"")*)"
        |"(?P<text>(?:[^"\\\n]|\\.)*)"
        |'(?P<char>\\[^\n]+?|[^'\\\n]{1,2})'
        |(?P<mark>[][(){}:])""", re.M | re.S | re.X)


def code_strings(text: str) -> list[str]:
    """C# 源码里的字符串和字符常量，不含注释；插值串的花括号里面继续按代码扫，冒号后的格式段算文字。"""
    found = []

    def code(position: int, inside: bool) -> int:
        depth = 0
        while match := CODE_TOKEN.search(text, position):
            position = match.end()
            if match["hole"]:
                position = interpolated(position, "@" in match["hole"])
            elif match["mark"] == ":":
                if inside and depth == 0:
                    end = text.index("}", position)
                    found.append(unescape(text[position:end]))
                    return end + 1
            elif match["mark"] and match["mark"] in "([{":
                depth += 1
            elif match["mark"]:
                if inside and depth == 0:
                    return position
                depth -= 1
            elif not match["skip"]:
                found.append(match["verbatim"] or unescape(match["text"] or match["char"] or ""))
        return len(text)

    def interpolated(position: int, verbatim: bool) -> int:
        start, literal = position, []
        while position < len(text):
            pair, char = text[position:position + 2], text[position]
            if pair in ("{{", "}}") or (pair == '""' if verbatim else char == "\\"):
                position += 2
            elif char in '{"':
                literal.append(text[start:position])
                if char == '"':
                    position += 1
                    break
                start = position = code(position + 1, True)
            else:
                position += 1
        found.extend(literal if verbatim else map(unescape, literal))
        return position

    code(0, False)
    return found


SOURCES = (
    ("GameUnity/Configs/Json", "*.json", lambda text: json_strings(json.loads(text))),
    ("GameUnity/Assets/BundleAssets/UI", "*.prefab", prefab_strings),
    ("GameUnity/Assets/Scripts/HotFix", "*.cs", code_strings),
    ("GameUnity/Packages/com.dgame.shared-gameplay", "*.cs", code_strings),
)
UNSHOWN = {"Editor", "Fantasy-Next.Unity"}  # 编辑器代码和 Fantasy 上游副本，里面的字玩家看不到


def used_chars() -> dict[str, list[str]]:
    """工程里用到的字 → 出现它的文件（仓库相对路径，按路径排序）。"""
    used: dict[str, list[str]] = {}
    for folder, pattern, read in SOURCES:
        root = REPO / folder
        paths = sorted((path for path in root.rglob(pattern) if UNSHOWN.isdisjoint(path.relative_to(root).parts)),
                       key=lambda path: path.as_posix())
        if not paths:
            raise SystemExit(f"没有扫描到文件：{folder}/**/{pattern}")
        for path in paths:
            for char in set("".join(read(path.read_text(encoding="utf-8-sig")))):
                if visible(char):
                    used.setdefault(char, []).append(path.relative_to(REPO).as_posix())
    return used


# ---- charset.txt ----

def format_chars(chars: set[str]) -> list[str]:
    """每 64 个码位一行：起始码位加这一段里的字；空白、组合符号和反斜杠写成 \\uXXXX。"""
    rows: dict[int, str] = {}
    for char in sorted(chars):
        code = ord(char)
        plain = char != "\\" and unicodedata.category(char)[0] in "LNPS"
        rows[code // 64] = rows.get(code // 64, "") + (char if plain else f"\\u{code:04X}" if code < 0x10000 else f"\\U{code:08X}")
    return [f"U+{row * 64:04X} {text}" for row, text in rows.items()]


def write_charset(digest: str, kept: set[str], missing: set[str]) -> None:
    lines = [f"# 由 {BUILD} 生成，不要手改", HASH_TITLE, digest, KEPT_TITLE, *format_chars(kept),
             MISSING_TITLE, *format_chars(missing)]
    CHARSET.write_bytes(("\n".join(lines) + "\n").encode("utf-8"))


def read_charset() -> tuple[str, set[str]]:
    """字体的 SHA-256，以及不用再报的字（保留的，和源字体也没有的）。"""
    lines = CHARSET.read_bytes().decode("utf-8").split("\n")
    known = {char for line in lines if line.startswith("U+") for char in unescape(line.split(" ", 1)[1])}
    return lines[lines.index(HASH_TITLE) + 1], known


# ---- 命令 ----

def places(char: str, paths: list[str]) -> str:
    return f"“{char}”（U+{ord(char):04X}）：{paths[0]}" + (f" 等 {len(paths)} 个文件" if len(paths) > 1 else "")


def build() -> int:
    try:
        import fontTools
        from fontTools import subset
        from fontTools.ttLib import TTFont
    except ImportError:
        fontTools = None
    required = (TOOL / "requirements.txt").read_text(encoding="utf-8").strip().split("==")[1]
    if fontTools is None or fontTools.version != required:
        print(f"build 需要 fonttools {required}：在虚拟环境里 pip install -r Tools/FontSubset/requirements.txt", file=sys.stderr)
        return 2

    font = TTFont(SOURCE, recalcBBoxes=False, recalcTimestamp=False)
    available = {chr(code) for code in font.getBestCmap()}
    used = used_chars()
    wanted = base_chars() | used.keys()
    missing = wanted - available
    known = read_charset()[1] if CHARSET.exists() else set()

    options = subset.Options()
    options.hinting = True
    options.notdef_outline = True
    options.name_IDs = ["*"]
    options.name_languages = ["*"]
    options.layout_features = []
    options.layout_closure = False
    options.drop_tables += ["GSUB", "GPOS", "GDEF"]
    subsetter = subset.Subsetter(options)
    subsetter.populate(unicodes=map(ord, wanted & available))
    subsetter.subset(font)
    for record in font["name"].names:
        if record.nameID in NAMES:
            record.string = NAMES[record.nameID]
    font.save(FONT)
    # 和要保留的字共用字形的码位会一起留下，字表按裁好的字体写。
    kept = {chr(code) for code in TTFont(FONT).getBestCmap()}
    write_charset(hashlib.sha256(FONT.read_bytes()).hexdigest(), kept, missing)
    print(f"保留 {len(kept)} 个字，{SOURCE.stat().st_size} → {FONT.stat().st_size} 字节")
    shown = sorted(missing & used.keys(), key=lambda char: (char in known, char))
    if shown:
        print(f"工程里用到、源字体也没有的 {len(shown)} 个字，手机上用系统字体显示，之后 check 不再报：")
        print("\n".join(("" if char in known else "新出现 ") + places(char, used[char]) for char in shown))
    return 0


def check() -> int:
    digest, known = read_charset()
    errors = [f"字体里没有{places(char, paths)}" for char, paths in sorted(used_chars().items()) if char not in known]
    if hashlib.sha256(FONT.read_bytes()).hexdigest() != digest:
        errors.append(f"工程里的字体不是裁字工具生成的那份：{FONT.relative_to(REPO).as_posix()}")
    if errors:
        print("\n".join(errors) + f"\n在仓库根目录运行：{BUILD}")
        return 1
    print("字体和字表一致")
    return 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("command", choices=("build", "check"))
    sys.exit({"build": build, "check": check}[parser.parse_args().command]())
