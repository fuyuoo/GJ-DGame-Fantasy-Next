"""从来源工程导入棋盘声震反馈用到的音效、特殊落地文本和特殊落地组合（spec #274「客户端配置与来源映射」，#276）。

用法（仓库根目录）：
    python -X utf8 GameConfig/Tools/import_board_feedback.py <来源工程>/Assets/GameResource/Tables [--check]

不带 --check 时写源表，不导表；带 --check 时只读复算并与当前源表、音频文件比较，有差异时退出码 1。
导入后走 `python .agents/scripts/workflow.py luban preview` → 审批 → `apply`。合入方按 main 的源表重跑本脚本即可重放。

写入范围
- 通用/音效配置表.xlsx：来源 SoundSFX 的 21 行（合成 1100008–1100021，另 1100025、1100029、1100030、1100088、1100089、
  1100090、1100095）。地址为来源 SourcePath（完整无扩展名，保留名称中重复的点分段）；新行其余列取本表通用默认值，
  已有行只改地址。按 ID 升序排列。第 15 档 1100022 不可达（现有可合成源等级 1–14），不入表。
- 二合/界面文本表.xlsx：来源 1901006、1901005、1901007 → 51000250、51000251、51000252。中文按
  import_merge_batch1.py 的优先级（LanguageCN 覆盖 Language），英文取 LanguageEN。已有行就地改写，没有的追加。
- 二合/特殊落地配置表.xlsx：整表重写。来源 TransmitterEffect 按发射器 ID 取 X1 前三组，与本工程同 ID 发射器掉落袋
  （棋子配置表 DropBag）相交，每颗棋子取首个包含它的组次为档位（1–3），按（发射器, 棋子）唯一登记。没有来源行的发射器
  不登记；来源行没有对应发射器的跳过并打印。
--check 另核对：二合/棋盘反馈配置表.xlsx 的特殊落地档位表三档文本与上面的映射一致；21 条音效在
GameUnity/Assets/BundleAssets/Audios/<地址>.wav 存在且与来源 Sound/SFX 下的同名文件逐字节相同。
"""
import sys
from collections import Counter
from contextlib import closing
from pathlib import Path

import openpyxl

from import_merge_batch1 import Reader, read_language

ROOT = Path(__file__).resolve().parents[2]
DATAS = ROOT / "GameConfig" / "Datas"
AUDIOS = ROOT / "GameUnity" / "Assets" / "BundleAssets" / "Audios"
SOUND_IDS = [*range(1100008, 1100022), 1100025, 1100029, 1100030, 1100088, 1100089, 1100090, 1100095]
# 音效配置表新行除 ID、地址外各列的默认值（与表内现有行一致）：PlayMode 到 MaxPlayCount。
SOUND_DEFAULTS = [0, 1, 1, 1, 1, 0, 0.2, 0, 0, 1, 500, 128, 0]
# 来源文本 → (本地文本 ID, 档位)。档位即来源 TransmitterEffectHandle 里命中 X1 第几组时显示的飘字。
TEXTS = {1901006: (51000250, 1), 1901005: (51000251, 2), 1901007: (51000252, 3)}
TIERS = 3
LANDING = ("特殊落地配置表.xlsx", "特殊落地配置表")
LANDING_HEADER = [
    ("EmitterId", "int#ref=TbMergePieceConfig", "发射器棋子 ID"),
    ("PieceId", "int#ref=TbMergePieceConfig", "该发射器掉落袋里的产物棋子 ID"),
    ("Tier", "int#ref=TbBoardLandingTierConfig", "档位：来源 TransmitterEffect X1 第几组（1–3）"),
]


def read_sfx(r):
    return {"Id": r.i32(), "BankName": r.text(), "SourcePath": r.text(), "Type": r.i32()}


def read_effect(r):
    row = {"ID": r.i32()}
    for name in ("X1", "X2", "X4", "X8", "X16"):
        row[name] = [r.ints() for _ in range(r.take("h"))]
    return row


def drop_bags():
    """本工程棋子配置表里每个发射器的掉落袋棋子（按表内顺序）。"""
    with closing(openpyxl.load_workbook(DATAS / "二合" / "棋子配置表.xlsx", read_only=True, data_only=True)) as book:
        rows = book["棋子配置表"].values
        header = next(rows)
        key, kind, bag = header.index("Id"), header.index("Kind"), header.index("DropBag")
        return {row[key]: [int(entry.split(",")[0]) for entry in (row[bag] or "").split(";") if entry.strip()]
                for row in rows if not row[0] and row[key] and row[kind] == "发射器"}


def landing_pairs(effects, bags):
    pairs, skipped = [], []
    for emitter, row in sorted(effects.items()):
        if emitter not in bags:
            skipped.append(emitter)
            continue
        groups = row["X1"][:TIERS]
        for piece in bags[emitter]:
            tier = next((index + 1 for index, group in enumerate(groups) if piece in group), 0)
            if tier:
                pairs.append((emitter, piece, tier))
    return pairs, skipped


def data_rows(page, first):
    """first 行起的数据行（首列为空、第二列有值），返回 (行号, 值列表)。"""
    return [(index, list(values)) for index, values in enumerate(page.iter_rows(min_row=first, values_only=True), first)
            if values[0] is None and values[1] is not None]


def main(source, check):
    def load(name, read):
        return Reader(source / f"{name}.bytes").rows(read)

    sfx = {row["Id"]: row for row in load("SoundSFX", read_sfx)}
    chinese = dict(load("Language", read_language)) | dict(load("LanguageCN", read_language))
    english = dict(load("LanguageEN", read_language))
    effects = {row["ID"]: row for row in load("TransmitterEffect", read_effect)}
    missing = [sound for sound in SOUND_IDS if sound not in sfx] + [text for text in TEXTS if text not in chinese or text not in english]
    if missing:
        raise SystemExit(f"来源缺行：{missing}")
    sounds = {sound: sfx[sound]["SourcePath"] for sound in SOUND_IDS}
    texts = {local: (f"特殊落地飘字：{tier} 档（来源 {text}）", chinese[text], english[text])
             for text, (local, tier) in TEXTS.items()}
    pairs, skipped = landing_pairs(effects, drop_bags())

    sound_path = DATAS / "通用" / "音效配置表.xlsx"
    text_path = DATAS / "二合" / "界面文本表.xlsx"
    landing_path = DATAS / "二合" / LANDING[0]
    sound_book = openpyxl.load_workbook(sound_path)
    text_book = openpyxl.load_workbook(text_path)
    sound_page, text_page = sound_book["音效配置表"], text_book["界面文本"]
    current_sounds = {values[1]: values for _, values in data_rows(sound_page, 5)}
    current_texts = {values[1]: (row, values) for row, values in data_rows(text_page, 6)}

    if check:
        problems = []
        for sound, location in sounds.items():
            if sound not in current_sounds:
                problems.append(f"音效配置表缺 {sound}")
            elif current_sounds[sound][2] != location:
                problems.append(f"音效配置表 {sound}.Location={current_sounds[sound][2]}，来源为 {location}")
            audio = AUDIOS / f"{location}.wav"
            if not audio.exists():
                problems.append(f"缺音频 {audio.relative_to(ROOT)}")
            elif audio.read_bytes() != (source.parent / "Sound" / "SFX" / f"{location}.wav").read_bytes():
                problems.append(f"音频与来源不同 {audio.relative_to(ROOT)}")
        for local, (_, zh, en) in texts.items():
            values = current_texts.get(local, (None, None))[1]
            if values is None or values[4:6] != [zh, en]:
                problems.append(f"界面文本表 {local} 应为 {zh} / {en}，当前 {values and values[4:6]}")
        with closing(openpyxl.load_workbook(DATAS / "二合" / "棋盘反馈配置表.xlsx", read_only=True)) as book:
            tiers = {row[1]: row[2] for row in book["特殊落地档位表"].iter_rows(min_row=5, values_only=True) if row[1]}
        expected_tiers = {tier: local for local, tier in TEXTS.values()}
        if tiers != expected_tiers:
            problems.append(f"特殊落地档位表应为 {expected_tiers}，当前 {tiers}")
        with closing(openpyxl.load_workbook(landing_path, read_only=True)) as book:
            current = [tuple(row[1:4]) for row in book[LANDING[1]].iter_rows(min_row=5, values_only=True) if row[1]]
        for pair in sorted(set(pairs) - set(current)):
            problems.append(f"特殊落地配置表缺 {pair}")
        for pair in sorted(set(current) - set(pairs)):
            problems.append(f"特殊落地配置表多出 {pair}")
        if len(current) != len(set(current)):
            problems.append("特殊落地配置表有重复行")
    else:
        rows = dict(current_sounds)
        for sound, location in sounds.items():
            rows[sound] = [None, sound, location, *rows[sound][3:]] if sound in rows else [None, sound, location, *SOUND_DEFAULTS]
        sound_page.delete_rows(5, sound_page.max_row)
        for row, key in enumerate(sorted(rows), 5):
            for column, value in enumerate(rows[key], 1):
                sound_page.cell(row, column, value)
        sound_book.save(sound_path)

        for local, (note, zh, en) in texts.items():
            if local in current_texts:
                row = current_texts[local][0]
                for column, value in zip((4, 5, 6), (note, zh, en)):
                    text_page.cell(row, column, value)
            else:
                text_page.append([None, local, None, note, zh, en])
        text_book.save(text_path)

        book = openpyxl.Workbook()
        page = book.active
        page.title = LANDING[1]
        page.append(["##var", *(name for name, _, _ in LANDING_HEADER)])
        page.append(["##type", *(kind for _, kind, _ in LANDING_HEADER)])
        page.append(["##group"])
        page.append(["##", *(note for _, _, note in LANDING_HEADER)])
        for pair in pairs:
            page.append([None, *pair])
        book.save(landing_path)

    tiers = Counter(tier for _, _, tier in pairs)
    print(f"音效 {len(sounds)} 行，文本 {len(texts)} 行，特殊落地组合 {len(pairs)} 组："
          + "、".join(f"{tier} 档 {tiers[tier]}" for tier in sorted(tiers)))
    print("来源有 TransmitterEffect、本工程没有该发射器：" + ("、".join(map(str, skipped)) or "无"))
    if check:
        print("\n".join(problems) or "核对一致")
        return 1 if problems else 0
    return 0


if __name__ == "__main__":
    arguments = sys.argv[1:]
    sys.exit(main(Path(arguments[0]), "--check" in arguments))
