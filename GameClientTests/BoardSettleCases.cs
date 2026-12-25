using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 松手与收拢（spec #266 输入与显示、票 #270）：移动、交换立即兑现、不加锁，可立即再拿起；盘外、同格、无效释放与拒绝不改玩法；
/// 入包只尝试入包，失败时棋子留在原格；交换后立即交付，订单只兑现一次。收拢的剩余距离按 exp(−速度 × 秒) 衰减到终止距离。
/// 收拢的显示、射线和再抓由 PlayMode BoardSettle 用例覆盖。
/// </summary>
internal static class BoardSettleCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardSettleDecaysByTheConfiguredSpeedAndEndDistance), BoardSettleDecaysByTheConfiguredSpeedAndEndDistance),
        (nameof(BoardSettleMoveAndSwapLandAtOnceWithoutLocks), BoardSettleMoveAndSwapLandAtOnceWithoutLocks),
        (nameof(BoardSettleFailedReleasesKeepThePlay), BoardSettleFailedReleasesKeepThePlay),
        (nameof(BoardSettleDeliveringRightAfterASwapLandsOnce), BoardSettleDeliveringRightAfterASwapLandsOnce),
        (nameof(BoardSettleReversedOpeningMergeSelectsTheResult), BoardSettleReversedOpeningMergeSelectsTheResult)
    ];

    /// <summary>开局教学合成（5 从格 0 到格 1）反着拖：结果按正向落在格 1，选中跟到结果，不停在腾空的格 0。</summary>
    private static void BoardSettleReversedOpeningMergeSelectsTheResult()
    {
        var board = new Board(Build(2, "5N 5N 0E 0E", Settings(openingMerges: [new OpeningMerge(0, 0, 1, 0, Plain)])));
        Check.True(board.Logic.Drag(1, 0), "反着拖被接受");
        Check.Equal(1, board.View.Data.Selected, "选中跟到合成结果");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "播完后显示最新状态");
        Check.Equal(6, board.View.Data.Cells[1].Piece, "结果在正向的目标格");
        Check.Equal(1, board.View.Data.Selected, "播完后仍选中结果");
    }

    /// <summary>
    /// 正式值速度 10、终止距离 1：一格（150）收拢约 0.501 秒，结束时剩余正好是终止距离；起点已在终止距离内为 0 秒。
    /// 换成速度 20、终止距离 5，同一段距离按新参数收拢。
    /// </summary>
    private static void BoardSettleDecaysByTheConfiguredSpeedAndEndDistance()
    {
        float seconds = MergeBoardSettle.Seconds(150, 10, 1);
        Check.True(Math.Abs(seconds - Math.Log(150) / 10) < 1e-5, $"一格收拢秒数（实际 {seconds}）");
        Check.True(Math.Abs(150 * MergeBoardSettle.Remaining(10, seconds) - 1) < 1e-3, "收拢结束时剩余终止距离");
        Check.True(Math.Abs(MergeBoardSettle.Remaining(10, 0.1f) - Math.Exp(-1)) < 1e-6, "0.1 秒剩余 e^-1");
        Check.Equal(0f, MergeBoardSettle.Seconds(1, 10, 1), "起点等于终止距离直接对齐");
        Check.Equal(0f, MergeBoardSettle.Seconds(0.5f, 10, 1), "起点在终止距离内直接对齐");
        float faster = MergeBoardSettle.Seconds(150, 20, 5);
        Check.True(Math.Abs(faster - Math.Log(30) / 20) < 1e-5, $"换配置后按新速度和终止距离（实际 {faster}）");
        Check.True(faster < seconds, "更快的配置更早结束");
    }

    /// <summary>移动、交换被接受时界面立即显示结果，没有表现任务、不锁格；新格立刻能再拿起，选中跟到目标。</summary>
    private static void BoardSettleMoveAndSwapLandAtOnceWithoutLocks()
    {
        var board = new Board(Build(2, "5N 0E 7N 0E"));
        Check.True(board.Logic.Drag(0, 1), "移动被接受");
        board.AssertShows(board.Session.State, "移动立即显示");
        Check.Equal(0, board.View.Plays.Count, "移动没有表现任务");
        Check.True(board.Logic.CanDrag(1), "移动后的棋子立即可再拿起");
        Check.Equal(1, board.View.Data.Selected, "选中跟到目标");

        Check.True(board.Logic.Drag(1, 2), "交换被接受");
        board.AssertShows(board.Session.State, "交换立即显示");
        Check.Equal(Other, board.View.Data.Cells[1].Piece, "被换的棋子到源格");
        Check.Equal(Plain, board.View.Data.Cells[2].Piece, "拖动的棋子到目标格");
        Check.Equal(0, board.View.Plays.Count, "交换没有表现任务");
        Check.True(board.Logic.CanDrag(1) && board.Logic.CanDrag(2), "交换的两枚都立即可再拿起");
        Check.Equal(2, board.View.Data.Selected, "选中跟到交换目标");
    }

    /// <summary>
    /// 盘外（没有落点）、同格、遮罩目标、半遮罩不合成和气泡目标的释放都不被接受，玩法和显示不变、选中留在源格；
    /// 不能入包的气泡与满包时入包失败，棋子留在原格。
    /// </summary>
    private static void BoardSettleFailedReleasesKeepThePlay()
    {
        var board = new Board(Build(3, "5N 5B 7H 0E 6M 1N"));
        board.Logic.Tap(0);
        var before = board.Session.State;
        foreach (var (target, what) in new[] { (-1, "盘外"), (0, "同格"), (4, "遮罩"), (2, "半遮罩异链"), (1, "气泡目标") })
        {
            Check.Equal(false, board.Logic.Drag(0, target), $"{what}释放不被接受");
            Check.True(ReferenceEquals(before, board.Session.State), $"{what}释放玩法不变");
            board.AssertShows(before, $"{what}释放后显示不变");
            Check.Equal(0, board.View.Data.Selected, $"{what}释放后选中留在源格");
        }

        Check.Equal(false, board.Logic.StoreToBag(1), "气泡不能入包");
        Check.True(board.Logic.StoreToBag(5), "能入包的棋子入包");
        Check.Equal(-1, board.View.Data.Selected, "入包成功清选");
        var full = board.Session.State;
        Check.Equal(false, board.Logic.StoreToBag(0), "满包时入包失败");
        Check.True(ReferenceEquals(full, board.Session.State), "入包失败玩法不变");
        Check.Equal(Plain, board.View.Data.Cells[0].Piece, "入包失败棋子留在原格");
    }

    /// <summary>订单要 3：把 3 交换到另一格后立即交付，只交付一次、只有一枚交付棋子的表现，再交付不被接受。</summary>
    private static void BoardSettleDeliveringRightAfterASwapLandsOnce()
    {
        var board = new Board(Build(2, "3N 5N 0E 0E"));
        Check.True(board.Logic.Drag(0, 1), "交换被接受");
        board.Logic.DeliverOrder(0);
        board.Logic.DeliverOrder(0);
        Check.Equal(1, board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.DeliverOrder),
            "交付只被接受一次");
        var delivered = board.View.Plays.Where(play => play.Event.Kind == MergeEventKind.PieceDelivered).ToArray();
        Check.Equal(1, delivered.Length, "只有一枚交付棋子的表现");
        Check.Equal(1, delivered[0].Event.Source, "交付的棋子从交换后的格子出发");
        board.View.CompleteAll();
        Check.Sequence([true], board.Session.State.OrderDone, "订单兑现一次");
        board.AssertShows(board.Session.State, "播完后显示最新状态");
    }
}
