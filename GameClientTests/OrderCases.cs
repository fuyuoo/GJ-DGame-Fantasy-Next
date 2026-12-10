using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 订单栏、领取入口、领日奖励与恢复（原 PlayMode <c>ClaimEntryWaitsForAnEarlierOrderThatIsStillPlaying</c>、
/// <c>DeliveringTheSelectedPieceClearsTheSelectionWhenItLands</c>、<c>OrderBarClaimEntryAndRewardPopupFollowTheRulesPassedIn</c>，
/// 以及 <c>GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopup</c>、<c>RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullState</c>
/// 的逻辑断言）。交付与领取在提交时立即结算，订单卡、领取入口和换天在表现落地时才变。
/// </summary>
internal static class OrderCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ClaimEntryWaitsForTheSlowestOrder), ClaimEntryWaitsForTheSlowestOrder),
        (nameof(DeliveringTheSelectedPieceClearsTheSelectionOnLanding), DeliveringTheSelectedPieceClearsTheSelectionOnLanding),
        (nameof(OrderCardStaysUntilItsCompletionLands), OrderCardStaysUntilItsCompletionLands),
        (nameof(ClaimEntryAppearsAfterTheLastOrderLands), ClaimEntryAppearsAfterTheLastOrderLands),
        (nameof(BoardStaysModalUntilTheDayAdvanceLands), BoardStaysModalUntilTheDayAdvanceLands),
        (nameof(OrderViewDataFollowsTheSessionRules), OrderViewDataFollowsTheSessionRules),
        (nameof(RestoreDropsTasksAndRebuildsOrdersFromTheFullState), RestoreDropsTasksAndRebuildsOrdersFromTheFullState),
        (nameof(OrderCardBecomesDeliverableOnce), OrderCardBecomesDeliverableOnce),
        (nameof(DeliverableCardsAreNotReplayedOnOpenOrRestore), DeliverableCardsAreNotReplayedOnOpenOrRestore),
        (nameof(DeliveredOrderIsNotReplayedWhenRestoredToBeforeDelivery), DeliveredOrderIsNotReplayedWhenRestoredToBeforeDelivery)
    ];

    // 第 1 天两单：Big 要 1×2、5×1，给 7 金币和棋子 7；Small 要 1×1，给 3 金币。日奖励 4 钻石、棋子 7×2、6 体力。
    // 第 2 天一单 Next 要 5×1，给 5 金币。
    private const int BigOrder = 101, SmallOrder = 102, NextOrder = 103, Big = 0, Small = 1;
    private const int BigGold = 7, SmallGold = 3, DayDiamond = 4, DayPieces = 2, DayStamina = 6;
    // 格 4 是第 2 天解锁的经营日遮罩，格 5 第 3 天解锁。两单都交付后格 9 的 5 还在（Big 扣的是格 8 的 5），格 6 一直空着。
    private const int UnlockingMask = 4, LaterMask = 5, EmptyCell = 6, LeftoverPlain = 9;

    /// <summary>4×3：产品 1 在格 0、1、2，5 在格 8、9，格 3、10 是不相关的 9，格 6、7、11 空。</summary>
    private static Board TwoOrderDay() => new(Build(4, "1N 1N 1N 9N 9D 9D 0E 0E 5N 5N 9N 0E",
        unlockDays: new() { [UnlockingMask] = 2, [LaterMask] = 3 },
        orders:
        [
            new(BigOrder, [new(Produced, 2), new(Plain, 1)], [Gold(BigGold), new(RewardType.Piece, Other, 1)]),
            new(SmallOrder, [new(Produced, 1)], [Gold(SmallGold)]),
            new(NextOrder, [new(Plain, 1)], [Gold(5)])
        ],
        days:
        [
            new(1, [new(RewardType.Diamond, 0, DayDiamond), new(RewardType.Piece, Other, DayPieces),
                new(RewardType.Stamina, 0, DayStamina)], [BigOrder, SmallOrder]),
            new(2, [Gold(9)], [NextOrder])
        ]));

    /// <summary>
    /// 先交付 Big（最后落地的是进临时奖励仓的棋子），紧接着交付 Small（当天最后一单）。Small 先播完：只有它的金币落地，
    /// Big 还在播，入口不出现；Big 的每一条表现播放期间都核对一次，全部播完才出现领取入口。
    /// </summary>
    private static void ClaimEntryWaitsForTheSlowestOrder()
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
        Check.True(!data.CanClaimDay, "表现播完前不出现领取入口");

        CompleteOrder(board, SmallOrder);
        Check.Equal(before.Gold + SmallGold, data.Gold, "后交付的最后一单先播完，只有它的金币落地");
        Check.Equal(0, data.DepotCount, "先交付的订单还没播完，它的奖励棋子没落地");
        Check.True(!data.CanClaimDay, "先交付的订单还在播时不出现领取入口");

        int checkedPlays = 0;
        while (board.View.Pending.FirstOrDefault() is { } play)
        {
            play.Land();
            Check.True(!data.CanClaimDay, $"先交付的订单第 {checkedPlays + 1} 条表现落地后、播完前不出现领取入口");
            play.Complete();
            checkedPlays++;
        }
        Check.True(checkedPlays > 1, "在先交付的订单播放期间核对过");
        Check.True(data.CanClaimDay, "所有订单的表现播完后出现领取入口");
        Check.Equal(0, data.Orders.Count, "订单栏里没有订单卡");
        board.AssertShows(board.Session.State, "全部落地后");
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
    /// 金币是旧值、领取入口不出现；订单完成落地后卡片离开订单栏，金币落地后入账。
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
        Check.Equal(before.Gold + BigGold, delivered.Gold, "订单的金币奖励取订单表");
        Check.Equal(Count(before, Produced) - 2, Count(delivered, Produced), "按需求数量扣掉 1");
        Check.Equal(Count(before, Plain) - 1, Count(delivered, Plain), "按需求数量扣掉 5");

        var card = data.Orders.Single(order => order.Index == Big);
        Check.True(card.Ready && !card.Deliverable, "完成动画播完前订单卡还在，按凑齐显示、不能再点");
        Check.Equal(before.Gold, data.Gold, "金币落地前显示旧值");
        Check.True(!data.CanClaimDay, "订单动画结束前没有领取入口");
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

    /// <summary>当天还有订单没完成时没有领取入口、领不了；最后一单的表现全部播完才出现入口。未领取期间棋盘照常可用。</summary>
    private static void ClaimEntryAppearsAfterTheLastOrderLands()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        Check.True(!data.CanClaimDay, "订单没有全部完成时没有领取入口");

        board.Logic.DeliverOrder(Big);
        board.View.CompleteAll();
        Check.True(!board.Session.State.DayRewardReady && !data.CanClaimDay, "还有一单没完成时不可领取");
        board.Logic.ClaimDayReward();
        Check.Equal(1, board.Session.Submitted.Count, "没有入口时领取不提交");

        board.Logic.DeliverOrder(Small);
        Check.True(board.Session.State.DayRewardReady, "当天订单全部完成后日奖励可领取");
        while (board.View.Pending.FirstOrDefault() is { } play)
        {
            play.Land();
            Check.True(!data.CanClaimDay, $"最后一单的 {play.Event.Kind} 播完前没有领取入口");
            board.Logic.ClaimDayReward();
            play.Complete();
        }
        Check.Equal(2, board.Session.Submitted.Count, "入口出现前点领取不提交");
        Check.True(data.CanClaimDay, "最后一单的订单动画结束后出现领取入口");
        Check.Equal(0, data.Orders.Count, "订单栏里没有订单卡");

        board.Logic.Drag(LeftoverPlain, EmptyCell);
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, "未领取日奖励时棋盘照常可用");
    }

    /// <summary>
    /// 领取时逻辑立即换天、发日奖励、解开到期的经营日遮罩、装入新一天的订单。奖励弹窗关闭（换天落地）前整盘不可操作，
    /// 界面停在前一天：经营日、订单栏、遮罩和钻石都是旧值；换天落地后显示新一天的订单并播入场，遮罩随后揭开，棋盘恢复操作。
    /// </summary>
    private static void BoardStaysModalUntilTheDayAdvanceLands()
    {
        var board = TwoOrderDay();
        var data = board.View.Data;
        board.Logic.DeliverOrder(Big);
        board.Logic.DeliverOrder(Small);
        board.View.CompleteAll();
        var ready = board.Session.State;

        board.Logic.ClaimDayReward();
        var advanced = board.Session.State;
        Check.Equal(2, advanced.Day, "领取时逻辑立即换天");
        Check.Sequence([false], advanced.OrderDone, "装入新一天的订单");
        Check.Equal(ready.Diamond + DayDiamond, advanced.Diamond, "日奖励的钻石取日奖励表");
        Check.Equal(ready.Stamina + DayStamina, advanced.Stamina, "日奖励的体力取日奖励表");
        Check.Equal(ready.RewardDepot.Count + DayPieces, advanced.RewardDepot.Count, "日奖励的棋子进临时奖励仓");
        Check.Equal(CellState.HalfMask, advanced.States[UnlockingMask], "到解锁日的经营日遮罩变成格子状态表配置的下一状态");
        Check.Equal(CellState.DayMask, advanced.States[LaterMask], "没到解锁日的经营日遮罩不变");
        Check.Equal(MergeEventKind.DayAdvanced, board.View.Pending.First().Event.Kind, "先播换天（奖励弹窗）");

        int submitted = board.Session.Submitted.Count;
        Check.True(!data.CanInteract, "弹窗关闭前棋盘不可操作");
        board.Logic.Drag(LeftoverPlain, EmptyCell);
        board.Logic.Tap(LeftoverPlain);
        Check.Equal(submitted, board.Session.Submitted.Count, "弹窗关闭前拖拽不提交");
        Check.Equal(-1, data.Selected, "弹窗关闭前点格子不选中");
        Check.Equal(1, data.Day, "弹窗关闭前顶栏还是前一天");
        Check.Equal(0, data.Orders.Count, "弹窗关闭前不显示新订单");
        Check.Equal(CellState.DayMask, data.Cells[UnlockingMask].State, "弹窗关闭前遮罩还盖着");
        Check.Equal(ready.Diamond, data.Diamond, "弹窗关闭前日奖励还没入账显示");

        board.View.Pending.First().Land();
        Check.True(data.CanInteract, "弹窗关闭后棋盘恢复操作");
        Check.Equal(2, data.Day, "弹窗关闭后顶栏是新一天");
        Check.Sequence([NextOrder], data.Orders.Select(order => order.OrderId), "弹窗关闭后显示新一天的订单");
        Check.True(data.OrdersEntering, "新一天的订单播放入场");
        board.View.CompleteAll();
        Check.True(!data.OrdersEntering, "入场只播一次");
        Check.Equal(CellState.HalfMask, data.Cells[UnlockingMask].State, "遮罩的表现落地后解开");
        board.AssertShows(advanced, "换天全部落地后");

        board.Logic.Drag(LeftoverPlain, EmptyCell);
        Check.Equal(submitted + 1, board.Session.Submitted.Count, "弹窗关闭后可以拖拽");
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, "弹窗关闭后的拖拽被接受");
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
                    new(101, [new(Other, 1)], [Gold(7), new(RewardType.Piece, 3, 1)]),
                    new(102, [new(Produced, 2)], [Gold(3)]),
                    new(103, [new(Plain, 1)], [Gold(5)])
                ],
                days:
                [
                    new(1, [new(RewardType.Diamond, 0, 4), new(RewardType.Piece, 3, 2), new(RewardType.Stamina, 0, 6)], [101, 102]),
                    new(2, [Gold(9)], [103])
                ]),
            shown: [(102, [2]), (101, [0])], put: Other, afterOrders: (10, 0, 0, 1), afterClaim: (10, 4, 6, 3),
            next: [(103, [1])]);

        // 第二组：第 1 天一单 201 要 5×3、给钻石；日奖励只有金币。第 2 天两单都凑不齐。
        AssertFollowsRules("第二组", Build(4, "5N 5N 5N 0E 9N 9N 0E 0E",
                orders:
                [
                    new(201, [new(Plain, 3)], [new(RewardType.Diamond, 0, 2)]),
                    new(202, [new(Produced, 1)], [Gold(1)]),
                    new(203, [new(6, 1)], [new(RewardType.Stamina, 0, 9)])
                ],
                days: [new(1, [Gold(8)], [201]), new(2, [], [202, 203])]),
            shown: [(201, [3])], put: 0, afterOrders: (0, 2, 0, 0), afterClaim: (8, 2, 0, 0),
            next: [(202, [0]), (203, [0])]);
    }

    /// <param name="shown">第 1 天订单卡按显示顺序的订单 ID 与各需求项的已有数量。</param>
    /// <param name="put">交付前用 GM 指令摆到空格上的棋子，0 为不摆。</param>
    /// <param name="afterOrders">全部交付并落地后，金币、钻石、体力比开局多出的量和临时奖励仓件数。</param>
    /// <param name="afterClaim">领取日奖励并落地后，同上。</param>
    private static void AssertFollowsRules(string group, MergeRules rules, (int Id, int[] Owned)[] shown, int put,
        (int Gold, int Diamond, int Stamina, int Depot) afterOrders, (int Gold, int Diamond, int Stamina, int Depot) afterClaim,
        (int Id, int[] Owned)[] next)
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
        AssertGains(data, opening, afterOrders, $"{group}：订单奖励取会话规则的订单表");

        Check.True(data.CanClaimDay, $"{group}：出现领取入口");
        board.Logic.ClaimDayReward();
        var claim = board.Session.Committed[^1];
        Check.Equal(1, claim.Events.Single(item => item.Kind == MergeEventKind.DayAdvanced).FinishedDay,
            $"{group}：换天事件带刚完成的经营日（奖励弹窗按它取会话规则的日奖励）");
        board.View.CompleteAll();
        AssertGains(data, opening, afterClaim, $"{group}：日奖励取会话规则的日奖励表");
        AssertOrders(board, next, $"{group}第 2 天");
    }

    private static void AssertOrders(Board board, (int Id, int[] Owned)[] expected, string what)
    {
        var orders = board.View.Data.Orders;
        var rules = board.Session.Rules;
        Check.Sequence(expected.Select(item => item.Id), orders.Select(order => order.OrderId), $"{what}：订单卡与顺序");
        foreach (var (order, (id, owned)) in orders.Zip(expected))
        {
            Check.Sequence(rules.Orders[id].Requirements, order.Requirements, $"{what}：订单 {id} 的需求");
            Check.Sequence(owned, order.Owned, $"{what}：订单 {id} 的已有数量");
            Check.Sequence(rules.Orders[id].Rewards, order.Rewards, $"{what}：订单 {id} 的奖励");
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
    /// 订单表现播到一半时恢复（读档、重连恢复、服务器纠正走同一个通知）：表现任务全部丢弃、补间直接完成，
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
            orders: [new(order, [new(Sellable, 1)], [Gold(1)])], days: [new(1, [], [order])]));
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
    /// spec #135 Q4：第 1 天 401 要 5（开局已凑齐）、402 要 12；第 2 天 403 要 9（开局在棋盘上）。
    /// 打开时已可交付的 401 第一次有状态的重算只登记、之后也不标；恢复到同一状态后 401 不重标；
    /// 恢复到 402 已凑齐的状态，只标 402 一次；两单交付后领取日奖励，换天落地前不标，落地后的重算标 403，前一天的订单不再出现。
    /// </summary>
    private static void DeliverableCardsAreNotReplayedOnOpenOrRestore()
    {
        const int ready = 401, later = 402, next = 403;
        var board = new Board(Build(3, "5N 9N 0E 0E 0E 0E 0E 0E 0E",
            orders:
            [
                new(ready, [new(Plain, 1)], [Gold(1)]),
                new(later, [new(Sellable, 1)], [Gold(1)]),
                new(next, [new(Replacement, 1)], [Gold(1)])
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
        Check.True(data.CanClaimDay, "两单交付后出现领取入口");
        board.Logic.ClaimDayReward();
        Check.Equal(MergeEventKind.DayAdvanced, view.Pending.First().Event.Kind, "先播换天");
        Check.Equal(0, data.Orders.Count, "换天落地前订单栏为空");
        Check.Sequence([], view.BecameDeliverable, "换天落地前不标");

        view.Pending.First().Land();
        Check.Sequence([next], data.Orders.Select(order => order.OrderId), "换天落地后只有新一天的订单");
        Check.Sequence([next], view.BecameDeliverable, "换天落地后的重算标新一天里凑齐的 403");
        view.CompleteAll();
        Check.Sequence([next], view.BecameDeliverable, "之后不再标");
    }

    /// <summary>
    /// spec #135 用户故事 5：已交付的单在交付表现中途（完成动画锁定中、或已离栏而奖励还在飞）恢复到交付前，
    /// 它一直可交付过，不再标“刚变为可交付”。
    /// </summary>
    private static void DeliveredOrderIsNotReplayedWhenRestoredToBeforeDelivery()
    {
        const int order = 301;
        var board = new Board(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(order, [new(Sellable, 1)], [Gold(1)])], days: [new(1, [], [order])]));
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
