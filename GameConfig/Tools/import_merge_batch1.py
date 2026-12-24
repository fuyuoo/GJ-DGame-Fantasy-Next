"""从来源工程导入二合配置（spec #4「配置」节、#312），重写 GameConfig/Datas/二合/ 下仍跟随来源工程的三张表。

用法（仓库根目录）：
    python -X utf8 GameConfig/Tools/import_merge_batch1.py <来源工程>/Assets/GameResource/Tables

只写源表，不导表；表、Bean、枚举的登记在 Datas/Defines/ 手工维护。导入后走
`python .agents/scripts/workflow.py luban preview` → 审批 → `apply`。

重写范围：格子状态配置表、背包扩容配置表、订单角色配置表，每次运行整表重写。
其余表手工维护，本脚本不写：
- 订单配置表、日奖励配置表、初始棋盘配置表：内容照策划先行版（spec #553），改后用
  `GameConfig/Tools/check_planner_content.py` 比对。
- 棋子配置表、棋子文本表：直接在表里增改（spec #553）。
- 界面文本表、GameConfig杂项配置表、资源配置表。

过滤、映射和修正规则
- 格子状态表（来源 ItemStatus）：导入 7 行的移动、合成、拖拽、作为目标开关和下一状态；
  普通格的交付订单开关修正为可交付；可激活、可处置、可入包三列只有普通格为 true（来源 CanTap 沿用“可选中”
  的含义，7 行全为 true，不导入）；CanMatchOrder、CanUnlockMask_Level 不导入。
- 背包扩容表（来源 ItemBackpackExpandConfig）：24 行全部导入，键为扩容后的格数。
- 订单角色表（来源 SpineRes，spec #312，整表只导客户端）：导入来源 OrderData 全部行引用的角色，含当前订单未投放的；
  来源缺号（9）不补。骨骼数据地址取 Path 的文件名（本工程收集目录按文件名寻址），待机动作取 Idle，反馈动作取 active。
- 引用校验：OrderData、SpineRes 的 ID 不能重复；来源订单角色必须是正整数且在 SpineRes 中存在，角色的 Path、Idle、active
  不能为空；本工程订单配置表用到的角色都要在导入的角色里。不满足时列出全部问题并停止，不写任何表、不静默剔除。
"""
import struct
import sys
from collections import Counter
from contextlib import closing
from pathlib import Path

import openpyxl

OUT = Path(__file__).resolve().parents[1] / "Datas" / "二合"
STATES = {1: "空格", 2: "普通格", 3: "气泡格", 4: "半遮罩格", 5: "经营日遮罩", 6: "普通遮罩", 7: "奖励遮罩"}
NORMAL = 2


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


def read_status(r):
    row = {"ID": r.i32(), "CanMove": r.i32() != 0}
    for name in ("CanMerge", "CanTap", "CanDrag", "CanTarget", "CanUnlockMask_Level", "CanMatchOrder",
                 "CanSubmitOrder"):
        row[name] = r.flag()
    row["NextStatus"] = r.i32()
    return row


def read_language(r):
    """来源文本表的一行；棋盘反馈导入脚本（import_board_feedback.py）也用。"""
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


def placed_roles():
    """本工程订单配置表里每张订单的（订单 ID, 角色 ID）。"""
    with closing(openpyxl.load_workbook(OUT / "订单配置表.xlsx", read_only=True, data_only=True)) as book:
        rows = book["订单配置表"].values
        header = next(rows)
        order, role = header.index("Id"), header.index("SpineResId")
        return [(row[order], row[role]) for row in rows if not row[0] and row[order] is not None]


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


def main(source):
    def load(name, read):
        return Reader(source / f"{name}.bytes").rows(read)

    def state_row(row):
        # 来源表没有激活、处置、入包三列：只有普通格允许；普通格也总能交付订单。
        normal = row["ID"] == NORMAL
        can_activate = can_dispose = can_store = normal
        return [STATES[row["ID"]], row["CanMove"], row["CanMerge"], can_activate, can_dispose, can_store,
                row["CanDrag"], row["CanTarget"], row["CanSubmitOrder"] or normal,
                STATES[row["NextStatus"]] if row["NextStatus"] else None]

    state_rows = [state_row(row) for row in load("ItemStatus", read_status)]
    expand_rows = load("ItemBackpackExpandConfig", lambda r: [r.i32(), r.i32()])

    problems = []

    def keyed(table, read):
        # 先查重再建字典：重复 ID 不能让后一行悄悄覆盖前一行。
        result = {}
        for row in load(table, read):
            if row["ID"] in result:
                problems.append(f"{table} ID={row['ID']}：主键重复")
            else:
                result[row["ID"]] = row
        return result

    spines = keyed("SpineRes", read_spine)
    role_ids = set()
    for order in keyed("OrderData", read_order).values():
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
    placed = placed_roles()
    for order_id, role in placed:
        if role not in role_ids:
            problems.append(f"订单配置表 Id={order_id} SpineResId={role}：不在导入的角色里")
    if problems:
        raise SystemExit("订单角色引用校验失败，未写任何表：\n" + "\n".join(problems))

    counts = {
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
        "背包扩容表": write("背包扩容配置表.xlsx", "背包扩容配置表", [
            ("Slots", "int", None, "扩容后的格数"),
            ("DiamondPrice", "int#range=[0,]", None, "扩到该格数的钻石价"),
        ], expand_rows),
        "订单角色表": write("订单角色配置表.xlsx", "订单角色配置表", [
            ("Id", "int#range=[1,]", "c", "角色 ID（来源 SpineRes.ID，缺号不补）"),
            ("SkeletonData", "string!", "c", "骨骼数据资源地址（SkeletonDataAsset 文件名）"),
            ("IdleAnimation", "string!", "c", "待机动作名，循环播放"),
            ("FeedbackAnimation", "string!", "c", "反馈动作名：订单凑齐、有效交付时各从头播一次"),
        ], role_rows),
    }
    for name, count in counts.items():
        print(f"{name}：{count} 行")
    used = Counter(role for _, role in placed)
    print("订单角色投放：" + "、".join(f"{row[0]}={used[row[0]]}" for row in role_rows)
          + "；未投放：" + ("、".join(str(row[0]) for row in role_rows if not used[row[0]]) or "无"))


if __name__ == "__main__":
    main(Path(sys.argv[1]))
