using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 右上角应援礼盒入口与订单星标（spec #588）：进度等星星落地才加、什么时候待领、点了做什么。
/// 受控订单都要一件 6（二级），首盒发的一级材料是 5；目标取 <see cref="OpenAssist"/>：首盒 2 星，之后 3 星。
/// </summary>
internal static class AssistCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(AssistEntryFollowsTheProgress), AssistEntryFollowsTheProgress),
        (nameof(AssistOrderStarsShowOnlyWhenTheyCount), AssistOrderStarsShowOnlyWhenTheyCount),
        (nameof(AssistReadyEntryClaimsWithOneTap), AssistReadyEntryClaimsWithOneTap),
        (nameof(AssistEntryHoldsBackWhenTheGiftCannotBeClaimed), AssistEntryHoldsBackWhenTheGiftCannotBeClaimed),
        (nameof(AssistNoticeWaitsForAClearBoard), AssistNoticeWaitsForAClearBoard)
    ];

    private const int Need = 6;

    /// <summary>每个经营日 <paramref name="ordersPerDay"/> 单，订单 ID 从 101 起连续；棋盘上有 <paramref name="pieces"/> 件 6，一行。</summary>
    private static Board Open(MergeAssistSettings assist, int pieces, params int[] ordersPerDay)
    {
        int id = 100;
        var days = ordersPerDay.Select((count, day) =>
            new MergeDay(day + 1, [Gold(1)], Enumerable.Range(0, count).Select(_ => ++id).ToArray())).ToArray();
        return new Board(Build(8, string.Join(' ', Enumerable.Range(0, 8).Select(cell => cell < pieces ? $"{Need}N" : "0E")),
            orders: days.SelectMany(day => day.OrderIds).Select(order => new MergeOrder(order, [new(Need, 1)], [])).ToArray(),
            days: days, assist: assist));
    }

    private static void Expect(Board board, int stars, int target, bool ready, string what)
    {
        var entry = board.View.Data.Assist;
        Check.True(entry.Shown, $"{what}：入口显示");
        Check.Equal((stars, target, ready), (entry.Stars, entry.Target, entry.Ready), $"{what}：星数、目标、待领");
    }

    private static IEnumerable<FakePlayback> Playing(Board board, MergeEventKind kind) =>
        board.View.Pending.Where(play => play.Event.Kind == kind);

    /// <summary>交付一单，推进到棋子已送到、订单完成和星星正在同时播。</summary>
    private static void DeliverUntilTheStarFlies(Board board, int index)
    {
        board.Logic.DeliverOrder(index);
        Playing(board, MergeEventKind.PieceDelivered).Single().Complete();
        Check.Equal(1, Playing(board, MergeEventKind.OrderDelivered).Count(), "订单完成在播");
        Check.Equal(1, Playing(board, MergeEventKind.AssistStarAdded).Count(), "星星与订单完成同时起飞");
    }

    /// <summary>
    /// 第 2 天解锁：换天全部播完前没有入口；交付后星星落地前进度不变，落地就加 1，不等订单的其余表现；
    /// 星星比其余表现慢时也等它落地任务才结束；跳到终态直接是最新值。最后一天领奖播完后入口隐藏。
    /// </summary>
    private static void AssistEntryFollowsTheProgress()
    {
        var board = Open(OpenAssist(unlockDay: 2), 3, 1, 3);
        var data = board.View.Data;
        Check.True(!data.Assist.Shown, "解锁前隐藏");
        board.Logic.TapAssist();
        Check.Equal(0, board.View.Tips.Count, "没有入口时点击无效");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.True(!data.Assist.Shown && !data.Orders.Any(order => order.AssistStar), "第 1 天交单不攒星");

        board.Logic.TapProgressCard();
        Check.Equal(2, board.Session.State.Day, "逻辑已是第 2 天");
        Check.True(!data.Assist.Shown, "换天播完前仍隐藏");
        board.View.CompleteAll();
        Expect(board, 0, 2, false, "第 2 天");

        DeliverUntilTheStarFlies(board, 0);
        Check.Equal(1, board.Session.State.AssistStars, "逻辑立即加星");
        Expect(board, 0, 2, false, "星星还在飞");
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Expect(board, 1, 2, false, "星星落地");
        Check.True(!board.Logic.Idle && data.ProgressDone == 0, "订单的表现还在播");
        board.View.CompleteAll();
        Expect(board, 1, 2, false, "全部播完");

        DeliverUntilTheStarFlies(board, 1);
        while (board.View.Pending.FirstOrDefault(play => play.Event.Kind != MergeEventKind.AssistStarAdded) is { } other)
            other.Complete();
        Check.True(!board.Logic.Idle, "其余播完仍等星星");
        Expect(board, 1, 2, false, "只剩星星在飞");
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Check.True(board.Logic.Idle, "星星落地后结束");
        Check.Equal(2, data.Assist.Stars, "满星");

        board.Logic.TapAssist();
        Put(board, Need);
        DeliverUntilTheStarFlies(board, 2);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Expect(board, 1, 3, false, "跳到终态");

        board.Logic.TapProgressCard();
        board.View.CompleteAll();
        Check.True(board.Session.State.AllDaysCompleted, "全部完成");
        Check.True(!data.Assist.Shown, "全部完成后隐藏");
    }

    /// <summary>
    /// 星标只在交付会加星时出现：正在交付的那张留着自己的星，逻辑一满，其余订单的星立即消失；领取后重新出现。
    /// </summary>
    private static void AssistOrderStarsShowOnlyWhenTheyCount()
    {
        var board = Open(OpenAssist(), 3, 4);
        var data = board.View.Data;
        bool Star(int order) => data.Orders.Single(item => item.OrderId == order).AssistStar;
        Check.True(data.Orders.All(order => order.AssistStar), "开局每张订单都有星标");
        board.Logic.DeliverOrder(0);
        Check.True(Star(101) && Star(102) && Star(103), "差一颗满：都有");
        board.Logic.DeliverOrder(1);
        Check.True(Star(101) && Star(102), "交付中的两张留着自己的星");
        Check.True(!Star(103) && !Star(104), "已满，其余订单没有");
        board.View.CompleteAll();
        Check.True(!data.Orders.Any(order => order.AssistStar), "满星期间没有");
        board.Logic.DeliverOrder(2);
        Check.True(!Star(103) && !Playing(board, MergeEventKind.AssistStarAdded).Any(), "满星时交付不出星");
        board.View.CompleteAll();
        board.Logic.TapAssist();
        Check.True(data.Orders.Single().AssistStar, "领取后重新攒星");
    }

    /// <summary>最后一颗星落地才待领；待领时连点只提交一次领取，星数清零、目标换成后续的；没满时点击只提示还差几单。</summary>
    private static void AssistReadyEntryClaimsWithOneTap()
    {
        var board = Open(OpenAssist(), 2, 4);
        int Claims() => board.Session.Submitted.Count(item => item.Command.Kind == MergeCommandType.ClaimAssistBox);
        board.Logic.TapAssist();
        Check.Sequence([$"#{MergeAssistView.TEXT_NEED_ORDERS}(2)"], board.View.Tips, "还差 2 单");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        DeliverUntilTheStarFlies(board, 1);
        Expect(board, 1, 2, false, "最后一颗还在飞");
        board.Logic.TapAssist();
        Check.Equal(0, Claims(), "星星落地前不能领");
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Expect(board, 2, 2, true, "满星待领");

        board.Logic.TapAssist();
        board.Logic.TapAssist();
        board.Logic.TapAssist();
        Check.Equal(1, Claims(), "连点只提交一次");
        Check.Equal(1, board.Session.State.AssistBoxes, "领到一盒");
        Expect(board, 0, 3, false, "领取后");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "全部播完");
    }

    /// <summary>
    /// 满星但当天到上限、后续礼盒没有缺件时不显示待领，点击说明原因；首盒没有可发的材料时照策划版仍显示待领，点了才提示，星数不变。
    /// </summary>
    private static void AssistEntryHoldsBackWhenTheGiftCannotBeClaimed()
    {
        var board = Open(OpenAssist(limits: [new(1, 1)]), 0, 2);
        AddStars(board, 2);
        Expect(board, 2, 2, true, "没到上限");
        board.Logic.TapAssist();
        AddStars(board, 3);
        Expect(board, 3, 3, false, "到了当日上限");
        board.Logic.TapAssist();
        Check.Equal($"#{MergeAssistView.TEXT_DAY_LIMIT}", board.View.Tips[^1], "说明今日已领");

        board = Open(OpenAssist(needMissingFromDay: 1), 0, 1);
        AddStars(board, 2);
        board.Logic.TapAssist();
        Put(board, Need);
        AddStars(board, 3);
        Expect(board, 3, 3, false, "没有缺件");
        board.Logic.TapAssist();
        Check.Equal($"#{MergeAssistView.TEXT_NO_MISSING}", board.View.Tips[^1], "说明委托已备齐");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.True(!board.View.Data.Assist.Ready, "没有在场订单也不待领");

        // 首盒：唯一的订单已经备齐，棋盘上也没有发射器，没有可发的一级材料。
        board = Open(OpenAssist(), 1, 1);
        AddStars(board, 2);
        Expect(board, 2, 2, true, "首盒没有可发的材料");
        board.Logic.TapAssist();
        Check.Equal($"#{MergeAssistView.TEXT_NO_FIRST_PIECE}", board.View.Tips[^1], "点了才提示");
        Expect(board, 2, 2, true, "被拒后星数不变");
    }

    /// <summary>待领气泡：交单的表现播完、上面没有弹窗时才露出来；弹窗和换天期间提醒也不开始计时。</summary>
    private static void AssistNoticeWaitsForAClearBoard()
    {
        var board = Open(OpenAssist(), 1, 2);
        board.Tick();
        Check.True(!board.Logic.AssistNoticeClear, "没满星没有气泡");
        AddStars(board, 1);
        DeliverUntilTheStarFlies(board, 0);
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Check.True(board.View.Data.Assist.Ready && board.Logic.AssistAwake, "满星，开始计时");
        Check.True(!board.Logic.AssistNoticeClear, "交单还在播，气泡让开");
        board.View.CompleteAll();
        Check.True(board.Logic.AssistNoticeClear, "播完后露出来");
        board.OverlayOpen = true;
        board.Tick();
        Check.True(!board.Logic.AssistNoticeClear && !board.Logic.AssistAwake, "弹窗开着");
        board.OverlayOpen = false;
        board.Tick();
        Check.True(board.Logic.AssistNoticeClear, "弹窗关掉后恢复");
    }

    private static void AddStars(Board board, int count)
    {
        board.View.CompleteAll();
        Check.True(board.Session.TrySubmit(MergeCommand.GmAddAssistStars(count), out var rejection) && rejection == MergeRejection.None,
            $"GM 加 {count} 颗星（{rejection}）");
        board.View.CompleteAll();
    }

    private static void Put(Board board, int piece)
    {
        board.View.CompleteAll();
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, piece, 0), out _), $"GM 放 {piece}");
        board.View.CompleteAll();
    }
}
