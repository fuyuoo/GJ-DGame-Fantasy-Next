using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.SharedGameplay
{
    /// <summary>订单保留还缺的一件棋子。</summary>
    public readonly struct MergeMissingPiece
    {
        public int PieceId { get; }
        public int OrderId { get; }

        internal MergeMissingPiece(int pieceId, int orderId)
        {
            PieceId = pieceId;
            OrderId = orderId;
        }
    }

    /// <summary>订单保留，由 <see cref="MergeOrders.Reserve"/> 给出。各列表按分配先后排列。</summary>
    public sealed class MergeOrderReservation
    {
        /// <summary>留给在场订单的格子下标。</summary>
        public IReadOnlyList<int> Cells { get; }
        /// <summary>留给在场订单的背包下标。</summary>
        public IReadOnlyList<int> BackpackSlots { get; }
        /// <summary>在场订单还缺的棋子，每缺一件一条。</summary>
        public IReadOnlyList<MergeMissingPiece> Missing { get; }

        internal MergeOrderReservation(IReadOnlyList<int> cells, IReadOnlyList<int> backpackSlots,
            IReadOnlyList<MergeMissingPiece> missing)
        {
            Cells = cells;
            BackpackSlots = backpackSlots;
            Missing = missing;
        }
    }

    /// <summary>订单规则的查询：哪些订单在场、当前需求、交付金币、留给订单的棋子。都只读状态。</summary>
    public static class MergeOrders
    {
        /// <summary>
        /// 在场订单在当天订单序列里的下标，从小到大：当天未完成、没有前置订单或前置订单已完成的，
        /// 取前 <see cref="MergeSettings.ActiveOrderLimit"/> 张。其余未完成的是候场订单。
        /// </summary>
        public static IReadOnlyList<int> Active(MergeRules rules, IMergeQuery state) => Active(rules, state.Day, state.OrderDone);

        /// <summary>同 <see cref="Active(MergeRules, IMergeQuery)"/>，经营日和各单是否完成由调用方给出：界面按已经播完的完成情况显示订单栏。</summary>
        public static IReadOnlyList<int> Active(MergeRules rules, int day, IReadOnlyList<bool> done)
        {
            var orderIds = rules.Days[day - 1].OrderIds;
            var finished = new HashSet<int>();
            for (int i = 0; i < orderIds.Count; i++)
            {
                if (done[i])
                    finished.Add(orderIds[i]);
            }

            var active = new List<int>();
            for (int i = 0; i < orderIds.Count && active.Count < rules.Settings.ActiveOrderLimit; i++)
            {
                int after = rules.Orders[orderIds[i]].AfterOrderId;
                if (!done[i] && (after == 0 || finished.Contains(after)))
                    active.Add(i);
            }
            return active;
        }

        /// <summary>
        /// 订单的当前需求：可变需求的第一项换成进入当天时定下的棋子，数量不变；其余同订单表。
        /// 不在当天序列里的订单给出订单表的需求。
        /// </summary>
        public static IReadOnlyList<PieceCount> Needs(MergeRules rules, IMergeQuery state, int orderId)
        {
            var needs = rules.Orders[orderId].Requirements;
            int index = IndexOf(rules, state, orderId);
            int first = index < 0 ? 0 : state.OrderFirstNeeds[index];
            if (first == 0)
                return needs;

            var current = needs.ToArray();
            current[0] = new PieceCount(first, needs[0].Count);
            return current;
        }

        /// <summary>交付订单得到的金币：当前需求各项“数量 × 2^(等级 − 1)”相加，再乘 <see cref="MergeSettings.OrderGoldPerLevelOne"/>。</summary>
        public static int Gold(MergeRules rules, IMergeQuery state, int orderId)
        {
            long units = 0;
            foreach (var need in Needs(rules, state, orderId))
            {
                long unit = need.Count;
                for (int level = 1; level < rules.Pieces[need.PieceId].Level; level++)
                    unit = checked(unit * 2);
                units = checked(units + unit);
            }
            return checked((int)(units * rules.Settings.OrderGoldPerLevelOne));
        }

        /// <summary>交付订单得到的全部奖励，按发放顺序：先是 <see cref="Gold"/>（为 0 时没有），再是订单表的额外奖励。</summary>
        public static IReadOnlyList<RewardEntry> Rewards(MergeRules rules, IMergeQuery state, int orderId)
        {
            var rewards = new List<RewardEntry>();
            int gold = Gold(rules, state, orderId);
            if (gold > 0)
                rewards.Add(new RewardEntry(RewardType.Gold, 0, gold));
            rewards.AddRange(rules.Orders[orderId].Rewards);
            return rewards;
        }

        /// <summary>
        /// 订单保留：按在场订单、需求、逐件的顺序分配，每件先取棋盘上可交付的格子（按 X、再按 Y），再取背包（下标从小到大），
        /// 同一件只分一次；都没有时记为缺件。
        /// </summary>
        public static MergeOrderReservation Reserve(MergeRules rules, IMergeQuery state) =>
            Reserve(rules, state, state.Cells, state.States);

        /// <summary>
        /// 同 <see cref="Reserve(MergeRules, IMergeQuery)"/>，棋盘换成 <paramref name="cells"/> 和 <paramref name="states"/>
        /// （道具逐轮推演时的虚拟棋盘），订单和背包仍取 <paramref name="state"/>。
        /// </summary>
        /// <param name="cellOrder">棋盘上取格子的先后，每格恰好出现一次；为 null 时按 X、再按 Y。</param>
        public static MergeOrderReservation Reserve(MergeRules rules, IMergeQuery state, IReadOnlyList<int> cells,
            IReadOnlyList<CellState> states, IReadOnlyList<int> cellOrder = null)
        {
            var reserved = new List<int>();
            var slots = new List<int>();
            var missing = new List<MergeMissingPiece>();
            var orderIds = rules.Days[state.Day - 1].OrderIds;
            foreach (int index in Active(rules, state))
            {
                foreach (var need in Needs(rules, state, orderIds[index]))
                {
                    for (int i = 0; i < need.Count; i++)
                    {
                        int cell = FreeCell(rules, state.Width, cells, states, cellOrder, need.PieceId, reserved);
                        int slot = cell < 0 ? FreeSlot(state, need.PieceId, slots) : -1;
                        if (cell >= 0)
                            reserved.Add(cell);
                        else if (slot >= 0)
                            slots.Add(slot);
                        else
                            missing.Add(new MergeMissingPiece(need.PieceId, orderIds[index]));
                    }
                }
            }
            return new MergeOrderReservation(reserved, slots, missing);
        }

        /// <summary>订单在当天订单序列里的下标，不在时为 -1。同一天订单 ID 不重复，由规则配置校验保证。</summary>
        internal static int IndexOf(MergeRules rules, IMergeQuery state, int orderId)
        {
            var orderIds = rules.Days[state.Day - 1].OrderIds;
            for (int i = 0; i < orderIds.Count; i++)
            {
                if (orderIds[i] == orderId)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// 装入 <see cref="MergeState.Day"/> 的订单：都未完成；可变需求取候选里第一个玩家持有的棋子
        /// （棋盘上可交付的格子加背包，不含临时奖励仓），都没有取最后一个。换天时在发日奖励和解遮罩之前调用。
        /// </summary>
        internal static void Load(MergeRules rules, MergeState state)
        {
            var orderIds = rules.Days[state.Day - 1].OrderIds;
            state.OrderDone = new bool[orderIds.Count];
            state.OrderFirstNeeds = new int[orderIds.Count];
            for (int i = 0; i < orderIds.Count; i++)
            {
                foreach (int choice in rules.Orders[orderIds[i]].FirstNeedChoices)
                {
                    state.OrderFirstNeeds[i] = choice;
                    if (FreeCell(rules, state.Width, state.Pieces, state.States, null, choice, Array.Empty<int>()) >= 0 ||
                        state.Backpack.Contains(choice))
                        break;
                }
            }
        }

        /// <summary>存档里的订单与当天配置对得上：数量相同，有候选的订单定下了其中一个，没有候选的为 0。</summary>
        internal static bool IsValid(MergeRules rules, MergeState state)
        {
            var orderIds = rules.Days[state.Day - 1].OrderIds;
            if (state.OrderDone.Length != orderIds.Count)
                return false;
            for (int i = 0; i < orderIds.Count; i++)
            {
                var choices = rules.Orders[orderIds[i]].FirstNeedChoices;
                int first = state.OrderFirstNeeds[i];
                if (choices.Count == 0 ? first != 0 : !choices.Contains(first))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 第一个放着该棋子、可交付、不在 <paramref name="used"/> 里的格子，没有返回 -1。
        /// 先后按 <paramref name="cellOrder"/>，为 null 时按 X、再按 Y。
        /// </summary>
        private static int FreeCell(MergeRules rules, int width, IReadOnlyList<int> cells, IReadOnlyList<CellState> states,
            IReadOnlyList<int> cellOrder, int pieceId, IReadOnlyList<int> used)
        {
            int height = cells.Count / width;
            for (int i = 0; i < cells.Count; i++)
            {
                int cell = cellOrder == null ? i % height * width + i / height : cellOrder[i];
                if (cells[cell] == pieceId && !used.Contains(cell) &&
                    MergeCellAccess.Allows(rules, states[cell], CellAction.SubmitOrder))
                    return cell;
            }
            return -1;
        }

        private static int FreeSlot(IMergeQuery state, int pieceId, IReadOnlyList<int> used)
        {
            for (int slot = 0; slot < state.Backpack.Count; slot++)
            {
                if (state.Backpack[slot] == pieceId && !used.Contains(slot))
                    return slot;
            }
            return -1;
        }
    }
}
