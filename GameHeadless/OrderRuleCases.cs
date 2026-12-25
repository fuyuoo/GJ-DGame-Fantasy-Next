using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// spec #553「订单规则」的固定用例：在场与候场、追加单、可变需求、按等级算金币、订单保留。受控配置，预期手工推导。
/// 状态行同 <see cref="OrderCases"/>。受控棋子表：1→2→3 一条链（1、2、3 级），5、6 各自一条链、都是 1 级。背包 4 格。
/// 受控订单表：
/// 11 要 1×1；12 要 1×1；13 要 1×1；14 要 5×1；21 要 1×1；22 要 5×1，前置 21；23 要 6×1；
/// 31 要 3×2 和 1×1，第一项候选 2、5、6；41 要 3×2 和 1×1；42 要 2×1，额外给 3 钻石；
/// 51 要 1×2；52 要 1×1 和 5×1；53 要 6×1。
/// 每个用例的在场上限、经营日写在用例里。
/// </summary>
internal static class OrderRuleCases
{
    public static FixedCase[] Run() => [ActiveWindow(), After(), FirstNeed(), GoldByLevel(), Reservation()];

    /// <summary>
    /// 当天 11、12、13、14，上限 2 和 3：候场单棋子齐也不能交付、不扣棋子；交付后按配置顺序补位，不是谁先交付补谁的位置。
    /// </summary>
    private static FixedCase ActiveWindow()
    {
        const string board = "1N 1N 1N 5N";
        var two = new Script(Rules(2, board, [[11, 12, 13, 14], [11]], limit: 2));
        two.Active();
        two.Do(MergeCommand.DeliverOrder(13));
        foreach (int order in new[] { 12, 11, 13, 14 })
        {
            two.Do(MergeCommand.DeliverOrder(order));
            two.Active();
        }
        var three = new Script(Rules(2, board, [[11, 12, 13, 14], [11]], limit: 3));
        three.Active();
        three.Do(MergeCommand.DeliverOrder(14));
        three.Do(MergeCommand.DeliverOrder(13));
        three.Active();
        three.Do(MergeCommand.DeliverOrder(13));
        three.Do(MergeCommand.DeliverOrder(99));
        const string after = "[0E 1N 1N 5N] 100/101/100 depot[] bag[] day1 orders[0010]";
        return two.Case("order-active-window", three,
            "active [11,12]",
            "OrderNotActive [1N 1N 1N 5N] 100/100/100 depot[] bag[] day1 orders[0000]",
            "None [0E 1N 1N 5N] 100/101/100 depot[] bag[] day1 orders[0100] " +
            "Deliver 1 from 0 to #12; Order #12 done at 1; Res Gold+1 from -1",
            "active [11,13]",
            "None [0E 1N 0E 5N] 100/102/100 depot[] bag[] day1 orders[1100] " +
            "Deliver 1 from 2 to #11; Order #11 done at 0; Res Gold+1 from -1",
            "active [13,14]",
            "None [0E 0E 0E 5N] 100/103/100 depot[] bag[] day1 orders[1110] " +
            "Deliver 1 from 1 to #13; Order #13 done at 2; Res Gold+1 from -1",
            "active [14]",
            "None [0E 0E 0E 0E] 100/104/100 depot[] bag[] day1 orders[1111] ready " +
            "Deliver 5 from 3 to #14; Order #14 done at 3; Res Gold+1 from -1; DayReady 1",
            "active []",
            "active [11,12,13]",
            "OrderNotActive [1N 1N 1N 5N] 100/100/100 depot[] bag[] day1 orders[0000]",
            $"None {after} Deliver 1 from 0 to #13; Order #13 done at 2; Res Gold+1 from -1",
            "active [11,12,14]",
            $"OrderCompleted {after}",
            $"OrderNotFound {after}");
    }

    /// <summary>
    /// 当天 21、22（21 之后）、23：22 一开始不在场、交付被拒，但占着当天总数。交完 21、23 只剩 22 时还不能领取；
    /// 22 进场、交付后才可领取。第二局上限 1：21 完成后 22 按配置顺序排在 23 前面。
    /// </summary>
    private static FixedCase After()
    {
        const string board = "1N 5N 6N 0E";
        var script = new Script(Rules(2, board, [[21, 22, 23], [11]]));
        script.Active();
        script.Do(MergeCommand.DeliverOrder(22));
        script.Do(MergeCommand.DeliverOrder(23));
        script.Active();
        script.Do(MergeCommand.DeliverOrder(21));
        script.Active();
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.DeliverOrder(22));
        script.Do(MergeCommand.ClaimDayReward());
        var one = new Script(Rules(2, board, [[21, 22, 23]], limit: 1));
        one.Active();
        one.Setup(1001, MergeCommand.DeliverOrder(21), 1);
        one.Active();
        const string onlyAfterLeft = "[0E 5N 0E 0E] 100/102/100 depot[] bag[] day1 orders[101]";
        return script.Case("order-after", one,
            "active [21,23]",
            "OrderNotActive [1N 5N 6N 0E] 100/100/100 depot[] bag[] day1 orders[000]",
            "None [1N 5N 0E 0E] 100/101/100 depot[] bag[] day1 orders[001] " +
            "Deliver 6 from 2 to #23; Order #23 done at 2; Res Gold+1 from -1",
            "active [21]",
            $"None {onlyAfterLeft} Deliver 1 from 0 to #21; Order #21 done at 0; Res Gold+1 from -1",
            "active [22]",
            $"DayRewardNotReady {onlyAfterLeft}",
            "None [0E 0E 0E 0E] 100/103/100 depot[] bag[] day1 orders[111] ready " +
            "Deliver 5 from 1 to #22; Order #22 done at 1; Res Gold+1 from -1; DayReady 1",
            "None [0E 0E 0E 0E] 100/103/100 depot[] bag[] day2 orders[0] Day 1>2",
            "active [21]",
            "active [22]");
    }

    /// <summary>
    /// 第 2 天的 31 候选 2、5、6，换天时定：棋盘上有 2 也有 5 取 2；只有背包里有 5 取 5；都没有取 6
    /// （气泡、半遮罩里的 2 和临时奖励仓里的 2 都不算，仓里的 2 是这次领取发的日奖励）。数量用订单表的 2，第二项不变。
    /// 定下后删掉棋盘上的 2 不改需求；存读档往返一致；交付扣的是定下的棋子，金币按它算（2 级 ×2 加 1 级 ×1 = 5）。
    /// 坏存档：不在候选里的棋子、有候选却没定、没有候选的订单定了棋子都被拒绝。开局就在这一天时开局定。
    /// </summary>
    private static FixedCase FirstNeed()
    {
        RewardEntry[] pieceReward = [new RewardEntry(RewardType.Piece, 2, 1)];
        var first = new Script(Rules(3, "1N 2N 2N 5N 1N 0E", [[11], [31, 14]]));
        first.Setup(1001, MergeCommand.DeliverOrder(11), 1);
        first.Setup(1002, MergeCommand.ClaimDayReward(), 1);
        first.Needs(31);
        first.Needs(41);
        var saved = first.Game.SaveState();
        var state = first.Game.State;
        var rules = first.Game.Rules;
        string Restore(int value, int index) => Restored(rules, Changed(saved, state, SavedField.OrderFirstNeed, value, index));
        first.Note($"another choice {Restore(5, 0)}, not a choice {Restore(3, 0)}, undecided {Restore(0, 0)}, " +
            $"fixed order decided {Restore(5, 1)}");
        first.Do(MergeCommand.Delete(1));
        first.Needs(31);
        string digest = first.Game.ComputeStateDigest(3);
        first.Load(first.Game.SaveState());
        first.Note($"same digest {first.Game.ComputeStateDigest(3) == digest}");
        first.Needs(31);
        first.Do(MergeCommand.DeliverOrder(31));
        first.Do(MergeCommand.Undo());
        first.Do(MergeCommand.DeliverOrder(31));

        var second = new Script(Rules(3, "1N 5N 0E 0E 0E 0E", [[11], [31]]));
        second.Setup(1001, MergeCommand.StoreToBag(1), 1);
        second.Setup(1002, MergeCommand.DeliverOrder(11), 1);
        second.Setup(1003, MergeCommand.ClaimDayReward(), 1);
        second.Needs(31);

        var last = new Script(Rules(3, "1N 2B 2H 0E 0E 0E", [[11], [31]], pieceReward));
        last.Setup(1001, MergeCommand.DeliverOrder(11), 1);
        last.Do(MergeCommand.ClaimDayReward());
        last.Needs(31);

        var opening = new Script(Rules(3, "5N 0E 0E 0E 0E 0E", [[31]]));
        opening.Needs(31);
        return first.Case("order-first-need", [second, last, opening],
            "needs #31 [2x2,1x1]",
            "needs #41 [3x2,1x1]",
            "another choice restored, not a choice rejected, undecided rejected, fixed order decided rejected",
            "None [0E 0E 2N 5N 1N 0E] 100/101/100 depot[] bag[] day2 orders[00] Delete 2 from 1",
            "needs #31 [2x2,1x1]",
            "same digest True",
            "needs #31 [2x2,1x1]",
            "NotEnoughPieces [0E 0E 2N 5N 1N 0E] 100/101/100 depot[] bag[] day2 orders[00]",
            "None [0E 2N 2N 5N 1N 0E] 100/101/100 depot[] bag[] day2 orders[00] Restore 2>1",
            "None [0E 0E 0E 5N 0E 0E] 100/106/100 depot[] bag[] day2 orders[10] " +
            "Deliver 2 from 1 to #31; Deliver 2 from 2 to #31; Deliver 1 from 4 to #31; Order #31 done at 0; Res Gold+5 from -1",
            "needs #31 [5x2,1x1]",
            "None [0E 2B 2H 0E 0E 0E] 100/101/100 depot[2] bag[] day2 orders[0] Day 1>2; Depot 2 x1 from -1",
            "needs #31 [6x2,1x1]",
            "needs #31 [5x2,1x1]");
    }

    /// <summary>
    /// 41 是 3 级 ×2 加 1 级 ×1：2×4 + 1 = 9；42 是 2 级 ×1：2。单价 1 时给 9、2，单价 7 时给 63、14，单价 0 时没有金币事件。
    /// 42 在订单表里的 3 钻石随后发。少一个 3 时 41 交付被拒，不得金币。
    /// </summary>
    private static FixedCase GoldByLevel()
    {
        Script Play(int price)
        {
            var script = new Script(Rules(2, "3N 3N 1N 2N", [[41, 42], [11]], price: price));
            script.Do(MergeCommand.DeliverOrder(41));
            script.Do(MergeCommand.DeliverOrder(42));
            return script;
        }
        var lacking = new Script(Rules(2, "3N 0E 1N 2N", [[41, 42], [11]]));
        lacking.Do(MergeCommand.DeliverOrder(41));
        const string first = "Deliver 3 from 0 to #41; Deliver 3 from 1 to #41; Deliver 1 from 2 to #41; Order #41 done at 0";
        const string second = "Deliver 2 from 3 to #42; Order #42 done at 1";
        return Play(1).Case("order-gold-by-level", [Play(7), Play(0), lacking],
            $"None [0E 0E 0E 2N] 100/109/100 depot[] bag[] day1 orders[10] {first}; Res Gold+9 from -1",
            $"None [0E 0E 0E 0E] 100/111/103 depot[] bag[] day1 orders[11] ready {second}; " +
            "Res Gold+2 from -1; Res Diamond+3 from -1; DayReady 1",
            $"None [0E 0E 0E 2N] 100/163/100 depot[] bag[] day1 orders[10] {first}; Res Gold+63 from -1",
            $"None [0E 0E 0E 0E] 100/177/103 depot[] bag[] day1 orders[11] ready {second}; " +
            "Res Gold+14 from -1; Res Diamond+3 from -1; DayReady 1",
            $"None [0E 0E 0E 2N] 100/100/100 depot[] bag[] day1 orders[10] {first}",
            $"None [0E 0E 0E 0E] 100/100/103 depot[] bag[] day1 orders[11] ready {second}; Res Diamond+3 from -1; DayReady 1",
            "NotEnoughPieces [3N 0E 1N 2N] 100/100/100 depot[] bag[] day1 orders[00]");
    }

    /// <summary>
    /// 51（1×2）、52（1×1、5×1）在场，53（6×1）候场。棋盘 3×2 上可交付的 1 在格 1（第 1 列）和格 3（第 0 列），背包是 5、1、1。
    /// 51 先取格 3、再取格 1；52 的 1 棋盘上没了，取背包第 1 格（第 2 格的 1 多出来，不保留），5 取背包第 0 格；53 的 6 不保留。
    /// 从背包取出那件 5 并换成气泡、半遮罩和临时奖励仓里的 5 都不算时，缺件记在 52 上。
    /// 交掉 51 后 53 进场，它的 6 开始保留。什么都没有时逐件列出缺件和订单。
    /// </summary>
    private static FixedCase Reservation()
    {
        int[][] days = [[51, 52, 53]];
        var held = new Script(Rules(3, "5N 1N 1N 1N 1N 6N", days, limit: 2));
        foreach (int cell in new[] { 0, 2, 4 })
            held.Setup(1001, MergeCommand.StoreToBag(cell), 1);
        held.Show();
        held.Reserve();
        held.Do(MergeCommand.DeliverOrder(51));
        held.Reserve();
        var locked = new Script(Rules(3, "5B 1N 5H 1N 1N 6N", days, limit: 2));
        locked.Do(MergeCommand.GmStoreReward(5), gm: true);
        locked.Reserve();
        var empty = new Script(Rules(3, "0E 0E 0E 0E 0E 0E", days, limit: 2));
        empty.Reserve();
        return held.Case("order-reservation", [locked, empty],
            "state [0E 1N 0E 1N 0E 6N] 100/100/100 depot[] bag[5,1,1] day1 orders[000]",
            "reserve cells[3,1] bag[1,0] missing[]",
            "None [0E 0E 0E 0E 0E 6N] 100/102/100 depot[] bag[5,1,1] day1 orders[100] " +
            "Deliver 1 from 3 to #51; Deliver 1 from 1 to #51; Order #51 done at 0; Res Gold+2 from -1",
            "reserve cells[5] bag[1,0] missing[]",
            "None [5B 1N 5H 1N 1N 6N] 100/100/100 depot[5] bag[] day1 orders[000] Depot 5 x1 from -1",
            "reserve cells[3,1,4] bag[] missing[5#52]",
            "reserve cells[] bag[] missing[1#51,1#51,1#52,5#52]");
    }

    private sealed class Script(MergeRules rules) : OrderCases.Script(rules)
    {
        /// <summary>记一行在场订单的 ID。</summary>
        public void Active()
        {
            var orderIds = Game.Rules.Days[Game.State.Day - 1].OrderIds;
            Note($"active [{string.Join(",", MergeOrders.Active(Game.Rules, Game.State).Select(index => orderIds[index]))}]");
        }

        /// <summary>记一行订单的当前需求。</summary>
        public void Needs(int orderId) => Note($"needs #{orderId} " +
            $"[{string.Join(",", MergeOrders.Needs(Game.Rules, Game.State, orderId).Select(need => $"{need.PieceId}x{need.Count}"))}]");

        /// <summary>记一行订单保留：格子、背包下标、缺件#订单。</summary>
        public void Reserve()
        {
            var reserved = MergeOrders.Reserve(Game.Rules, Game.State);
            Note($"reserve cells[{string.Join(",", reserved.Cells)}] bag[{string.Join(",", reserved.BackpackSlots)}] " +
                $"missing[{string.Join(",", reserved.Missing.Select(item => $"{item.PieceId}#{item.OrderId}"))}]");
        }
    }

    /// <param name="days">每个经营日的订单序列。</param>
    /// <param name="firstDayRewards">第 1 天的日奖励，默认没有；其余天都没有。</param>
    private static MergeRules Rules(int width, string cells, int[][] days, RewardEntry[]? firstDayRewards = null, int limit = 5,
        int price = 1)
    {
        var initial = InitialCells(width, cells);
        MergePiece Piece(int id, int chain, int level, int result) => new(id: id, kind: PieceKind.Product, resourceType: null,
            level: level, chainId: chain, mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0,
            disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "order-rule-case", "v1", 7)],
            Settings = Settings(backpackInitialSlots: 4, backpackMaxSlots: 4, activeOrderLimit: limit, orderGoldPerLevelOne: price),
            Pieces = [Piece(1, 1, 1, 2), Piece(2, 1, 2, 3), Piece(3, 1, 3, 0), Piece(5, 2, 1, 0), Piece(6, 3, 1, 0)],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders =
            [
                new(11, [new(1, 1)], []), new(12, [new(1, 1)], []), new(13, [new(1, 1)], []), new(14, [new(5, 1)], []),
                new(21, [new(1, 1)], []), new(22, [new(5, 1)], [], afterOrderId: 21), new(23, [new(6, 1)], []),
                new(31, [new(3, 2), new(1, 1)], [], firstNeedChoices: [2, 5, 6]),
                new(41, [new(3, 2), new(1, 1)], []),
                new(42, [new(2, 1)], [new(RewardType.Diamond, 0, 3)]),
                new(51, [new(1, 2)], []), new(52, [new(1, 1), new(5, 1)], []), new(53, [new(6, 1)], [])
            ],
            Days = days.Select((orders, index) => new MergeDay(index + 1, index == 0 ? firstDayRewards ?? [] : [], orders)).ToArray(),
            Schedules = [],
            Shop = Shop(),
            Tools = Tools(),
            Assist = Assist()
        });
    }
}
