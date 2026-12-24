"""只读比对：订单、日奖励、初始棋盘与棋子的商城价、中文说明和策划先行版配置逐项一致（spec #553 V1）。

用法（仓库根目录）：
    python -X utf8 GameConfig/Tools/check_planner_content.py <策划版目录>

策划版目录是含 `config/` 的那一层：第 1～4 天和初始棋盘取 `config/unity.json`，第 5、6 天取 `config/rhythm.json`。
比对每天的单数、订单顺序、需求、角色、追加单、可变需求、交付奖励、日奖励和 63 格初始棋盘，并核对订单角色都在订单角色表里。
棋子的商城价：策划版的货架不卖 1 级棋子（`src/model.js` 的 `shelf`），本工程只看价格，所以 1 级应为 0，其余等于策划版。
没有差异时退出码 0；有差异时逐条列出，退出码 1。
"""
import json
import sys
from contextlib import closing
from pathlib import Path

import openpyxl

TABLES = Path(__file__).resolve().parents[1] / "Datas" / "二合"
STATES = {1: "空格", 2: "普通格", 3: "气泡格", 4: "半遮罩格", 5: "经营日遮罩", 6: "普通遮罩", 7: "奖励遮罩"}
# 策划版把这张单的候选写死在 src/model.js 的换天规则里，配置里没有。
CODED_CHOICES = {30051: [1003, 303]}


def rows(name):
    with closing(openpyxl.load_workbook(TABLES / f"{name}.xlsx", read_only=True, data_only=True)) as book:
        values = list(book[name].values)
    header = values[0]
    return [dict(zip(header, row)) for row in values if not row[0] and any(value is not None for value in row)]


def split(text):
    """「类型,棋子,数量;…」→ 列表，数字转成整数。"""
    return [[int(part) if part.lstrip("-").isdigit() else part for part in item.split(",")]
            for item in str(text or "").split(";") if item]


def main(planner):
    unity = json.loads((planner / "config/unity.json").read_text("utf8"))
    days = unity["days"] + json.loads((planner / "config/rhythm.json").read_text("utf8"))
    orders = {row["Id"]: row for row in rows("订单配置表")}
    rewards = {row["Day"]: row for row in rows("日奖励配置表")}
    roles = {row["Id"] for row in rows("订单角色配置表")}
    board = {(row["X"], row["Y"]): row for row in rows("初始棋盘配置表")}
    problems = []

    def same(where, table, wanted):
        if table != wanted:
            problems.append(f"{where}：表 {table}，策划版 {wanted}")

    same("经营日", list(rewards), [day["day"] for day in days])
    same("订单表的订单", sorted(orders), sorted(order["id"] for day in days for order in day["orders"]))
    for day in days:
        row = rewards.get(day["day"], {})
        same(f"第 {day['day']} 天订单序列", [item for item, in split(row.get("OrderIds"))], [order["id"] for order in day["orders"]])
        same(f"第 {day['day']} 天日奖励", split(row.get("Rewards")), day["rewards"])
        for order in day["orders"]:
            row = orders.get(order["id"], {})
            where = f"订单 {order['id']} "
            same(where + "需求", split(row.get("Requirements")), order["need"])
            same(where + "交付奖励", split(row.get("Rewards")), order["rewards"])
            same(where + "角色", row.get("SpineResId"), order["role"])
            same(where + "追加单前置", row.get("AfterOrderId"), order.get("afterOrder"))
            same(where + "可变需求候选", [item for item, in split(row.get("FirstNeedChoices"))],
                 order.get("bagChoices") or CODED_CHOICES.get(order["id"], []))
            if row.get("SpineResId") not in roles:
                problems.append(f"{where}角色 {row.get('SpineResId')} 不在订单角色表")
    same("初始棋盘格数", len(board), len(unity["cells"]))
    for index, cell in enumerate(unity["cells"]):
        position = (index % unity["width"], index // unity["width"])
        row = board.get(position, {})
        same(f"初始棋盘 {position}",
             [row.get("PieceId"), row.get("State"), row.get("UnlockDay"), split(row.get("Rewards")), row.get("RewardIcon")],
             [cell["id"], STATES[cell["state"]], cell["day"], cell["reward"], cell["icon"]])

    pieces = {row["Id"]: row for row in rows("棋子配置表")}
    with closing(openpyxl.load_workbook(TABLES / "棋子文本表.xlsx", read_only=True, data_only=True)) as book:
        texts = {row[1]: row[4] for sheet in book.worksheets for row in sheet.values if isinstance(row[1], int)}
    for piece in unity["pieces"].values():
        row = pieces.get(piece["id"], {})
        same(f"棋子 {piece['id']} 商城价", row.get("ShopDiamondPrice"), piece["shop"] if piece["level"] >= 2 else 0)
        same(f"棋子 {piece['id']} 说明", texts.get(row.get("DescTextId")), piece["desc"])

    for problem in problems:
        print(problem)
    print(f"比对 {len(days)} 天、{sum(len(day['orders']) for day in days)} 单、{len(unity['cells'])} 格初始棋盘、"
          f"{len(unity['pieces'])} 个棋子的商城价和说明，差异 {len(problems)} 条")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(Path(sys.argv[1])))
