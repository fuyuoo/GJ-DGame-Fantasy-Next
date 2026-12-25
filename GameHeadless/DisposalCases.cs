using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 处置与背包规则的固定用例（出售、删除、撤销、入包、出包、扩容）：受控配置，预期逐条按 spec #4「共享玩法」手工推导。
/// 格子写法同 <see cref="RuleCases"/>。每行状态为「棋盘 体力/金币/钻石 bag[背包棋子]/已解锁格数 undo[棋子@原格 扣回金币]」。
/// 开局时间 1000，第 n 条指令的序号为 n、逻辑时间为 1000+n。
/// 受控棋子表：1（出售 5 金币）→2（出售 8）；3 删除；4 不可处置；9 金币资源棋子（不可处置）；20 手动发射器（不可处置）。
/// 背包默认初始 2 格、上限 4 格，扩到第 3 格 10 钻石、第 4 格 25 钻石。
/// </summary>
internal static class DisposalCases
{
    /// <param name="formal">正式配置，格子准入用例的正式表分支取它的格子状态表。</param>
    public static FixedCase[] Run(MergeRules formal) =>
        [SellAndDelete(), Undo(), StoreAndTake(), Expand(), RoundTrip(), CellAccess(formal), Placement(), SkipChargeAndDeleteAccess(),
            ToolPiece(formal)];

    /// <summary>
    /// 出售按售价加金币，删除不加；两者都只对所在格可处置（标准夹具只有普通格）且处置方式相符的棋子有效：
    /// 不可处置的棋子、用错指令、气泡、半遮罩、空格、越界都拒绝。
    /// </summary>
    private static FixedCase SellAndDelete()
    {
        var script = new Script(Rules(4, "1N 3N 4N 1B 1H 0E 1N 3N"));
        script.Open();
        script.Do(MergeCommand.Sell(0));
        script.Do(MergeCommand.Delete(1));
        foreach (var command in new[]
                 {
                     MergeCommand.Sell(1), MergeCommand.Sell(2), MergeCommand.Delete(2), MergeCommand.Sell(3),
                     MergeCommand.Delete(3), MergeCommand.Sell(4), MergeCommand.Delete(6), MergeCommand.Sell(7),
                     MergeCommand.Sell(8), MergeCommand.Delete(-1)
                 })
            script.Do(command);
        const string after = " [0E 0E 4N 1B 1H 0E 1N 3N] 100/105/100 bag[]/2 undo[3@1 0]";
        return script.Case("dispose-sell-delete",
            "open [1N 3N 4N 1B 1H 0E 1N 3N] 100/100/100 bag[]/2 undo[]",
            "None [0E 3N 4N 1B 1H 0E 1N 3N] 100/105/100 bag[]/2 undo[1@0 5] Sell 1 from 0; Res Gold+5 from 0",
            "None" + after + " Delete 3 from 1",
            "CellLocked" + after, "CannotDispose" + after, "CannotDispose" + after, "CellLocked" + after,
            "CellLocked" + after, "CellLocked" + after, "CannotDispose" + after, "CannotDispose" + after,
            "CellOutOfBounds" + after, "CellOutOfBounds" + after);
    }

    /// <summary>
    /// 撤销把最近一次处置的棋子放回原格，出售的扣回金币；撤销后记录用掉。原格被占时拒绝、记录保留，腾出后可以再撤；
    /// 其他指令（这里是移动）不让记录失效，只有新的出售或删除会覆盖它。金币不够扣回时拒绝、记录保留，刚好够时通过。
    /// 本批没有花金币的指令，金币不足的局面用改过金币的存档摆出。
    /// </summary>
    private static FixedCase Undo()
    {
        var script = new Script(Rules(3, "1N 2N 3N 0E 0E 0E"));
        var undo = MergeCommand.Undo();
        script.Do(undo);
        script.Do(MergeCommand.Sell(0));
        script.Do(undo);
        script.Do(undo);
        script.Do(MergeCommand.Sell(1));
        script.Do(MergeCommand.Drag(2, 1));
        script.Do(undo);
        script.Do(MergeCommand.Drag(1, 2));
        script.Do(undo);
        script.Do(MergeCommand.Sell(0));
        script.Do(MergeCommand.Delete(2));
        script.Do(undo);
        script.Do(MergeCommand.Sell(1));
        script.Reload(SavedField.Gold, 7);
        script.Do(undo);
        script.Reload(SavedField.Gold, 8);
        script.Do(undo);
        return script.Case("dispose-undo",
            "NoUndo [1N 2N 3N 0E 0E 0E] 100/100/100 bag[]/2 undo[]",
            "None [0E 2N 3N 0E 0E 0E] 100/105/100 bag[]/2 undo[1@0 5] Sell 1 from 0; Res Gold+5 from 0",
            "None [1N 2N 3N 0E 0E 0E] 100/100/100 bag[]/2 undo[] Res Gold-5 from 0; Restore 1>0",
            "NoUndo [1N 2N 3N 0E 0E 0E] 100/100/100 bag[]/2 undo[]",
            "None [1N 0E 3N 0E 0E 0E] 100/108/100 bag[]/2 undo[2@1 8] Sell 2 from 1; Res Gold+8 from 1",
            "None [1N 3N 0E 0E 0E 0E] 100/108/100 bag[]/2 undo[2@1 8] Move 2>1 3",
            "CellOccupied [1N 3N 0E 0E 0E 0E] 100/108/100 bag[]/2 undo[2@1 8]",
            "None [1N 0E 3N 0E 0E 0E] 100/108/100 bag[]/2 undo[2@1 8] Move 1>2 3",
            "None [1N 2N 3N 0E 0E 0E] 100/100/100 bag[]/2 undo[] Res Gold-8 from 1; Restore 2>1",
            "None [0E 2N 3N 0E 0E 0E] 100/105/100 bag[]/2 undo[1@0 5] Sell 1 from 0; Res Gold+5 from 0",
            "None [0E 2N 0E 0E 0E 0E] 100/105/100 bag[]/2 undo[3@2 0] Delete 3 from 2",
            "None [0E 2N 3N 0E 0E 0E] 100/105/100 bag[]/2 undo[] Restore 3>2",
            "None [0E 0E 3N 0E 0E 0E] 100/113/100 bag[]/2 undo[2@1 8] Sell 2 from 1; Res Gold+8 from 1",
            "NotEnoughGold [0E 0E 3N 0E 0E 0E] 100/7/100 bag[]/2 undo[2@1 8]",
            "None [0E 2N 3N 0E 0E 0E] 100/0/100 bag[]/2 undo[] Res Gold-8 from 1; Restore 2>1");
    }

    /// <summary>
    /// 可入包格（标准夹具只有普通格）上的棋子（含资源棋子）入包排到末尾，背包满拒绝；发射器、气泡、半遮罩、空格、越界不能入包。
    /// 出包到指定空格或行优先第一个空格，取出后其余棋子前移；位置上没有棋子、指定格有棋子或越界拒绝。
    /// 第二局：棋盘满时出包到第一个空格被拒绝。
    /// </summary>
    private static FixedCase StoreAndTake()
    {
        var script = new Script(Rules(3, "1N 2N 3N 20N 1B 1H 0E 4N 9N", bagInitial: 3));
        script.Open();
        foreach (int cell in new[] { 3, 4, 5, 6, 9, 0, 1, 8, 2 })
            script.Do(MergeCommand.StoreToBag(cell));
        foreach (var (index, target) in new[] { (3, -1), (-1, -1), (0, 3), (0, 9), (0, -2), (0, -1), (1, 8), (0, 6), (0, -1) })
            script.Do(MergeCommand.TakeFromBag(index, target));

        var full = new Script(Rules(2, "1N 2N"));
        full.Do(MergeCommand.StoreToBag(0));
        full.Do(MergeCommand.GmPutPiece(0, 3, 0), gm: true);
        full.Do(MergeCommand.TakeFromBag(0));
        full.Do(MergeCommand.TakeFromBag(0, 0));
        const string opening = " [1N 2N 3N 20N 1B 1H 0E 4N 9N] 100/100/100 bag[]/3 undo[]";
        const string stored = " [0E 0E 3N 20N 1B 1H 0E 4N 0E] 100/100/100 bag[1,2,9]/3 undo[]";
        const string taken = " [1N 0E 3N 20N 1B 1H 2N 4N 9N] 100/100/100 bag[]/3 undo[]";
        return script.Case("bag-store-take", full,
            "open" + opening,
            "CannotStore" + opening, "CellLocked" + opening, "CellLocked" + opening, "CellLocked" + opening,
            "CellOutOfBounds" + opening,
            "None [0E 2N 3N 20N 1B 1H 0E 4N 9N] 100/100/100 bag[1]/3 undo[] Store 1 0>bag0",
            "None [0E 0E 3N 20N 1B 1H 0E 4N 9N] 100/100/100 bag[1,2]/3 undo[] Store 2 1>bag1",
            "None" + stored + " Store 9 8>bag2",
            "BagFull" + stored,
            "NotInBag" + stored, "NotInBag" + stored, "CellOccupied" + stored, "CellOutOfBounds" + stored,
            "CellOutOfBounds" + stored,
            "None [1N 0E 3N 20N 1B 1H 0E 4N 0E] 100/100/100 bag[2,9]/3 undo[] Take 1 bag0>0",
            "None [1N 0E 3N 20N 1B 1H 0E 4N 9N] 100/100/100 bag[2]/3 undo[] Take 9 bag1>8",
            "None" + taken + " Take 2 bag0>6",
            "NotInBag" + taken,
            "None [0E 2N] 100/100/100 bag[1]/2 undo[] Store 1 0>bag0",
            "None [3N 2N] 100/100/100 bag[1]/2 undo[] Spawn 3 -1>0",
            "BoardFull [3N 2N] 100/100/100 bag[1]/2 undo[]",
            "CellOccupied [3N 2N] 100/100/100 bag[1]/2 undo[]");
    }

    /// <summary>
    /// 扩容按扩容表扣钻石加一格（到第 3 格 10、第 4 格 25），加出来的格子马上能用；钻石不足、已到上限拒绝。
    /// 报价查询与扣的钻石一致，到上限后为 -1。
    /// </summary>
    private static FixedCase Expand()
    {
        var script = new Script(Rules(3, "1N 2N 3N", diamond: 30));
        script.Open();
        script.Do(MergeCommand.StoreToBag(0));
        script.Do(MergeCommand.StoreToBag(1));
        script.Do(MergeCommand.StoreToBag(2));
        script.Price();
        script.Do(MergeCommand.ExpandBag());
        script.Do(MergeCommand.StoreToBag(2));
        script.Price();
        script.Do(MergeCommand.ExpandBag());

        var maxed = new Script(Rules(3, "1N 2N 3N", diamond: 35));
        for (int i = 0; i < 3; i++)
            maxed.Do(MergeCommand.ExpandBag());
        maxed.Price();
        return script.Case("bag-expand", maxed,
            "open [1N 2N 3N] 100/100/30 bag[]/2 undo[]",
            "None [0E 2N 3N] 100/100/30 bag[1]/2 undo[] Store 1 0>bag0",
            "None [0E 0E 3N] 100/100/30 bag[1,2]/2 undo[] Store 2 1>bag1",
            "BagFull [0E 0E 3N] 100/100/30 bag[1,2]/2 undo[]",
            "price 10",
            "None [0E 0E 3N] 100/100/20 bag[1,2]/3 undo[] Res Diamond-10 from -1; BagExpand 3",
            "None [0E 0E 0E] 100/100/20 bag[1,2,3]/3 undo[] Store 3 2>bag2",
            "price 25",
            "NotEnoughDiamond [0E 0E 0E] 100/100/20 bag[1,2,3]/3 undo[]",
            "None [1N 2N 3N] 100/100/25 bag[]/3 undo[] Res Diamond-10 from -1; BagExpand 3",
            "None [1N 2N 3N] 100/100/0 bag[]/4 undo[] Res Diamond-25 from -1; BagExpand 4",
            "BagMaxed [1N 2N 3N] 100/100/0 bag[]/4 undo[]",
            "price -1");
    }

    /// <summary>
    /// 背包和撤销记录随存档原样恢复，恢复后继续执行结果相同。
    /// 格数超上限或装不下已有棋子、背包或撤销记录里有未知棋子、撤销原格越界、扣回金币为负、截断都被拒绝。
    /// </summary>
    private static FixedCase RoundTrip()
    {
        var script = new Script(Rules(4, "1N 2N 3N 1N"));
        script.Do(MergeCommand.StoreToBag(1));
        script.Do(MergeCommand.StoreToBag(2));
        script.Do(MergeCommand.Sell(0));
        var rules = script.Game.Rules;
        var saved = script.Game.SaveState();
        var savedState = script.Game.State;
        var restored = MergeGame.Restore(rules, saved);
        script.Note($"same digest {restored.ComputeStateDigest(3) == script.Game.ComputeStateDigest(3)}");
        restored.Submit(MergeCommand.Undo(), 4, 1004);
        restored.Submit(MergeCommand.TakeFromBag(0), 5, 1005);
        script.Do(MergeCommand.Undo());
        script.Do(MergeCommand.TakeFromBag(0));
        script.Note($"continues the same {restored.SaveState().SequenceEqual(script.Game.SaveState())}");

        string Restore(SavedField field, int value) => Restored(rules, Changed(saved, savedState, field, value));
        script.Note("capacity above the limit " + Restore(SavedField.BackpackCapacity, 5));
        script.Note("capacity below the stored count " + Restore(SavedField.BackpackCapacity, 1));
        script.Note("unknown piece in bag " + Restore(SavedField.BackpackPiece, 99));
        script.Note("unknown undo piece " + Restore(SavedField.UndoPiece, 99));
        script.Note("undo cell out of range " + Restore(SavedField.UndoCell, 4));
        script.Note("negative undo gold " + Restore(SavedField.UndoGold, -1));
        script.Note("truncated " + Restored(rules, saved[..^1]));
        return script.Case("disposal-roundtrip",
            "None [1N 0E 3N 1N] 100/100/100 bag[2]/2 undo[] Store 2 1>bag0",
            "None [1N 0E 0E 1N] 100/100/100 bag[2,3]/2 undo[] Store 3 2>bag1",
            "None [0E 0E 0E 1N] 100/105/100 bag[2,3]/2 undo[1@0 5] Sell 1 from 0; Res Gold+5 from 0",
            "same digest True",
            "None [1N 0E 0E 1N] 100/100/100 bag[2,3]/2 undo[] Res Gold-5 from 0; Restore 1>0",
            "None [1N 2N 0E 1N] 100/100/100 bag[3]/2 undo[] Take 2 bag0>1",
            "continues the same True",
            "capacity above the limit rejected", "capacity below the stored count rejected",
            "unknown piece in bag rejected", "unknown undo piece rejected", "undo cell out of range rejected",
            "negative undo gold rejected", "truncated rejected");
    }

    /// <summary>
    /// 激活、处置、入包按格子状态表放行（spec #86 场景 CellAccessFollowsControlledTables）。同一局面先用正式配置的格子状态表，
    /// 再用受控表 A（半遮罩可激活）点半遮罩上的手动发射器、收取半遮罩上的资源棋子，最后用受控表 B（普通格不可处置、不可入包）出售、入包。
    /// 正式表：半遮罩上的激活拒绝 CellLocked，普通格上的出售、入包成功；受控表结果相反。正式表改了这几列开关，本用例会出现差异。
    /// </summary>
    private static FixedCase CellAccess(MergeRules formalRules)
    {
        const string board = "20H 9H 1N 2N 0E 0E";
        var formal = new Script(Rules(3, board, cellStates: [.. formalRules.CellStates.Values]));
        formal.Open();
        formal.Do(MergeCommand.TapEmitter(0));
        formal.Do(MergeCommand.CollectResource(1));
        formal.Do(MergeCommand.Sell(2));
        formal.Do(MergeCommand.StoreToBag(3));

        var activate = new Script(Rules(3, board, cellStates: CellStates(halfMaskActivates: true)));
        activate.Do(MergeCommand.TapEmitter(0));
        activate.Do(MergeCommand.CollectResource(1));

        var locked = new Script(Rules(3, board, cellStates: WithRow(
            new MergeCellStateRule(CellState.Normal, true, true, true, false, false, true, true, true, null))));
        locked.Do(MergeCommand.Sell(2));
        locked.Do(MergeCommand.StoreToBag(3));
        const string opening = " [20H 9H 1N 2N 0E 0E] 100/100/100 bag[]/2 undo[]";
        return formal.Case("cell-access-follows-tables", [activate, locked],
            "open" + opening,
            "CellLocked" + opening, "CellLocked" + opening,
            "None [20H 9H 0E 2N 0E 0E] 100/105/100 bag[]/2 undo[1@2 5] Sell 1 from 2; Res Gold+5 from 2",
            "None [20H 9H 0E 0E 0E 0E] 100/105/100 bag[2]/2 undo[1@2 5] Store 2 3>bag0",
            "None [20H 9H 1N 2N 1N 0E] 99/100/100 bag[]/2 undo[] Res Stamina-1 from 0; Spawn 1 0>4",
            "None [20H 0E 1N 2N 1N 0E] 99/103/100 bag[]/2 undo[] Collect 9 from 1; Res Gold+3 from 1",
            "CellLocked" + opening, "CellLocked" + opening);
    }

    /// <summary>
    /// 新棋子只落空格（spec #86 场景 PlacementOnlyLandsOnEmptyCells）。3×3 棋盘：
    /// GM 生成到第一个空格取行优先（格 2，按列会是格 3）；发射器产出落最近空格，同距离先比 X 再比 Y（先格 3、再格 7）。
    /// 取出到第一个空格落格 0 后撤销原格被占（CellOccupied）；取出到气泡、半遮罩、发射器格拒绝 CellOccupied，
    /// GM 生成到这些格拒绝 GmInvalid；领取临时奖励仓落行优先第一个空格。
    /// </summary>
    private static FixedCase Placement()
    {
        var script = new Script(Rules(3, "1N 2N 0E 0E 20N 0E 1B 0E 1H"));
        script.Open();
        script.Do(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, 3, 0), gm: true);
        script.Do(MergeCommand.TapEmitter(4));
        script.Do(MergeCommand.TapEmitter(4));
        script.Do(MergeCommand.Sell(0));
        script.Do(MergeCommand.StoreToBag(1));
        script.Do(MergeCommand.TakeFromBag(0));
        script.Do(MergeCommand.Undo());
        script.Do(MergeCommand.StoreToBag(2));
        foreach (int cell in new[] { 6, 8, 4 })
            script.Do(MergeCommand.TakeFromBag(0, cell));
        foreach (int cell in new[] { 6, 8, 4 })
            script.Do(MergeCommand.GmPutPiece(cell, 3, 0), gm: true);
        script.Do(MergeCommand.GmStoreReward(4), gm: true);
        script.Do(MergeCommand.ClaimReward(4));
        const string occupied = " [2N 0E 0E 1N 20N 0E 1B 1N 1H] 98/105/100 bag[3]/2 undo[1@0 5]";
        return script.Case("placement-only-empty-cells",
            "open [1N 2N 0E 0E 20N 0E 1B 0E 1H] 100/100/100 bag[]/2 undo[]",
            "None [1N 2N 3N 0E 20N 0E 1B 0E 1H] 100/100/100 bag[]/2 undo[] Spawn 3 -1>2",
            "None [1N 2N 3N 1N 20N 0E 1B 0E 1H] 99/100/100 bag[]/2 undo[] Res Stamina-1 from 4; Spawn 1 4>3",
            "None [1N 2N 3N 1N 20N 0E 1B 1N 1H] 98/100/100 bag[]/2 undo[] Res Stamina-1 from 4; Spawn 1 4>7",
            "None [0E 2N 3N 1N 20N 0E 1B 1N 1H] 98/105/100 bag[]/2 undo[1@0 5] Sell 1 from 0; Res Gold+5 from 0",
            "None [0E 0E 3N 1N 20N 0E 1B 1N 1H] 98/105/100 bag[2]/2 undo[1@0 5] Store 2 1>bag0",
            "None [2N 0E 3N 1N 20N 0E 1B 1N 1H] 98/105/100 bag[]/2 undo[1@0 5] Take 2 bag0>0",
            "CellOccupied [2N 0E 3N 1N 20N 0E 1B 1N 1H] 98/105/100 bag[]/2 undo[1@0 5]",
            "None" + occupied + " Store 3 2>bag0",
            "CellOccupied" + occupied, "CellOccupied" + occupied, "CellOccupied" + occupied,
            "GmInvalid" + occupied, "GmInvalid" + occupied, "GmInvalid" + occupied,
            "None" + occupied + " Depot 4 x1 from -1",
            "None [2N 4N 0E 1N 20N 0E 1B 1N 1H] 98/105/100 bag[3]/2 undo[1@0 5] Claim 4>1");
    }

    /// <summary>
    /// 跳过充能的报价和指令、删除指令都按格子状态表放行。同一局面（普通格 0 上的手动发射器点了 3 次、正在充能）：
    /// 标准表下报价为价格序列首项 0，跳过充能和删除格 1 的棋子 3 都成功；
    /// 受控表（普通格不可激活、不可处置）下读同一份存档，报价为 -1，跳过充能和删除都拒绝 CellLocked。
    /// </summary>
    private static FixedCase SkipChargeAndDeleteAccess()
    {
        const string board = "20N 3N 0E 0E 0E 0E";
        var standard = new Script(Rules(3, board));
        standard.Setup(OpeningTime + 1, MergeCommand.TapEmitter(0), 3);
        var charging = standard.Game.SaveState();
        standard.Show();
        standard.Note($"skip price {MergeGame.SkipChargePrice(standard.Game.Rules, standard.Game.State, 0)}");
        standard.Do(MergeCommand.SkipCharge(0));
        standard.Do(MergeCommand.Delete(1));

        var locked = new Script(Rules(3, board, cellStates: WithRow(
            new MergeCellStateRule(CellState.Normal, true, true, false, false, true, true, true, true, null))));
        locked.Load(charging);
        locked.Note($"skip price {MergeGame.SkipChargePrice(locked.Game.Rules, locked.Game.State, 0)}");
        locked.Do(MergeCommand.SkipCharge(0));
        locked.Do(MergeCommand.Delete(1));
        const string tapped = " [20N 3N 1N 1N 1N 0E] 97/100/100 bag[]/2 undo[]";
        return standard.Case("cell-access-skip-charge-delete", locked,
            "state" + tapped,
            "skip price 0",
            "None" + tapped + " SkipCharge 0",
            "None [20N 0E 1N 1N 1N 0E] 97/100/100 bag[]/2 undo[3@1 0] Delete 3 from 1",
            "skip price -1",
            "CellLocked" + tapped, "CellLocked" + tapped);
    }

    /// <summary>
    /// 道具棋子（spec #553「道具棋子」）：取正式棋子表登记的三行 1601–1603 放进受控棋盘，格 5 是半遮罩上的同款。
    /// GM 能放到棋盘和临时奖励仓；出售、删除拒绝 CannotDispose；拖到半遮罩或普通格的同款上都拒绝 ToolNotMovable；
    /// 入包、取出、从临时奖励仓领取都成功。
    /// 三种都不能带气泡生成：拒绝 GmInvalid，存档和摘要不变；同一格不带气泡照常生成。
    /// </summary>
    private static FixedCase ToolPiece(MergeRules formal)
    {
        var tools = formal.Pieces.Values.Where(piece => piece.Kind == PieceKind.Tool).OrderBy(piece => piece.Id).ToArray();
        var script = new Script(Rules(3, "0E 0E 0E 0E 0E 1601H", extraPieces: tools));
        script.Do(MergeCommand.GmPutPiece(0, 1601, 0), gm: true);
        script.Do(MergeCommand.GmPutPiece(1, 1601, 0), gm: true);
        script.Do(MergeCommand.GmPutPiece(2, 1602, 0), gm: true);
        script.Do(MergeCommand.GmStoreReward(1603), gm: true);
        foreach (var command in new[]
                 {
                     MergeCommand.Sell(0), MergeCommand.Delete(0), MergeCommand.Drag(0, 5), MergeCommand.Drag(0, 1),
                     MergeCommand.StoreToBag(2), MergeCommand.TakeFromBag(0, 3), MergeCommand.ClaimReward(1603)
                 })
            script.Do(command);
        script.Note($"can merge {MergeCellAccess.CanMerge(script.Game.Rules, script.Game.State, 0, 1)}");
        script.Note("shelf sellable " + string.Join(",", tools.Select(piece => piece.ShelfSellable)));
        byte[] saved = script.Game.SaveState();
        string digest = script.Game.ComputeStateDigest(1);
        foreach (var tool in tools)
            script.Do(MergeCommand.GmPutPiece(4, tool.Id, 1), gm: true);
        script.Note($"same save {script.Game.SaveState().SequenceEqual(saved)} digest {script.Game.ComputeStateDigest(1) == digest}");
        script.Do(MergeCommand.GmPutPiece(4, 1602, 0), gm: true);
        const string placed = " [1601N 1601N 1602N 0E 0E 1601H] 100/100/100 bag[]/2 undo[]";
        const string claimed = " [1601N 1601N 1603N 1602N 0E 1601H] 100/100/100 bag[]/2 undo[]";
        return script.Case("tool-piece",
            "None [1601N 0E 0E 0E 0E 1601H] 100/100/100 bag[]/2 undo[] Spawn 1601 -1>0",
            "None [1601N 1601N 0E 0E 0E 1601H] 100/100/100 bag[]/2 undo[] Spawn 1601 -1>1",
            "None" + placed + " Spawn 1602 -1>2",
            "None" + placed + " Depot 1603 x1 from -1",
            "CannotDispose" + placed, "CannotDispose" + placed, "ToolNotMovable" + placed, "ToolNotMovable" + placed,
            "None [1601N 1601N 0E 0E 0E 1601H] 100/100/100 bag[1602]/2 undo[] Store 1602 2>bag0",
            "None [1601N 1601N 0E 1602N 0E 1601H] 100/100/100 bag[]/2 undo[] Take 1602 bag0>3",
            "None" + claimed + " Claim 1603>2",
            "can merge False",
            "shelf sellable False,False,False",
            "GmInvalid" + claimed, "GmInvalid" + claimed, "GmInvalid" + claimed,
            "same save True digest True",
            "None [1601N 1601N 1603N 1602N 1602N 1601H] 100/100/100 bag[]/2 undo[] Spawn 1602 -1>4");
    }

    /// <summary>标准格子状态表换掉一行。</summary>
    private static MergeCellStateRule[] WithRow(MergeCellStateRule row) =>
        [.. CellStates().Select(rule => rule.State == row.State ? row : rule)];

    /// <summary>状态行：棋盘、资源、背包和撤销记录。</summary>
    private sealed class Script(MergeRules rules) : CaseScript(rules)
    {
        protected override string State(IMergeQuery state, bool full)
        {
            var cells = Enumerable.Range(0, state.Cells.Count)
                .Select(cell => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}");
            string undo = state.UndoPiece == 0 ? "" : $"{state.UndoPiece}@{state.UndoCell} {state.UndoGold}";
            return $"[{string.Join(" ", cells)}] {state.Stamina}/{state.Gold}/{state.Diamond} " +
                $"bag[{string.Join(",", state.Backpack)}]/{state.BackpackCapacity} undo[{undo}]";
        }
    }

    private static MergeRules Rules(int width, string cells, int diamond = 100, int bagInitial = 2,
        MergeCellStateRule[]? cellStates = null, MergePiece[]? extraPieces = null)
    {
        var initial = InitialCells(width, cells);
        MergePiece Piece(int id, PieceKind kind, int chain, int level, int result, PieceDisposal disposal,
            int price = 0) =>
            new(id: id, kind: kind, resourceType: kind == PieceKind.Resource ? RewardType.Gold : null, level: level, chainId: chain, mergeResultId: result,
                resourceValue: kind == PieceKind.Resource ? 3 : 0, bubbleReleasePrice: 0, disposal: disposal,
                sellPrice: price, shopDiamondPrice: 0, afterMergeDrops: [],
                emitter: kind == PieceKind.Emitter
                    ? new MergeEmitterRule(mode: EmitMode.Manual, dropBag: [new PieceCount(1, 1)], usesPerLayer: 3, layers: 1,
                        chargeSeconds: 60, skipChargeFactor: 0, depletedPieceId: 0)
                    : null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "disposal-case", "v1", 7)],
            Settings = Settings(initialDiamond: diamond, backpackInitialSlots: bagInitial,
                backpackMaxSlots: 4),
            Pieces =
            [
                Piece(1, PieceKind.Product, 1, 1, 2, PieceDisposal.Sell, 5),
                Piece(2, PieceKind.Product, 1, 2, 0, PieceDisposal.Sell, 8),
                Piece(3, PieceKind.Product, 2, 1, 0, PieceDisposal.Delete),
                Piece(4, PieceKind.Product, 3, 1, 0, PieceDisposal.None),
                Piece(9, PieceKind.Resource, 4, 1, 0, PieceDisposal.None),
                Piece(20, PieceKind.Emitter, 5, 1, 0, PieceDisposal.None),
                .. extraPieces ?? []
            ],
            CellStates = cellStates ?? CellStates(),
            InitialCells = initial,
            BackpackExpansions = [new MergeBackpackExpansion(3, 10), new MergeBackpackExpansion(4, 25)],
            Orders = Orders(),
            Days = Days(),
            Schedules = [],
            Shop = Shop(),
            Tools = Tools(),
            Assist = Assist()
        });
    }
}
