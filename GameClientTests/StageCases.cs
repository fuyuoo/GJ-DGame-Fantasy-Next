using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 整段表现（#577）：一条指令的全部事件由 <see cref="IMergeStage"/> 决定何时起播与落地，可以锁住整盘、推迟可交付反馈。
/// 正式界面里领取应援礼盒（#588）、道具（#579）和升级派对（#595）已在用；这里验通用行为，由假界面给出受控的一段（<see cref="TimelineStage"/>）。
/// </summary>
internal static class StageCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(QueueStagePlaysEventsInItsOwnOrder), QueueStagePlaysEventsInItsOwnOrder),
        (nameof(QueueStageLocksTheWholeBoard), QueueStageLocksTheWholeBoard),
        (nameof(QueueStageReleasesTheLockOnEveryExit), QueueStageReleasesTheLockOnEveryExit),
        (nameof(QueueStageDelaysDeliverableFeedback), QueueStageDelaysDeliverableFeedback),
        (nameof(StageReleasesOneOrderAtATime), StageReleasesOneOrderAtATime)
    ];

    private static void QueueStagePlaysEventsInItsOwnOrder()
    {
        PlaysOverlappedAndByInterval();
        ShowsTheBoardRoundByRound();
    }

    /// <summary>三件产物：第 3 件先起播，第 1 件在它播完前重叠起播，第 2 件不经平时的表现、按间隔落地；谁落地就只显示谁。</summary>
    private static void PlaysOverlappedAndByInterval()
    {
        var board = new Board(Build(3, "0E 0E 0E"));
        var stage = new TimelineStage
        {
            Script =
            [
                (0, run => run.Play(2)),
                (0.2, run => run.Play(0)),
                (0.5, run => run.Land(1)),
                (1, run => run.Complete())
            ]
        };
        CommitTogether(board, stage, MergeCommand.GmPutPiece(0, Plain, 0), MergeCommand.GmPutPiece(1, Other, 0),
            MergeCommand.GmPutPiece(2, SingleLevel, 0));

        Check.Sequence([2], Started(board), "一开始只起播第 3 件");
        AssertPieces(board, [0, 0, 0], "起播后还没落地");
        stage.Advance(0.2);
        Check.Sequence([2, 0], Started(board), "第 3 件没播完，第 1 件重叠起播");
        board.View.Plays[1].Complete();
        AssertPieces(board, [Plain, 0, 0], "第 1 件先播完，只显示它");
        stage.Advance(0.3);
        AssertPieces(board, [Plain, Other, 0], "间隔到点，第 2 件落地");
        Check.Equal(2, board.View.Plays.Count, "直接落地的事件不走平时的表现");
        board.View.Plays[0].Complete();
        AssertPieces(board, [Plain, Other, SingleLevel], "第 3 件落地");
        Check.True(!board.Logic.Idle, "事件都落地了，整段没结束仍不空闲");
        stage.Advance(0.5);
        Check.True(board.Logic.Idle, "整段结束后空闲");
        board.AssertShows(board.Session.State, "整段结束");
    }

    /// <summary>
    /// 八件一级棋子分三轮合到格 0，每轮间隔 1 秒：每轮显示那一轮的棋盘，第一次落地不露出最终的四级；
    /// 没给中间内容的格子保持不变，已经到最终内容的格子不采用给的内容。
    /// </summary>
    private static void ShowsTheBoardRoundByRound()
    {
        const int one = PrerequisiteLow, two = one + 1, three = one + 2, four = FirstStageEmitter;
        var board = new Board(Build(4, string.Join(' ', Enumerable.Repeat($"{one}N", 8))));
        // 每条合成给出这一轮之后的样子：源格清空、目标格是结果。
        static void Merge(IMergeStageRun run, int index)
        {
            var item = run.Events[index];
            run.Land(index, MergeStageCell.Empty(item.Source), new MergeStageCell(item.Target, item.Piece));
        }
        var stage = new TimelineStage
        {
            Script =
            [
                (0, run =>
                {
                    run.Land(0);
                    AssertPieces(board, [one, 0, one, one, one, one, one, one], "没给中间内容：格 0 不露出最终结果，格 1 已清空");
                    run.Show(new MergeStageCell(0, two), new MergeStageCell(1, four));
                    AssertPieces(board, [two, 0, one, one, one, one, one, one], "补上中间内容，已到最终内容的格 1 不采用");
                    for (int index = 1; index < 4; index++)
                        Merge(run, index);
                }),
                (1, run =>
                {
                    Merge(run, 4);
                    Merge(run, 5);
                }),
                (2, run => Merge(run, 6)),
                (3, run => run.Complete())
            ]
        };
        CommitTogether(board, stage, MergeCommand.Drag(1, 0), MergeCommand.Drag(3, 2), MergeCommand.Drag(5, 4),
            MergeCommand.Drag(7, 6), MergeCommand.Drag(2, 0), MergeCommand.Drag(6, 4), MergeCommand.Drag(4, 0));

        AssertPieces(board, [two, 0, two, 0, two, 0, two, 0], "第一轮");
        stage.Advance(1);
        AssertPieces(board, [three, 0, 0, 0, three, 0, 0, 0], "第二轮");
        stage.Advance(1);
        AssertPieces(board, [four, 0, 0, 0, 0, 0, 0, 0], "第三轮");
        stage.Advance(1);
        board.AssertShows(board.Session.State, "整段结束");
    }

    /// <summary>
    /// 锁定期间棋盘、订单、背包、商城、体力都不提交也不能打开，进度卡不变、点了无效，到点的商城结算、自动补位和合成吸引都不发生；
    /// 整段结束后同样的操作都生效。
    /// </summary>
    private static void QueueStageLocksTheWholeBoard()
    {
        // 5、5 可合成；9 凑齐订单；30 周围有空格，可以自动补位；货架第 1 天就该结算。
        const int plainA = 0, plainB = 1, single = 2, put = 11;
        var board = new Board(Build(4, "5N 5N 9N 12N 0E 30N 0E 0E 0E 0E 0E 0E", settings: Settings(backpackMaxSlots: 2),
            shop: ShelfShop(), expansions: [new MergeBackpackExpansion(2, 1)],
            orders: [new(1, [new(SingleLevel, 1)], [])], days: [new(1, [], [1])])) { AttractInterval = 1 };
        var stage = Put(board, put, new TimelineStage { LocksBoard = true });
        board.AssertProgress(MergeProgressCard.InProgress, 0, 1, "锁定时");
        int submitted = board.Session.Submitted.Count;

        void Operate()
        {
            var logic = board.Logic;
            logic.Tap(single);
            logic.Drag(plainA, plainB);
            logic.DeliverOrder(0);
            logic.StoreToBag(3);
            logic.TakeFromBag(0);
            logic.ExpandBag();
            logic.BuyStamina(out _);
            logic.BuyShelfPiece(0, out _);
            logic.RefreshShelf(out _);
            logic.ClaimReward();
            logic.TapProgressCard();
            logic.TapDay();
            logic.OpenDetail(Plain, MergeDetailContext.InfoBar);
        }

        Operate();
        board.Logic.OnShopOpened();
        board.Tick(times: 5, deltaSeconds: 1);
        Check.Equal(submitted, board.Session.Submitted.Count, "锁定期间没有任何提交，包括商城结算与自动补位");
        Check.True(!board.Logic.CanOpenPanels && !board.View.Data.CanInteract, "背包、商城、体力入口不能打开，棋盘不可操作");
        Check.True(!board.Logic.Tap(single) && !board.Logic.CanDrag(plainA) && !board.Logic.CanMerge(plainA, plainB),
            "点格子无效，棋子拿不起来，没有合成提示");
        Check.True(board.View.Data.Selected < 0 && board.View.Data.Detail == null && board.View.ProgressPopups == 0,
            "没有选中、没有打开详情和进度弹窗");
        Check.Equal(0, board.View.Attracts.Count, "锁定期间没有合成吸引");
        board.AssertProgress(MergeProgressCard.InProgress, 0, 1, "锁定期间进度卡不变");

        stage.Run.Complete();
        Check.True(board.Logic.CanOpenPanels && board.View.Data.CanInteract, "整段结束后解锁");
        board.View.Stage = null;
        board.Tick(deltaSeconds: 1);
        Check.True(board.View.Attracts.Count > 0, "结束后合成吸引恢复");
        for (int i = 0; i < 4; i++)
        {
            board.Tick();
            board.View.CompleteAll();
        }
        var idle = board.Session.Committed.Select(commit => commit.Command.Kind).ToArray();
        Check.True(idle.Contains(MergeCommandType.SettleShop) && idle.Contains(MergeCommandType.AutoEmit),
            "结束后补上商城结算与自动补位");
        Operate();
        Check.Sequence([
            MergeCommandType.Drag, MergeCommandType.DeliverOrder, MergeCommandType.StoreToBag, MergeCommandType.TakeFromBag,
            MergeCommandType.ExpandBag, MergeCommandType.BuyStamina, MergeCommandType.BuyShelfPiece, MergeCommandType.RefreshShelf
        ], board.Session.Submitted.Skip(submitted).Select(item => item.Command.Kind)
            .Where(kind => kind is not (MergeCommandType.SettleShop or MergeCommandType.AutoEmit)), "结束后同样的操作都提交");
    }

    /// <summary>每种退出都解除整盘锁、通知整段表现停下、直接显示最终棋盘，之后它的调用全部忽略。</summary>
    private static void QueueStageReleasesTheLockOnEveryExit()
    {
        const int cell = 2;
        (string What, Action<Board, TimelineStage> Exit)[] exits =
        [
            ("正常结束", (_, stage) => stage.Run.Complete()),
            ("平时的表现出错", (board, stage) =>
            {
                stage.Run.Play(0);
                board.View.Plays.Single().Complete(faulted: true);
            }),
            ("跳到终态", (board, _) =>
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
            }),
            ("快照恢复", (board, _) => board.Session.Restore(board.Session.Game.Clone())),
            ("关页", (board, _) => board.Logic.Dispose())
        ];
        foreach (var (what, exit) in exits)
        {
            var board = new Board(Build(3, "5N 0E 0E"));
            var stage = Put(board, cell, new TimelineStage { LocksBoard = true });
            Check.True(!board.Logic.CanOpenPanels && !stage.Run.Token.IsCancellationRequested, $"{what}：之前锁着");
            exit(board, stage);
            AssertReleased(board, stage, what, closed: what == "关页");
        }

        var thrown = new Board(Build(3, "5N 0E 0E"));
        var failing = new TimelineStage { LocksBoard = true, Script = [(0, _ => throw new InvalidOperationException("整段表现"))] };
        try
        {
            Put(thrown, cell, failing);
            throw new CheckFailed("整段表现抛出的异常没有照旧抛出");
        }
        catch (InvalidOperationException)
        {
        }
        AssertReleased(thrown, failing, "抛异常", closed: false);

        static void AssertReleased(Board board, TimelineStage stage, string what, bool closed)
        {
            Check.True(board.Logic.CanOpenPanels, $"{what}：整盘解锁");
            Check.True(stage.Run.Token.IsCancellationRequested, $"{what}：通知整段表现停下");
            int renders = board.View.Renders, plays = board.View.Plays.Count;
            stage.Run.Land(0);
            stage.Run.Show(MergeStageCell.Empty(cell));
            stage.Run.Play(0);
            stage.Run.Complete();
            Check.True(renders == board.View.Renders && plays == board.View.Plays.Count, $"{what}：之后的调用被忽略");
            if (closed)
                return;
            board.AssertShows(board.Session.State, what);
            Check.True(board.Logic.Idle, $"{what}：棋盘空闲");
            board.View.Stage = null;
            Check.True(board.Logic.Drag(0, 1), $"{what}：可以操作");
        }
    }

    /// <summary>
    /// 订单 201 要 12、202 要 9（开局已凑齐，排在前面）。整段表现里放下 12：结束前 201 的已有数量、绿勾和排序都不变，
    /// 只有 12 所在格子的底板立即变成已凑齐（策划版换图后立即变，#597 调度结论）；202 仍可交付；结束时 201 排到前面、反馈播一次。
    /// 中途跳到终态时直接显示已凑齐，不补播。
    /// </summary>
    private static void QueueStageDelaysDeliverableFeedback()
    {
        const int waiting = 201, ready = 202, put = 1;
        foreach (bool skipped in new[] { false, true })
        {
            var board = new Board(Build(3, "9N 0E 0E", orders: [new(waiting, [new(Sellable, 1)], []), new(ready, [new(SingleLevel, 1)], [])],
                days: [new(1, [], [waiting, ready])]));
            var view = board.View;
            var data = view.Data;
            Check.Sequence([ready, waiting], data.Orders.Select(order => order.OrderId), "放下 12 之前的排序");

            var stage = Put(board, put, new TimelineStage { DelaysDeliverable = true }, Sellable);
            stage.Run.Land(0);
            Check.Equal(Sellable, data.Cells[put].Piece, "12 已经显示");
            Check.Sequence([ready, waiting], data.Orders.Select(order => order.OrderId), "结束前排序不变");
            Check.True(data.Orders[0] is { Ready: true, Deliverable: true }, "本来可交付的订单不受影响");
            Check.True(data.Orders[1] is { Ready: false, Deliverable: false } && data.Orders[1].Owned[0] == 0, "结束前没有绿勾、不可交付");
            Check.Equal(MergeOrderBadge.Ready, data.OrderBadges[put], "格子的订单底板不推迟");
            Check.Sequence([], view.BecameDeliverable, "结束前没有反馈");
            Check.True(board.Logic.CanOpenPanels && data.CanInteract, "只推迟反馈的整段表现不锁整盘");

            if (skipped)
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
            }
            else
            {
                stage.Run.Complete();
            }
            board.Logic.Refresh();
            Check.Sequence([waiting, ready], data.Orders.Select(order => order.OrderId), "结束后重新排序");
            Check.True(data.Orders[0].Deliverable && data.Orders[0].Owned[0] == 1, "结束后可交付");
            Check.Equal(MergeOrderBadge.Ready, data.OrderBadges[put], "结束后的订单底板");
            Check.Sequence(skipped ? [] : [waiting], view.BecameDeliverable, skipped ? "跳到终态不补播" : "结束后反馈只播一次");
            Check.Equal(skipped ? 0 : 1, view.ReadySounds, "提示音跟着反馈播");
        }
    }

    private static void StageReleasesOneOrderAtATime()
    {
        ReleasesOnlyTheTargetOrder();
        LightsAfterTheLastFillOfTheOrder();
        ReleasesAnOrderThatIsAlreadyDeliverable();
        ReleasesByQuantityWithoutFills();
    }

    /// <summary>
    /// 双蝶给 201 补两件 3；202 也要 3，203 开局已凑齐、排在前面。每放行一件只有 201 加 1，第二件时亮起并播一次反馈；
    /// 202 和排序到结束才更新，201 不重播。锁着时亮起的 201 也不能交付。只放行一件就跳到终态的，直接显示最新状态、不补播。
    /// </summary>
    private static void ReleasesOnlyTheTargetOrder()
    {
        const int target = 201, same = 202, ready = 203, piece = 3;
        (string What, int Releases, Action<Board, TimelineStage> Exit)[] exits =
        [
            ("正常结束", 2, (_, stage) => stage.Run.Complete()),
            ("跳到终态", 1, (board, _) =>
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
            }),
            ("亮起后跳到终态", 2, (board, _) =>
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
            }),
            ("快照恢复", 1, (board, _) => board.Session.Restore(board.Session.Game.Clone())),
            ("关页", 1, (board, _) => board.Logic.Dispose())
        ];
        foreach (var (what, releases, exit) in exits)
        {
            var board = Day("82N 82N 2N 2N 9N 0E", new(target, [new(piece, 2)], []), new(same, [new(piece, 1)], []),
                new(ready, [new(SingleLevel, 1)], []));
            var view = board.View;
            var stage = UseButterfly(board, 1);
            AssertOrders(board, $"{what}：放行前", (ready, 1, true), (target, 0, false), (same, 0, false));
            Focuses(target);

            stage.Run.ReleaseOrder(target, piece);
            AssertOrders(board, $"{what}：放行一件", (ready, 1, true), (target, 1, false), (same, 0, false));
            Check.Sequence([], view.BecameDeliverable, $"{what}：没凑齐，没有反馈");
            if (releases == 2)
            {
                stage.Run.ReleaseOrder(target, piece);
                AssertOrders(board, $"{what}：放行两件", (ready, 1, true), (target, 2, true), (same, 0, false));
                Check.Sequence([target], view.BecameDeliverable, $"{what}：凑齐时播一次反馈");
                Check.Equal(1, view.ReadySounds, $"{what}：亮起时播一声");
                Check.Sequence([], view.ComesForward, $"{what}：订单栏不滑回最前");
                Focuses(target);
                stage.Run.ReleaseOrder(target, piece);
                stage.Run.ReleaseOrder(999, piece);
                board.Logic.Refresh();
                AssertOrders(board, $"{what}：多余的放行", (ready, 1, true), (target, 2, true), (same, 0, false));
                int submitted = board.Session.Submitted.Count;
                board.Logic.DeliverOrder(0);
                Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：锁着时不能交付");
            }

            view.Stage = null;
            exit(board, stage);
            int renders = view.Renders;
            stage.Run.ReleaseOrder(target, piece);
            Check.Equal(renders, view.Renders, $"{what}：之后的放行被忽略");
            if (what == "关页")
                continue;
            board.Logic.Refresh();
            Focuses();
            AssertOrders(board, $"{what}：结束后重算并排序", (target, 2, true), (same, 2, true), (ready, 1, true));
            Check.Sequence(what == "正常结束" ? [target, same] : releases == 2 ? [target] : [], view.BecameDeliverable,
                $"{what}：放行时播过的不重播，跳到终态不补播");
            Check.Sequence(what == "正常结束" ? [target, same] : [], view.ComesForward, $"{what}：重新排序时才滑回最前，跳到终态不滑");
            board.Logic.DeliverOrder(0);
            Check.Equal(MergeCommand.DeliverOrder(target), board.Session.Submitted[^1].Command, $"{what}：解锁后能交付");

            void Focuses(params int[] orders) =>
                Check.Sequence(orders, view.Data.Orders.Where(order => order.Focused).Select(order => order.OrderId), $"{what}：聚焦的订单");
        }
    }

    /// <summary>
    /// 场上的一件 3 留给 201，双蝶给 202 补 84 和 3。202 的卡上 3 本来就显示 1，放行 84 后数量已够，仍等 3 也放行才亮。
    /// </summary>
    private static void LightsAfterTheLastFillOfTheOrder()
    {
        const int keeper = 201, target = 202, low = DeepLow + 1, high = 3;
        var board = Day("82N 82N 2N 83N 3N 0E", new(keeper, [new(high, 1)], []), new(target, [new(high, 1), new(low, 1)], []));
        var stage = UseButterfly(board, 1);
        Check.Sequence([(target, low), (target, high)], stage.Run.Events.Where(item => item.Kind == MergeEventKind.ButterflyFilled)
            .Select(item => (item.Value, item.Piece)), "补的两件");

        stage.Run.ReleaseOrder(target, low);
        var card = board.View.Data.Orders.Single(order => order.OrderId == target);
        Check.Sequence([1, 1], card.Owned, "数量已够");
        Check.True(!card.Ready && board.View.BecameDeliverable.Count == 0, "还有一件没放行，不亮");
        stage.Run.ReleaseOrder(target, high);
        card = board.View.Data.Orders.Single(order => order.OrderId == target);
        Check.Sequence([2, 1], card.Owned, "两件都放行");
        Check.True(card is { Ready: true, Deliverable: true }, "最后一件放行后亮起");
        stage.Run.Complete();
        Check.Sequence([target], board.View.BecameDeliverable, "反馈只播一次");
        Check.Equal((1, 1), (board.View.ReadySounds, board.View.ComesForward.Count), "亮起时播过一声，滑到最前时不再播");
    }

    /// <summary>两张订单都要 3、场上只有一件：两张卡都亮着，发夹补的是后一张。放行只加它的数量，不播反馈。</summary>
    private static void ReleasesAnOrderThatIsAlreadyDeliverable()
    {
        const int keeper = 201, target = 202, piece = 3;
        var board = Day("82N 2N 3N", new(keeper, [new(piece, 1)], []), new(target, [new(piece, 1)], []));
        var stage = UseButterfly(board, 0);
        AssertOrders(board, "放行前", (keeper, 1, true), (target, 1, true));
        Check.Sequence([target], board.View.Data.Orders.Where(order => order.Focused).Select(order => order.OrderId), "使用前已可交付的目标也聚焦");
        stage.Run.ReleaseOrder(target, piece);
        AssertOrders(board, "放行后", (keeper, 1, true), (target, 2, true));
        stage.Run.Complete();
        AssertOrders(board, "结束后", (keeper, 2, true), (target, 2, true));
        Check.True(board.View.BecameDeliverable.Count == 0 && board.View.ComesForward.Count == 0, "使用前已可交付，不重播反馈、不滑");
    }

    /// <summary>
    /// 指令里没有蝴蝶补件时按数量放行，不超过最新逻辑状态；没有推迟反馈的整段表现放行无效。
    /// 跳到终态后，下一段照常停在提交前，结束时反馈播一次。
    /// </summary>
    private static void ReleasesByQuantityWithoutFills()
    {
        const int order = 201;
        var board = Day("0E 0E 0E", new MergeOrder(order, [new(Sellable, 2)], []));
        var stage = Put(board, 0, new TimelineStage { DelaysDeliverable = true }, Sellable);
        stage.Run.ReleaseOrder(order, Sellable);
        stage.Run.ReleaseOrder(order, Sellable);
        AssertOrders(board, "只有一件，放行两次", (order, 1, false));
        board.Logic.SkipToLatest();
        board.Logic.Refresh();

        stage = Put(board, 1, new TimelineStage { DelaysDeliverable = true }, Sellable);
        AssertOrders(board, "下一段没有放行", (order, 1, false));
        stage.Run.Complete();
        AssertOrders(board, "下一段结束", (order, 2, true));
        Check.Sequence([order], board.View.BecameDeliverable, "没有放行时结束后播一次");

        stage = Put(board, 2, new TimelineStage(), Sellable);
        int renders = board.View.Renders;
        stage.Run.ReleaseOrder(order, Sellable);
        Check.Equal(renders, board.View.Renders, "没有推迟反馈的整段表现放行无效");
    }

    /// <summary>3 列棋盘，第 1 天是这几张订单。</summary>
    private static Board Day(string cells, params MergeOrder[] orders) =>
        new(Build(3, cells, orders: orders, days: [new(1, [], orders.Select(order => order.Id).ToArray())]));

    /// <summary>格 0 的发夹用在 <paramref name="target"/> 上，由锁整盘、推迟反馈的一段表现播放。</summary>
    private static TimelineStage UseButterfly(Board board, int target)
    {
        var stage = new TimelineStage { LocksBoard = true, DelaysDeliverable = true };
        board.View.Stage = stage;
        Check.True(board.Session.TrySubmit(MergeCommand.UseButterfly(0, target), out _), "发夹生效");
        return stage;
    }

    /// <summary>订单栏从前到后：订单 ID、第一个需求项的已有数量、是否亮绿勾且可交付。</summary>
    private static void AssertOrders(Board board, string what, params (int Id, int Owned, bool Ready)[] expected)
    {
        Check.Sequence(expected, board.View.Data.Orders.Select(order => (order.OrderId, order.Owned[0], order.Ready)), what);
        Check.True(board.View.Data.Orders.All(order => order.Ready == order.Deliverable), $"{what}：绿勾与可交付一致");
    }

    /// <summary>在 <paramref name="cell"/> 放一件棋子，由 <paramref name="stage"/> 播放。</summary>
    private static TimelineStage Put(Board board, int cell, TimelineStage stage, int piece = Other)
    {
        board.View.Stage = stage;
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var rejection) &&
            rejection == MergeRejection.None, "放棋子被接受");
        return stage;
    }

    /// <summary>几条指令的事件当作一条指令的结果一次交给界面逻辑：现有指令还发不出这样的多条事件。</summary>
    private static void CommitTogether(Board board, IMergeStage stage, params MergeCommand[] commands)
    {
        var events = commands.SelectMany(board.Session.SubmitUnseen).ToArray();
        Check.Equal(commands.Length, events.Length, "每条指令一条事件");
        board.View.Stage = stage;
        board.Logic.OnCommitted(board.Session, new MergeCommitted(commands[0], events, board.Session.State));
    }

    /// <summary>按起播顺序，各条表现的落点格。</summary>
    private static IEnumerable<int> Started(Board board) => board.View.Plays.Select(play => play.Event.Target);

    private static void AssertPieces(Board board, int[] pieces, string what) =>
        Check.Sequence(pieces, board.View.Data.Cells.Select(cell => cell.Piece), what);

    /// <summary>按受控时钟执行脚本的整段表现；时钟到点的步骤在 <see cref="Advance"/> 里按顺序执行。</summary>
    internal sealed class TimelineStage : IMergeStage
    {
        private int _next;
        private double _time;

        public bool LocksBoard { get; init; }
        public bool DelaysDeliverable { get; init; }
        public (double At, Action<IMergeStageRun> Step)[] Script { get; init; } = [];
        public IMergeStageRun Run { get; private set; }

        public void Play(IMergeStageRun run)
        {
            Run = run;
            Advance(0);
        }

        public void Advance(double seconds)
        {
            _time += seconds;
            while (_next < Script.Length && Script[_next].At <= _time + 1e-9)
                Script[_next++].Step(Run);
        }
    }
}
