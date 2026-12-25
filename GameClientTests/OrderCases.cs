using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 订单栏、进度卡、领日奖励与恢复（原 PlayMode <c>ClaimEntryWaitsForAnEarlierOrderThatIsStillPlaying</c>、
/// <c>DeliveringTheSelectedPieceClearsTheSelectionWhenItLands</c>、<c>OrderBarClaimEntryAndRewardPopupFollowTheRulesPassedIn</c>，
/// 以及 <c>GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopup</c>、<c>RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullState</c>
/// 的逻辑断言）。交付与领取在提交时立即结算，订单卡、今日进度、进度卡状态和换天在表现落地时才变；领日奖励的表现时机见 <see cref="DayClaimCases"/>。
/// </summary>
internal static class OrderCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ProgressCardCountsFinishedOrders), ProgressCardCountsFinishedOrders),
        (nameof(ProgressCardBecomesClaimableAfterTheLastOrderLands), ProgressCardBecomesClaimableAfterTheLastOrderLands),
        (nameof(ProgressCardShowsTheNextDayOnceReleased), ProgressCardShowsTheNextDayOnceReleased),
        (nameof(LastConfiguredDayFinishesAfterTheClaim), LastConfiguredDayFinishesAfterTheClaim),
        (nameof(DeliveringTheSelectedPieceClearsTheSelectionOnLanding), DeliveringTheSelectedPieceClearsTheSelectionOnLanding),
        (nameof(OrderCardStaysUntilItsCompletionLands), OrderCardStaysUntilItsCompletionLands),
        (nameof(OrderViewDataFollowsTheSessionRules), OrderViewDataFollowsTheSessionRules),
        (nameof(RestoreDropsTasksAndRebuildsOrdersFromTheFullState), RestoreDropsTasksAndRebuildsOrdersFromTheFullState),
        (nameof(OrderCardBecomesDeliverableOnce), OrderCardBecomesDeliverableOnce),
        (nameof(OrdersReadyTogetherChimeOnce), OrdersReadyTogetherChimeOnce),
        (nameof(DeliverableCardsAreNotReplayedOnOpenOrRestore), DeliverableCardsAreNotReplayedOnOpenOrRestore),
        (nameof(DeliveredOrderIsNotReplayedWhenRestoredToBeforeDelivery), DeliveredOrderIsNotReplayedWhenRestoredToBeforeDelivery),
        (nameof(OrderDeliveryIsAcceptedOncePerValidDelivery), OrderDeliveryIsAcceptedOncePerValidDelivery),
        (nameof(OrderBarShowsOnlyActiveOrders), OrderBarShowsOnlyActiveOrders),
        (nameof(OrderBarRefillsAfterDelivery), OrderBarRefillsAfterDelivery),
        (nameof(UnlockedOrderLeadsTheBar), UnlockedOrderLeadsTheBar),
        (nameof(VariableNeedShowsTheChosenPiece), VariableNeedShowsTheChosenPiece)
    ];

    // 在场上限 2 的一天四单，按顺序：First 要 5，Second 要 1，Queued 要 7，Added 要 9、在 First 交付后才出现。单价 3，每单都是 1 级一件。
    private const int FirstOrder = 501, SecondOrder = 502, QueuedOrder = 503, AddedOrder = 504, UnitGold = 3;

    private static Board LimitedDay() => new(Build(4, "5N 1N 7N 9N 0E 0E 0E 0E",
        settings: Settings(activeOrderLimit: 2, orderGold: UnitGold),
        orders:
        [
            new(FirstOrder, [new(Plain, 1)], []),
            new(SecondOrder, [new(Produced, 1)], []),
            new(QueuedOrder, [new(Other, 1)], []),
            new(AddedOrder, [new(SingleLevel, 1)], [], afterOrderId: FirstOrder)
        ],
        days: [new(1, [Gold(1)], [FirstOrder, SecondOrder, QueuedOrder, AddedOrder])]));

    /// <summary>棋子都凑齐时，候场单和前置单没交付的追加单也不进订单栏、不亮订单底板；进度总数含它们；金币按等级和单价算。</summary>
    private static void OrderBarShowsOnlyActiveOrders()
    {
        var board = LimitedDay();
        var data = board.View.Data;
        Check.Sequence([FirstOrder, SecondOrder], data.Orders.Select(order => order.OrderId), "只显示在场的两单");
        Check.Sequence([MergeOrderBadge.Ready, MergeOrderBadge.Ready, MergeOrderBadge.None, MergeOrderBadge.None],
            data.OrderBadges.Take(4), "候场单要的 7、9 没有订单底板");
        board.AssertProgress(MergeProgressCard.InProgress, 0, 4, "开局");
        Check.Sequence([Gold(UnitGold)], data.Orders[0].Rewards, "订单卡显示算出的金币");
        Check.Sequence([], board.View.OrdersEntered, "打开页面不播入场");
    }

    /// <summary>
    /// 完成表现落地后才补位，补进来的各播一次入场，没动的不播；先交付没有追加单的 Second，再交付 First 后 Added 出现。
    /// 落地前跳到终态时直接显示补位后的订单栏，不播入场。
    /// </summary>
    private static void OrderBarRefillsAfterDelivery()
    {
        var board = LimitedDay();
        var view = board.View;
        var data = view.Data;
        board.Logic.DeliverOrder(1);
        Check.Sequence([FirstOrder, SecondOrder], data.Orders.Select(order => order.OrderId), "完成表现落地前不补位");
        view.CompleteAll();
        Check.Sequence([FirstOrder, QueuedOrder], data.Orders.Select(order => order.OrderId), "候场的 Queued 补位");
        Check.Sequence([QueuedOrder], view.OrdersEntered, "只有补位的播入场");
        board.AssertProgress(MergeProgressCard.InProgress, 1, 4, "交付一单");

        var beforeAdded = board.Session.Game.Clone();
        board.Logic.DeliverOrder(0);
        view.CompleteAll();
        Check.Sequence([AddedOrder, QueuedOrder], data.Orders.Select(order => order.OrderId), "前置单交付后追加单出现在最前");
        Check.Sequence([QueuedOrder, AddedOrder], view.OrdersEntered, "追加单播入场");
        board.Logic.Refresh();
        Check.Equal(2, view.OrdersEntered.Count, "之后的重算不再入场");

        board.Session.Restore(beforeAdded);
        board.Logic.DeliverOrder(0);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.Sequence([AddedOrder, QueuedOrder], data.Orders.Select(order => order.OrderId), "跳到终态直接显示补位后的订单栏");
        Check.Equal(2, view.OrdersEntered.Count, "恢复和跳到终态都不播入场");
    }

    /// <summary>
    /// 刚解锁的追加单排最前，越过先前就凑齐的 Second；之后 Queued 凑齐，排到它前面；追加单自己凑齐又回到最前，其余按平时排。
    /// 再交付 Second 后全部按平时排（凑齐的在前，同类按当天序列）。规则里在场订单的顺序始终不变。
    /// 恢复到两单都已交付的状态时不知道先后，追加单不提前。
    /// </summary>
    private static void UnlockedOrderLeadsTheBar()
    {
        var board = new Board(Build(4, "5N 1N 0E 0E 0E 0E 0E 0E", orders:
            [
                new(FirstOrder, [new(Plain, 1)], []), new(QueuedOrder, [new(Other, 1)], []),
                new(SecondOrder, [new(Produced, 1)], []),
                new(AddedOrder, [new(SingleLevel, 1)], [], afterOrderId: FirstOrder)
            ],
            days: [new(1, [Gold(1)], [FirstOrder, QueuedOrder, SecondOrder, AddedOrder])]));
        var session = board.Session;
        void Expect(string what, params int[] orders) =>
            Check.Sequence(orders, board.View.Data.Orders.Select(order => order.OrderId), what);
        void Put(int piece)
        {
            Check.True(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, piece, 0), out _), $"GM 放 {piece}");
            board.View.CompleteAll();
        }

        Expect("开局：凑齐的在前", FirstOrder, SecondOrder, QueuedOrder);
        board.Logic.DeliverOrder(0);
        Expect("完成表现落地前不变", FirstOrder, SecondOrder, QueuedOrder);
        board.View.CompleteAll();
        Expect("追加单没凑齐也排最前", AddedOrder, SecondOrder, QueuedOrder);
        Check.Sequence([1, 2, 3], MergeOrders.Active(session.Rules, session.State), "规则里在场订单仍按配置顺序");
        Put(Other);
        Expect("之后凑齐的排到追加单前面", QueuedOrder, AddedOrder, SecondOrder);
        Put(SingleLevel);
        Expect("追加单凑齐后回到最前", AddedOrder, QueuedOrder, SecondOrder);
        board.Logic.DeliverOrder(1);
        board.View.CompleteAll();
        Expect("再交付一单后按平时排", SecondOrder, AddedOrder);

        var both = MergeGame.Create(session.Rules, Fixture.OpeningTime);
        session.Restore(both.Clone());
        Check.Equal(MergeRejection.None, both.Submit(MergeCommand.DeliverOrder(SecondOrder), 1, Fixture.OpeningTime).Rejection, "交付 Second");
        Check.Equal(MergeRejection.None, both.Submit(MergeCommand.DeliverOrder(FirstOrder), 2, Fixture.OpeningTime).Rejection, "交付 First");
        session.Restore(both);
        Expect("恢复后不知道交付先后，按平时排", QueuedOrder, AddedOrder);
    }

    /// <summary>
    /// 可变需求定为第二候选 6（2 级）：订单卡的需求、数量、金币和订单底板，详情页的订单状态都按 6，
    /// 表里写的 7 和首选 8 没有底板。凑够两件后可以交付。
    /// </summary>
    private static void VariableNeedShowsTheChosenPiece()
    {
        const int order = 601, chosen = 6, preferred = 8;
        var board = new Board(Build(4, "6N 7N 0E 0E", settings: Settings(orderGold: UnitGold),
            orders: [new(order, [new(Other, 2)], [], firstNeedChoices: [preferred, chosen, Merged])],
            days: [new(1, [Gold(1)], [order])]));
        var data = board.View.Data;
        var card = data.Orders.Single();
        Check.Sequence([new PieceCount(chosen, 2)], card.Requirements, "需求是手上有的 6，数量照订单表");
        Check.Sequence([1], card.Owned, "已有一件 6");
        Check.Sequence([Gold(2 * 2 * UnitGold)], card.Rewards, "金币按 6 的等级算");
        Check.Sequence([MergeOrderBadge.Tick, MergeOrderBadge.None], data.OrderBadges.Take(2), "要两件只齐一件：勾画在 6 上，不在 7 上");

        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, chosen, 0), out var put) &&
                   put == MergeRejection.None, "GM 再放一件 6");
        board.View.CompleteAll();
        board.Logic.OpenDetail(chosen, MergeDetailContext.InfoBar);
        Check.Equal(MergeDetailOrderStatus.OrderReady, data.Detail.Chain.Single(item => item.PieceId == chosen).Order, "详情页：6 整单已齐");
        board.Logic.OpenDetail(Other, MergeDetailContext.InfoBar);
        Check.True(data.Detail.Chain.All(item => item.Order == MergeDetailOrderStatus.None), "详情页：7、8 没有订单要");
        board.Logic.DeliverOrder(0);
        Check.True(board.Session.State.OrderDone[0], "交付成功");
    }

    // 第 1 天两单：Big 要 1×2、5×1，给 3 金币和棋子 7；Small 要 1×1，给 1 金币。日奖励 4 钻石、棋子 7×2、6 体力。
    // 第 2 天一单 Next 要 5×1，给 1 金币。金币按棋子等级算（都是 1 级、单价 1）。
    private const int BigOrder = 101, SmallOrder = 102, NextOrder = 103, Big = 0, Small = 1;
    private const int BigGold = 3, SmallGold = 1, DayDiamond = 4, DayPieces = 2, DayStamina = 6;
    // 格 4 是第 2 天解锁的经营日遮罩，格 5 第 3 天解锁。两单都交付后格 9 的 5 还在（Big 扣的是格 8 的 5），格 6 一直空着。
    private const int UnlockingMask = 4, LaterMask = 5, EmptyCell = 6, LeftoverPlain = 9;

    /// <summary>4×3：产品 1 在格 0、1、2，5 在格 8、9，格 3、10 是不相关的 9，格 6、7、11 空。</summary>
    private static Board TwoOrderDay() => new(Build(4, "1N 1N 1N 9N 9D 9D 0E 0E 5N 5N 9N 0E",
        unlockDays: new() { [UnlockingMask] = 2, [LaterMask] = 3 },
        orders:
        [
            new(BigOrder, [new(Produced, 2), new(Plain, 1)], [new(RewardType.Piece, Other, 1)]),
            new(SmallOrder, [new(Produced, 1)], []),
            new(NextOrder, [new(Plain, 1)], [])
        ],
        days:
        [
            new(1, [new(RewardType.Diamond, 0, DayDiamond), new(RewardType.Piece, Other, DayPieces),
                new(RewardType.Stamina, 0, DayStamina)], [BigOrder, SmallOrder]),
            new(2, [Gold(9)], [NextOrder])
        ]));

    /// <summary>
    /// 今日进度按订单完成落地计数：交付后、完成落地前不变，落地即加一；进度弹窗的 x/y 与日奖励跟着订单栏显示的经营日。
    /// 最后一单的完成落地后逻辑上已可领取，但它的表现还在播时进度卡仍是进行中（满进度），点它打开进度弹窗。
    /// </summary>
    private static void ProgressCardCountsFinishedOrders()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        var popup = data.ProgressPopup;
        board.AssertProgress(MergeProgressCard.InProgress, 0, 2, "开局");
        Check.Equal(1, popup.Day, "进度弹窗：第 1 天");
        Check.True(popup.ShowsReward, "进度弹窗：不是最后一个配置日，显示说明与奖励");
        Check.Sequence(board.Session.Rules.Days[0].Rewards, popup.Rewards, "进度弹窗：奖励取当天的日奖励");

        board.Logic.DeliverOrder(Big);
        while (board.View.Pending.First() is { Event.Kind: not MergeEventKind.OrderDelivered } play)
        {
            board.AssertProgress(MergeProgressCard.InProgress, 0, 2, $"Big 的 {play.Event.Kind} 播完前");
            play.Complete();
        }
        board.AssertProgress(MergeProgressCard.InProgress, 0, 2, "Big 的完成落地前");
        board.View.Pending.First().Land();
        board.AssertProgress(MergeProgressCard.InProgress, 1, 2, "Big 的完成落地后加一");
        Check.Equal(1, popup.Done, "进度弹窗的已完成数跟着加一");
        Check.Equal(2, popup.Total, "进度弹窗的总数");
        board.View.CompleteAll();
        board.AssertProgress(MergeProgressCard.InProgress, 1, 2, "Big 播完");

        board.Logic.DeliverOrder(Small);
        Check.True(board.Session.State.DayRewardReady, "逻辑上已可领取");
        while (board.View.Pending.First() is { Event.Kind: not MergeEventKind.OrderDelivered } play)
            play.Complete();
        board.View.Pending.First().Land();
        board.AssertProgress(MergeProgressCard.InProgress, 2, 2, "最后一单的完成落地后满进度，表现还在播仍是进行中");
        while (board.View.Pending.FirstOrDefault() is { } play)
        {
            play.Land();
            board.AssertProgress(MergeProgressCard.InProgress, 2, 2, $"最后一单的 {play.Event.Kind} 播完前仍是进行中");
            board.Logic.TapProgressCard();
            play.Complete();
        }
        Check.Equal(2, board.Session.Submitted.Count, "进行中点进度卡不提交领取");
        Check.True(board.View.ProgressPopups > 0, "进行中点进度卡打开进度弹窗");
        board.AssertProgress(MergeProgressCard.Claimable, 2, 2, "全部播完后可领取");
    }

    /// <summary>
    /// 取代原 <c>ClaimEntryWaitsForTheSlowestOrder</c> 与 <c>ClaimEntryAppearsAfterTheLastOrderLands</c>：
    /// 只交付一单时不可领取；先交付 Big（最后落地的是进临时奖励仓的棋子），紧接着交付 Small（当天最后一单），Small 先播完，
    /// Big 的每一条表现播放期间都核对一次，期间点进度卡不提交；全部播完才可领取。未领取期间棋盘照常可用。
    /// </summary>
    private static void ProgressCardBecomesClaimableAfterTheLastOrderLands()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        var before = board.Session.State;
        Check.Equal(0, before.RewardDepot.Count, "开局临时奖励仓为空");

        board.Logic.DeliverOrder(Big);
        board.Logic.DeliverOrder(Small);
        Check.Equal(2, board.Session.Committed.Count, "两单都交付成功");
        Check.True(board.Session.State.OrderDone.All(done => done), "逻辑上两单都完成");
        Check.True(board.Session.State.DayRewardReady, "逻辑上已经可领取");
        Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, "表现播完前不可领取");

        CompleteOrder(board, SmallOrder);
        Check.Equal(before.Gold + SmallGold, data.Gold, "后交付的最后一单先播完，只有它的金币落地");
        Check.Equal(0, data.DepotCount, "先交付的订单还没播完，它的奖励棋子没落地");
        board.AssertProgress(MergeProgressCard.InProgress, 1, 2, "先交付的订单还在播时不可领取");

        int checkedPlays = 0;
        while (board.View.Pending.FirstOrDefault() is { } play)
        {
            play.Land();
            Check.Equal(MergeProgressCard.InProgress, data.ProgressCard,
                $"先交付的订单第 {checkedPlays + 1} 条表现落地后、播完前不可领取");
            board.Logic.TapProgressCard();
            play.Complete();
            checkedPlays++;
        }
        Check.True(checkedPlays > 1, "在先交付的订单播放期间核对过");
        Check.Equal(2, board.Session.Submitted.Count, "可领取前点进度卡不提交");
        board.AssertProgress(MergeProgressCard.Claimable, 2, 2, "所有订单的表现播完后可领取");
        Check.Equal(0, data.Orders.Count, "订单栏里没有订单卡");
        board.AssertShows(board.Session.State, "全部落地后");

        board.Logic.Drag(LeftoverPlain, EmptyCell);
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, "未领取日奖励时棋盘照常可用");
    }

    /// <summary>
    /// 点可领取的进度卡进入领取中（满进度）；放行后进度卡是新一天的 0 / N（第 2 天一单），经营日、订单栏和进度弹窗仍是旧值；
    /// 换天生效后经营日与进度卡一致。
    /// </summary>
    private static void ProgressCardShowsTheNextDayOnceReleased()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        board.Logic.DeliverOrder(Big);
        board.Logic.DeliverOrder(Small);
        board.View.CompleteAll();
        board.AssertProgress(MergeProgressCard.Claimable, 2, 2, "两单播完");

        board.Logic.TapProgressCard();
        Check.Equal(MergeCommandType.ClaimDayReward, board.Session.Committed[^1].Command.Kind, "点可领取的进度卡提交领取");
        board.AssertProgress(MergeProgressCard.Claiming, 2, 2, "放行前是领取中，满进度");

        board.View.Pending.Single().Land();
        board.AssertProgress(MergeProgressCard.Released, 0, 1, "放行后是新一天的 0 / 1");
        Check.Equal(1, data.Day, "放行后经营日仍是旧值");
        Check.Equal(0, data.Orders.Count, "放行后订单栏仍是前一天的（已交付完）");
        Check.True(data.ProgressPopup is { Day: 1, Done: 2, Total: 2 }, "进度弹窗仍跟订单栏显示的前一天");

        board.View.CompleteAll();
        Check.Equal(2, data.Day, "换天生效");
        board.AssertProgress(MergeProgressCard.InProgress, 0, 1, "换天生效后是新一天的进行中");
        Check.True(data.ProgressPopup is { Day: 2, Done: 0, Total: 1 }, "进度弹窗换到新一天");
    }

    /// <summary>
    /// 最后一个配置日（只配了 1 天）：领取前进度弹窗照常显示说明和奖励，做完后可领取；领取表现播完后是满进度的已完结，
    /// 进度弹窗没有说明和奖励，点进度卡打开进度弹窗、不提交。
    /// </summary>
    private static void LastConfiguredDayFinishesAfterTheClaim()
    {
        const int order = 301;
        var board = new Board(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(order, [new(Plain, 1)], [])], days: [new(1, [Gold(9)], [order])]));
        var data = board.View.Data;
        board.AssertProgress(MergeProgressCard.InProgress, 0, 1, "开局");
        Check.True(data.ProgressPopup is { Day: 1, Done: 0, Total: 1, ShowsReward: true, Rewards.Count: 1 },
            "进行中：进度弹窗显示说明和奖励");

        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.AssertProgress(MergeProgressCard.Claimable, 1, 1, "做完后可领取");
        Check.True(data.ProgressPopup.ShowsReward, "可领取：进度弹窗仍显示说明和奖励");
        board.Logic.TapProgressCard();
        board.View.CompleteAll();
        board.AssertProgress(MergeProgressCard.Finished, 1, 1, "领取后已完结");
        Check.True(data.ProgressPopup is { Day: 1, Done: 1, Total: 1, ShowsReward: false, Rewards.Count: 0 },
            "已完结：进度弹窗没有说明和奖励");

        int submitted = board.Session.Submitted.Count;
        board.Logic.TapProgressCard();
        Check.Equal(submitted, board.Session.Submitted.Count, "点已完结的进度卡不提交");
        Check.Equal(1, board.View.ProgressPopups, "点已完结的进度卡打开进度弹窗");
    }

    /// <summary>选中的棋子被订单交付扣走：扣除落地前仍选中，落地后取消选中，信息栏不再显示它。</summary>
    private static void DeliveringTheSelectedPieceClearsTheSelectionOnLanding()
    {
        const int selected = 0;
        var board = TwoOrderDay();
        var data = board.View.Data;
        board.Logic.Tap(selected);
        Check.Equal(selected, data.Selected, "选中了订单要的棋子");
        Check.Equal($"name{Produced}", data.Title, "信息栏显示选中的棋子");

        // Small 按 X、再按 Y 扣第一个 1，正是选中的格 0。
        board.Logic.DeliverOrder(Small);
        Check.Equal(0, board.Session.State.Cells[selected], "交付扣走了选中的棋子");
        Check.Equal(selected, data.Selected, "扣除落地前仍选中");
        Check.Equal($"name{Produced}", data.Title, "扣除落地前信息栏仍显示它");

        board.View.Pending.First().Land();
        Check.Equal(-1, data.Selected, "扣除落地后取消选中");
        Check.Equal(null, data.Title, "选中的棋子被扣走后信息栏不再显示标题");
        board.View.CompleteAll();
        Check.Equal(-1, data.Selected, "表现播完后仍没有选中");
    }

    /// <summary>
    /// 交付后逻辑立即完成、发金币、按需求数量扣棋子（棋盘不够时从背包扣）。完成动画落地前订单卡留在原位、按凑齐显示但不能再点，
    /// 金币是旧值、进度卡是进行中；订单完成落地后卡片离开订单栏，金币落地后入账。
    /// </summary>
    private static void OrderCardStaysUntilItsCompletionLands()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        // 背包放一个 1：Big 扣掉棋盘上的两个后，Small 只能从背包扣。
        board.Logic.StoreToBag(2);
        Check.Sequence([Produced], board.Session.State.Backpack, "棋子放进了背包");
        Check.Sequence([Big, Small], data.Orders.Select(order => order.Index), "两单都凑齐，按当天顺序");
        Check.True(data.Orders.All(order => order.Deliverable), "凑齐的订单显示交付按钮");

        var before = board.Session.State;
        board.Logic.DeliverOrder(Big);
        var delivered = board.Session.State;
        Check.True(delivered.OrderDone[Big], "交付在逻辑上立即完成");
        Check.Equal(before.Gold + BigGold, delivered.Gold, "订单的金币按棋子等级算");
        Check.Equal(Count(before, Produced) - 2, Count(delivered, Produced), "按需求数量扣掉 1");
        Check.Equal(Count(before, Plain) - 1, Count(delivered, Plain), "按需求数量扣掉 5");

        var card = data.Orders.Single(order => order.Index == Big);
        Check.True(card.Ready && !card.Deliverable, "完成动画播完前订单卡还在，按凑齐显示、不能再点");
        Check.Equal(before.Gold, data.Gold, "金币落地前显示旧值");
        Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, "订单动画结束前进度卡是进行中");
        board.Logic.DeliverOrder(Big);
        Check.Equal(1, board.Session.Submitted.Count(item => item.Command.Kind == MergeCommandType.DeliverOrder),
            "正在播放完成动画的订单卡不能再点");

        // 逐条落地：订单完成落地前卡片一直在，落地后离开；金币要等它自己的表现落地。
        while (board.View.Pending.First() is { Event.Kind: not MergeEventKind.OrderDelivered } play)
        {
            Check.True(data.Orders.Any(order => order.Index == Big), $"{play.Event.Kind} 落地前订单卡还在");
            play.Complete();
        }
        board.View.Pending.First().Land();
        Check.True(data.Orders.All(order => order.Index != Big), "完成落地后订单卡从栏里消失");
        Check.Equal(before.Gold, data.Gold, "金币的表现还没落地");
        board.View.CompleteAll();
        Check.Equal(delivered.Gold, data.Gold, "金币落地后入账");
        board.AssertShows(delivered, "Big 全部落地后");

        board.Logic.DeliverOrder(Small);
        Check.Equal(0, board.Session.State.Backpack.Count, "棋盘上没有 1 时从背包扣");
        board.View.CompleteAll();
        Check.Equal(0, data.Orders.Count, "两单都播完后订单栏为空");
    }

    /// <summary>
    /// 订单栏与日奖励读的是会话规则：两组不同的受控规则（订单数、需求、奖励、日奖励都不同），各自的订单卡、交付后的资源、
    /// 领取后的日奖励和第 2 天的订单都按各自的规则。
    /// </summary>
    private static void OrderViewDataFollowsTheSessionRules()
    {
        // 第一组：第 1 天两单，101 要 7（棋盘上没有，凑不齐排在后面）、102 要 1×2；日奖励钻石、棋子、体力。第 2 天一单。
        AssertFollowsRules("第一组", Build(4, "1N 1N 5N 0E 9N 9N 0E 0E",
                orders:
                [
                    new(101, [new(Other, 1)], [new(RewardType.Piece, 3, 1)]),
                    new(102, [new(Produced, 2)], []),
                    new(103, [new(Plain, 1)], [])
                ],
                days:
                [
                    new(1, [new(RewardType.Diamond, 0, 4), new(RewardType.Piece, 3, 2), new(RewardType.Stamina, 0, 6)], [101, 102]),
                    new(2, [Gold(9)], [103])
                ]),
            shown: [(102, [2], 2), (101, [0], 1)], put: Other, afterOrders: (3, 0, 0, 1), afterClaim: (3, 4, 6, 3),
            next: [(103, [1], 1)]);

        // 第二组：第 1 天一单 201 要 5×3、给钻石（另有按等级算的 3 金币）；日奖励只有金币。第 2 天两单都凑不齐。
        AssertFollowsRules("第二组", Build(4, "5N 5N 5N 0E 9N 9N 0E 0E",
                orders:
                [
                    new(201, [new(Plain, 3)], [new(RewardType.Diamond, 0, 2)]),
                    new(202, [new(Produced, 1)], []),
                    new(203, [new(6, 1)], [new(RewardType.Stamina, 0, 9)])
                ],
                days: [new(1, [Gold(8)], [201]), new(2, [], [202, 203])]),
            shown: [(201, [3], 3)], put: 0, afterOrders: (3, 2, 0, 0), afterClaim: (11, 2, 0, 0),
            next: [(202, [0], 1), (203, [0], 2)]);
    }

    /// <param name="shown">第 1 天订单卡按显示顺序的订单 ID、各需求项的已有数量与金币（1 级棋子 1、2 级 2，乘件数）。</param>
    /// <param name="put">交付前用 GM 指令摆到空格上的棋子，0 为不摆。</param>
    /// <param name="afterOrders">全部交付并落地后，金币、钻石、体力比开局多出的量和临时奖励仓件数。</param>
    /// <param name="afterClaim">领取日奖励并落地后，同上。</param>
    private static void AssertFollowsRules(string group, MergeRules rules, (int Id, int[] Owned, int Gold)[] shown, int put,
        (int Gold, int Diamond, int Stamina, int Depot) afterOrders, (int Gold, int Diamond, int Stamina, int Depot) afterClaim,
        (int Id, int[] Owned, int Gold)[] next)
    {
        var board = new Board(rules);
        var data = board.View.Data;
        var opening = board.Session.State;
        AssertOrders(board, shown, $"{group}第 1 天");

        if (put != 0)
            board.Session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, put, 0), out _);
        board.View.CompleteAll();
        for (int index = 0; index < shown.Length; index++)
            board.Logic.DeliverOrder(index);
        board.View.CompleteAll();
        Check.Equal(shown.Length, board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.DeliverOrder),
            $"{group}：第 1 天的订单都交付了");
        AssertGains(data, opening, afterOrders, $"{group}：订单奖励按会话规则");

        Check.Equal(MergeProgressCard.Claimable, data.ProgressCard, $"{group}：进度卡可领取");
        board.Logic.TapProgressCard();
        var claim = board.Session.Committed[^1];
        Check.Equal(1, claim.Events.Single(item => item.Kind == MergeEventKind.DayAdvanced).FinishedDay,
            $"{group}：换天事件带刚完成的经营日（奖励弹窗按它取会话规则的日奖励）");
        board.View.CompleteAll();
        AssertGains(data, opening, afterClaim, $"{group}：日奖励取会话规则的日奖励表");
        AssertOrders(board, next, $"{group}第 2 天");
    }

    private static void AssertOrders(Board board, (int Id, int[] Owned, int Gold)[] expected, string what)
    {
        var orders = board.View.Data.Orders;
        var rules = board.Session.Rules;
        Check.Sequence(expected.Select(item => item.Id), orders.Select(order => order.OrderId), $"{what}：订单卡与顺序");
        foreach (var (order, (id, owned, gold)) in orders.Zip(expected))
        {
            Check.Sequence(rules.Orders[id].Requirements, order.Requirements, $"{what}：订单 {id} 的需求");
            Check.Sequence(owned, order.Owned, $"{what}：订单 {id} 的已有数量");
            Check.Sequence([Gold(gold), .. rules.Orders[id].Rewards], order.Rewards, $"{what}：订单 {id} 的奖励");
        }
    }

    private static void AssertGains(MergeBoardViewData data, IMergeQuery opening,
        (int Gold, int Diamond, int Stamina, int Depot) expected, string what)
    {
        Check.Equal(opening.Gold + expected.Gold, data.Gold, $"{what}（金币）");
        Check.Equal(opening.Diamond + expected.Diamond, data.Diamond, $"{what}（钻石）");
        Check.Equal(opening.Stamina + expected.Stamina, data.Stamina, $"{what}（体力）");
        Check.Equal(expected.Depot, data.DepotCount, $"{what}（临时奖励仓）");
    }

    /// <summary>
    /// 订单表现播到一半时恢复（读档、有分歧的快照恢复、服务器纠正走同一个通知）：表现任务全部丢弃、补间直接完成，
    /// 订单栏按恢复后的完整状态重建，交付过的订单卡回到栏里、可以再交付；旧任务的回调不再改显示。
    /// </summary>
    private static void RestoreDropsTasksAndRebuildsOrdersFromTheFullState()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        var saved = board.Session.Game.Clone();

        board.Logic.DeliverOrder(Big);
        while (board.View.Pending.First() is { Event.Kind: not MergeEventKind.ResourceChanged } play)
            play.Complete();
        Check.True(data.Orders.All(order => order.Index != Big), "交付的订单卡已经离开订单栏");
        Check.Equal(saved.State.Gold, data.Gold, "订单奖励还没落地");
        var stale = board.View.Pending.ToArray();

        board.Session.Restore(saved);
        Check.Equal(1, board.View.CompletedAnimations, "没播完的表现直接完成");
        Check.True(board.Logic.Idle, "表现任务全部丢弃");
        Check.True(board.Session.State.OrderDone.All(done => !done), "读回交付之前的进度");
        board.AssertShows(saved.State, "恢复后");
        Check.Sequence([Big, Small], data.Orders.Select(order => order.Index), "订单栏按完整状态重建");
        Check.True(data.Orders.All(order => order.Deliverable), "重建后的订单卡没有锁定");

        int renders = board.View.Renders;
        foreach (var play in stale)
        {
            play.Land();
            play.Complete();
        }
        Check.Equal(renders, board.View.Renders, "旧任务的回调不重新显示");

        board.Logic.DeliverOrder(Big);
        Check.True(board.Session.State.OrderDone[Big], "重建后可以交付");
    }

    /// <summary>
    /// spec #135 Q4：订单只要可出售的 12。放 12 那次重算标“刚变为可交付”，之后落地、到点 Tick 的整体重算、点格子和拖拽的重算都不再标；
    /// 卖掉 12 后不可交付、不标；再放 12 再标一次；交付后完成动画锁定中不可交付、不标。
    /// </summary>
    private static void OrderCardBecomesDeliverableOnce()
    {
        const int order = 301, recover = 120, plain = 0, empty = 8;
        var board = new Board(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E",
            settings: Settings(initialStamina: StaminaMax - 1, staminaRecoverSeconds: recover),
            orders: [new(order, [new(Sellable, 1)], [])], days: [new(1, [], [order])]));
        var view = board.View;
        var data = view.Data;
        Check.True(!data.Orders.Single().Deliverable, "放 12 前不可交付");

        PutSellable(board);
        Check.Sequence([order], view.BecameDeliverable, "放 12 那次重算标一次");
        Check.True(data.Orders.Single().Deliverable, "放 12 后可交付");

        view.BecameDeliverable.Clear();
        view.CompleteAll();
        int renders = view.Renders;
        board.Session.LogicalTime = board.Session.State.StaminaAnchor + recover;
        board.Tick();
        Check.Equal(renders + 1, view.Renders, "体力恢复点 Tick 整体重算");
        board.Logic.Tap(plain);
        board.Logic.Drag(plain, empty);
        Check.Equal(MergeCommandType.Drag, board.Session.Committed[^1].Command.Kind, "拖拽被接受");
        view.CompleteAll();
        Check.True(data.Orders.Single().Deliverable, "一直可交付");
        Check.Sequence([], view.BecameDeliverable, "落地、Tick 与其他指令的重算不再标");

        int sellable = CellOf(board.Session.State, Sellable);
        board.Logic.Tap(sellable);
        board.Logic.Sell();
        Check.Equal(MergeCommandType.Sell, board.Session.Committed[^1].Command.Kind, "卖掉 12");
        view.CompleteAll();
        Check.True(!data.Orders.Single().Deliverable, "卖掉后不可交付");
        Check.Sequence([], view.BecameDeliverable, "卖掉后不标");

        PutSellable(board);
        Check.Sequence([order], view.BecameDeliverable, "再放 12 再标一次");

        view.BecameDeliverable.Clear();
        view.CompleteAll();
        board.Logic.DeliverOrder(0);
        var card = data.Orders.Single();
        Check.True(card.Ready && !card.Deliverable, "交付后完成动画锁定中，不可交付");
        view.CompleteAll();
        Check.Equal(0, data.Orders.Count, "完成落地后订单卡离开");
        Check.Sequence([], view.BecameDeliverable, "交付后不标");
    }

    /// <summary>
    /// #625：订单凑齐时和爆光同时播一声。501 开局已凑齐；502、503 都要 12，放一件 12 时一起凑齐，只播一声。
    /// 打开页面、之后的重算、跳到终态和快照恢复都不补播。整段表现推迟反馈的见 <see cref="StageCases"/>。
    /// </summary>
    private static void OrdersReadyTogetherChimeOnce()
    {
        const int ready = 501, first = 502, second = 503;
        var board = new Board(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(ready, [new(Plain, 1)], []), new(first, [new(Sellable, 1)], []), new(second, [new(Sellable, 1)], [])],
            days: [new(1, [], [ready, first, second])]));
        var view = board.View;
        board.Logic.Tap(0);
        Check.True(view.Data.Orders.Single(order => order.OrderId == ready).Deliverable, "501 开局已可交付");
        Check.Equal(0, view.ReadySounds, "打开页面不补播");

        PutSellable(board);
        Check.Sequence([first, second], view.BecameDeliverable, "一件 12 让两单一起凑齐");
        Check.Equal(1, view.ReadySounds, "一起凑齐只播一声");

        view.CompleteAll();
        board.Logic.Tap(0);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        board.Session.Restore(board.Session.Game.Clone());
        board.Logic.Refresh();
        Check.Equal(1, view.ReadySounds, "重算、跳到终态和恢复快照都不补播");
    }

    /// <summary>
    /// spec #135 Q4：第 1 天 401 要 5（开局已凑齐）、402 要 12；第 2 天 403 要 9（开局在棋盘上）。
    /// 打开时已可交付的 401 第一次有状态的重算只登记、之后也不标；恢复到同一状态后 401 不重标；
    /// 恢复到 402 已凑齐的状态，只标 402 一次；两单交付后领取日奖励，放行后到整条领取表现播完（换天生效）前不标，生效后的重算标 403，前一天的订单不再出现。
    /// </summary>
    private static void DeliverableCardsAreNotReplayedOnOpenOrRestore()
    {
        const int ready = 401, later = 402, next = 403;
        var board = new Board(Build(3, "5N 9N 0E 0E 0E 0E 0E 0E 0E",
            orders:
            [
                new(ready, [new(Plain, 1)], []),
                new(later, [new(Sellable, 1)], []),
                new(next, [new(SingleLevel, 1)], [])
            ],
            days: [new(1, [Gold(1)], [ready, later]), new(2, [Gold(1)], [next])]));
        var view = board.View;
        var data = view.Data;
        Check.Sequence([ready], data.Orders.Where(order => order.Deliverable).Select(order => order.OrderId), "打开时 401 已可交付");
        Check.Sequence([], view.BecameDeliverable, "打开后第一次有状态的重算只登记");
        board.Logic.Tap(0);
        Check.Sequence([], view.BecameDeliverable, "之后的重算也不标");

        var laterReady = board.Session.Game.Clone();
        Check.Equal(MergeRejection.None, laterReady.Submit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Sellable, 0),
            1, board.Session.LogicalTime, allowGm: true).Rejection, "另一局里凑齐 402");
        board.Session.Restore(board.Session.Game.Clone());
        Check.Sequence([], view.BecameDeliverable, "恢复后仍可交付的 401 不重标");

        board.Session.Restore(laterReady);
        Check.Sequence([ready, later], data.Orders.Where(order => order.Deliverable).Select(order => order.OrderId),
            "恢复后两单都可交付");
        Check.Sequence([later], view.BecameDeliverable, "恢复到 402 已凑齐的状态，只标 402");

        view.BecameDeliverable.Clear();
        board.Logic.DeliverOrder(0);
        board.Logic.DeliverOrder(1);
        view.CompleteAll();
        Check.Equal(MergeProgressCard.Claimable, data.ProgressCard, "两单交付后进度卡可领取");
        board.Logic.TapProgressCard();
        Check.Sequence([MergeEventKind.DayAdvanced], view.Pending.Select(play => play.Event.Kind), "先只播换天");
        Check.Equal(0, data.Orders.Count, "放行前订单栏为空");
        Check.Sequence([], view.BecameDeliverable, "放行前不标");

        view.Pending.First().Land();
        Check.True(view.Pending.Count() > 1, "放行后日奖励的表现开始播放");
        Check.Equal(0, data.Orders.Count, "放行后、换天生效前订单栏仍为空");
        Check.Sequence([], view.BecameDeliverable, "放行后、换天生效前不标");

        view.CompleteAll();
        Check.Sequence([next], data.Orders.Select(order => order.OrderId), "换天生效后只有新一天的订单");
        Check.Sequence([next], view.BecameDeliverable, "换天生效后的重算标新一天里凑齐的 403");
        // 点哪一格都行：任意一次点格子都会重算可交付标记。
        board.Logic.Tap(1);
        Check.Sequence([next], view.BecameDeliverable, "之后的重算不再标");
    }

    /// <summary>
    /// spec #135 用户故事 5：已交付的单在交付表现中途（完成动画锁定中、或已离栏而奖励还在飞）恢复到交付前，
    /// 它一直可交付过，不再标“刚变为可交付”。
    /// </summary>
    private static void DeliveredOrderIsNotReplayedWhenRestoredToBeforeDelivery()
    {
        const int order = 301;
        var board = new Board(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(order, [new(Sellable, 1)], [])], days: [new(1, [], [order])]));
        var view = board.View;
        PutSellable(board);
        view.CompleteAll();
        var beforeDelivery = board.Session.Game.Clone();
        view.BecameDeliverable.Clear();

        board.Logic.DeliverOrder(0);
        Check.True(view.Data.Orders.Single() is { Ready: true, Deliverable: false }, "交付后完成动画锁定中");
        board.Session.Restore(beforeDelivery.Clone());
        Check.True(view.Data.Orders.Single().Deliverable, "完成动画中途恢复到交付前，订单可交付");
        Check.Sequence([], view.BecameDeliverable, "完成动画中途恢复不重标");

        board.Logic.DeliverOrder(0);
        while (view.Pending.First() is { Event.Kind: not MergeEventKind.OrderDelivered } play)
            play.Complete();
        view.Pending.First().Land();
        Check.Equal(0, view.Data.Orders.Count, "完成落地，订单卡离栏");
        Check.Equal(beforeDelivery.State.Gold, view.Data.Gold, "金币的表现还没落地");
        board.Session.Restore(beforeDelivery.Clone());
        Check.True(view.Data.Orders.Single().Deliverable, "离栏后恢复到交付前，订单可交付");
        Check.Sequence([], view.BecameDeliverable, "离栏后恢复不重标");
    }

    /// <summary>
    /// spec #312「触发」：有效交付在本地接受、卡片锁定的那次重算标一次“交付刚被接受”（顾客角色从头再笑一次），不逐件、不等表现。
    /// 打开页面、被拒绝的交付、锁定中重复点击、需求逐件飞行与落地、完成落地都不标；另一单在前一单播放中交付时只标它自己；
    /// 交付表现中途恢复到交付前不标，再交付是新的一次有效交付，再标一次。
    /// </summary>
    private static void OrderDeliveryIsAcceptedOncePerValidDelivery()
    {
        var board = TwoOrderDay();
        var view = board.View;
        Check.True(view.Data.Orders.All(order => order.Deliverable), "开局两单都可交付");
        Check.Sequence([], view.DeliveryAccepted, "打开页面不标");
        var beforeDelivery = board.Session.Game.Clone();

        board.Logic.DeliverOrder(Big);
        Check.Sequence([BigOrder], view.DeliveryAccepted, "本地接受、卡片锁定的那次重算标 Big 一次");
        Check.True(view.Data.Orders.Single(order => order.OrderId == BigOrder) is { Ready: true, Deliverable: false },
            "Big 锁定");
        Check.True(view.Pending.Any(), "标的时候表现还没播完");
        board.Logic.DeliverOrder(Big);
        Check.Equal(1, board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.DeliverOrder),
            "锁定中重复点击不提交");
        while (view.Pending.First() is { Event.Kind: MergeEventKind.PieceDelivered } play)
            play.Complete();
        Check.Sequence([BigOrder], view.DeliveryAccepted, "需求逐件飞行、落地不再标");

        board.Logic.DeliverOrder(Small);
        Check.Sequence([BigOrder, SmallOrder], view.DeliveryAccepted, "Big 还在播时交付 Small，只标 Small");
        board.Session.Restore(beforeDelivery.Clone());
        Check.True(view.Data.Orders.All(order => order.Deliverable), "表现中途恢复到交付前，两单都可交付");
        Check.Sequence([BigOrder, SmallOrder], view.DeliveryAccepted, "恢复不标");

        board.Logic.DeliverOrder(Small);
        Check.Sequence([BigOrder, SmallOrder, SmallOrder], view.DeliveryAccepted, "恢复后再交付是新的一次，再标");
        view.CompleteAll();
        Check.Sequence([BigOrder, SmallOrder, SmallOrder], view.DeliveryAccepted, "完成落地不标");

        // 缺棋子的单交付被拒绝：不锁定、不标。
        const int order = 301;
        var missing = new Board(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(order, [new(Sellable, 1)], [])], days: [new(1, [], [order])]));
        missing.Logic.DeliverOrder(0);
        Check.True(!missing.Session.State.OrderDone[0], "缺棋子的交付被拒绝");
        Check.Sequence([], missing.View.DeliveryAccepted, "被拒绝的交付不标");
    }

    private static void PutSellable(Board board) =>
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Sellable, 0), out var put) &&
                   put == MergeRejection.None, "GM 放 12");

    private static int CellOf(IMergeQuery state, int pieceId)
    {
        for (int cell = 0; cell < state.Cells.Count; cell++)
        {
            if (state.Cells[cell] == pieceId)
                return cell;
        }
        throw new CheckFailed($"棋盘上没有棋子 {pieceId}");
    }

    /// <summary>逐条播完某一单交付的表现。</summary>
    private static void CompleteOrder(Board board, int orderId)
    {
        while (board.View.Pending.FirstOrDefault(play =>
                   play.Command.Kind == MergeCommandType.DeliverOrder && play.Command.A == orderId) is { } play)
            play.Complete();
    }

    /// <summary>棋盘和背包里这种棋子的总数。</summary>
    private static int Count(IMergeQuery state, int pieceId) =>
        state.Cells.Count(piece => piece == pieceId) + state.Backpack.Count(piece => piece == pieceId);
}
