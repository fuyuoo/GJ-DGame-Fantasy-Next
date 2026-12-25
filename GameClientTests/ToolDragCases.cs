using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 道具棋子的操作（#584，策划版 <c>input.js</c>）：拖动即使用、造型机叠放计时、磁铁点选、预览与提示、没用成时留在原格。
/// 默认订单要一件 3（价值 4），产出预算是吸入总价值的 1.5 倍向上取整；时长是受控输入。
/// </summary>
internal static class ToolDragCases
{
    private const float Hold = 0.25f;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ToolDragUsesTheStylerWhereItLands), ToolDragUsesTheStylerWhereItLands),
        (nameof(ToolDragStacksTwoStylersAfterTheHold), ToolDragStacksTwoStylersAfterTheHold),
        (nameof(ToolDragMagnetByDraggingOrTapping), ToolDragMagnetByDraggingOrTapping),
        (nameof(ToolDragPreviewsEveryMagnetCombination), ToolDragPreviewsEveryMagnetCombination),
        (nameof(ToolDragNeverMovesATool), ToolDragNeverMovesATool),
        (nameof(ToolDragLeavesTheButterflyAlone), ToolDragLeavesTheButterflyAlone),
        (nameof(ToolButterflyCombosPlayThroughTheStage), ToolButterflyCombosPlayThroughTheStage),
        (nameof(ToolDragWaitsForOtherPresentations), ToolDragWaitsForOtherPresentations),
        (nameof(ToolDragLocksTheBoardWhileItPlays), ToolDragLocksTheBoardWhileItPlays),
        (nameof(ToolDragAimsAtTheCellUnderThePointer), ToolDragAimsAtTheCellUnderThePointer)
    ];

    /// <summary>
    /// 三件一级（预算 5）给出一件 3；六件一级（预算 9）给出订单缺的两件 3：预览件数就是结算的产物件数，高亮是卷入的格子。
    /// 同一格上移动不重算。范围里没有棋子时不提交、不变，只提示。
    /// </summary>
    private static void ToolDragUsesTheStylerWhereItLands()
    {
        foreach (var (cells, need, swept) in new[]
        {
            ("81N 0E 0E 0E 0E 5N 7N 0E 0E 9N 0E 0E", 1, new[] { 5, 6, 9 }),
            ("81N 5N 0E 0E 7N 5N 7N 0E 9N 9N 0E 0E", 2, new[] { 1, 4, 5, 6, 8, 9 })
        })
        {
            var board = new Board(Build(4, cells, orders: [new MergeOrder(1, [new PieceCount(3, need)], [])]));
            var aim = Lift(board, 0);
            Check.True(aim.Plan == null && board.Logic.InfoNote == null, "刚拿起没有预览");
            board.Logic.AimTool(5, 0);
            Check.Equal($"#51000801({need})", board.Logic.InfoNote, "预计件数");
            Check.Sequence(swept, aim.Cells, "高亮卷入的格子");
            var area = aim.Plan.Wind.Area;
            Check.Equal((0, 0, 2, 2), (area.Left, area.Top, area.Right, area.Bottom), "3×3 的范围框");

            int projections = board.Session.Projections;
            for (int i = 0; i < 5; i++)
                board.Logic.AimTool(5, 0.1 * i);
            Check.Equal(projections, board.Session.Projections, "同一格上移动不重算");

            Check.True(board.Logic.DropTool(5, 1), "松手用掉");
            Check.Equal(MergeCommand.UseStyler(0, 5), board.Session.Submitted.Single().Command, "提交的指令");
            Check.Equal(need, board.Session.Committed.Single().Events.Count(item => item.Kind == MergeEventKind.ToolProduced), "结算件数与预览一致");
            Check.True(board.Logic.ToolAim == null && board.Logic.InfoNote == null && board.View.Tips.Count == 0, "预览收起，没有提示");
        }

        // 拿起后放回原格同样是使用，中心是原格。
        var home = new Board(Build(4, "81N 5N 7N 0E 9N 0E 0E 0E"));
        Lift(home, 0);
        Check.True(home.Logic.DropTool(0, 0), "放回原格也发动");
        Check.Equal(MergeCommand.UseStyler(0, 0), home.Session.Submitted.Single().Command, "以原格为中心");

        var empty = new Board(Build(4, "81N 0E 0E 5N"));
        var nothing = Lift(empty, 0);
        empty.Logic.AimTool(1, 0);
        Check.Equal("#51000802", empty.Logic.InfoNote, "无有效产出");
        Check.Sequence([], nothing.Cells, "没有效果时不高亮棋子");
        Check.True(nothing.Plan.Wind != null, "范围框照样显示");
        Unused(empty, 1, "#51000807", "没有效果");
    }

    /// <summary>
    /// 停不够就松手：在那一格触发双风。停够后合为一体，可以继续拖到别处再松手。中途移开重新计时；合为一体后经过磁铁仍是双风。
    /// </summary>
    private static void ToolDragStacksTwoStylersAfterTheHold()
    {
        const string cells = "81N 81N 0E 80N 0E 5N 7N 9N";
        var quick = new Board(Build(4, cells));
        var aim = Lift(quick, 0);
        quick.Logic.AimTool(1, 0);
        quick.Logic.HoldTool(Hold * 0.9, Hold);
        Check.True(!aim.Joined && aim.Plan.Effect == MergeToolEffect.TwinWind, "停不够不合为一体，松手也是双风");
        Check.True(quick.Logic.DropTool(1, Hold * 0.9), "在那一格松手");
        Check.Equal(MergeCommand.UseStyler(0, 1, 1), quick.Session.Submitted.Single().Command, "中心是另一台所在格");

        var held = new Board(Build(4, cells));
        aim = Lift(held, 0);
        held.Logic.AimTool(1, 0);
        held.Logic.AimTool(2, 0.1);
        Check.True(aim.Other == -1 && aim.Plan.Effect == MergeToolEffect.Wind, "移开后又是单风");
        held.Logic.AimTool(1, 0.2);
        held.Logic.HoldTool(Hold + 0.1, Hold);
        Check.True(!aim.Joined, "移开过，从回来时重新计时");
        held.Logic.HoldTool(Hold + 0.2, Hold);
        Check.True(aim.Joined, "停够后合为一体");
        held.Logic.AimTool(3, 1);
        Check.Equal(MergeToolEffect.TwinWind, aim.Plan.Effect, "合为一体后拖到磁铁上仍是双风");
        held.Logic.AimTool(-1, 1);
        Check.True(aim is { Joined: true, Plan: null }, "拖到盘外仍是一体");
        held.Logic.AimTool(6, 2);
        Check.Equal((1, MergeToolEffect.TwinWind), (aim.Other, aim.Plan.Effect), "继续拖到别处");
        Check.True(held.Logic.DropTool(6, 2), "在别处松手");
        Check.Equal(MergeCommand.UseStyler(0, 6, 1), held.Session.Submitted.Single().Command, "两台一起用在松手的格");
    }

    /// <summary>四件 5 吸成两件 6：拖过去和先后点选提交同一条指令，结果相同。取消选中后再点别的棋子只是选中。</summary>
    private static void ToolDragMagnetByDraggingOrTapping()
    {
        const string cells = "80N 5N 5N 9N 0E 5N 0E 5N";
        var dragged = new Board(Build(4, cells));
        var aim = Lift(dragged, 0);
        dragged.Logic.AimTool(1, 0);
        Check.Equal($"#51000803(name{Plain},4)", dragged.Logic.InfoNote, "目标名称和件数");
        Check.Sequence([1, 2, 5, 7], aim.Cells.Order(), "高亮四件同款");
        Check.True(dragged.Logic.DropTool(1, 0), "拖过去松手");

        var tapped = new Board(Build(4, cells));
        tapped.Logic.Tap(0);
        Check.Sequence(["#51000811"], tapped.View.Tips, "点磁铁提示怎么用");
        tapped.Logic.Tap(1);
        Check.Equal(dragged.Session.Submitted.Single(), tapped.Session.Submitted.Single(), "点选提交同一条指令");
        Check.Sequence(dragged.Session.State.Cells, tapped.Session.State.Cells, "结果相同");
        Check.Equal(2, tapped.Session.State.Cells.Count(piece => piece == 6), "四件吸成两件");
        Check.Equal(-1, tapped.View.Data.Selected, "用掉后没有选中");

        foreach (var (cancel, what) in new[] { (0, "再点一次磁铁"), (4, "点空格") })
        {
            var board = new Board(Build(4, cells));
            board.Logic.Tap(0);
            board.Logic.Tap(cancel);
            Check.Equal(-1, board.View.Data.Selected, $"{what}取消选中");
            board.Logic.Tap(1);
            Check.True(board.Session.Submitted.Count == 0 && board.View.Data.Selected == 1, $"{what}之后点棋子只是选中");
        }

        // 点到没有同款的棋子：不提交，磁铁也不再选中。
        var alone = new Board(Build(4, cells));
        alone.Logic.Tap(0);
        alone.Logic.Tap(3);
        Check.Sequence(["#51000811", "#51000808"], alone.View.Tips, "没有同款");
        alone.Logic.Tap(1);
        Check.True(alone.Session.Submitted.Count == 0 && alone.Session.State.Cells[0] == Magnet, "磁铁保留，之后不会误用");
    }

    /// <summary>双磁铁、磁铁叠造型机、造型机叠磁铁（拖动与点选）的提示、高亮与指令；没有同款时按效果给提示。</summary>
    private static void ToolDragPreviewsEveryMagnetCombination()
    {
        const string cells = "80N 80N 81N 0E 5N 5N 7N 7N 9N 9N 9N 9N";
        var twin = new Board(Build(4, cells));
        var aim = Lift(twin, 0);
        twin.Logic.AimTool(1, 0);
        Check.Equal("#51000805", twin.Logic.InfoNote, "双磁铁");
        Check.Sequence([1, 4, 5, 6, 7], aim.Cells.Order(), "高亮第一轮的各对和落点");
        Check.True(twin.Logic.DropTool(1, 0), "双磁铁用掉");
        Check.Equal(MergeCommand.UseMagnet(0, 1), twin.Session.Submitted.Single().Command, "双磁铁的指令");

        foreach (var (source, target) in new[] { (0, 2), (2, 0) })
        {
            var storm = new Board(Build(4, cells));
            aim = Lift(storm, source);
            storm.Logic.AimTool(target, 0);
            int products = aim.Plan.Wind.Products.Count;
            Check.True(products > 0, "有产物");
            Check.Equal($"#51000806({products})", storm.Logic.InfoNote, "龙卷的预计件数");
            Check.Sequence([target, 4, 5, 6, 7], aim.Cells.Order(), "高亮落点和第一轮的各对");
            Check.True(storm.Logic.DropTool(target, 0), "龙卷用掉");
            Check.Equal(MergeCommand.UseMagnet(source, target), storm.Session.Submitted.Single().Command, "龙卷的指令");
            Check.Equal(products, storm.Session.Committed.Single().Events.Count(item => item.Kind == MergeEventKind.ToolProduced), "龙卷件数与预览一致");
        }

        var tapped = new Board(Build(4, cells));
        tapped.Logic.Tap(2);
        Check.Sequence(["#51000810"], tapped.View.Tips, "点造型机提示怎么用");
        tapped.Logic.Tap(4);
        Check.True(tapped.Session.Submitted.Count == 0 && tapped.View.Data.Selected == 4, "造型机不能点普通棋子使用");
        tapped.Logic.Tap(2);
        tapped.Logic.Tap(0);
        Check.Equal(MergeCommand.UseMagnet(2, 0), tapped.Session.Submitted.Single().Command, "先点造型机再点磁铁");

        foreach (var (tool, note, tip) in new[] { (Magnet, "#51000804", "#51000808"), (Styler, "#51000802", "#51000808") })
        {
            var nothing = new Board(Build(4, $"80N {tool}N 0E 0E"));
            Lift(nothing, 0);
            nothing.Logic.AimTool(1, 0);
            Check.Equal(note, nothing.Logic.InfoNote, "没有效果的提示");
            Unused(nothing, 1, tip, "没有效果");
        }
    }

    /// <summary>造型机拖到空格是使用；磁铁拖到空格什么也没变。拖到背包收纳，拖到盘外不提示也不变；别的棋子拖到道具上是交换。</summary>
    private static void ToolDragNeverMovesATool()
    {
        var used = new Board(Build(4, "81N 0E 5N 7N 0E 0E 9N 0E"));
        Lift(used, 0);
        Check.True(used.Logic.DropTool(1, 0), "拖到空格用掉");
        Check.True(!used.Session.State.Cells.Contains(Styler), "造型机没有移到空格");

        var board = new Board(Build(4, "80N 0E 5N 5N"));
        Lift(board, 0);
        Unused(board, 1, "#51000808", "磁铁拖到空格");
        Lift(board, 0);
        Unused(board, -1, null, "盘外松手");
        Lift(board, 0);
        Unused(board, 0, null, "磁铁放回原格");

        Lift(board, 0);
        board.Logic.AimTool(-1, 0);
        Check.True(board.Logic.StoreToBag(0), "拖到背包收纳");
        board.Logic.ReleaseTool();
        Check.Sequence([Magnet], board.Session.State.Backpack, "背包里是磁铁");

        var swapped = new Board(Build(4, "80N 5N 0E 0E"));
        Check.True(!swapped.Logic.LiftTool(1) && swapped.Logic.Drag(1, 0), "别的棋子不走道具，拖到磁铁上被接受");
        Check.Sequence([Plain, Magnet, 0, 0], swapped.Session.State.Cells, "交换位置");
    }

    /// <summary>
    /// 界面还没接入蝴蝶发夹时（spec #607 的操作另做）：磁铁拖到它上面没有效果，造型机照常以那一格为中心，都不动它；它自己不能拖动使用。
    /// 直接提交的蝴蝶指令照常播完：两件 2 升成订单缺的 3，用掉后没有选中，棋盘与逻辑状态一致。
    /// </summary>
    private static void ToolDragLeavesTheButterflyAlone()
    {
        const string cells = "82N 80N 5N 7N 81N 9N 0E 0E";
        var magnet = new Board(Build(4, cells));
        Lift(magnet, 1);
        magnet.Logic.AimTool(0, 0);
        Check.Equal("#51000804", magnet.Logic.InfoNote, "磁铁在发夹上没有效果");
        Unused(magnet, 0, "#51000808", "磁铁拖到发夹上");

        var styler = new Board(Build(4, cells));
        Lift(styler, 4);
        Check.True(styler.Logic.DropTool(0, 0), "造型机用在发夹所在的格");
        Check.Equal(Butterfly, styler.Session.State.Cells[0], "发夹没有被卷走");

        var alone = new Board(Build(4, cells));
        Check.True(!alone.Logic.LiftTool(0) && !alone.Logic.Drag(0, 6) && !alone.Logic.Drag(0, 1), "发夹拖到空格和磁铁上都被拒");
        Check.Equal(0, alone.Session.State.Cells.Count(piece => piece == 3), "没有补件");

        var used = new Board(Build(4, "82N 82N 2N 2N 0E 0E 0E 0E", orders: [new MergeOrder(1, [new PieceCount(3, 2)], [])]));
        used.Logic.Tap(2);
        Check.True(used.Session.TrySubmit(MergeCommand.UseButterfly(0, 1), out _), "双蝶生效");
        Check.Equal(-1, used.View.Data.Selected, "用掉后没有选中");
        used.View.CompleteAll();
        used.AssertShows(used.Session.State, "播完");
        Check.Sequence([0, 0, 3, 3, 0, 0, 0, 0], used.Session.State.Cells, "补了两件");
    }

    /// <summary>
    /// 直接提交的蝴蝶组合，事件逐条落地：没有漏处理的，播完棋盘、临时奖励仓与逻辑状态一致，指令之前的内容到落地才变。
    /// 蝶加造型机：满盘一件 3（预算 6）换四件 5，三件落格、一件入仓，入仓的到最后一条才计入。
    /// 蝶加磁铁：四件 83 合两级再升成 86，合成目标依次显示 84、84、85、86。
    /// </summary>
    private static void ToolButterflyCombosPlayThroughTheStage()
    {
        MergeEventKind[] tools = [MergeEventKind.ToolUsed, MergeEventKind.SecondToolUsed];
        const MergeEventKind merged = MergeEventKind.ToolMerged, filled = MergeEventKind.ButterflyFilled;
        foreach (var (cells, need, kinds, watched, shown, expected, depot) in new[]
        {
            ("82N 81N 80N 80N 3N 80N 80N 80N 80N", new PieceCount(Plain, 4),
                new[] { MergeEventKind.PieceSwept, filled, filled, filled, filled }, 4, new[] { 3, 3, 0, 5, 5, 5, 5 },
                new[] { 5, 5, 80, 80, 5, 80, 80, 80, 80 }, 1),
            ("82N 80N 83N 83N 83N 83N", new PieceCount(DeepTop, 1),
                new[] { merged, merged, merged, filled }, 4, new[] { 83, 83, 84, 84, 85, 86 },
                new[] { 0, 0, 0, 0, 86, 0 }, 0)
        })
        {
            var board = new Board(Build(3, cells, orders: [new MergeOrder(1, [need], [])]));
            var stage = new StageCases.TimelineStage { LocksBoard = true, DelaysDeliverable = true };
            board.View.Stage = stage;
            Check.True(board.Session.TrySubmit(MergeCommand.UseButterfly(0, 1), out _), "组合生效");
            var events = stage.Run.Events;
            Check.Sequence([.. tools, .. kinds], events.Select(item => item.Kind), "事件次序");
            Check.Equal(Butterfly, board.View.Data.Cells[0].Piece, "落地前仍是原来的棋盘");

            var seen = new List<int>();
            for (int i = 0; i < events.Count; i++)
            {
                var item = events[i];
                Check.Equal(0, board.View.Data.DepotCount, "入仓的一件还没落地");
                stage.Run.Land(i, item.Kind switch
                {
                    merged => [MergeStageCell.Empty(item.Source), new MergeStageCell(item.Target, item.Piece)],
                    filled => [],
                    _ => [MergeStageCell.Empty(item.Source)]
                });
                seen.Add(board.View.Data.Cells[watched].Piece);
            }
            Check.Sequence(shown, seen, $"格 {watched} 逐条落地后显示的棋子");
            board.View.Stage = null;
            stage.Run.Complete();
            Check.Sequence(expected, board.Session.State.Cells, "结算后的棋盘");
            Check.Equal(depot, board.View.Data.DepotCount, "临时奖励仓件数");
            board.AssertShows(board.Session.State, "播完");
            Check.True(board.Logic.Idle, "播完没有剩下的表现");
        }
    }

    /// <summary>别的表现还在播时，拖动和点选都不提交，道具留在原格并提示；播完就能用。</summary>
    private static void ToolDragWaitsForOtherPresentations()
    {
        foreach (var (tool, target) in new[] { (Styler, 1), (Magnet, 1) })
        {
            var board = new Board(Build(4, $"{tool}N 5N 5N 7N 0E 0E 0E 0E"));
            Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(7, Other, 0), out _) && !board.Logic.Idle, "有棋子还没落地");
            int submitted = board.Session.Submitted.Count;
            Lift(board, 0);
            Check.True(!board.Logic.DropTool(target, 0), "松手没有用掉");
            if (tool == Magnet)
            {
                board.Logic.Tap(0);
                board.Logic.Tap(target);
                Check.Sequence(["#51000809", "#51000811", "#51000809"], board.View.Tips, "点选同样要等");
            }
            else
                Check.Sequence(["#51000809"], board.View.Tips, "提示稍后再用");
            Check.True(board.Session.Submitted.Count == submitted && board.Session.State.Cells[0] == tool, "没有提交，道具留在原格");

            board.View.CompleteAll();
            Lift(board, 0);
            Check.True(board.Logic.DropTool(target, 0), "播完后可以用");
        }
    }

    /// <summary>道具的整段表现锁住整盘：合成吸引、自动补位都不发生，进度卡不变，道具和棋子都拿不起来；结束后恢复。</summary>
    private static void ToolDragLocksTheBoardWhileItPlays()
    {
        var board = new Board(Build(4, "80N 5N 5N 7N 7N 0E 0E 0E 0E 80N 30N 0E 0E 0E 0E 0E")) { AttractInterval = 1 };
        var stage = new StageCases.TimelineStage { LocksBoard = true, DelaysDeliverable = true };
        board.View.Stage = stage;
        Lift(board, 0);
        Check.True(board.Logic.DropTool(1, 0), "用掉磁铁");
        int submitted = board.Session.Submitted.Count;
        board.Tick(times: 5, deltaSeconds: 1);
        Check.True(!board.Logic.CanDrag(9) && !board.Logic.CanDrag(3) && !board.Logic.Tap(3) && !board.Logic.CanOpenPanels, "整盘锁定");
        Check.True(board.Session.Submitted.Count == submitted && board.View.Attracts.Count == 0, "没有自动补位和合成吸引");
        board.AssertProgress(MergeProgressCard.InProgress, 0, 1, "锁定期间");

        board.View.Stage = null;
        stage.Run.Complete();
        board.AssertShows(board.Session.State, "整段结束");
        board.Tick(deltaSeconds: 1);
        board.Tick(deltaSeconds: 1);
        Check.True(board.Logic.CanDrag(9) && board.AutoEmits.Any(), "结束后恢复");
    }

    /// <summary>行距为负（局部 y 向上）的 3 列 7 格：每格连同格缝的一半归这一格，四边之外和缺角没有落点。</summary>
    private static void ToolDragAimsAtTheCellUnderThePointer()
    {
        var grid = new MergeSnapGrid(3, 7, 5, -5, 12, -12, 10, 10);
        foreach (var (x, y, cell) in new[]
        {
            (5f, -5f, 0), (10.9f, -5f, 0), (11.1f, -5f, 1), (34.9f, -10.9f, 2), (34.9f, -11.1f, 5), (5f, -29f, 6),
            (-1.1f, -5f, -1), (35.1f, -5f, -1), (5f, 1.1f, -1), (5f, -35.1f, -1), (17f, -29f, -1)
        })
            Check.Equal(cell, MergeBoardSnap.CellAt(grid, x, y), $"({x}, {y})");
    }

    private static MergeToolAim Lift(Board board, int cell)
    {
        Check.True(board.Logic.CanDrag(cell) && board.Logic.LiftTool(cell), $"拿起格 {cell} 的道具");
        return board.Logic.ToolAim;
    }

    /// <summary>在 <paramref name="target"/> 松手没有用掉：没有提交，棋盘不变，只多出 <paramref name="tip"/>（为空则没有提示）。</summary>
    private static void Unused(Board board, int target, string? tip, string what)
    {
        int submitted = board.Session.Submitted.Count, tips = board.View.Tips.Count;
        var cells = board.Session.State.Cells.ToArray();
        Check.True(!board.Logic.DropTool(target, 0), $"{what}：没有用掉");
        Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：没有提交");
        Check.Sequence(cells, board.Session.State.Cells, $"{what}：棋盘不变");
        Check.Sequence(tip == null ? [] : [tip], board.View.Tips.Skip(tips), $"{what}：提示");
        Check.True(board.Logic.ToolAim == null, $"{what}：预览收起");
    }
}
