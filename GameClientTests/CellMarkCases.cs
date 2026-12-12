using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 逐格显示的满级标与发射器角标（spec #118 Q2–Q4）、资源满级光效（spec #135 Q7）：满级标与光效按界面当前显示的棋子与格子状态判定，
/// 角标三态按可激活、不在充能的发射器的发射方式判定。
/// </summary>
internal static class CellMarkCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(MaxLevelMarksOnlyProductAndResourceChainTops), MaxLevelMarksOnlyProductAndResourceChainTops),
        (nameof(MaxLevelMarkFollowsTheShownPiece), MaxLevelMarkFollowsTheShownPiece),
        (nameof(FormalChainTopsShowTheMaxMark), FormalChainTopsShowTheMaxMark),
        (nameof(MaxResourceGlowOnlyOnResourceChainTops), MaxResourceGlowOnlyOnResourceChainTops),
        (nameof(FormalResourceChainTopsGlow), FormalResourceChainTopsGlow),
        (nameof(EmitterBadgeHasThreeStatesAndHidesWhileCharging), EmitterBadgeHasThreeStatesAndHidesWhileCharging),
        (nameof(ChargeFollowsTheEmitterAcrossASwap), ChargeFollowsTheEmitterAcrossASwap)
    ];

    /// <summary>
    /// 受控规则的三条链：产品链 1→2→3、资源链 11（只有一级，即链顶）、发射器链 20 与 30（都是链顶）。
    /// 普通格上的产品链顶 3、资源链顶 11 显示满级标；非顶级的 1、5，发射器链顶 20、30 不显示；
    /// 产品链顶 6 在气泡格、半遮罩格、普通遮罩格都不显示。
    /// </summary>
    private static void MaxLevelMarksOnlyProductAndResourceChainTops()
    {
        var board = new Board(Build(3, "3N 11N 20N 5N 6B 6H 30N 1N 6M"));
        Check.Sequence([true, true, false, false, false, false, false, false, false],
            board.View.Data.Cells.Select(HasMark), "各格的满级标");
    }

    /// <summary>两个次顶级棋子 5 合成出链顶 6：落地前目标格显示的仍是 5、没有满级标，手动落地后显示 6 并带满级标。</summary>
    private static void MaxLevelMarkFollowsTheShownPiece()
    {
        const int source = 0, target = 1;
        var board = new Board(Build(2, "5N 5N 0E 0E"));
        var data = board.View.Data;
        board.Logic.Drag(source, target);
        Check.Equal(6, board.Session.State.Cells[target], "逻辑立即合成出链顶");
        Check.Equal(Plain, data.Cells[target].Piece, "落地前目标格显示旧棋子");
        Check.True(!HasMark(data.Cells[target]), "落地前目标格没有满级标");

        board.View.Pending.First().Land();
        Check.Equal(6, data.Cells[target].Piece, "落地后目标格显示链顶");
        Check.True(HasMark(data.Cells[target]), "落地后目标格显示满级标");
        board.View.CompleteAll();
        Check.True(HasMark(data.Cells[target]), "表现播完后满级标仍在");
    }

    /// <summary>
    /// 正式规则：每种棋子用 GM 放到开局棋盘腾出的一个空格，落地后读这一格的满级标。
    /// 合成结果为 0 的产品与资源棋子为真，发射器（含链顶）、前置物与非链顶棋子为假；不写死棋子 ID。
    /// </summary>
    private static void FormalChainTopsShowTheMaxMark()
    {
        var marked = new HashSet<PieceKind>();
        int emitterTops = 0;
        foreach (var (piece, shown) in FormalPiecesShownAlone())
        {
            bool top = piece.MergeResultId == 0;
            bool expected = top && piece.Kind is PieceKind.Product or PieceKind.Resource;
            Check.Equal(expected, HasMark(shown), $"棋子 {piece.Id}（{piece.Kind}，合成结果 {piece.MergeResultId}）的满级标");
            if (expected)
                marked.Add(piece.Kind);
            if (top && piece.Kind == PieceKind.Emitter)
                emitterTops++;
        }

        Check.True(marked.Contains(PieceKind.Product) && marked.Contains(PieceKind.Resource), "正式规则里有带满级标的产品与资源链顶");
        Check.True(emitterTops > 0, "正式规则里有不带满级标的发射器链顶");
    }

    /// <summary>
    /// 受控规则的资源链 13→14 与只有一级的资源 11、产品链顶 3、发射器链顶 20：普通格上的资源链顶 14、11 显示资源满级光效（同时有满级标），
    /// 产品链顶、发射器链顶、资源非链顶 13 不显示；资源链顶 14 在气泡格、半遮罩格不显示。
    /// 两个 13 合成出 14：落地前目标格显示的仍是 13、没有光效，手动落地后显示 14 并带光效。
    /// </summary>
    private static void MaxResourceGlowOnlyOnResourceChainTops()
    {
        var board = new Board(Build(3, $"{GoldResourceTop}N 3N {Emitter}N {GoldResource}N {GoldResourceTop}B {GoldResourceTop}H " +
                                       $"{StaminaResource}N 0E 0E"));
        var cells = board.View.Data.Cells;
        Check.Sequence([true, false, false, false, false, false, true, false, false],
            cells.Select(Glows), "各格的资源满级光效");

        const int source = 0, target = 1;
        board = new Board(Build(2, $"{GoldResource}N {GoldResource}N 0E 0E"));
        var data = board.View.Data;
        board.Logic.Drag(source, target);
        Check.Equal(GoldResourceTop, board.Session.State.Cells[target], "逻辑立即合成出资源链顶");
        Check.Equal(GoldResource, data.Cells[target].Piece, "落地前目标格显示旧棋子");
        Check.True(!Glows(data.Cells[target]), "落地前目标格没有光效");

        board.View.Pending.First().Land();
        Check.Equal(GoldResourceTop, data.Cells[target].Piece, "落地后目标格显示资源链顶");
        Check.True(Glows(data.Cells[target]), "落地后目标格显示光效与满级标");
        board.View.CompleteAll();
        Check.True(Glows(data.Cells[target]), "表现播完后光效仍在");
    }

    /// <summary>正式规则：合成结果为 0 的资源棋子显示资源满级光效，其余棋子（含产品与发射器链顶）都不显示；不写死棋子 ID。</summary>
    private static void FormalResourceChainTopsGlow()
    {
        int glowing = 0;
        foreach (var (piece, shown) in FormalPiecesShownAlone())
        {
            bool expected = piece.Kind == PieceKind.Resource && piece.MergeResultId == 0;
            Check.Equal(expected, Glows(shown),
                $"棋子 {piece.Id}（{piece.Kind}，合成结果 {piece.MergeResultId}）的资源满级光效");
            if (expected)
                glowing++;
        }

        Check.True(glowing > 0, "正式规则里有带光效的资源链顶");
    }

    private static bool HasMark(MergeCellView cell) => cell.MaxLevelMark != MergeMaxLevelMark.None;

    private static bool Glows(MergeCellView cell) => cell.MaxLevelMark == MergeMaxLevelMark.MarkAndGlow;

    /// <summary>正式规则：每种棋子（按 ID）用 GM 放到开局棋盘腾出的一个空格，落地后返回这一格的显示内容。</summary>
    private static IEnumerable<(MergePiece Piece, MergeCellView Shown)> FormalPiecesShownAlone()
    {
        var rules = Fixture.FormalRules;
        foreach (var piece in rules.Pieces.Values.OrderBy(piece => piece.Id))
        {
            var board = new Board(rules);
            int cell = EmptyOneCell(board);
            Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(cell, piece.Id, 0), out var put) &&
                       put == MergeRejection.None, $"GM 放棋子 {piece.Id}");
            board.View.CompleteAll();
            var shown = board.View.Data.Cells[cell];
            Check.Equal(piece.Id, shown.Piece, $"棋子 {piece.Id} 已落地");
            yield return (piece, shown);
        }
    }

    /// <summary>开局棋盘可能没有空格：先合成第一对可合成的棋子，等它落地，返回一个空格。</summary>
    private static int EmptyOneCell(Board board)
    {
        if (FirstEmpty(board.Session.State) is int empty)
            return empty;

        var (source, target) = ProductionStepPicker.FirstMerge(board.Session.Rules, board.Session.State, mergeOnlyTarget: false) ??
                               throw new CheckFailed("正式初始棋盘上没有可合成的一对棋子");
        board.Logic.Drag(source, target);
        board.View.CompleteAll();
        return FirstEmpty(board.Session.State) ?? throw new CheckFailed("合成后仍没有空格");
    }

    private static int? FirstEmpty(IMergeQuery state)
    {
        for (int cell = 0; cell < state.Cells.Count; cell++)
        {
            if (state.States[cell] == CellState.Empty)
                return cell;
        }
        return null;
    }

    /// <summary>
    /// 棋盘 3×3：自动发射器 30 在格 0（八邻格都摆着棋子，不会自动补位），手动发射器 20 在格 6，充能 8 秒。
    /// 可激活时手动为“星星加体力”、自动为“只有星星”、普通棋子为“无”；产出两件进入充能后为“无”；
    /// 充能结束前一秒仍为“无”，到充能结束点 Tick 整体重算后恢复；再产出两件进入充能，跳过充能被接受、落地后恢复。
    /// </summary>
    private static void EmitterBadgeHasThreeStatesAndHidesWhileCharging()
    {
        const int auto = 0, plain = 1, manual = 6, charge = 8;
        var board = new Board(Build(3, "30N 5N 0E 5N 5N 0E 20N 0E 0E", chargeSeconds: charge));
        var data = board.View.Data;
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[manual].EmitterBadge, "可激活的手动发射器");
        Check.Equal(MergeEmitterBadge.Star, data.Cells[auto].EmitterBadge, "可激活的自动发射器");
        Check.Equal(MergeEmitterBadge.None, data.Cells[plain].EmitterBadge, "非发射器");

        board.ProduceTwice(manual);
        board.View.CompleteAll();
        long chargeEnd = board.Session.State.ChargeEndTime(manual);
        Check.True(chargeEnd > 0, "用完一层进入充能");
        Check.True(data.Charges[manual] > 0f, "充能中显示充能遮罩");
        Check.Equal(MergeEmitterBadge.None, data.Cells[manual].EmitterBadge, "充能中没有角标");

        board.Session.LogicalTime = chargeEnd - 1;
        board.Tick();
        Check.Equal(MergeEmitterBadge.None, data.Cells[manual].EmitterBadge, "充能结束前仍没有角标");
        board.Session.LogicalTime = chargeEnd;
        board.Tick();
        Check.Equal(0f, data.Charges[manual], "充能结束遮罩清零");
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[manual].EmitterBadge, "充能结束后整体重算，角标恢复");

        Check.Equal(manual, data.Selected, "手动发射器仍被选中");
        board.Logic.Tap(manual);
        board.Logic.Tap(manual);
        Check.Equal(4, board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter),
            "再产出两件");
        board.View.CompleteAll();
        Check.True(board.Session.State.ChargeEndTime(manual) > 0, "再次进入充能");
        Check.Equal(MergeEmitterBadge.None, data.Cells[manual].EmitterBadge, "再次充能时没有角标");

        board.Logic.SkipCharge();
        Check.Equal(MergeCommandType.SkipCharge, board.Session.Committed[^1].Command.Kind, "跳过充能被接受");
        board.View.CompleteAll();
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[manual].EmitterBadge, "跳过充能落地后角标恢复");
    }

    private static void ChargeFollowsTheEmitterAcrossASwap()
    {
        var board = new Board(Build(2, "20N 3N 0E 0E", chargeSeconds: 8));
        board.ProduceTwice(0);
        board.View.CompleteAll();
        var data = board.View.Data;
        Check.True(data.Charges[0] > 0 && HasMark(data.Cells[1]), "交换前左边充能、右边满级");
        board.Logic.Drag(0, 1);
        board.View.CompleteAll();
        Check.True(data.Charges[0] == 0 && HasMark(data.Cells[0]), "满级棋子移到左侧，原充能遮罩已清除");
        Check.True(data.Charges[1] > 0 && !HasMark(data.Cells[1]), "充能遮罩随发射器移到右侧");
        Check.Equal(MergeEmitterBadge.None, data.Cells[1].EmitterBadge, "充能中不显示角标");
    }
}
