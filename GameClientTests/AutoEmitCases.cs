using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 自动补位的提交时机（原 PlayMode <c>AutoEmitterRefillsAfterSpaceAndCharge</c>，以及 <c>AutoEmitterFillsNeighboursWhenTheBoardIsIdle</c>、
/// <c>AutoEmitWaitsForTheDraggedPiece</c> 的逻辑部分）：棋盘空闲、没有拿着棋子、有可补位的自动发射器时，
/// 每次整体重新显示后的下一次 Tick 提交一条；页面自己提交，用例只观察提交了几条、补到哪里。
/// 棋盘 5×5，自动发射器在中心格 12。
/// </summary>
internal static class AutoEmitCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(AutoEmitSubmitsOnceWhenIdleAfterLanding), AutoEmitSubmitsOnceWhenIdleAfterLanding),
        (nameof(AutoEmitRefillsAfterSpaceSkipAndChargeEnd), AutoEmitRefillsAfterSpaceSkipAndChargeEnd),
        (nameof(AutoEmitWaitsWhileDragging), AutoEmitWaitsWhileDragging)
    ];

    private const int Width = 5, Center = 12;
    private static readonly int[] s_neighbours = NeighboursOf(Width, Center);

    /// <summary>中心格放 <paramref name="center"/>，八邻格的前 <paramref name="prefilled"/> 格摆可删除的棋子 5，其余空格。</summary>
    private static Board AutoBoard(string center, int prefilled = 0, int uses = 16, int chargeSeconds = 600) =>
        new(Build(Width, string.Join(' ', Enumerable.Range(0, Width * Width).Select(cell =>
                cell == Center ? center : s_neighbours.Take(prefilled).Contains(cell) ? $"{Plain}N" : "0E")),
            autoUses: uses, chargeSeconds: chargeSeconds));

    private static int[] Filled(MergeCommitted commit) => commit.Events
        .Where(item => item.Kind == MergeEventKind.PieceSpawned).Select(item => item.Target).ToArray();

    /// <summary>
    /// GM 放自动发射器：放置落地前不提交；落地后的 Tick 恰好提交一条，产物都从中心飞向八邻格（按 X、再按 Y），落地前不显示。
    /// 补满后再 Tick、点格子整体重新显示后再 Tick，提交条数都不变；自动发射器角标只有星星，16 次只用 8 次不充能。
    /// </summary>
    private static void AutoEmitSubmitsOnceWhenIdleAfterLanding()
    {
        var board = AutoBoard("0E");
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(Center, AutoEmitter, 0), out var put) &&
                   put == MergeRejection.None, "GM 放自动发射器");
        board.Tick(3);
        Check.Equal(0, board.AutoEmits.Count(), "放置表现落地前没有提交自动补位");

        board.View.CompleteAll();
        Check.Equal(AutoEmitter, board.View.Data.Cells[Center].Piece, "提交前自动发射器已经落地显示");
        board.Tick();
        var commit = board.AutoEmits.Single();
        var spawned = commit.Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).ToArray();
        Check.True(spawned.All(item => item.Source == Center), "产物都从自动发射器飞出");
        Check.Sequence(s_neighbours, spawned.Select(item => item.Target), "补满八邻格，按 X、再按 Y");
        Check.True(s_neighbours.All(cell => board.View.Data.Cells[cell].Piece == 0), "产物落地前不显示");

        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "补位落地后");
        Check.Equal(MergeEmitterBadge.Star, board.View.Data.Cells[Center].EmitterBadge, "自动发射器只有星星角标");
        Check.Equal(0f, board.View.Data.Charges[Center], "16 次只用了 8 次，没有充能");

        board.Tick(3);
        Check.Equal(1, board.AutoEmits.Count(), "补满后到下一次整体重新显示之前不再提交");
        board.Logic.Tap(s_neighbours[0]);
        board.Tick(3);
        Check.Equal(1, board.AutoEmits.Count(), "整体重新显示后提交条数不变");
    }

    /// <summary>
    /// 每层 3 次、充能 12 秒，八邻格先摆 6 件：开局空闲补满剩下 2 格。删掉一个邻格后补上（次数用尽，进入充能）；
    /// 充能中再删一格不提交；跳过充能后补上；再删两格用尽次数，删第三格等到充能结束才补；最后点自动发射器，产出落在八邻格外。
    /// </summary>
    private static void AutoEmitRefillsAfterSpaceSkipAndChargeEnd()
    {
        const int uses = 3, chargeSeconds = 12, prefilled = 6;
        var board = AutoBoard($"{AutoEmitter}N", prefilled, uses, chargeSeconds);
        var data = board.View.Data;
        var autoEmits = board.AutoEmits;
        void Refilled(int count, int[] cells, string what)
        {
            board.Tick();
            Check.Equal(count, autoEmits.Count(), what);
            Check.Sequence(cells, Filled(autoEmits.Last()), what);
            board.View.CompleteAll();
        }

        Refilled(1, s_neighbours.Skip(prefilled).ToArray(), "空闲后只补空着的两格");

        DeleteByHand(board, s_neighbours[0]);
        Refilled(2, [s_neighbours[0]], "删掉一个邻格的棋子后补上");
        Check.True(board.Session.Project().ChargeEndTime(Center) > 0, "次数用尽进入充能");
        Check.True(data.Charges[Center] > 0, "次数用尽显示充能遮罩");

        DeleteByHand(board, s_neighbours[1]);
        board.Tick(3);
        Check.True(board.Session.Project().ChargeEndTime(Center) > 0, "仍在充能");
        Check.Equal(2, autoEmits.Count(), "充能中不提交");
        Check.Equal(0, board.Session.State.Cells[s_neighbours[1]], "腾出的格子空着");

        board.Logic.Tap(Center);
        Check.True(data.SkipPrice >= 0, "选中充能中的自动发射器出现跳过按钮");
        board.Logic.SkipCharge();
        Refilled(3, [s_neighbours[1]], "跳过充能后补位");
        Check.Equal(0f, data.Charges[Center], "跳过后充能遮罩消失");

        DeleteByHand(board, s_neighbours[2]);
        Refilled(4, [s_neighbours[2]], "腾出的格子补上");
        DeleteByHand(board, s_neighbours[3]);
        Refilled(5, [s_neighbours[3]], "腾出的格子补上");
        long chargeEnd = board.Session.Project().ChargeEndTime(Center);
        Check.True(chargeEnd > 0, "次数再次用尽");
        DeleteByHand(board, s_neighbours[4]);
        board.Session.LogicalTime = chargeEnd - 1;
        board.Tick(3);
        Check.Equal(5, autoEmits.Count(), "充能结束前不提交");
        board.Session.LogicalTime = chargeEnd;
        board.Tick();
        Refilled(6, [s_neighbours[4]], "充能结束后自己补位");
        Check.True(autoEmits.Last().After.LogicalTime >= chargeEnd, "到充能结束才补");

        board.Logic.Tap(Center);
        Check.Equal(0, board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter),
            "第一次点是选中");
        board.Logic.Tap(Center);
        var taps = board.Session.Committed.Where(commit => commit.Command.Kind == MergeCommandType.TapEmitter).ToArray();
        Check.Equal(1, taps.Length, "第二次点产出");
        var outside = Filled(taps[0]);
        Check.Equal(1, outside.Length, "每次一件");
        Check.True(!s_neighbours.Contains(outside[0]) && outside[0] != Center, "落在八邻格外");
        board.View.CompleteAll();
        board.Tick(3);
        Check.Equal(6, autoEmits.Count(), "八邻格满时不再补位");
    }

    /// <summary>
    /// 拿起一个邻格的棋子不松手：期间腾出的另一个邻格落地、棋盘空闲后也不补；松手把棋子放到八邻格外，
    /// 松手当时不提交，下一次 Tick 提交一条，补上拿走的格子和腾出的格子。
    /// </summary>
    private static void AutoEmitWaitsWhileDragging()
    {
        var board = AutoBoard($"{AutoEmitter}N");
        board.Tick();
        board.View.CompleteAll();
        Check.Equal(1, board.AutoEmits.Count(), "开局空闲后补满");

        int held = s_neighbours[0], vacated = s_neighbours[7], outside = 0;
        board.Logic.SetDragging(true);
        Check.True(board.Session.TrySubmit(MergeCommand.Delete(vacated), out var deleted) && deleted == MergeRejection.None,
            "删掉一个邻格的棋子");
        board.View.CompleteAll();
        board.Tick(3);
        Check.Equal(1, board.AutoEmits.Count(), "拿着棋子时腾出的邻格不被补位");
        Check.Equal(0, board.Session.State.Cells[vacated], "腾出的格子空着");

        board.Logic.SetDragging(false);
        board.Logic.Drag(held, outside);
        Check.Equal(0, board.Session.State.Cells[held], "松手后棋子移走");
        Check.Equal(1, board.AutoEmits.Count(), "松手当时还没提交");
        board.Tick();
        Check.Equal(2, board.AutoEmits.Count(), "松手后补位");
        Check.Sequence([held, vacated], Filled(board.AutoEmits.Last()), "补上拿走的格子和腾出的格子");
    }

    /// <summary>选中一格，出现删除按钮后点删除，等删除落地。</summary>
    private static void DeleteByHand(Board board, int cell)
    {
        board.Logic.Tap(cell);
        Check.True(board.View.Data.CanDelete, $"选中第 {cell} 格出现删除按钮");
        board.Logic.Delete();
        Check.Equal(0, board.Session.State.Cells[cell], $"第 {cell} 格的棋子被删除");
        board.View.CompleteAll();
    }
}
