using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using MergeToolPair = GameLogic.MergeToolPair;

/// <summary>
/// 道具样片的固定局面（#583）：策划版在第 3 天、同一块棋盘上触发五种效果得到的事件，两边录像用同一份。
/// 样片用它核对规则的结果，GameClientTests 链接它核对排期。棋子用工程编号。
/// </summary>
internal static class MergeToolSampleData
{
    public const int Columns = 7;
    public const int Rows = 9;
    public const int Dryer = 1601;
    public const int Butterfly = 1602;
    public const int Magnet = 1603;

    /// <summary>取样时的道具规则（spec #579、#607 的数值）。用例都用这一份，正式表调数不影响它们。</summary>
    public static MergeToolSettings Tools => new(Dryer, Magnet, windRadius: 1, twinWindColumns: 3, twinWindRows: 4, sweepMaxLevel: 5,
        valueNumerator: 3, valueDenominator: 2, new MergeButterflySettings(Butterfly,
            new ToolLevelGap[] { new(8, 1), new(6, 2), new(1, 3) }, twinFills: 3, new BoardPoint[] { new(1, 3), new(3, 7), new(5, 3) },
            spreadDistance: 3, spreadWeight: 5, windFillWeight: 10000, windSweptWeight: 100, windValueWeight: 1));

    /// <summary>取样那天的五张订单，每张一件。编号用正式表里的，订单卡才有角色。</summary>
    public static MergeOrder[] Orders => new[] { (30031, 302), (30032, 902), (1010, 305), (1009, 904), (1008, 306) }
        .Select(order => new MergeOrder(order.Item1, new[] { new PieceCount(order.Item2, 1) }, Array.Empty<RewardEntry>())).ToArray();

    /// <summary>两件道具所在的格子：把后一件拖到前一件上。</summary>
    public const int Target = 31;
    public const int Source = 32;

    /// <summary>配置的动画速度。</summary>
    public const float Speed = 1.2f;

    /// <summary>63 格，0 为空；道具的两格写 -1。</summary>
    public static readonly int[] Board =
    {
        301, 903, 1003, 304, 0, 902, 503,
        1002, 304, 301, 904, 505, 301, 903,
        904, 503, 0, 1001, 303, 1003, 302,
        303, 905, 1002, 301, 903, 304, 0,
        1003, 301, 504, -1, -1, 902, 505,
        304, 902, 0, 303, 1001, 301, 904,
        0, 505, 301, 903, 502, 504, 1002,
        302, 1001, 904, 304, 0, 503, 301,
        503, 903, 303, 1003, 902, 302, 504
    };

    // 订单保留的三格不被卷走。
    private static readonly int[] s_reserved = { 14, 36, 49 };

    /// <summary>双磁铁每轮的「源 目标 棋子 结果」。</summary>
    private static readonly string[] s_rounds =
    {
        "29 24 301 302,18 38 303 304,47 30 504 505,13 25 903 904,7 23 1002 1003,17 39 1001 1002,57 45 903 904,5 33 902 903," +
        "55 44 301 302,3 26 304 305,2 19 1003 1004,6 15 503 504,34 43 505 506,59 28 1003 1004,35 52 304 305,41 10 904 905," +
        "0 9 301 302,40 12 301 302,61 20 302 303,21 58 303 304,54 56 503 504",
        "58 38 304 305,9 24 302 303,11 30 505 506,45 25 904 905,48 39 1002 1003,1 33 903 904,56 15 504 505,28 19 1004 1005,44 12 302 303",
        "12 24 303 304,26 38 305 306,43 30 506 507,39 23 1003 1004,51 33 904 905",
        "8 24 304 305"
    };

    public static MergeToolWindPlan TwinWind()
    {
        var taken = Enumerable.Range(0, Board.Length).Where(cell => Board[cell] > 0 && !s_reserved.Contains(cell))
            .Select(cell => new MergeToolPiece(cell, Board[cell])).ToArray();
        // 扣掉 11、22 两件，换成订单缺的 305、306；其余飞回原格。
        var arrivals = new[] { new MergeToolPiece(11, 305), new MergeToolPiece(22, 306) }
            .Concat(taken.Where(piece => piece.Cell is not (11 or 22))).ToArray();
        return MergeToolWindPlan.Create(Columns, new MergeToolArea(Columns, Rows, Target, 3, 4), Target, true, Speed, taken, arrivals);
    }

    /// <summary>单风的局面：<see cref="Target"/> 格不放道具，放一件 903；造型机从 <see cref="Source"/> 拖到 <see cref="SingleTarget"/>。</summary>
    public const int SingleTarget = 24;
    public const int SinglePiece = 903;

    public static MergeToolWindPlan SingleWind()
    {
        // 扣掉 17、18、25、30、31 五件，换来两件 305；其余两件飞回原格。
        var taken = new[] { 17, 18, 23, 24, 25, 30, 31 }
            .Select(cell => new MergeToolPiece(cell, cell == Target ? SinglePiece : Board[cell])).ToArray();
        var arrivals = new[] { new MergeToolPiece(17, 305), new MergeToolPiece(18, 305), taken[2], taken[3] };
        return MergeToolWindPlan.Create(Columns, new MergeToolArea(Columns, Rows, SingleTarget, 1, 1), SingleTarget, false, Speed, taken, arrivals);
    }

    public static MergeToolMagnetPlan TwinMagnet() => MergeToolMagnetPlan.Create(Target, true, Pairs(s_rounds));

    /// <summary>单磁铁的局面同 <see cref="SingleWind"/>：磁铁从 <see cref="Source"/> 拖到 <see cref="SingleTarget"/> 的 301 上。</summary>
    public static MergeToolMagnetPlan SingleMagnet() => MergeToolMagnetPlan.Create(SingleTarget, false,
        Pairs(new[] { "55 24 301 302,0 9 301 302,44 29 301 302,40 12 301 302", "12 24 302 303,29 9 302 303", "9 24 303 304" }));

    /// <summary>磁力龙卷：磁铁从 <see cref="Source"/> 拖到 <see cref="Target"/> 的造型机上，先吸合双磁铁的第一轮，再满盘卷一次。</summary>
    public static MergeToolMagnetPlan Storm()
    {
        var rounds = Pairs(s_rounds.Take(1));
        var board = Apply(MergeToolMagnetPlan.Create(Target, true, rounds));
        var taken = new[] { 1, 8, 9, 10, 11, 12, 15, 19, 20, 22, 23, 24, 25, 26, 28, 30, 33, 38, 39, 44, 45, 46, 48, 50, 51, 56, 58, 60, 62 }
            .Select(cell => new MergeToolPiece(cell, board[cell])).ToArray();
        // 扣掉 1、10、50 三件，换成订单缺的一件 306；其余飞回原格。
        var arrivals = new[] { new MergeToolPiece(1, 306) }.Concat(taken.Where(piece => piece.Cell is not (1 or 10 or 50)));
        return MergeToolMagnetPlan.Create(Target, true, rounds, new MergeToolSweep(taken, arrivals, 1), Speed);
    }

    /// <summary>照磁铁的排期把样片棋盘推到最后；道具的格子为空，单磁铁的 <see cref="Target"/> 格放 <see cref="SinglePiece"/>。</summary>
    public static int[] Apply(MergeToolMagnetPlan plan)
    {
        var board = Board.Select(piece => System.Math.Max(0, piece)).ToArray();
        if (!plan.Dual)
            board[Target] = SinglePiece;
        foreach (var move in plan.Moves)
        {
            board[move.Pair.Source] = 0;
            board[move.Pair.Target] = move.Pair.Result;
        }
        if (plan.Storm == null)
            return board;
        foreach (var piece in plan.Storm.Taken)
            board[piece.Cell] = 0;
        foreach (var piece in plan.Storm.Arrivals)
            board[piece.Cell] = piece.Piece;
        return board;
    }

    /// <summary>
    /// 蝴蝶的局面（#610）：策划版 GM 的“双蝴蝶”“蝴蝶＋磁铁”试用档，两件道具在 <see cref="Source"/>、<see cref="Target"/> 格，写 -1。
    /// </summary>
    public static readonly int[] ButterflyBoard =
    {
        301, 903, 502, 303, 0, 902, 503,
        1002, 302, 301, 903, 502, 303, 1001,
        303, 901, 0, 1001, 303, 1002, 302,
        503, 902, 1002, 301, 903, 302, 0,
        1002, 301, 502, -1, -1, 902, 1002,
        302, 1001, 0, 303, 1002, 301, 903,
        0, 502, 301, 903, 302, 503, 1002,
        302, 1001, 502, 303, 0, 503, 301,
        503, 903, 303, 1002, 902, 302, 502
    };

    /// <summary>试用档那天的五张订单，第四张开局就能交。编号用正式表里的，订单卡才有角色。</summary>
    public static MergeOrder[] ButterflyOrders => new[]
        {
            (30051, new[] { 1003 }), (30052, new[] { 304, 502 }), (30053, new[] { 305 }), (30054, new[] { 903, 303 }), (30055, new[] { 504, 303 })
        }
        .Select(order => new MergeOrder(order.Item1, order.Item2.Select(piece => new PieceCount(piece, 1)).ToArray(), Array.Empty<RewardEntry>()))
        .ToArray();

    /// <summary>双蝶补三件，从 <see cref="Source"/> 拖到 <see cref="Target"/>：材料格、材料、补上的棋子、订单。</summary>
    public static readonly (int Cell, int From, int Piece, int Order)[] TwinButterflyFills =
    {
        (8, 302, 305, 30053), (44, 301, 304, 30052), (11, 502, 504, 30055)
    };

    /// <summary>策划版触发双蝶、蝶加磁铁得到的事件。</summary>
    public static MergeEvent[] TwinButterflyEvents => new[]
        {
            new MergeEvent(MergeEventKind.ToolUsed, Source, Target, Butterfly, (int)MergeToolEffect.TwinButterfly),
            new MergeEvent(MergeEventKind.SecondToolUsed, Target, Target, Butterfly, 0)
        }
        .Concat(TwinButterflyFills.Select(fill => new MergeEvent(MergeEventKind.ButterflyFilled, fill.Cell, fill.Cell, fill.Piece, fill.Order)))
        .ToArray();

    /// <summary>同一局面点一下 <see cref="Source"/> 格的发夹：最左一列的 302 升成订单缺的 305。</summary>
    public static MergeEvent[] SingleButterflyEvents => new[]
    {
        new MergeEvent(MergeEventKind.ToolUsed, Source, Source, Butterfly, (int)MergeToolEffect.Butterfly),
        new MergeEvent(MergeEventKind.ButterflyFilled, 35, 35, 305, 30053)
    };

    /// <inheritdoc cref="TwinButterflyEvents"/>
    public static MergeEvent[] ButterflyMagnetEvents => new[]
    {
        new MergeEvent(MergeEventKind.ToolUsed, Source, Target, Magnet, (int)MergeToolEffect.ButterflyMagnet),
        new MergeEvent(MergeEventKind.SecondToolUsed, Target, Target, Butterfly, 0),
        new MergeEvent(MergeEventKind.ToolMerged, 8, 46, 303, 1),
        new MergeEvent(MergeEventKind.ToolMerged, 35, 26, 303, 1),
        new MergeEvent(MergeEventKind.ToolMerged, 26, 46, 304, 2),
        new MergeEvent(MergeEventKind.ButterflyFilled, 46, 46, 305, 30053)
    };

    /// <summary>
    /// 蝶加造型机（#613）：策划版 GM 的“蝴蝶＋吹风机”试用档，棋盘同 <see cref="ButterflyBoard"/>，造型机从 <see cref="Source"/> 拖到
    /// <see cref="Target"/> 的蝴蝶上，风心都在这一格。五张订单都在场时补四件，九件全扣。
    /// </summary>
    public const int ButterflyWindCenter = 18;

    public static readonly (int Cell, int Piece, int Order)[] ButterflyWindFourFills =
    {
        (10, 305, 30053), (11, 304, 30052), (12, 504, 30055), (17, 1003, 30051)
    };

    /// <summary>不放订单 30051：补三件，24、26 两格飞回。</summary>
    public static readonly (int Cell, int Piece, int Order)[] ButterflyWindThreeFills =
    {
        (10, 305, 30053), (11, 304, 30052), (12, 504, 30055)
    };

    /// <summary>只放订单 30053：补一件，扣四件，其余飞回。</summary>
    public static readonly (int Cell, int Piece, int Order)[] ButterflyWindOneFills = { (10, 305, 30053) };

    /// <summary>不放订单 30053、棋盘用 <see cref="ButterflyDepotBoard"/>：扣一件换四件，两件落在道具腾出的格子，最后一件进临时奖励仓。</summary>
    public static readonly (int Cell, int Piece, int Order)[] ButterflyWindDepotFills =
    {
        (24, 304, 30052), (31, 504, 30055), (32, 1003, 30051), (-1, 903, 30054)
    };

    /// <summary>没有空格的局面：空格放 901，903 都换成 902，24 格放一件 505。</summary>
    public static int[] ButterflyDepotBoard => ButterflyBoard
        .Select((piece, cell) => cell == 24 ? 505 : piece == 0 ? 901 : piece == 903 ? 902 : piece).ToArray();

    /// <summary>策划版触发蝶加造型机得到的事件。</summary>
    public static MergeEvent[] ButterflyWindFourEvents =>
        ButterflyWind(ButterflyBoard, new[] { 10, 11, 12, 17, 18, 19, 24, 25, 26 }, ButterflyWindFourFills);

    /// <inheritdoc cref="ButterflyWindFourEvents"/>
    public static MergeEvent[] ButterflyWindThreeEvents =>
        ButterflyWind(ButterflyBoard, new[] { 10, 11, 12, 17, 18, 19, 25 }, ButterflyWindThreeFills);

    /// <inheritdoc cref="ButterflyWindFourEvents"/>
    public static MergeEvent[] ButterflyWindOneEvents =>
        ButterflyWind(ButterflyBoard, new[] { 10, 11, 12, 17 }, ButterflyWindOneFills);

    /// <inheritdoc cref="ButterflyWindFourEvents"/>
    public static MergeEvent[] ButterflyWindDepotEvents => ButterflyWind(ButterflyDepotBoard, new[] { 24 }, ButterflyWindDepotFills);

    // 四个局面卷入的都是同样九格，差别在扣了哪几件。
    private static MergeEvent[] ButterflyWind(int[] board, int[] spent, (int Cell, int Piece, int Order)[] fills) => new[]
        {
            new MergeEvent(MergeEventKind.ToolUsed, Source, Target, Dryer, (int)MergeToolEffect.ButterflyWind),
            new MergeEvent(MergeEventKind.SecondToolUsed, Target, Target, Butterfly, 0)
        }
        .Concat(new[] { 10, 11, 12, 17, 18, 19, 24, 25, 26 }
            .Select(cell => new MergeEvent(MergeEventKind.PieceSwept, cell, cell, board[cell], spent.Contains(cell) ? 1 : 0)))
        .Concat(fills.Select(fill => new MergeEvent(MergeEventKind.ButterflyFilled, ButterflyWindCenter, fill.Cell, fill.Piece, fill.Order)))
        .ToArray();

    /// <summary>蝴蝶表现的排期；样片里的棋子编号都是链号加等级，低一级就是减一。</summary>
    public static MergeToolButterflyPlan ButterflyPlan(MergeEvent[] events) =>
        MergeToolButterflyPlan.Of(Columns, Rows, events, cell => ButterflyBoard[cell], piece => piece - 1, Speed);

    private static MergeToolPair[][] Pairs(System.Collections.Generic.IEnumerable<string> rounds) => rounds.Select(round =>
        round.Split(',').Select(pair => pair.Split(' ').Select(int.Parse).ToArray())
            .Select(pair => new MergeToolPair(pair[0], pair[1], pair[2], pair[3])).ToArray()).ToArray();
}
