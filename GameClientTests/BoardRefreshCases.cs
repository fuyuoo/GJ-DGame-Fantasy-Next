using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 一次操作里整盘只重算一次（spec #530「操作、空闲与拖动」，票 #540），并且仍然同步完成：
/// 假会话同正式会话，一次提交只发一条通知；假界面同正式界面，合成与交付扣棋子一开始播放就落地，产物飞到才落地并随即播完。
/// 收拢、高档落地粒子在界面上不被打断由 PlayMode BoardSettle、BoardLanding 用例覆盖，这里核对它们依赖的先后。
/// </summary>
internal static class BoardRefreshCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardRefreshRunsOncePerStep), BoardRefreshRunsOncePerStep),
        (nameof(BoardRefreshFinishesBeforeTheReleaseReturns), BoardRefreshFinishesBeforeTheReleaseReturns),
        (nameof(BoardRefreshComesBeforeTheLandingFeedback), BoardRefreshComesBeforeTheLandingFeedback),
        (nameof(BoardRefreshRunsWhileTheBoardIsCovered), BoardRefreshRunsWhileTheBoardIsCovered),
        (nameof(BoardRefreshGivesOneShotMarksExactlyOnce), BoardRefreshGivesOneShotMarksExactlyOnce),
        (nameof(BoardRefreshShowsNewValuesRightAfterTheSubmit), BoardRefreshShowsNewValuesRightAfterTheSubmit),
        (nameof(BoardRefreshFollowsChangesAfterTheCommit), BoardRefreshFollowsChangesAfterTheCommit)
    ];

    private const int Order = 301, NextOrder = 302;

    private static Board Online(MergeRules rules)
    {
        var board = new Board(rules);
        board.View.LandsOnStart = true;
        return board;
    }

    private static int Renders(Board board, Action step)
    {
        int before = board.View.Renders;
        step();
        return board.View.Renders - before;
    }

    /// <summary>产物飞到：同一次调用里落地、播完。</summary>
    private static void Arrive(Board board)
    {
        var play = board.View.Pending.Single(item => item.Event.Kind == MergeEventKind.PieceSpawned);
        play.Land();
        play.Complete();
    }

    private static void BoardRefreshRunsOncePerStep()
    {
        var merge = Online(Build(3, "5N 5N 0E 0E 0E 0E 0E 0E 0E"));
        int merged = Renders(merge, () => merge.Logic.Drag(0, 1));
        Check.Equal(6, merge.View.Data.Cells[1].Piece, "合成当帧已显示结果");

        var emit = Online(Build(3, "0E 0E 0E 0E 20N 0E 0E 0E 0E"));
        emit.Logic.Tap(4);
        int tapped = Renders(emit, () => emit.Logic.Tap(4));
        Check.Equal(StaminaMax - EmitterStaminaCost, emit.View.Data.Stamina, "点生成器当帧已扣体力");
        int landed = Renders(emit, () => Arrive(emit));
        Check.True(emit.Logic.Idle, "产物落地后不再锁格");
        emit.AssertShows(emit.Session.State, "产物落地后");

        // 两件需求：第二件等第一件飞完才起飞，当帧只有第一件的扣除落地。
        var deliver = Online(Build(3, "5N 7N 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(Order, [new(Plain, 1), new(Other, 1)], [])], days: [new(1, [], [Order])]));
        int delivered = Renders(deliver, () => deliver.Logic.DeliverOrder(0));
        Check.Equal(1, deliver.View.Data.Cells.Count(cell => cell.Piece != 0), "交付当帧第一件已扣除");

        Check.Equal("合成 1，点生成器 1，落地 1，交订单 1",
            $"合成 {merged}，点生成器 {tapped}，落地 {landed}，交订单 {delivered}", "整盘重算次数");
    }

    /// <summary>移动、交换：松手的提交返回时已经显示结果，收拢随后起播；之后没有补上的重算来打断它。</summary>
    private static void BoardRefreshFinishesBeforeTheReleaseReturns()
    {
        var board = Online(Build(2, "5N 0E 7N 0E"));
        Check.True(board.Logic.Drag(0, 1), "移动被接受");
        board.AssertShows(board.Session.State, "移动返回时");
        Check.Equal(0, Renders(board, () => board.Tick(3)), "移动之后不再重算");
        Check.True(board.Logic.Drag(1, 2), "交换被接受");
        board.AssertShows(board.Session.State, "交换返回时");
        Check.Equal(0, Renders(board, () => board.Tick(3)), "交换之后不再重算");
    }

    /// <summary>落地反馈（高档粒子、飘字）给出时落点已显示产物；同一帧里之后没有重算再动这一格。</summary>
    private static void BoardRefreshComesBeforeTheLandingFeedback()
    {
        var board = Online(Build(3, "0E 0E 0E 0E 20N 0E 0E 0E 0E"));
        board.Logic.Tap(4);
        board.Logic.Tap(4);
        var play = board.View.Pending.Single();
        play.Land();
        Check.Equal(Produced, board.View.Landings.Single().ShownPiece, "落地反馈时落点已显示产物");
        Check.Equal(0, Renders(board, () =>
        {
            play.Complete();
            board.Tick(3);
        }), "落地反馈之后不再重算");
        Check.Equal(1, board.View.Landings.Count, "落地反馈只有一次");
    }

    /// <summary>棋盘被全屏窗口盖住：没有每帧回调，提交与落地仍当场显示。</summary>
    private static void BoardRefreshRunsWhileTheBoardIsCovered()
    {
        var board = Online(Build(3, "5N 5N 0E 0E 20N 0E 0E 0E 0E"));
        board.Logic.Tap(4);
        board.Logic.SetForeground(false);
        board.Logic.Tap(4);
        Check.Equal(StaminaMax - EmitterStaminaCost, board.View.Data.Stamina, "盖住时花费立即显示");
        Arrive(board);
        board.AssertShows(board.Session.State, "盖住时产物落地");
        board.Logic.Drag(0, 1);
        Check.Equal(6, board.View.Data.Cells[1].Piece, "盖住时合成当场显示");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "盖住时全部播完");
    }

    /// <summary>入场、背包提示、“刚变为可交付”“交付已接受”都只随一次重算给出，去掉重复重算后仍各给一次、不丢。</summary>
    private static void BoardRefreshGivesOneShotMarksExactlyOnce()
    {
        var board = Online(Build(3, "5N 5N 7N 0E 0E 0E 0E 0E 0E",
            orders: [new(Order, [new(6, 1)], []), new(NextOrder, [new(3, 1)], [])],
            days: [new(1, [Gold(1)], [Order]), new(2, [], [NextOrder])]));
        var view = board.View;
        board.Logic.Drag(0, 1);
        Check.Sequence([Order], view.BecameDeliverable, "合成凑齐订单，标一次刚变为可交付");
        view.CompleteAll();

        board.Logic.DeliverOrder(0);
        Check.Sequence([Order], view.DeliveryAccepted, "交付当场标一次已接受");
        view.CompleteAll();
        Check.Sequence([Order], view.BecameDeliverable, "交付后不再标刚变为可交付");
        Check.Sequence([Order], view.DeliveryAccepted, "播完后不再标已接受");

        board.Logic.StoreToBag(2);
        board.Logic.OpenDetail(Other, MergeDetailContext.Backpack);
        board.Logic.HintDetailPiece(Other);
        Check.Sequence([Other], view.BagHints, "背包提示当场给出");

        board.Logic.TapProgressCard();
        view.CompleteAll();
        Check.Equal(2, view.Data.Day, "换到新一天");
        Check.Sequence([NextOrder], view.OrdersEntered, "新一天的订单入场一次");
        board.Logic.Refresh();
        Check.Sequence([NextOrder], view.OrdersEntered, "之后的重算不再入场");
        Check.Sequence([Other], view.BagHints, "背包提示不重发");
    }

    /// <summary>提交返回后立即读到新值：花费、扩容、选中与格子。</summary>
    private static void BoardRefreshShowsNewValuesRightAfterTheSubmit()
    {
        var board = Online(Build(3, "5N 12N 0E 0E 20N 0E 0E 0E 0E", Settings(backpackMaxSlots: 2), expansions: [new(2, 10)]));
        board.Logic.ExpandBag();
        Check.Equal(2, board.View.Data.BagCapacity, "扩容后的背包格数");
        Check.Equal(board.Session.State.Diamond, board.View.Data.Diamond, "扩容的花费");
        Check.True(board.Logic.StoreToBag(0), "入包被接受");
        Check.Equal(1, board.View.Data.BagCount, "入包后的件数");
        Check.Equal(0, board.View.Data.Cells[0].Piece, "入包后原格为空");
        board.Logic.Tap(4);
        board.Logic.Tap(4);
        Check.Equal(StaminaMax - EmitterStaminaCost, board.View.Data.Stamina, "点生成器的花费");
        Check.True(board.View.Data.CanInteract, "提交后仍可操作");
    }

    /// <summary>提交只重算一次；之后会话状态变了或服务器确认到了，各通知一次、重算一次。</summary>
    private static void BoardRefreshFollowsChangesAfterTheCommit()
    {
        var board = Online(Build(3, "5N 0E 0E 0E 0E 0E 0E 0E 0E"));
        Check.Equal(1, Renders(board, () => board.Logic.Drag(0, 1)), "提交只重算一次");
        board.Session.Status = EMergeSessionStatus.Recovering;
        board.Session.CanSubmit = false;
        Check.Equal(1, Renders(board, () => board.Logic.OnBoardChanged(board.Session)), "会话状态变化重算一次");
        Check.True(!board.View.Data.CanInteract, "会话不能再提交时当场显示");
        Check.Equal("#51000033", board.View.Data.Description, "显示新的同步状态");

        board.Session.Status = EMergeSessionStatus.Ready;
        board.Session.CanSubmit = true;
        board.Logic.OnBoardChanged(board.Session);
        board.Logic.Drag(1, 2);
        Check.Equal(1, Renders(board, () => board.Logic.OnBoardChanged(board.Session)), "之后的服务器确认照常重算");
    }
}
