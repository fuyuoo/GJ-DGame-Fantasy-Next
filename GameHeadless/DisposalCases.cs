using DGame.SharedGameplay;

/// <summary>
/// 处置与背包规则的固定用例（出售、删除、撤销、入包、出包、扩容）：受控配置，预期逐条按 spec #4「共享玩法」手工推导。
/// 格子写法同 <see cref="RuleCases"/>。每行状态为「棋盘 体力/金币/钻石 bag[背包棋子]/已解锁格数 undo[棋子@原格 扣回金币]」。
/// 开局时间 1000，第 n 条指令的序号为 n、逻辑时间为 1000+n。
/// 受控棋子表：1（出售 5 金币）→2（出售 8）；3 删除；4 不可处置；9 金币资源棋子（不可处置）；20 手动发射器（不可处置）。
/// 背包默认初始 2 格、上限 4 格，扩到第 3 格 10 钻石、第 4 格 25 钻石。
/// </summary>
internal static class DisposalCases
{
    private const long OpeningTime = 1000;
    private const string StateLetters = "?ENBHDMR";
    // 存档头：宽 4 + 高 4 + 种子 4 + 逻辑时间 8 + 经营日 4 + 体力 4，之后是金币。
    private const int GoldOffset = 28;

    public static FixedCase[] Run() => [SellAndDelete(), Undo(), StoreAndTake(), Expand(), RoundTrip()];

    /// <summary>
    /// 出售按售价加金币，删除不加；两者都只对普通格上处置方式相符的棋子有效：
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
        script.Reload(bytes => bytes[GoldOffset] = 7);
        script.Do(undo);
        script.Reload(bytes => bytes[GoldOffset] = 8);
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
    /// 普通格上的棋子（含资源棋子）入包排到末尾，背包满拒绝；发射器、气泡、半遮罩、空格、越界不能入包。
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
        var restored = MergeGame.Restore(rules, saved);
        script.Note($"same digest {restored.ComputeStateDigest(3) == script.Game.ComputeStateDigest(3)}");
        restored.Submit(MergeCommand.Undo(), 4, 1004);
        restored.Submit(MergeCommand.TakeFromBag(0), 5, 1005);
        script.Do(MergeCommand.Undo());
        script.Do(MergeCommand.TakeFromBag(0));
        script.Note($"continues the same {restored.SaveState().SequenceEqual(script.Game.SaveState())}");

        // 存档末尾：已解锁格数 4 + 背包棋子数 4 + 两个棋子 8 + 撤销棋子 4 + 原格 4 + 扣回金币 4。
        string Restore(int fromEnd, byte value)
        {
            var bytes = (byte[])saved.Clone();
            bytes[^fromEnd] = value;
            return Restored(rules, bytes);
        }
        script.Note("capacity above the limit " + Restore(28, 5));
        script.Note("capacity below the stored count " + Restore(28, 1));
        script.Note("unknown piece in bag " + Restore(20, 99));
        script.Note("unknown undo piece " + Restore(12, 99));
        script.Note("undo cell out of range " + Restore(8, 4));
        script.Note("negative undo gold " + Restore(1, 0x80));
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

    private static string Restored(MergeRules rules, byte[] saved)
    {
        try
        {
            MergeGame.Restore(rules, saved);
            return "restored";
        }
        catch (InvalidDataException)
        {
            return "rejected";
        }
    }

    /// <summary>一局固定用例：按顺序提交指令并把每一步记成一行。</summary>
    private sealed class Script(MergeRules rules)
    {
        private readonly List<string> _lines = [];
        private long _sequence;

        public MergeGame Game { get; private set; } = MergeGame.Create(rules, OpeningTime);

        public void Open() => _lines.Add("open " + State());

        public void Note(string line) => _lines.Add(line);

        public void Price() => _lines.Add($"price {MergeGame.BackpackExpandPrice(rules, Game.State)}");

        public void Do(MergeCommand command, bool gm = false)
        {
            _sequence++;
            var outcome = Game.Submit(command, _sequence, OpeningTime + _sequence, gm);
            string events = outcome.Events.Length == 0 ? "" : " " + string.Join("; ", outcome.Events.Select(RuleCases.EventText));
            _lines.Add($"{outcome.Rejection} {State()}{events}");
        }

        /// <summary>存档改几个字节后再读回来，用来摆出指令到不了的局面。</summary>
        public void Reload(Action<byte[]> change)
        {
            var saved = Game.SaveState();
            change(saved);
            Game = MergeGame.Restore(rules, saved);
        }

        public FixedCase Case(string name, params string[] expected) => new(name, expected, _lines.ToArray());

        public FixedCase Case(string name, Script next, params string[] expected) =>
            new(name, expected, _lines.Concat(next._lines).ToArray());

        private string State()
        {
            var state = Game.State;
            var cells = Enumerable.Range(0, state.Cells.Count)
                .Select(cell => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}");
            string undo = state.UndoPiece == 0 ? "" : $"{state.UndoPiece}@{state.UndoCell} {state.UndoGold}";
            return $"[{string.Join(" ", cells)}] {state.Stamina}/{state.Gold}/{state.Diamond} " +
                $"bag[{string.Join(",", state.Backpack)}]/{state.BackpackCapacity} undo[{undo}]";
        }
    }

    private static MergeRules Rules(int width, string cells, int diamond = 100, int bagInitial = 2)
    {
        var tokens = cells.Split(' ');
        var initial = tokens.Select((token, index) => new MergeInitialCell(index + 1, index % width, index / width,
            int.Parse(token[..^1]), (CellState)StateLetters.IndexOf(token[^1]), 0, [])).ToArray();
        MergePiece Piece(int id, PieceKind kind, int subType, int chain, int level, int result, PieceDisposal disposal,
            int price = 0) =>
            new(id, kind, subType, level, chain, result, kind == PieceKind.Resource ? 3 : 0, 0, disposal, price, [],
                kind == PieceKind.Emitter ? [new PieceBagEntry(1, 1)] : [], kind == PieceKind.Emitter ? 3 : 0,
                kind == PieceKind.Emitter ? 1 : 0, kind == PieceKind.Emitter ? 60 : 0, 0, 0);
        return MergeRules.FromTables(
            [new MergeBoardRow(1, width, tokens.Length / width, "disposal-case", "v1", 7)],
            new MergeSettings(100, 120, 1, 100, 100, diamond, 9, [0], [0], 1, bagInitial, 4, 10),
            [
                Piece(1, PieceKind.Product, 0, 1, 1, 2, PieceDisposal.Sell, 5),
                Piece(2, PieceKind.Product, 0, 1, 2, 0, PieceDisposal.Sell, 8),
                Piece(3, PieceKind.Product, 0, 2, 1, 0, PieceDisposal.Delete),
                Piece(4, PieceKind.Product, 0, 3, 1, 0, PieceDisposal.None),
                Piece(9, PieceKind.Resource, (int)RewardType.Gold, 4, 1, 0, PieceDisposal.None),
                Piece(20, PieceKind.Emitter, MergeGame.ManualEmitter, 5, 1, 0, PieceDisposal.None)
            ],
            [
                new(CellState.Empty, false, false, true, false, true, false, null),
                new(CellState.Normal, true, true, true, true, true, true, null),
                new(CellState.Bubble, true, false, true, true, false, false, CellState.Normal),
                new(CellState.HalfMask, false, true, true, false, true, false, CellState.Normal),
                new(CellState.DayMask, false, false, true, false, false, false, CellState.HalfMask),
                new(CellState.NormalMask, false, false, true, false, false, false, CellState.HalfMask),
                new(CellState.RewardMask, false, false, true, false, false, false, CellState.HalfMask)
            ],
            initial, [new MergeBackpackExpansion(3, 10), new MergeBackpackExpansion(4, 25)]);
    }
}
