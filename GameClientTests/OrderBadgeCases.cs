using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;
using static GameLogic.MergeOrderBadge;

/// <summary>
/// 棋盘格的订单标记（spec #607、票 #636）：只标订单保留的格子，一共要两件、只齐一件的画勾，其余垫底；
/// 标哪些格子始终按最新逻辑状态，只有显示的棋子还没换成逻辑上的棋子的格子先不标；画勾还是垫底也按最新逻辑状态，
/// 只有蝴蝶正在补的订单按卡上显示的进度（票 #612）。
/// </summary>
internal static class OrderBadgeCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(OrderBadgeMarksOnlyReservedPieces), OrderBadgeMarksOnlyReservedPieces),
        (nameof(OrderBadgeTicksHalfOfAPair), OrderBadgeTicksHalfOfAPair),
        (nameof(OrderBadgeFollowsTheLogicDuringAStage), OrderBadgeFollowsTheLogicDuringAStage),
        (nameof(OrderBadgeWaitsForTheButterflyToReachTheOrder), OrderBadgeWaitsForTheButterflyToReachTheOrder),
        (nameof(OrderBadgeFreesDeliveredAndMarksRefilledOrders), OrderBadgeFreesDeliveredAndMarksRefilledOrders),
        (nameof(OrderBadgeWaitsForTheNewDay), OrderBadgeWaitsForTheNewDay),
        (nameof(OrderBadgeHidesWhileThePieceIsLifted), OrderBadgeHidesWhileThePieceIsLifted)
    ];

    private const int First = 701, Second = 702, Third = 703;

    private static Board Open(int width, string cells, PieceCount[][] needs, MergeSettings? settings = null) =>
        new(Build(width, cells, settings, orders: needs.Select((need, index) => new MergeOrder(First + index, need, [])).ToArray(),
            days: [new(1, [Gold(1)], Enumerable.Range(First, needs.Length).ToArray())]));

    private static void AssertBadges(Board board, MergeOrderBadge[] expected, string what) =>
        Check.Sequence(expected, board.View.Data.OrderBadges, what);

    /// <summary>有标记的格子就是订单保留的格子。</summary>
    private static void AssertMatchesReserve(Board board, string what)
    {
        var session = board.Session;
        Check.Sequence(MergeOrders.Reserve(session.Rules, session.State).Cells.OrderBy(cell => cell),
            Enumerable.Range(0, session.State.Cells.Count).Where(cell => board.View.Data.OrderBadges[cell] != None), $"{what}：与订单保留一致");
    }

    private static void Put(Board board, int cell, int piece)
    {
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var rejection) && rejection == MergeRejection.None,
            $"GM 在格 {cell} 放 {piece}");
        board.View.CompleteAll();
    }

    /// <summary>
    /// 3 列两行，先列后行取：五件 5 只要三件，取格 0、3、1；三件没凑齐（要四件）时已有的都垫底。
    /// 多出来的一对合掉、一件被卷成别的棋子后，标记不变。候场订单、气泡和半遮罩格不标。
    /// </summary>
    private static void OrderBadgeMarksOnlyReservedPieces()
    {
        var board = Open(3, "5N 5N 5N 5N 5N 0E", [[new(Plain, 3)]]);
        MergeOrderBadge[] marks = [Ready, Ready, None, Ready, None, None];
        AssertBadges(board, marks, "多出来的两件不标");
        AssertMatchesReserve(board, "多出来的两件不标");
        Check.True(board.Logic.Drag(4, 2), "合掉多出来的一对");
        AssertBadges(board, marks, "合成刚提交");
        board.View.CompleteAll();
        AssertBadges(board, marks, "合掉以后");
        AssertMatchesReserve(board, "合掉以后");

        // 旋风以正中为目标扫过整盘：订单要两件 5 和缺着的一件 9，多出来的 5 被卷走、换成 9，有标记的两件 5 都留下。
        var swept = Open(3, $"5N 0E 5N 5N 0E 0E {Styler}N 0E 0E", [[new(Plain, 2), new(SingleLevel, 1)]]);
        AssertBadges(swept, [Ready, None, None, Ready, None, None, None, None, None], "卷走以前");
        Check.True(swept.Session.TrySubmit(MergeCommand.UseStyler(6, 4), out var rejection) && rejection == MergeRejection.None, "用造型机");
        swept.View.CompleteAll();
        Check.Sequence([Plain, 0, SingleLevel, Plain, 0, 0, 0, 0, 0], swept.Session.State.Cells, "多出来的 5 换成 9");
        AssertBadges(swept, [Ready, None, Ready, Ready, None, None, None, None, None], "保留的两件标记不变，换来的 9 也标上");
        AssertMatchesReserve(swept, "卷走以后");

        AssertBadges(Open(3, "5N 5N 5N", [[new(Plain, 4)]]), [Ready, Ready, Ready], "要四件只齐三件：照样垫底");
        AssertBadges(Open(4, "5B 5H 5N 5N", [[new(Plain, 3)]]), [None, None, Ready, Ready], "气泡、半遮罩格不标");
        AssertBadges(Open(3, "5N 7N 5N", [[new(Plain, 1)], [new(Other, 1)], [new(Plain, 1)]], Settings(activeOrderLimit: 1)),
            [Ready, None, None], "候场订单要的不标");
    }

    /// <summary>
    /// 策划版 <c>tests/order-highlight.cjs</c> 的七种局面：两格依次是它的 39、40，A=901、B=304，另两种需求 X=303、Y=504 场上没有；
    /// 三张订单依次要 A+X、Y+X、A+B。
    /// </summary>
    private static void OrderBadgeTicksHalfOfAPair()
    {
        const int a = SingleLevel, b = Plain, x = Other, y = Sellable;
        PieceCount[] third = [new(a, 1), new(b, 1)];
        PieceCount[][] orders = [[new(a, 1), new(x, 1)], [new(y, 1), new(x, 1)], third];

        AssertBadges(Open(2, $"{b}N {b}N", orders), [Tick, None], "partial：A+B 只齐一件 B");

        var bag = Open(3, $"{b}N {b}N {a}N", orders);
        Check.True(bag.Logic.StoreToBag(2), "A 入包");
        bag.View.CompleteAll();
        AssertBadges(bag, [Ready, None, None], "bag：A 在背包，A+B 备齐");

        AssertBadges(Open(2, $"{b}N {a}N", orders), [Ready, Ready], "both：A、B 都在场上");
        AssertBadges(Open(2, $"{b}N {b}N", [[new(b, 1)], orders[1], third]), [Ready, Tick], "shared：先把底给备齐的，剩下的画勾");
        AssertBadges(Open(2, $"{b}N {b}N", [[new(b, 2)]]), [Ready, Ready], "pair：同种要两件，备齐");
        AssertBadges(Open(2, $"{b}N 0E", [[new(b, 2)]]), [Tick, None], "one：同种要两件，只有一件");
        AssertBadges(Open(2, $"{b}N 0E", [[new(a, 1)]]), [None, None], "none：没有需求");

        // 没备齐的订单排在前面时，底仍先给备齐的；同一种棋子写成两个需求项，和要两件一样。
        AssertBadges(Open(2, $"{b}N {b}N", [third, [new(b, 1)]]), [Ready, Tick], "没备齐的排在前面");
        AssertBadges(Open(2, $"{b}N 0E", [[new(b, 1), new(b, 1)]]), [Tick, None], "两个需求项是同一种棋子");
    }

    /// <summary>
    /// 要 5 和 7，盘上只有 5（勾）。整段表现放下 7、推迟可交付反馈：提交那一刻 5 就变成底，7 的格子还没换图、不标；
    /// 换图后立即标，订单卡仍显示没凑齐。中途跳到终态时直接显示结果。
    /// </summary>
    private static void OrderBadgeFollowsTheLogicDuringAStage()
    {
        foreach (bool skipped in new[] { false, true })
        {
            var board = Open(3, "5N 0E 0E", [[new(Plain, 1), new(Other, 1)]]);
            AssertBadges(board, [Tick, None, None], "提交以前");
            var stage = new StageCases.TimelineStage { DelaysDeliverable = true };
            board.View.Stage = stage;
            Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(1, Other, 0), out var rejection) && rejection == MergeRejection.None,
                "放下 7");
            AssertBadges(board, [Ready, None, None], "提交后：原有的立即更新，没换图的不标");
            if (skipped)
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
                AssertBadges(board, [Ready, Ready, None], "跳到终态");
                continue;
            }
            stage.Run.Show(new MergeStageCell(1, SingleLevel));
            AssertBadges(board, [Ready, None, None], "显示的是中间棋子");
            stage.Run.Land(0);
            AssertBadges(board, [Ready, Ready, None], "换图后立即标");
            Check.True(!board.View.Data.Orders[0].Ready, "订单卡仍推迟");
            stage.Run.Complete();
            AssertBadges(board, [Ready, Ready, None], "整段结束");
            Check.True(board.View.Data.Orders[0].Ready, "结束后订单卡凑齐");
        }
    }

    /// <summary>
    /// 第一张要 5 和 3，第二张要一件 5；场上两件 5，发夹把 2 升成 3 补给第一张。底先给已经可交付的第二张，第一张那件 5 画勾：
    /// 发夹生效和 3 显示出来时都不变，放行后才换成底。中途跳到终态时直接显示结果。
    /// </summary>
    private static void OrderBadgeWaitsForTheButterflyToReachTheOrder()
    {
        foreach (bool skipped in new[] { false, true })
        {
            var board = Open(5, $"{Butterfly}N 2N 0E 5N 5N", [[new(Plain, 1), new(3, 1)], [new(Plain, 1)]]);
            AssertBadges(board, [None, None, None, Ready, Tick], "使用以前");
            var stage = new StageCases.TimelineStage { LocksBoard = true, DelaysDeliverable = true };
            board.View.Stage = stage;
            Check.True(board.Session.TrySubmit(MergeCommand.UseButterfly(0, 1), out _), "发夹生效");
            Check.Equal(3, board.Session.State.Cells[1], "逻辑上已经补齐");
            AssertBadges(board, [None, None, None, Ready, Tick], "生效后：仍画勾");
            if (skipped)
            {
                board.Logic.SkipToLatest();
                board.Logic.Refresh();
                AssertBadges(board, [None, Ready, None, Ready, Ready], "跳到终态");
                continue;
            }
            for (int i = 0; i < stage.Run.Events.Count; i++)
                stage.Run.Land(i);
            AssertBadges(board, [None, Ready, None, Ready, Tick], "补上的棋子显示出来：订单还没收到，仍画勾");
            stage.Run.ReleaseOrder(First, 3);
            AssertBadges(board, [None, Ready, None, Ready, Ready], "放行后换成底");
            stage.Run.Complete();
            AssertBadges(board, [None, Ready, None, Ready, Ready], "整段结束");
        }
    }

    /// <summary>
    /// 在场上限 2，三张各要一件 5，场上三件。交付第一张：扣掉的一件马上不标，补位的第三张按逻辑立即参与保留，
    /// 这时订单栏还没有它；完成表现播完后标记不变。
    /// </summary>
    private static void OrderBadgeFreesDeliveredAndMarksRefilledOrders()
    {
        var board = Open(3, "5N 5N 5N", [[new(Plain, 1)], [new(Plain, 1)], [new(Plain, 1)]], Settings(activeOrderLimit: 2));
        AssertBadges(board, [Ready, Ready, None], "候场的一张不标");
        board.Logic.DeliverOrder(0);
        Check.Equal(0, board.Session.State.Cells[0], "交付取走格 0");
        Check.Sequence([First, Second], board.View.Data.Orders.Select(order => order.OrderId), "完成表现还没播完，订单栏没补位");
        AssertBadges(board, [None, Ready, Ready], "补位的订单立即参与保留");
        board.View.CompleteAll();
        Check.Sequence([Second, Third], board.View.Data.Orders.Select(order => order.OrderId), "已补位");
        AssertBadges(board, [None, Ready, Ready], "播完以后");
    }

    /// <summary>领取日奖励后，换天表现落地前没有标记；落地后按新一天的订单算。</summary>
    private static void OrderBadgeWaitsForTheNewDay()
    {
        var board = new Board(Build(3, "5N 7N 7N", orders: [new(First, [new(Plain, 1)], []), new(Second, [new(Other, 1)], [])],
            days: [new(1, [Gold(1)], [First]), new(2, [Gold(1)], [Second])]));
        AssertBadges(board, [Ready, None, None], "第 1 天");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Logic.TapProgressCard();
        Check.Equal(2, board.Session.State.Day, "逻辑已换天");
        AssertBadges(board, [None, None, None], "换天表现落地前");
        board.View.CompleteAll();
        AssertBadges(board, [None, Ready, None], "换天落地后");
    }

    /// <summary>拿起时原格的底和勾都不画，其余格照常；手势结束后按最新数据画。棋盘格子控件用同一个判断。</summary>
    private static void OrderBadgeHidesWhileThePieceIsLifted()
    {
        var board = Open(4, "9N 5N 0E 0E", [[new(SingleLevel, 1)], [new(Plain, 1), new(Other, 1)]]);
        MergeOrderBadge[] Shown(int lifted) =>
            Enumerable.Range(0, 4).Select(cell => MergeBoardViewData.BadgeWhileLifting(board.View.Data.OrderBadges, cell, lifted)).ToArray();

        Check.Sequence([Ready, Tick, None, None], Shown(-1), "没有拿起");
        Check.Sequence([None, Tick, None, None], Shown(0), "拿起垫底的");
        Check.Sequence([Ready, None, None, None], Shown(1), "拿起画勾的");
        Put(board, 2, Other);
        Check.Sequence([Ready, None, Ready, None], Shown(1), "拿着时凑齐，原格仍不画");
        Check.Sequence([Ready, Ready, Ready, None], Shown(-1), "放下后按最新数据画");
    }
}
