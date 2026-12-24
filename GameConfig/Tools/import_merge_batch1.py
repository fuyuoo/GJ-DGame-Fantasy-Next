"""从来源工程导入二合第 1 批配置（spec #4、#5「配置」节），重写 GameConfig/Datas/二合/ 下来自来源工程的数据表。

用法（仓库根目录）：
    python GameConfig/Tools/import_merge_batch1.py <来源工程>/Assets/GameResource/Tables

只写源表，不导表；表、Bean、枚举的登记在 Datas/Defines/ 手工维护。导入后走
`python .agents/scripts/workflow.py luban preview` → 审批 → `apply`。

重写范围：棋子配置表、棋子文本表、格子状态配置表、初始棋盘配置表、背包扩容配置表、订单配置表、订单角色配置表、
日奖励配置表，每次运行整表重写。
不在重写范围内、手工维护的三张表：
- 界面文本表.xlsx：棋盘界面、提示和同步状态的固定文案，文本 ID 51000001 起，直接在表里增改。
- GameConfig杂项配置表.xlsx：数值来自 spec #4，由策划在表里调整。
- 资源配置表.xlsx：体力、金币、钻石的图标，只导客户端。本脚本只读体力图标。

过滤、映射和修正规则
- 棋子表（来源 ItemData）
  - 导入：ItemType1=1 普通产品；ItemType1=2 且 ItemType2=1 手动发射器；ItemType1=2 且 ItemType2=2
    自动发射器（只有珠宝盒 804–810，spec #100）；ItemType1=8 且有链 ID 的 1–3 级前置物；ItemType1=4
    资源棋子。其余（资源道具 1–4、宝箱、特殊物品、一次性发射器、策略工具）不导入。
  - 合成结果取 MergeGroup 首项；结果未导入时置空，该棋子暂为链顶（1204）。
  - 处置方式：SellPrice >0 出售并保留售价，=0 删除，-1 或空 不可处置。
  - 发射方式：来源 (2, 1) 填“手动”，(2, 2) 填“自动”，其余留空。资源类型：资源棋子按 ItemType2 填体力 /
    金币 / 钻石，其余留空。
  - 资源收取值只取资源棋子的 ItemValue 数量；气泡释放价取 Cost。
  - 商城钻石价（spec #200，货架售价）：取 ItemValue 里资源类型为钻石（3）的那一项的数量，只导入普通产品
    （ItemType1=1）里值 ≥ 2 的，其余填 0（不上架）。资源棋子 12–16 的钻石项是收取值，不是售价，不导入；
    普通产品里值为 1 的（301、501）也不导入。
  - 合成后掉落取 AfterMergeDrop，第三项气泡秒数大于 0 填 1、否则填 0，`[0, 权重]` 补成 `0,权重,0`；掉落袋取 DropItemPoint（DropItem 不用）。
  - 掉落袋、每层次数、层数、充能秒数、跳过系数、耗尽物只取发射器行（403 等前置物上的同名数据不导入）。
  - 名称与说明：文本 ID = 50000000 + 来源 ItemTipsTitle / ItemTipsDescription；中文取 LanguageCN，
    缺失取 Language，英文取 LanguageEN。
  - 图标：来源 ResourceId 在 ItemResource 中的资源名，即本工程 UIRaw/Atlas/MergePiece 下的资源地址。
  - 生产来源链（合成链详情页用，spec #208，只导客户端）：取 OriginItemTypeIDId，0 为没有。来源链必须是本表里
    含发射器的链；来源链没有发射器的已知清单（西式晚餐 1301–1309 → 链 16，靠未导入的一次性发射器 1205 产出）
    填 0。来源链不存在、来源链没有发射器且不在已知清单、来源链等于自己的链时，列出棋子 ID 并停止，不写任何表。
  - 详情说明文本（合成链详情页用，只导客户端）：文本 ID = 50000000 + 来源 ItemInfo，来源为 0 时留空（只有资源棋子
    有值）；文本取法同名称，同一文本被多个棋子共用时只写一行。与说明列（ItemTipsDescription）不是同一段文本。
- 格子状态表（来源 ItemStatus）：导入 7 行的移动、合成、拖拽、作为目标开关和下一状态；
  普通格的交付订单开关修正为可交付；可激活、可处置、可入包三列只有普通格为 true（来源 CanTap 沿用“可选中”
  的含义，7 行全为 true，不导入）；CanMatchOrder、CanUnlockMask_Level 不导入。
- 初始棋盘表（来源 FirstBoard）：63 格全部导入；解锁天数只保留经营日遮罩格；奖励 `[ID, 图标, 数量, _]`
  的 ID 1/2/3 映射为体力/金币/钻石，4（经验）不导入，其余 ID 视为棋子。体力奖励图标取本工程
  资源配置表的体力 Icon（spec #247），其余奖励保留第 2 项在 ItemResource 中的专图（只导客户端）。
- 背包扩容表（来源 ItemBackpackExpandConfig）：24 行全部导入，键为扩容后的格数。
- 订单表（来源 OrderData）：只导入被日奖励表引用的订单，其余（旧版本）不导入。需求 `[棋子, 数量]` 1–2 项原样
  导入；奖励 `[ID, 数量]` 的 ID 1/2/3 映射为体力/金币/钻石，4（经验）剔除，其余 ID 视为棋子。OrderType
  不导入；SpineResId 原样导入为订单角色（spec #312，只导客户端）。
- 订单角色表（来源 SpineRes，spec #312，整表只导客户端）：导入来源 OrderData 全部行引用的角色，含当前订单未投放的
  （12–14）；来源缺号（9）不补。骨骼数据地址取 Path 的文件名（本工程收集目录按文件名寻址），待机动作取 Idle，
  反馈动作取 active。
- 日奖励表（来源 DayReward）：全部经营日导入，订单序列保持来源顺序；ServiceTarget（服务目标）不导入。奖励里
  第 1 批之外的四类棋子过滤掉：宝箱（ItemType1=5）、策略道具（ItemType1=3）、万能（ItemType1=7 且
  ItemType2=1）、剪刀（ItemType1=7 且 ItemType2=2）；其余映射同订单奖励。
- 引用校验：日奖励引用的订单必须存在；订单需求、订单奖励和过滤后的日奖励里的棋子必须在棋子表。OrderData、
  SpineRes 的 ID 不能重复；订单角色必须是正整数且在 SpineRes 中存在，角色的 Path、Idle、active 不能为空。不满足时
  按「来源表 ID=行 字段」列出全部问题并停止，不写任何表、不静默剔除。
"""
import re
import struct
import sys
from collections import Counter
from contextlib import closing
from pathlib import Path

import openpyxl

OUT = Path(__file__).resolve().parents[1] / "Datas" / "二合"
TEXT_ID_BASE = 50000000
KINDS = {1: "普通产品", 2: "发射器", 8: "前置物", 4: "资源棋子"}
STATES = {1: "空格", 2: "普通格", 3: "气泡格", 4: "半遮罩格", 5: "经营日遮罩", 6: "普通遮罩", 7: "奖励遮罩"}
STAMINA = 1
RESOURCES = {STAMINA: "体力", 2: "金币", 3: "钻石"}
DIAMOND, PRODUCT, MIN_SHOP_PRICE = 3, 1, 2
# 导入报告核对的兜底池（spec #200 商城配置表 ShelfFallbackPool 的正式值）。
SHELF_FALLBACK_POOL = (302, 303, 304, 305, 306, 307)
DAY_MASK, NORMAL = 5, 2
# 来源发射器 (ItemType1, ItemType2) → 本工程 MergeEmitMode 枚举里的别名。
EMITTERS = {(2, 1): "手动", (2, 2): "自动"}
# 日奖励里过滤掉的四类，键为 (ItemType1, ItemType2)；整类过滤写 (ItemType1, None)。
DAY_REWARD_FILTERS = {(5, None): "宝箱", (3, None): "策略道具", (7, 1): "万能", (7, 2): "剪刀"}
EXPERIENCE = 4
# 来源链在本工程没有发射器的已知行：棋子 ID → 来源链。这些行的生产来源链填 0。
SOURCELESS = dict.fromkeys(range(1301, 1310), 16)


class Reader:
    def __init__(self, path):
        self.data = bytes(value ^ 0x9E for value in path.read_bytes())
        self.at = 0

    def take(self, fmt):
        value = struct.unpack_from("<" + fmt, self.data, self.at)[0]
        self.at += struct.calcsize(fmt)
        return value

    def i32(self):
        return self.take("i")

    def flag(self):
        return self.take("B") != 0

    def text(self):
        size = shift = 0
        while True:
            byte = self.take("B")
            size |= (byte & 0x7F) << shift
            shift += 7
            if not byte & 0x80:
                break
        value = self.data[self.at:self.at + size].decode("utf8")
        self.at += size
        return value

    def ints(self):
        return [self.i32() for _ in range(self.take("h"))]

    def rows(self, read):
        result = [read(self) for _ in range(self.i32())]
        assert self.at == len(self.data), "来源表结构与读取顺序不一致"
        return result


def read_item(r):
    row = {"ID": r.i32(), "Name": r.text(), "ResourceId": r.i32()}
    for name in ("ItemType1", "ItemType2", "ItemType3", "ItemLevel", "ItemTypeID", "Rarity"):
        row[name] = r.i32()
    row["ItemValue"] = [r.ints() for _ in range(r.take("h"))]
    row["Cost"] = r.i32()
    row["MergeGroup"] = [r.ints() for _ in range(r.take("h"))]
    row["SellPrice"] = r.i32()
    for name in ("AfterMergeDrop", "DropItem", "DropItemPoint"):
        row[name] = [r.ints() for _ in range(r.take("h"))]
    for name in ("NumberDropPerStack", "MaxStack", "StackRecharge", "SpeedUpCost", "DropItemLastID", "BagType",
                 "BagTypeBackup"):
        row[name] = r.i32()
    row["Toplevel"] = r.flag()
    for name in ("BackpackUnlockLevel", "ItemInfo", "OriginItemTypeIDId", "ItemTipsTitle", "ItemTipsDescription",
                 "LimitedTime"):
        row[name] = r.i32()
    row["VideoPath"] = r.text()
    row["AchievementCategoryId"] = r.i32()
    row["AchievementReward"] = r.ints()
    row["AchievementSeriesReward"] = r.ints()
    row["EnergyValue"] = r.i32()
    row["SeriesName"] = r.i32()
    return row


def read_status(r):
    row = {"ID": r.i32(), "CanMove": r.i32() != 0}
    for name in ("CanMerge", "CanTap", "CanDrag", "CanTarget", "CanUnlockMask_Level", "CanMatchOrder",
                 "CanSubmitOrder"):
        row[name] = r.flag()
    row["NextStatus"] = r.i32()
    return row


def read_board(r):
    return {"ID": r.i32(), "Item_Id": r.i32(), "Type": r.i32(), "Mask_UnlockLevel": r.i32(),
            "Rewards": r.ints(), "PositionXY": r.ints()}


def read_language(r):
    return r.i32(), r.text()


def read_order(r):
    return {"ID": r.i32(), "OrderType": r.i32(), "SpineResId": r.i32(),
            "OrderRequirements": [r.ints() for _ in range(r.take("h"))],
            "OrderRewards": [r.ints() for _ in range(r.take("h"))]}


def read_spine(r):
    row = {"ID": r.i32()}
    for name in ("Path", "StaticPath", "Static2Path", "Idle", "active", "Appear", "Disappear"):
        row[name] = r.text()
    return row


def read_day(r):
    return {"ID": r.i32(), "DayRewards": [r.ints() for _ in range(r.take("h"))], "ServiceTarget": r.i32(),
            "OrderList": r.ints()}


def read_stamina_icon():
    with closing(openpyxl.load_workbook(OUT / "资源配置表.xlsx", read_only=True, data_only=True)) as book:
        rows = book["资源配置表"].values
        header = next(rows)
        kind, icon = header.index("Type"), header.index("Icon")
        matches = [row[icon] for row in rows if not row[0] and row[kind] == RESOURCES[STAMINA]]
    if len(matches) != 1 or not matches[0]:
        raise SystemExit("资源配置表[Type=体力].Icon 必须有且仅有一行且图标不能为空")
    return matches[0]


def write(name, sheet, header, rows):
    book = openpyxl.Workbook()
    page = book.active
    page.title = sheet
    for index, tag in enumerate(("##var", "##type", "##group", "##")):
        page.append([tag, *(column[index] for column in header)])
    for row in rows:
        page.append([None, *row])
    book.save(OUT / name)
    return len(rows)


def write_text(rows):
    """文本表的 Content 横跨 7 个语言列，表头合并方式与 通用/文本配置表.xlsx 一致。"""
    book = openpyxl.Workbook()
    page = book.active
    page.title = "棋子文本"
    page.append(["##var", "ID", "ArgNum", "##备注", "Content"])
    page.append(["##type", "int", "int", None, "array,string"])
    page.append(["##group"])
    page.append(["##", "文本ID", "参数数量", None, "内容是 string 数组类型，数组索引对应 LocalizationType 枚举"])
    page.append(["##", None, None, "棋子文本ID是5开头：50000000 + 来源文本 ID", "中国", "欧美"])
    for line in range(1, 5):
        page.merge_cells(start_row=line, start_column=5, end_row=line, end_column=11)
    for text_id, note, chinese, english in rows:
        # ArgNum 是文本里 {0}、{1}… 占位符的个数，运行时按它核对传入的参数。
        page.append([None, text_id, len(set(re.findall(r"\{\d+\}", chinese))) or None, note, chinese, english])
    book.save(OUT / "棋子文本表.xlsx")
    return len(rows)


def main(source):
    def load(name, read):
        return Reader(source / f"{name}.bytes").rows(read)

    items = load("ItemData", read_item)
    icons = dict(load("ItemResource", lambda r: (r.i32(), (r.text(), r.text())[0])))
    chinese = dict(load("Language", read_language)) | dict(load("LanguageCN", read_language))
    english = dict(load("LanguageEN", read_language))

    def imported(item):
        kind = item["ItemType1"]
        return (kind in (1, 4) or (kind, item["ItemType2"]) in EMITTERS
                or (kind == 8 and item["ItemTypeID"] >= 5 and item["ItemLevel"] <= 3))

    pieces = [item for item in items if imported(item)]
    ids = {item["ID"] for item in pieces}

    def known(piece_id, where):
        if piece_id not in ids:
            raise SystemExit(f"{where} 引用了未导入的棋子 {piece_id}")
        return piece_id

    chains = {item["ItemTypeID"] for item in pieces}
    emitter_chains = {item["ItemTypeID"] for item in pieces if (item["ItemType1"], item["ItemType2"]) in EMITTERS}
    source_problems, sourceless, sourced = [], [], 0

    def source_chain(item):
        nonlocal sourced
        piece_id, origin = item["ID"], item["OriginItemTypeIDId"]
        if not origin:
            return 0
        if origin == item["ItemTypeID"]:
            source_problems.append(f"棋子 {piece_id} 的来源链 {origin} 是自己的链")
        elif origin not in chains:
            source_problems.append(f"棋子 {piece_id} 的来源链 {origin} 不存在")
        elif origin in emitter_chains:
            sourced += 1
            return origin
        elif SOURCELESS.get(piece_id) == origin:
            sourceless.append(piece_id)
        else:
            source_problems.append(f"棋子 {piece_id} 的来源链 {origin} 没有发射器，且不在已知清单")
        return 0

    piece_rows, text_rows, cut, shop_prices, lower, details = [], [], [], {}, {}, {}
    for item in pieces:
        piece_id, kind = item["ID"], item["ItemType1"]
        emit_mode = EMITTERS.get((kind, item["ItemType2"]))
        emitter, resource = emit_mode is not None, kind == 4
        result = item["MergeGroup"][0][1] if item["MergeGroup"] else 0
        if result and result not in ids:
            cut.append(f"{piece_id}→{result}")
            result = 0
        if result:
            lower.setdefault(result, []).append(piece_id)
        if resource and item["ItemValue"][0][0] != item["ItemType2"]:
            raise SystemExit(f"资源棋子 {piece_id} 的 ItemValue 类型与 ItemType2 不一致")
        price = item["SellPrice"]
        diamond = next((value[1] for value in item["ItemValue"] if value and value[0] == DIAMOND), 0)
        shop_price = diamond if kind == PRODUCT and diamond >= MIN_SHOP_PRICE else 0
        if shop_price:
            shop_prices[piece_id] = shop_price
        drops = [(known(drop[0], f"棋子 {piece_id} 合成后掉落") if drop[0] else 0, drop[1],
                  1 if len(drop) > 2 and drop[2] > 0 else 0) for drop in item["AfterMergeDrop"]]
        bag = [(known(entry[0], f"棋子 {piece_id} 掉落袋"), entry[1]) for entry in item["DropItemPoint"]] if emitter else []
        depleted = item["DropItemLastID"] if emitter else 0
        texts = [TEXT_ID_BASE + item[key] for key in ("ItemTipsTitle", "ItemTipsDescription")]
        detail = TEXT_ID_BASE + item["ItemInfo"] if item["ItemInfo"] else None
        if detail:
            details.setdefault(detail, []).append(piece_id)
        piece_rows.append([
            piece_id, KINDS[kind],
            emit_mode, RESOURCES[item["ItemType2"]] if resource else None, item["ItemLevel"],
            item["ItemTypeID"], result or None, item["ItemValue"][0][1] if resource else 0, item["Cost"],
            "出售" if price > 0 else "删除" if price == 0 else "不可处置", max(price, 0), shop_price,
            ";".join(",".join(map(str, drop)) for drop in drops) or None,
            ";".join(",".join(map(str, entry)) for entry in bag) or None,
            item["NumberDropPerStack"] if emitter else 0, item["MaxStack"] if emitter else 0,
            item["StackRecharge"] if emitter else 0, item["SpeedUpCost"] if emitter else 0,
            known(depleted, f"棋子 {piece_id} 耗尽物") if depleted else None, *texts, icons[item["ResourceId"]],
            source_chain(item), detail])
        for text_id, note in zip(texts, ("名称", "说明")):
            source_id = text_id - TEXT_ID_BASE
            text_rows.append((text_id, f"棋子 {piece_id} {note}", chinese[source_id], english[source_id]))
    if source_problems:
        raise SystemExit("棋子生产来源链校验失败，未写任何表：\n" + "\n".join(source_problems))
    for text_id, owners in details.items():
        source_id = text_id - TEXT_ID_BASE
        text_rows.append((text_id, f"棋子 {'、'.join(map(str, owners))} 详情说明", chinese[source_id],
                          english[source_id]))
    text_rows = sorted(set(text_rows))

    statuses = load("ItemStatus", read_status)
    def state_row(row):
        # 来源表没有激活、处置、入包三列：只有普通格允许；普通格也总能交付订单。
        normal = row["ID"] == NORMAL
        can_activate = can_dispose = can_store = normal
        return [STATES[row["ID"]], row["CanMove"], row["CanMerge"], can_activate, can_dispose, can_store,
                row["CanDrag"], row["CanTarget"], row["CanSubmitOrder"] or normal,
                STATES[row["NextStatus"]] if row["NextStatus"] else None]

    state_rows = [state_row(row) for row in statuses]

    stamina_icon = read_stamina_icon()
    board_rows = []
    for cell in load("FirstBoard", read_board):
        reward = cell["Rewards"]
        if reward and reward[0] == 4:
            reward = []
        reward_icon = None
        if reward:
            reward_icon = stamina_icon if reward[0] == STAMINA else icons[reward[1]]
            kind = RESOURCES.get(reward[0])
            reward = f"{kind},0,{reward[2]}" if kind else f"棋子,{known(reward[0], '初始棋盘奖励')},{reward[2]}"
        board_rows.append([cell["ID"], *cell["PositionXY"], known(cell["Item_Id"], f"初始棋盘 {cell['ID']}"),
                           STATES[cell["Type"]], cell["Mask_UnlockLevel"] if cell["Type"] == DAY_MASK else 0,
                           reward or None, reward_icon])

    expand_rows = load("ItemBackpackExpandConfig", lambda r: [r.i32(), r.i32()])

    by_id = {item["ID"]: item for item in items}
    problems, filtered, experience = [], dict.fromkeys(DAY_REWARD_FILTERS.values(), 0), 0

    def keyed(table, read):
        # 先查重再建字典：重复 ID 不能让后一行悄悄覆盖前一行。
        result = {}
        for row in load(table, read):
            if row["ID"] in result:
                problems.append(f"{table} ID={row['ID']}：主键重复")
            else:
                result[row["ID"]] = row
        return result

    orders = keyed("OrderData", read_order)
    spines = keyed("SpineRes", read_spine)
    days = load("DayReward", read_day)
    role_ids = set()
    for order in orders.values():
        role = order["SpineResId"]
        if role <= 0:
            problems.append(f"OrderData ID={order['ID']} SpineResId={role}：角色 ID 必须是正整数")
        elif role not in spines:
            problems.append(f"OrderData ID={order['ID']} SpineResId={role}：SpineRes 中没有这个角色")
        else:
            role_ids.add(role)
    role_rows = []
    for role in sorted(role_ids):
        spine = spines[role]
        for field in ("Path", "Idle", "active"):
            if not spine[field]:
                problems.append(f"SpineRes ID={role} {field}：不能为空")
        role_rows.append([role, Path(spine["Path"]).stem, spine["Idle"], spine["active"]])

    def rewards(entries, where):
        result = []
        for reward_id, count in entries:
            if reward_id in RESOURCES:
                result.append(f"{RESOURCES[reward_id]},0,{count}")
            elif reward_id in ids:
                result.append(f"棋子,{reward_id},{count}")
            else:
                problems.append(f"{where} 的奖励引用了第 1 批之外的棋子 {reward_id}")
        return ";".join(result) or None

    order_rows, day_rows, used = [], [], []
    for day in days:
        kept = []
        for reward in day["DayRewards"]:
            item = by_id.get(reward[0])
            name = item and (DAY_REWARD_FILTERS.get((item["ItemType1"], item["ItemType2"]))
                             or DAY_REWARD_FILTERS.get((item["ItemType1"], None)))
            if name:
                filtered[name] += 1
            else:
                kept.append(reward)
        for order_id in day["OrderList"]:
            if order_id in orders:
                used.append(order_id)
            else:
                problems.append(f"日奖励第 {day['ID']} 天引用了不存在的订单 {order_id}")
        day_rows.append([day["ID"], rewards(kept, f"日奖励第 {day['ID']} 天"), ";".join(map(str, day["OrderList"]))])
    for order_id in dict.fromkeys(used):
        order = orders[order_id]
        for piece_id, _ in order["OrderRequirements"]:
            if piece_id not in ids:
                problems.append(f"订单 {order_id} 的需求引用了第 1 批之外的棋子 {piece_id}")
        granted = [reward for reward in order["OrderRewards"] if reward[0] != EXPERIENCE]
        experience += len(order["OrderRewards"]) - len(granted)
        order_rows.append([order_id, ";".join(f"{piece_id},{count}" for piece_id, count in order["OrderRequirements"]),
                           rewards(granted, f"订单 {order_id}"), order["SpineResId"]])
    if problems:
        raise SystemExit("订单、订单角色与日奖励引用校验失败，未写任何表：\n" + "\n".join(problems))

    OUT.mkdir(parents=True, exist_ok=True)
    piece = "int#ref=TbMergePieceConfig?"
    counts = {
        "棋子表": write("棋子配置表.xlsx", "棋子配置表", [
            ("Id", "int", None, "棋子 ID"),
            ("Kind", "MergePieceKind", None, "类型"),
            ("EmitMode", "MergeEmitMode?", None, "发射方式：发射器必填，其余留空"),
            ("ResourceType", "MergeRewardType?", None, "资源类型：资源棋子必填体力、金币或钻石，其余留空"),
            ("Level", "int#range=[1,]", None, "等级"),
            ("ChainId", "int#range=[1,]", None, "链 ID"),
            ("MergeResultId", piece, None, "两个本棋子合成的结果，空为链顶"),
            ("ResourceValue", "int#range=[0,]", None, "资源收取值，只对资源棋子有效"),
            ("BubbleReleasePrice", "int#range=[0,]", None, "气泡释放价（钻石），释放时最低收 1"),
            ("Disposal", "MergeDisposal", None, "处置方式"),
            ("SellPrice", "int#range=[0,]", None, "售价（金币），只在出售时有效"),
            ("ShopDiamondPrice", "int#range=[0,]", None, "商城货架售价（钻石），0 为不上架；低于 2 的不上架"),
            ("AfterMergeDrops", "(list#sep=;),MergeDropWeight", None,
             "合成出本棋子后的掉落：棋子,权重,是否气泡（0 或 1）；棋子 0 为不掉落"),
            ("DropBag", "(list#sep=;),MergeBagEntry", None, "掉落袋：棋子,数量"),
            ("UsesPerLayer", "int#range=[0,]", None, "每层次数"),
            ("Layers", "int#range=[0,]", None, "层数"),
            ("ChargeSeconds", "int#range=[0,]", None, "每层充能秒数"),
            ("SkipChargeFactor", "int#range=[0,]", None, "跳过充能系数（钻石 / 一个充能周期）"),
            ("DepletedPieceId", piece, None, "次数耗尽后变成的棋子，空为保留"),
            ("NameTextId", "int#ref=TbTextConfig", None, "名称文本 ID"),
            ("DescTextId", "int#ref=TbTextConfig", None, "说明文本 ID"),
            ("Icon", "string", "c", "图标资源地址（UIRaw/Atlas/MergePiece 下的文件名）"),
            ("SourceChainId", "int", "c", "生产来源链：含发射器的链 ID，0 为没有（合成链详情页；导入脚本校验）"),
            ("DetailTextId", "int#ref=TbTextConfig?", "c", "详情说明文本 ID，空为没有（合成链详情页，只有资源棋子有）"),
        ], piece_rows),
        "棋子文本": write_text(text_rows),
        "格子状态表": write("格子状态配置表.xlsx", "格子状态配置表", [
            ("State", "MergeCellState", None, "格子状态"),
            ("CanMove", "bool", None, "其中的棋子可被移动或交换"),
            ("CanMerge", "bool", None, "可参与合成"),
            ("CanActivate", "bool", None, "可激活：点击发射、跳过充能、收取资源"),
            ("CanDispose", "bool", None, "可处置：出售、删除"),
            ("CanStore", "bool", None, "可入包"),
            ("CanDrag", "bool", None, "可拖起"),
            ("CanTarget", "bool", None, "可作为拖拽目标"),
            ("CanSubmitOrder", "bool", None, "其中的棋子可交付订单"),
            ("NextState", "MergeCellState?", None, "解开或转化后的状态，空为不转化"),
        ], state_rows),
        "初始棋盘表": write("初始棋盘配置表.xlsx", "初始棋盘配置表", [
            ("Id", "int", None, "格子序号"),
            ("X", "int#range=[0,]", None, "列，从 0 起"),
            ("Y", "int#range=[0,]", None, "行，从 0 起"),
            ("PieceId", piece, None, "初始棋子，空为没有棋子"),
            ("State", "MergeCellState", None, "初始状态"),
            ("UnlockDay", "int#range=[0,]", None, "经营日遮罩解开的经营日，其余状态填 0"),
            ("Rewards", "(list#sep=;),MergeReward", None, "奖励遮罩解开时的奖励：类型,棋子 ID,数量"),
            ("RewardIcon", "string", "c", "奖励遮罩格显示的图标资源地址，没有奖励为空"),
        ], board_rows),
        "背包扩容表": write("背包扩容配置表.xlsx", "背包扩容配置表", [
            ("Slots", "int", None, "扩容后的格数"),
            ("DiamondPrice", "int#range=[0,]", None, "扩到该格数的钻石价"),
        ], expand_rows),
        "订单表": write("订单配置表.xlsx", "订单配置表", [
            ("Id", "int", None, "订单 ID"),
            ("Requirements", "(list#sep=;),MergeOrderRequirement", None, "需求：棋子,数量；1–2 项"),
            ("Rewards", "(list#sep=;),MergeReward", None, "交付奖励：类型,棋子 ID,数量"),
            ("SpineResId", "int#ref=TbMergeOrderRoleConfig#range=[1,]", "c", "订单角色 ID（来源 OrderData.SpineResId，订单卡顾客 Spine）"),
        ], order_rows),
        "订单角色表": write("订单角色配置表.xlsx", "订单角色配置表", [
            ("Id", "int#range=[1,]", "c", "角色 ID（来源 SpineRes.ID，缺号不补）"),
            ("SkeletonData", "string!", "c", "骨骼数据资源地址（SkeletonDataAsset 文件名）"),
            ("IdleAnimation", "string!", "c", "待机动作名，循环播放"),
            ("FeedbackAnimation", "string!", "c", "反馈动作名：订单凑齐、有效交付时各从头播一次"),
        ], role_rows),
        "日奖励表": write("日奖励配置表.xlsx", "日奖励配置表", [
            ("Day", "int#range=[1,]", None, "经营日，从 1 起连续"),
            ("Rewards", "(list#sep=;),MergeReward", None, "领取日奖励时发放：类型,棋子 ID,数量"),
            ("OrderIds", "(list#sep=;),int#ref=TbMergeOrderConfig", None, "当天的订单序列"),
        ], day_rows),
    }
    print(f"来源棋子 {len(items)} 行，过滤掉 {len(items) - len(pieces)} 行")
    for name, count in counts.items():
        print(f"{name}：{count} 行")
    print("置空的合成结果：" + "、".join(cut))
    needed = sorted({piece_id for row in order_rows for piece_id, _ in
                     (map(int, need.split(",")) for need in row[1].split(";"))})
    unsold = [piece_id for piece_id in needed if piece_id not in shop_prices]
    unsold_lower = [f"{piece_id}←{source}" for piece_id in needed for source in lower.get(piece_id, [])
                    if source not in shop_prices]
    print(f"商城钻石价：导入 {len(shop_prices)} 个棋子；兜底池 "
          + "、".join(f"{piece_id}={shop_prices.get(piece_id, 0)}" for piece_id in SHELF_FALLBACK_POOL)
          + "；资源棋子带价：" + ("、".join(str(i) for i in shop_prices if by_id[i]["ItemType1"] == 4) or "无"))
    print(f"订单需求 {len(needed)} 种棋子，不可售：{'、'.join(map(str, unsold)) or '无'}；"
          f"低一级不可售：{'、'.join(unsold_lower) or '无'}；"
          f"合成结果被多颗棋子共用：{'、'.join(f'{k}←{v}' for k, v in lower.items() if len(v) > 1) or '无'}")
    print(f"生产来源链：有来源 {sourced} 行；来源链没有发射器而置 0 的 {len(sourceless)} 行："
          + "、".join(map(str, sourceless)))
    print(f"详情说明：{sum(map(len, details.values()))} 行棋子有值，共 {len(details)} 段文本")
    print(f"来源订单 {len(orders)} 行，未被日奖励引用而不导入 {len(orders) - len(order_rows)} 行；"
          f"剔除经验奖励 {experience} 条")
    placed = Counter(row[3] for row in order_rows)
    print("订单角色投放：" + "、".join(f"{row[0]}={placed[row[0]]}" for row in role_rows)
          + "；未投放：" + ("、".join(str(row[0]) for row in role_rows if not placed[row[0]]) or "无"))
    print(f"来源日奖励 {sum(len(day['DayRewards']) for day in days)} 条，过滤："
          + "、".join(f"{name} {count}" for name, count in filtered.items()))


if __name__ == "__main__":
    main(Path(sys.argv[1]))
