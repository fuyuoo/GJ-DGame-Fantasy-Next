using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 道具棋子的操作（#584、#611，策划版 <c>input.js</c>）：拖动即使用、造型机叠放计时、磁铁与蝴蝶发夹点选、预览与提示、没用成时留在原格。
/// 默认订单要一件 3（价值 4），产出预算是吸入总价值的 1.5 倍向上取整；时长是受控输入。
/// </summary>
internal static class ToolDragCases
{
    private const float Hold = 0.25f;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ToolDragUsesTheStylerWhereItLands), ToolDragUsesTheStylerWhereItLands),
        (nameof(ToolDragUsesTheStylerOnItsOwnCell), ToolDragUsesTheStylerOnItsOwnCell),
        (nameof(ToolDragUsesTheStylerOnAnEmptyCell), ToolDragUsesTheStylerOnAnEmptyCell),
        (nameof(ToolDragKeepsTheStylerWithoutProducts), ToolDragKeepsTheStylerWithoutProducts),
        (nameof(ToolDragStacksTwoStylersAfterTheHold), ToolDragStacksTwoStylersAfterTheHold),
        (nameof(ToolDragMagnetByDraggingOrTapping), ToolDragMagnetByDraggingOrTapping),
        (nameof(ToolDragTapsTheButterflyToUseIt), ToolDragTapsTheButterflyToUseIt),
        (nameof(ToolDragButterflyOntoAnOrder), ToolDragButterflyOntoAnOrder),
        (nameof(ToolDragButterflyOntoAPiece), ToolDragButterflyOntoAPiece),
        (nameof(ToolDragStacksTheButterflyBothWays), ToolDragStacksTheButterflyBothWays),
        (nameof(ToolButterflyCombosPlayThroughTheStage), ToolButterflyCombosPlayThroughTheStage),
        (nameof(ToolDragCancelsTheSelectedMagnet), ToolDragCancelsTheSelectedMagnet),
        (nameof(ToolDragDeselectsTheMagnetWithoutAMatch), ToolDragDeselectsTheMagnetWithoutAMatch),
        (nameof(ToolDragUsesTwoMagnets), ToolDragUsesTwoMagnets),
        (nameof(ToolDragUsesTheMagnetAndTheStylerEitherWay), ToolDragUsesTheMagnetAndTheStylerEitherWay),
        (nameof(ToolDragTapsTheStylerThenTheMagnet), ToolDragTapsTheStylerThenTheMagnet),
        (nameof(ToolDragSaysWhyMagnetsDoNothing), ToolDragSaysWhyMagnetsDoNothing),
        (nameof(ToolDragReturnsTheUnusedMagnet), ToolDragReturnsTheUnusedMagnet),
        (nameof(ToolDragStoresAToolInTheBag), ToolDragStoresAToolInTheBag),
        (nameof(ToolDragSwapsOtherPiecesWithATool), ToolDragSwapsOtherPiecesWithATool),
        (nameof(ToolDragWaitsForOtherPresentations), ToolDragWaitsForOtherPresentations),
        (nameof(ToolDragKeepsTheMagnetSelectedWhileWaiting), ToolDragKeepsTheMagnetSelectedWhileWaiting),
        (nameof(ToolDragEndsWhenInterrupted), ToolDragEndsWhenInterrupted),
        (nameof(ToolDragLocksTheBoardWhileItPlays), ToolDragLocksTheBoardWhileItPlays),
        (nameof(ToolDragAimsAtTheCellUnderThePointer), ToolDragAimsAtTheCellUnderThePointer)
    ];

    /// <summary>
    /// 三件一级（预算 5）给出一件 3；六件一级（预算 9）给出订单缺的两件 3：预览件数就是结算的产物件数，高亮是卷入的格子。
    /// 同一格上移动不重算。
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
            Check.True(aim.Plan == null && board.Logic.InfoNote(null) == null, "刚拿起没有预览");
            board.Logic.AimTool(5, 0);
            Check.Equal($"#51000801({need})", board.Logic.InfoNote(null), "预计件数");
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
            Check.True(board.Logic.ToolAim == null && board.Logic.InfoNote(null) == null && board.View.Tips.Count == 0, "预览收起，没有提示");
        }
    }

    /// <summary>拿起后放回原格同样是使用，中心是原格。</summary>
    private static void ToolDragUsesTheStylerOnItsOwnCell()
    {
        var home = new Board(Build(4, "81N 5N 7N 0E 9N 0E 0E 0E"));
        Lift(home, 0);
        Check.True(home.Logic.DropTool(0, 0), "放回原格也发动");
        Check.Equal(MergeCommand.UseStyler(0, 0), home.Session.Submitted.Single().Command, "以原格为中心");
    }

    /// <summary>造型机拖到空格是使用，不是移动。</summary>
    private static void ToolDragUsesTheStylerOnAnEmptyCell()
    {
        var used = new Board(Build(4, "81N 0E 5N 7N 0E 0E 9N 0E"));
        Lift(used, 0);
        Check.True(used.Logic.DropTool(1, 0), "拖到空格用掉");
        Check.True(!used.Session.State.Cells.Contains(Styler), "造型机没有移到空格");
    }

    /// <summary>范围里没有棋子时不提交、不变，只提示；范围框照样显示。</summary>
    private static void ToolDragKeepsTheStylerWithoutProducts()
    {
        var empty = new Board(Build(4, "81N 0E 0E 5N"));
        var nothing = Lift(empty, 0);
        empty.Logic.AimTool(1, 0);
        Check.Equal("#51000802", empty.Logic.InfoNote(null), "无有效产出");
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

    /// <summary>一枚磁铁和四件 5、一件没有同款的 9。</summary>
    private const string MagnetCells = "80N 5N 5N 9N 0E 5N 0E 5N";

    /// <summary>四件 5 吸成两件 6：拖过去和先后点选提交同一条指令，结果相同。</summary>
    private static void ToolDragMagnetByDraggingOrTapping()
    {
        var dragged = new Board(Build(4, MagnetCells));
        var aim = Lift(dragged, 0);
        dragged.Logic.AimTool(1, 0);
        Check.Equal($"#51000803(name{Plain},4)", dragged.Logic.InfoNote(null), "目标名称和件数");
        Check.Sequence([1, 2, 5, 7], aim.Cells.Order(), "高亮四件同款");
        Check.True(dragged.Logic.DropTool(1, 0), "拖过去松手");

        var tapped = new Board(Build(4, MagnetCells));
        tapped.Logic.Tap(0);
        Check.Sequence(["#51000811"], tapped.View.Tips, "点磁铁提示怎么用");
        tapped.Logic.Tap(1);
        Check.Equal(dragged.Session.Submitted.Single(), tapped.Session.Submitted.Single(), "点选提交同一条指令");
        Check.Sequence(dragged.Session.State.Cells, tapped.Session.State.Cells, "结果相同");
        Check.Equal(2, tapped.Session.State.Cells.Count(piece => piece == 6), "四件吸成两件");
        Check.Equal(-1, tapped.View.Data.Selected, "用掉后没有选中");
    }

    /// <summary>再点一次磁铁或点空格取消选中，之后点别的棋子只是选中。</summary>
    private static void ToolDragCancelsTheSelectedMagnet()
    {
        foreach (var (cancel, what) in new[] { (0, "再点一次磁铁"), (4, "点空格") })
        {
            var board = new Board(Build(4, MagnetCells));
            board.Logic.Tap(0);
            board.Logic.Tap(cancel);
            Check.Equal(-1, board.View.Data.Selected, $"{what}取消选中");
            board.Logic.Tap(1);
            Check.True(board.Session.Submitted.Count == 0 && board.View.Data.Selected == 1, $"{what}之后点棋子只是选中");
        }
    }

    /// <summary>选中磁铁后点到没有同款的棋子：不提交，磁铁也不再选中。</summary>
    private static void ToolDragDeselectsTheMagnetWithoutAMatch()
    {
        var alone = new Board(Build(4, MagnetCells));
        alone.Logic.Tap(0);
        alone.Logic.Tap(3);
        Check.Sequence(["#51000811", "#51000808"], alone.View.Tips, "没有同款");
        alone.Logic.Tap(1);
        Check.True(alone.Session.Submitted.Count == 0 && alone.Session.State.Cells[0] == Magnet, "磁铁保留，之后不会误用");
    }

    /// <summary>两枚磁铁、一台造型机，两种有同款的棋子和四件单级的 9。</summary>
    private const string StackCells = "80N 80N 81N 0E 5N 5N 7N 7N 9N 9N 9N 9N";

    /// <summary>磁铁拖到另一枚磁铁上：双磁铁的提示、高亮与指令。</summary>
    private static void ToolDragUsesTwoMagnets()
    {
        var twin = new Board(Build(4, StackCells));
        var aim = Lift(twin, 0);
        twin.Logic.AimTool(1, 0);
        Check.Equal("#51000805", twin.Logic.InfoNote(null), "双磁铁");
        Check.Sequence([1, 4, 5, 6, 7], aim.Cells.Order(), "高亮第一轮的各对和落点");
        Check.True(twin.Logic.DropTool(1, 0), "双磁铁用掉");
        Check.Equal(MergeCommand.UseMagnet(0, 1), twin.Session.Submitted.Single().Command, "双磁铁的指令");
    }

    /// <summary>磁铁拖到造型机上、造型机拖到磁铁上都是磁力龙卷：提示件数就是结算的产物件数。</summary>
    private static void ToolDragUsesTheMagnetAndTheStylerEitherWay()
    {
        foreach (var (source, target) in new[] { (0, 2), (2, 0) })
        {
            var storm = new Board(Build(4, StackCells));
            var aim = Lift(storm, source);
            storm.Logic.AimTool(target, 0);
            int products = aim.Plan.Wind.Products.Count;
            Check.True(products > 0, "有产物");
            Check.Equal($"#51000806({products})", storm.Logic.InfoNote(null), "龙卷的预计件数");
            Check.Sequence([target, 4, 5, 6, 7], aim.Cells.Order(), "高亮落点和第一轮的各对");
            Check.True(storm.Logic.DropTool(target, 0), "龙卷用掉");
            Check.Equal(MergeCommand.UseMagnet(source, target), storm.Session.Submitted.Single().Command, "龙卷的指令");
            Check.Equal(products, storm.Session.Committed.Single().Events.Count(item => item.Kind == MergeEventKind.ToolProduced), "龙卷件数与预览一致");
        }
    }

    /// <summary>先点造型机再点磁铁等于拖过去；造型机不能点普通棋子使用。</summary>
    private static void ToolDragTapsTheStylerThenTheMagnet()
    {
        var tapped = new Board(Build(4, StackCells));
        tapped.Logic.Tap(2);
        Check.Sequence(["#51000810"], tapped.View.Tips, "点造型机提示怎么用");
        tapped.Logic.Tap(4);
        Check.True(tapped.Session.Submitted.Count == 0 && tapped.View.Data.Selected == 4, "造型机不能点普通棋子使用");
        tapped.Logic.Tap(2);
        tapped.Logic.Tap(0);
        Check.Equal(MergeCommand.UseMagnet(2, 0), tapped.Session.Submitted.Single().Command, "先点造型机再点磁铁");
    }

    /// <summary>两枚磁铁没有同款、龙卷没有产物：瞄准时各有提示，松手不提交。</summary>
    private static void ToolDragSaysWhyMagnetsDoNothing()
    {
        foreach (var (tool, note, tip) in new[] { (Magnet, "#51000804", "#51000808"), (Styler, "#51000802", "#51000808") })
        {
            var nothing = new Board(Build(4, $"80N {tool}N 0E 0E"));
            Lift(nothing, 0);
            nothing.Logic.AimTool(1, 0);
            Check.Equal(note, nothing.Logic.InfoNote(null), "没有效果的提示");
            Unused(nothing, 1, tip, "没有效果");
        }
    }

    /// <summary>磁铁拖到空格只提示，盘外松手、放回原格不提示，都留在原格。</summary>
    private static void ToolDragReturnsTheUnusedMagnet()
    {
        var board = new Board(Build(4, "80N 0E 5N 5N"));
        Lift(board, 0);
        Unused(board, 1, "#51000808", "磁铁拖到空格");
        Lift(board, 0);
        Unused(board, -1, null, "盘外松手");
        Lift(board, 0);
        Unused(board, 0, null, "磁铁放回原格");
    }

    private static void ToolDragStoresAToolInTheBag()
    {
        var board = new Board(Build(4, "80N 0E 5N 5N"));
        Lift(board, 0);
        board.Logic.AimTool(-1, 0);
        Check.True(board.Logic.StoreToBag(0), "拖到背包收纳");
        board.Logic.ReleaseTool();
        Check.Sequence([Magnet], board.Session.State.Backpack, "背包里是磁铁");
    }

    private static void ToolDragSwapsOtherPiecesWithATool()
    {
        var swapped = new Board(Build(4, "80N 5N 0E 0E"));
        swapped.Logic.LiftTool(1);
        Check.True(swapped.Logic.ToolAim == null && swapped.Logic.Drag(1, 0), "别的棋子不走道具，拖到磁铁上被接受");
        Check.Sequence([Plain, Magnet, 0, 0], swapped.Session.State.Cells, "交换位置");
    }

    /// <summary>
    /// 点一下发夹提交一次；先选中另一件道具再点它是组合。没用成时弹出原因：源格是发夹时选中它，是磁铁、造型机时取消选中。
    /// </summary>
    private static void ToolDragTapsTheButterflyToUseIt()
    {
        var alone = new Board(Build(4, "82N 5N 2N 0E"));
        alone.Logic.Tap(1);
        Check.True(!alone.Logic.Tap(0), "使用没有点击反馈");
        Check.Equal((MergeCommand.UseButterfly(0, 0), MergeRejection.None), alone.Session.Submitted.Single(),
            "点一下只提交一次，先选中的普通棋子不影响");
        Check.Sequence([0, 5, 3, 0], alone.Session.State.Cells, "自动选材料");
        Check.True(alone.View.Tips.Count == 0 && alone.View.Data.Selected == -1, "没有提示，也没有选中");

        // 单只补不了缺两件的订单，发夹留在选中，再点另一只就是组合。
        foreach (var (cells, need, first, effect) in Combos)
        {
            var board = Combo(cells, need);
            board.Logic.Tap(1);
            Check.Sequence([first], board.View.Tips, $"{effect}：先点的一件");
            Check.Equal(1, board.View.Data.Selected, $"{effect}：先点的一件选中");
            board.Logic.Tap(0);
            Check.Equal((MergeCommand.UseButterfly(1, 0), MergeRejection.None), board.Session.Submitted.Single(), $"{effect}：组合只提交一次");
            Check.Equal(effect, board.Session.Committed.Single().Events[0].ToolEffect, "效果");
            Check.Equal(-1, board.View.Data.Selected, $"{effect}：用掉后没有选中");
        }

        // 先选中的一件为 -1 是直接点发夹。
        foreach (var (cells, first, tip, selected) in new[]
        {
            ("82N 3N 5N 0E", -1, "#51000865", 0), ("82N 5N 7N 0E", -1, "#51000868", 0),
            ("82N 80N 2N 0E", 1, "#51000866", -1), ("82N 81N 2N 0E", 1, "#51000867", -1), ("82N 82N 5N 0E", 1, "#51000868", 1)
        })
        {
            var board = new Board(Build(4, cells));
            if (first >= 0)
                board.Logic.Tap(first);
            int tips = board.View.Tips.Count;
            board.Logic.Tap(0);
            Check.Sequence([tip], board.View.Tips.Skip(tips), $"{cells}：原因");
            Check.True(board.Session.Submitted.Count == 0 && board.Session.State.Cells[0] == Butterfly, $"{cells}：没有提交，发夹还在");
            Check.Equal(selected, board.View.Data.Selected, $"{cells}：选中");
            if (selected == 0)
                Check.Equal(($"name{Butterfly}", $"desc{Butterfly}"), (board.View.Data.Title, board.View.Data.Description), "说明栏照常显示");
            board.Logic.Tap(2);
            Check.True(board.Session.Submitted.Count == 0 && board.View.Data.Selected == 2, $"{cells}：之后点棋子只是选中");
        }

        // 策划版 onTap 只在点到发夹时组合。
        var magnet = new Board(Build(4, "82N 80N 5N 0E"));
        magnet.Logic.Tap(0);
        magnet.Logic.Tap(1);
        Check.True(magnet.Session.Submitted.Count == 0 && magnet.View.Data.Selected == 1, "先发夹后磁铁只是选中磁铁");

        var waiting = new Board(Build(4, "82N 2N 0E 0E"));
        Check.True(waiting.Session.TrySubmit(MergeCommand.GmPutPiece(3, Other, 0), out _) && !waiting.Logic.Idle, "有棋子还没落地");
        waiting.Logic.Tap(0);
        Check.Sequence(["#51000809"], waiting.View.Tips, "别的表现在播时要等");
        Check.Equal((1, -1), (waiting.Session.Submitted.Count, waiting.View.Data.Selected), "没有提交，选中不变");
        waiting.Logic.Tap(1);
        waiting.Logic.Tap(0);
        Check.Equal((1, 1), (waiting.Session.Submitted.Count, waiting.View.Data.Selected), "先选中的一件仍选中");
        waiting.View.CompleteAll();
        waiting.Logic.Tap(0);
        Check.Equal(MergeCommand.UseButterfly(0, 0), waiting.Session.Submitted[^1].Command, "播完就能用");
    }

    /// <summary>
    /// 拖到订单卡上指定那张订单；补不了的退回并提示。能不能用只看预览查询：两张卡都亮着绿勾，后一张按保留仍缺件，照样能补。
    /// 候场订单、卡片之外不是落点；磁铁和造型机不认订单卡。
    /// </summary>
    private static void ToolDragButterflyOntoAnOrder()
    {
        var chosen = Orders("82N 2N 5N 0E", 5, 3, 6);
        Lift(chosen, 0);
        Matches(chosen, -1, "#51000860(name6)", [2], MergeCommand.UseButterfly(0, 0, 2), order: 2);
        Check.Sequence([0, 2, 6, 0], chosen.Session.State.Cells, "补的是指定的订单，不是等级更高的那张");

        var moved = Orders("82N 2N 5N 0E", 5, 3, 6);
        var aim = Lift(moved, 0);
        moved.Logic.AimTool(-1, 0, 1);
        int projections = moved.Session.Projections;
        moved.Logic.AimTool(-1, 0, 1);
        Check.Equal(projections, moved.Session.Projections, "同一张卡上移动不重算");
        moved.Logic.AimTool(-1, 0, 2);
        Check.Sequence([2], aim.Cells, "换到另一张卡");
        moved.Logic.AimTool(-1, 0);
        Check.True(aim.Plan == null && aim.Cells.Count == 0 && moved.Logic.InfoNote(null) == null, "离开订单卡收起预览");

        var lit = Orders("82N 3N 2N 0E", 5, 3, 3);
        Check.Sequence([true, true], lit.View.Data.Orders.Select(order => order.Deliverable), "两张卡都亮着绿勾");
        Lift(lit, 0);
        Refused(lit, -1, "#51000868", 0, order: 1);
        Lift(lit, 0);
        Matches(lit, -1, "#51000860(name3)", [2], MergeCommand.UseButterfly(0, 0, 2), order: 2);

        var poor = Orders("82N 2N 7N 0E", 5, 3, 6);
        Lift(poor, 0);
        Refused(poor, -1, "#51000868", 0, order: 2);
        var ready = Orders("82N 3N 6N 0E", 5, 3, 6);
        Lift(ready, 0);
        Refused(ready, -1, "#51000865", 0, order: 1);

        var waiting = Orders("82N 2N 5N 0E", 1, 3, 6);
        Lift(waiting, 0);
        Refused(waiting, -1, null, -1, order: 2);
        Lift(waiting, 0);
        Refused(waiting, -1, null, -1);
        foreach (int tool in new[] { Magnet, Styler })
        {
            var other = Orders($"{tool}N 2N 5N 5N", 5, 3, 6);
            Lift(other, 0);
            Refused(other, -1, null, -1, order: 1);
        }
    }

    /// <summary>拖到棋子上只用那一件，即使自动选会选别的；空格、不合适、已保留、盖着的都退回并提示。放回原格什么也不发生，拖到背包收纳。</summary>
    private static void ToolDragButterflyOntoAPiece()
    {
        const string cells = "82N 1N 2N 2N";
        var auto = new Board(Build(4, cells));
        auto.Logic.Tap(0);
        Check.Sequence([0, 3, 2, 2], auto.Session.State.Cells, "自动选等级最低的");
        var chosen = new Board(Build(4, cells));
        Lift(chosen, 0);
        Matches(chosen, 3, "#51000860(name3)", [3], MergeCommand.UseButterfly(0, 3));
        Check.Sequence([0, 1, 2, 3], chosen.Session.State.Cells, "用掉指定的那件");

        // 1 空格，2 不合适，3 留给前一张订单，4 半遮罩，5 发射器；格 6 是能用的材料。
        var refused = Orders($"82N 0E 5N 3N 2H {Emitter}N 2N 0E", 5, 3, 3);
        for (int target = 1; target <= 5; target++)
        {
            Lift(refused, 0);
            Refused(refused, target, "#51000868", 0);
        }

        var home = new Board(Build(4, cells));
        Lift(home, 0);
        Refused(home, 0, null, -1);
        Lift(home, 0);
        home.Logic.AimTool(-1, 0);
        Check.True(home.Logic.StoreToBag(0), "拖到背包收纳");
        home.Logic.ReleaseTool();
        Check.Sequence([Butterfly], home.Session.State.Backpack, "背包里是发夹");
    }

    /// <summary>
    /// 三种组合谁拖到谁上都行，停多久都不合为一体；提示、高亮、范围与结算一致。没有效果时退回，拿的是发夹就选中它。
    /// 合为一体的双风拖到发夹上仍是双风，发夹不动。
    /// </summary>
    private static void ToolDragStacksTheButterflyBothWays()
    {
        foreach (var (cells, need, _, effect) in Combos)
        {
            foreach (var (source, target) in new[] { (0, 1), (1, 0) })
            {
                var board = Combo(cells, need);
                var aim = Lift(board, source);
                board.Logic.AimTool(target, 0);
                board.Logic.HoldTool(Hold * 10, Hold);
                Check.True(!aim.Joined && aim.Other == -1, $"{effect}：不停留");
                Check.Equal(effect, aim.Plan.Effect, "效果");
                var (note, lit) = effect switch
                {
                    MergeToolEffect.TwinButterfly => ("#51000861(2)", new[] { 2, 3 }),
                    MergeToolEffect.ButterflyWind => ("#51000862(4)", new[] { 4 }),
                    _ => ($"#51000863(name{DeepTop})", new[] { 2, 3, 4, 5 })
                };
                Check.Equal(effect == MergeToolEffect.ButterflyWind, aim.Plan.Wind != null, $"{effect}：只有蝶加造型机有范围");
                if (aim.Plan.Wind is { Area: var area })
                    Check.Equal((0, 0, 2, 2), (area.Left, area.Top, area.Right, area.Bottom), "3×3 的范围框");
                Matches(board, target, note, lit, MergeCommand.UseButterfly(source, target));
            }
        }

        foreach (var (tool, tip) in new[] { (Magnet, "#51000866"), (Styler, "#51000867"), (Butterfly, "#51000868") })
        {
            foreach (var (source, target) in new[] { (0, 1), (1, 0) })
            {
                var board = new Board(Build(4, $"82N {tool}N 5N 0E"));
                Lift(board, source);
                Refused(board, target, tip, source == 0 || tool == Butterfly ? source : -1);
            }
        }

        var twin = new Board(Build(4, "81N 81N 82N 5N 0E 5N 7N 9N"));
        var joined = Lift(twin, 0);
        twin.Logic.AimTool(1, 0);
        twin.Logic.HoldTool(Hold, Hold);
        twin.Logic.AimTool(2, 1);
        Check.True(joined.Joined && joined.Plan.Effect == MergeToolEffect.TwinWind, "合为一体后拖到发夹上仍是双风");
        Check.True(twin.Logic.DropTool(2, 1), "在发夹上松手");
        Check.Equal(MergeCommand.UseStyler(0, 2, 1), twin.Session.Submitted.Single().Command, "提交的是双风");
        Check.Equal(Butterfly, twin.Session.State.Cells[2], "发夹没有被卷走");
    }

    /// <summary>三种组合的 3 列局面：格 0 是发夹，格 1 是另一件；唯一订单的需求，单独点格 1 时的提示，效果。</summary>
    private static readonly (string Cells, PieceCount Need, string FirstTip, MergeToolEffect Effect)[] Combos =
    [
        ("82N 82N 2N 2N 0E 0E", new PieceCount(3, 2), "#51000868", MergeToolEffect.TwinButterfly),
        ("82N 81N 80N 80N 3N 80N 80N 80N 80N", new PieceCount(Plain, 4), "#51000810", MergeToolEffect.ButterflyWind),
        ("82N 80N 83N 83N 83N 83N", new PieceCount(DeepTop, 1), "#51000811", MergeToolEffect.ButterflyMagnet)
    ];

    private static Board Combo(string cells, PieceCount need) =>
        new(Build(3, cells, orders: [new MergeOrder(1, [need], [])]));

    /// <summary>4 列棋盘，按次序各要一件 <paramref name="pieces"/> 的订单，订单 ID 从 1 起；同时在场 <paramref name="active"/> 张。</summary>
    private static Board Orders(string cells, int active, params int[] pieces) => new(Build(4, cells, Settings(activeOrderLimit: active),
        orders: pieces.Select((piece, index) => new MergeOrder(index + 1, [new PieceCount(piece, 1)], [])).ToArray(),
        days: [new MergeDay(1, [], Enumerable.Range(1, pieces.Length).ToArray())]));

    /// <summary>发夹的预览与松手：提示、高亮、提交的指令，补上的各件与预览逐件相同，播完棋盘与逻辑状态一致。</summary>
    private static void Matches(Board board, int target, string note, int[] lit, MergeCommand command, int order = 0)
    {
        board.Logic.AimTool(target, 0, order);
        var aim = board.Logic.ToolAim;
        Check.Equal(note, board.Logic.InfoNote(null), $"{note}：提示");
        Check.Sequence(lit, aim.Cells.Order(), $"{note}：高亮的材料");
        var fills = aim.Plan.Fills.Select(fill => (fill.Source, fill.Target, fill.PieceId, fill.OrderId)).ToArray();
        int tips = board.View.Tips.Count;
        Check.True(board.Logic.DropTool(target, 0, order), $"{note}：松手用掉");
        Check.Equal((command, MergeRejection.None), board.Session.Submitted.Single(), $"{note}：只提交一次");
        Check.Sequence(fills, board.Session.Committed.Single().Events.Where(item => item.Kind == MergeEventKind.ButterflyFilled)
            .Select(item => (item.Source, item.Target, item.Piece, item.Value)), $"{note}：补上的各件与预览一致");
        Check.True(board.View.Tips.Count == tips && board.View.Data.Selected == -1, $"{note}：没有提示和选中");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, note);
    }

    /// <summary>
    /// 拿着道具松手没有用掉（同 <see cref="Unused"/>），松手后选中 <paramref name="selected"/>。
    /// 有原因时预览说没有材料，没有高亮和范围；<paramref name="tip"/> 为空时不是落点，没有预览。
    /// </summary>
    private static void Refused(Board board, int target, string? tip, int selected, int order = 0)
    {
        var aim = board.Logic.ToolAim;
        string what = $"格 {target} 订单 {order}";
        board.Logic.AimTool(target, 0, order);
        Check.Equal(tip == null ? null : "#51000864", board.Logic.InfoNote(null), $"{what}：预览的提示");
        Check.True(aim.Cells.Count == 0 && aim.Plan?.Wind == null, $"{what}：没有高亮和范围");
        Unused(board, target, tip, what, order);
        Check.Equal(selected, board.View.Data.Selected, $"{what}：选中");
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

    /// <summary>别的表现还在播时拖动不提交，道具留在原格并提示；播完就能用。</summary>
    private static void ToolDragWaitsForOtherPresentations()
    {
        foreach (int tool in new[] { Styler, Magnet })
        {
            var board = Busy(tool);
            int submitted = board.Session.Submitted.Count;
            Lift(board, 0);
            Check.True(!board.Logic.DropTool(1, 0), "松手没有用掉");
            Check.Sequence(["#51000809"], board.View.Tips, "提示稍后再用");
            Check.True(board.Session.Submitted.Count == submitted && board.Session.State.Cells[0] == tool, "没有提交，道具留在原格");

            board.View.CompleteAll();
            Lift(board, 0);
            Check.True(board.Logic.DropTool(1, 0), "播完后可以用");
        }
    }

    /// <summary>点选磁铁时别的表现还在播：不提交、只提示，磁铁仍选中（策划版 <c>useMagnet</c>）；播完再点一次同款就用掉。</summary>
    private static void ToolDragKeepsTheMagnetSelectedWhileWaiting()
    {
        var board = Busy(Magnet);
        int submitted = board.Session.Submitted.Count;
        board.Logic.Tap(0);
        board.Logic.Tap(1);
        Check.Sequence(["#51000811", "#51000809"], board.View.Tips, "点选同样要等");
        Check.True(board.Session.Submitted.Count == submitted && board.Session.State.Cells[0] == Magnet, "没有提交，磁铁留在原格");
        Check.Equal(0, board.View.Data.Selected, "磁铁仍选中");

        board.View.CompleteAll();
        board.Logic.Tap(1);
        Check.Equal(MergeCommand.UseMagnet(0, 1), board.Session.Submitted[^1].Command, "播完再点一次同款就用掉");
        Check.Equal(-1, board.View.Data.Selected, "用掉后没有选中");
    }

    // 道具在格 0，格 1、2 是同款；另有一件棋子还没落地。
    private static Board Busy(int tool)
    {
        var board = new Board(Build(4, $"{tool}N 5N 5N 7N 0E 0E 0E 0E"));
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(7, Other, 0), out _) && !board.Logic.Idle, "有棋子还没落地");
        return board;
    }

    /// <summary>
    /// 拿着道具（含已合为一体的两台）时切后台或恢复快照：预览当场收起，迟到的松手不提交，道具留在原格；再拿起来重新计时，照常能用。
    /// </summary>
    private static void ToolDragEndsWhenInterrupted()
    {
        (string What, Action<Board> Interrupt)[] ways =
        [
            ("切后台", board => board.Logic.SkipToLatest()),
            ("快照恢复", board => board.Session.Restore(board.Session.Game.Clone()))
        ];
        foreach (var (what, interrupt) in ways)
        {
            var board = new Board(Build(4, "81N 81N 0E 80N 0E 5N 7N 9N"));
            var cells = board.Session.State.Cells.ToArray();
            var aim = Lift(board, 0);
            board.Logic.AimTool(1, 0);
            board.Logic.HoldTool(Hold, Hold);
            board.Logic.AimTool(6, 1);
            Check.True(aim.Joined && board.Logic.InfoNote(null) != null, $"{what}：之前合为一体，有预览");

            interrupt(board);
            Check.True(board.Logic.ToolAim == null && board.Logic.InfoNote(null) == null, $"{what}：预览收起");
            board.Logic.AimTool(6, 1);
            board.Logic.HoldTool(2, Hold);
            Unused(board, 6, null, $"{what}后迟到的松手");
            Check.True(board.Session.Submitted.Count == 0, $"{what}：没有提交过");
            Check.Sequence(cells, board.Session.State.Cells, $"{what}：道具都在原格");

            aim = Lift(board, 0);
            board.Logic.AimTool(1, 3);
            board.Logic.HoldTool(3 + Hold * 0.9, Hold);
            Check.True(!aim.Joined, $"{what}：重新拿起后重新计时");
            Check.True(board.Logic.DropTool(1, 3 + Hold * 0.9), $"{what}：照常能用");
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
        Check.True(board.Logic.CanDrag(cell), $"格 {cell} 拿得起来");
        board.Logic.LiftTool(cell);
        Check.True(board.Logic.ToolAim != null, $"格 {cell} 是道具");
        return board.Logic.ToolAim;
    }

    /// <summary>在 <paramref name="target"/> 松手没有用掉：没有提交，棋盘不变，只多出 <paramref name="tip"/>（为空则没有提示）。</summary>
    private static void Unused(Board board, int target, string? tip, string what, int order = 0)
    {
        int submitted = board.Session.Submitted.Count, tips = board.View.Tips.Count;
        var cells = board.Session.State.Cells.ToArray();
        Check.True(!board.Logic.DropTool(target, 0, order), $"{what}：没有用掉");
        Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：没有提交");
        Check.Sequence(cells, board.Session.State.Cells, $"{what}：棋盘不变");
        Check.Sequence(tip == null ? [] : [tip], board.View.Tips.Skip(tips), $"{what}：提示");
        Check.True(board.Logic.ToolAim == null, $"{what}：预览收起");
    }
}
