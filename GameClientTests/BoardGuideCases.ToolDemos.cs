using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

// 道具示范（spec #615，票 #622）：磁铁、造型机选目标，拖着道具时的提示，对话让开能操作的棋子，手指滑动。
// 都在第 1 天的自建棋盘上：没有日程和开局棋子，只有道具教学。
internal static partial class BoardGuideCases
{
    private const int DemoOrder = 1;

    private static void AssertNear(float expected, float actual, string what) =>
        Check.True(Math.Abs(expected - actual) < 1e-3f, $"{what}：期望 {expected}，实际 {actual}");

    private static MergeRules DemoRules(int width, string cells, params PieceCount[] needs) =>
        Build(width, cells, orders: [new(DemoOrder, needs, [])], days: [new(1, [], [DemoOrder])]);

    /// <summary>只剩 <paramref name="tool"/> 要教的棋盘，它已经说明过，等着示范；<paramref name="notice"/> 为真时还没说明。</summary>
    private static Board Demo(MergeRules rules, int tool, float distance = 2.6f, int ready = 10000, int value = 100, float cap = 3,
        bool notice = false)
    {
        var facts = new List<MergeGuideFact>();
        foreach (var (piece, introduced, taught) in new[]
        {
            (Styler, MergeGuideFact.IntroducedStyler, MergeGuideFact.TaughtStyler),
            (Butterfly, MergeGuideFact.IntroducedButterfly, MergeGuideFact.TaughtButterfly),
            (Magnet, MergeGuideFact.IntroducedMagnet, MergeGuideFact.TaughtMagnet)
        })
        {
            if (piece != tool)
                facts.Add(taught);
            else if (!notice)
                facts.Add(introduced);
        }
        var parameters = Parameters();
        parameters.ToolNoticeSeconds = NoticeSeconds;
        parameters.ToolDemoSeconds = DemoSeconds;
        parameters.MagnetDemoDistance = distance;
        parameters.StylerDemoReadyWeight = ready;
        parameters.StylerDemoValueWeight = value;
        parameters.StylerDemoDistanceCap = cap;
        var board = new Board(rules, guide: Guide(parameters, Remembering([.. facts])));
        board.Tick();
        return board;
    }

    private static void AssertMagnetDemo(Board board, int cell, int target, int[] lit, string what)
    {
        AssertSays(board, $"Tool{Magnet}", "#51000911", "#51000912", what, Cell(cell), Cell(target));
        AssertSlides(board, cell, target, lit, what);
        Check.Equal($"#51000927(name{board.Session.State.Cells[target]},{lit.Length})", board.Logic.InfoNote(null), $"{what}：信息栏件数");
    }

    private static void AssertStylerDemo(Board board, int cell, int target, int[] lit, string what)
    {
        AssertSays(board, $"Tool{Styler}", "#51000914", "#51000915", what, Cell(cell), Cell(target));
        AssertSlides(board, cell, target, lit, what);
        Check.Equal("#51000925", board.Logic.InfoNote(null), $"{what}：信息栏");
    }

    /// <summary>带箭头，手指从道具滑到目标，<paramref name="lit"/> 都亮。</summary>
    private static void AssertSlides(Board board, int cell, int target, int[] lit, string what)
    {
        var line = board.Logic.GuideLine;
        Check.True(line.Arrow, $"{what}：带箭头");
        Check.Equal<(MergeGuideTargetKind, int)?>((MergeGuideTargetKind.Cell, target), HandOf(board), $"{what}：手指滑到目标");
        Check.Equal<int?>(cell, line.HandFrom?.Id, $"{what}：手指从道具出发");
        Check.Sequence(lit, line.LitCells.Order(), $"{what}：一起亮的格子");
        Check.True(board.Logic.CanSkipToolGuide, $"{what}：带跳过");
    }

    /// <summary>
    /// 磁铁的目标依次比：能合出订单缺件、与缺件同链且等级更低、合成次数、与理想格距差多少、下标。第一轮会合的同款都亮，留给订单的不算。
    /// 选中磁铁后改说点一下目标。照做一次，第一轮合成的正是亮着的格子。
    /// </summary>
    private static void ToolGuidePicksTheMagnetTarget()
    {
        // 格 0 磁铁，格 2、3 是 83，格 5、6、8、9、11、12 是六件 5。
        const string Crowd = "80N 0E 83N 83N 0E 5N 5N 0E 5N 5N 0E 5N 5N 0E";
        AssertMagnetDemo(Demo(DemoRules(7, Crowd, new PieceCount(DeepLow + 1, 1)), Magnet), 0, 3, [2, 3], "合出缺件，次数少也优先");
        AssertMagnetDemo(Demo(DemoRules(7, Crowd, new PieceCount(DeepTop, 1)), Magnet), 0, 3, [2, 3], "与缺件同链、等级更低");
        AssertMagnetDemo(Demo(DemoRules(7, Crowd, new PieceCount(StageProductTop, 1)), Magnet), 0, 9, [5, 6, 8, 9, 11, 12], "都用不上时比次数");
        AssertMagnetDemo(Demo(DemoRules(7, "80N 83N 0E 5N 5N 0E 0E 83N 83N 83N 0E 0E 0E 0E", new PieceCount(StageProductTop, 1)), Magnet),
            0, 9, [1, 7, 8, 9], "连锁的次数也算");
        // 缺件要连锁到第二轮才合得出。
        AssertMagnetDemo(Demo(DemoRules(7, "80N 5N 5N 5N 5N 5N 5N 83N 83N 83N 83N 0E 0E 0E", new PieceCount(DeepLow + 2, 1)), Magnet),
            0, 9, [7, 8, 9, 10], "第二轮合出缺件");

        const string Line = "80N 5N 0E 5N 0E 0E 0E";
        AssertMagnetDemo(Demo(DemoRules(7, Line, new PieceCount(StageProductTop, 1)), Magnet), 0, 3, [1, 3], "离理想格距近的");
        AssertMagnetDemo(Demo(DemoRules(7, Line, new PieceCount(StageProductTop, 1)), Magnet, distance: 1), 0, 1, [1, 3], "理想格距可调");
        AssertMagnetDemo(Demo(DemoRules(7, "0E 5N 0E 80N 0E 5N 0E", new PieceCount(StageProductTop, 1)), Magnet), 3, 1, [1, 5], "都相同取下标小的");
        AssertMagnetDemo(Demo(DemoRules(7, "80N 5N 0E 5N 0E 5N 0E", new PieceCount(Plain, 1)), Magnet), 0, 3, [3, 5], "留给订单的不吸");
        AssertSilent(Demo(DemoRules(7, "80N 5N 0E 7N 0E 9N 9N", new PieceCount(StageProductTop, 1)), Magnet), "没有成对的同款");

        var board = Demo(DemoRules(7, Crowd, new PieceCount(StageProductTop, 1)), Magnet);
        int[] lit = [5, 6, 8, 9, 11, 12];
        board.Logic.Tap(0);
        AssertSays(board, $"Tool{Magnet}", "#51000911", "#51000913", "已选中磁铁", Cell(0), Cell(9));
        Check.True(board.Logic.GuideLine.HandFrom == null && HandOf(board) == (MergeGuideTargetKind.Cell, 9), "手指停在目标上");
        Check.Sequence(lit, board.Logic.GuideLine.LitCells.Order(), "同款照样亮");
        board.Logic.Tap(0);
        AssertMagnetDemo(board, 0, 9, lit, "取消选中后换回来");
        board.Logic.Tap(0);
        board.Logic.Tap(9);
        AssertFirstRound(board, "点选");

        var dragged = Demo(DemoRules(7, Crowd, new PieceCount(StageProductTop, 1)), Magnet);
        dragged.Logic.LiftTool(0);
        Check.True(dragged.Logic.DropTool(9, 0), "拖过去用掉");
        AssertFirstRound(dragged, "拖动");

        void AssertFirstRound(Board used, string what)
        {
            var commit = used.Session.Committed[^1];
            Check.Equal(MergeCommand.UseMagnet(0, 9), commit.Command, $"{what}照做一次");
            var first = commit.Events.Where(item => item.Kind == MergeEventKind.ToolMerged && item.Value == 1);
            Check.Sequence(lit, first.SelectMany(item => new[] { item.Source, item.Target }).Order(), $"{what}：第一轮合成的就是亮着的");
            used.View.CompleteAll();
            AssertSilent(used, $"{what}用过之后");
        }
    }

    /// <summary>
    /// 造型机的落点按分数取：能补上缺的整件、产出总价值、卷入件数、有上限的格距，同分取下标小的。没有缺件，或产物和扣掉的一样时不示范。
    /// 画出落点的 3×3 和卷入的棋子；照做一次，卷入的正是亮着的，产物是缺的整件。
    /// </summary>
    private static void ToolGuidePicksTheStylerTarget()
    {
        // 缺一件 85（价值 4）。格 2、9、16 竖着三件一级（落在格 9 预算 5，够整件），远处格 20 单独一件（预算 2，只够降级件）。
        const string Cells = "81N 0E 5N 0E 0E 0E 0E 0E 0E 7N 0E 0E 0E 0E 0E 0E 40N 0E 0E 0E 9N";
        var need = new PieceCount(DeepLow + 2, 1);
        Board With(int ready, int value, float cap) => Demo(DemoRules(7, Cells, need), Styler, ready: ready, value: value, cap: cap);
        AssertStylerDemo(With(10000, 100, 3), 0, 9, [2, 9, 16], "补上整件");
        AssertStylerDemo(With(10000, 0, 100), 0, 9, [2, 9, 16], "只看整件");
        AssertStylerDemo(With(0, 100, 100), 0, 9, [2, 9, 16], "只看总价值");
        AssertStylerDemo(With(0, 0, 3), 0, 9, [2, 9, 16], "格距封顶后比件数");
        AssertStylerDemo(With(0, 0, 100), 0, 20, [20], "格距不封顶时远的赢");
        AssertStylerDemo(Demo(DemoRules(7, "0E 0E 0E 0E 0E 0E 0E 0E 5N 0E 81N 0E 5N 0E 0E 0E 0E 0E 0E 0E 0E", new PieceCount(8, 1)), Styler),
            10, 8, [8], "同分取下标小的");
        Check.Equal("G5",Demo(DemoRules(7, "81N 5N 9N 0E 0E 0E 0E", new PieceCount(Plain, 1)), Styler).Logic.GuideLine?.Key.Split(':')[0],
            "没有缺件时不示范，轮到教交付");
        AssertSilent(Demo(DemoRules(7, "81N 84N 0E 0E 0E 0E 0E", need), Styler), "降级件和扣掉的一样，等于没变");

        var board = With(10000, 100, 3);
        var area = board.Logic.GuideLine.Area!.Value;
        Check.Equal((1, 0, 3, 2), (area.Left, area.Top, area.Right, area.Bottom), "落点的 3×3");
        board.Logic.LiftTool(0);
        Check.True(board.Logic.DropTool(9, 0), "照做一次");
        var events = board.Session.Committed[^1].Events;
        Check.Sequence([2, 9, 16], events.Where(item => item.Kind == MergeEventKind.PieceSwept).Select(item => item.Source).Order(), "卷入的就是亮着的");
        Check.Sequence([DeepLow + 2], events.Where(item => item.Kind == MergeEventKind.ToolProduced).Select(item => item.Piece), "产出缺的整件");
        board.View.CompleteAll();
        Check.True(board.Logic.GuideLine is not { Tool: not 0 }, "用过之后不再教");
    }

    /// <summary>
    /// 拖着在教的道具时，提示和高亮跟着落点，没有箭头和手指，信息栏是预览的文字。拖到棋盘外（含背包）、别的道具上，
    /// 发夹指着订单卡，发夹和磁铁在没有效果的位置时都收起，信息栏照常显示预览。放回后恢复示范，拖着时不计时。
    /// 拿起普通棋子时，说明和“跳过”也收起。
    /// </summary>
    private static void ToolGuideFollowsTheDrag()
    {
        // 格 0 是在教的道具，格 7 是另一件；5 在格 2、3，9 在格 5，7 在格 9。订单缺一件 8。
        MergeRules Rules(int tool, int other, string last = "0E") =>
            DemoRules(7, $"{tool}N 0E 5N 5N 0E 9N 0E {other}N 0E 7N 0E 0E 0E {last}", new PieceCount(8, 1));
        void Aim(Board board, int target, int order = MergeCommand.AnyOrder) => board.Logic.AimTool(target, 0, order);
        void AssertFollows(Board board, int text, string note, string what, params MergeGuideTarget[] focus)
        {
            var line = board.Logic.GuideLine ?? throw new CheckFailed($"{what}：没有显示引导");
            Check.True(line.Aiming && line.Lead == null && !line.Arrow && line.Hand == null, $"{what}：没有箭头和手指");
            Check.Equal($"#{text}", line.Text, $"{what}：文案");
            Check.Sequence(focus.Select(target => (target.Kind, target.Id, target.Last)),
                line.Focus.Select(target => (target.Kind, target.Id, target.Last)), $"{what}：高亮跟着落点");
            Check.Equal(note, board.Logic.InfoNote(null), $"{what}：信息栏是预览文字");
            Check.True(!board.Logic.CanSkipToolGuide, $"{what}：没有跳过");
        }
        void AssertHidden(Board board, string? note, string what)
        {
            AssertSilent(board, what);
            Check.Equal(note, board.Logic.InfoNote(null), $"{what}：信息栏");
        }

        // 没有预览时信息栏是常驻提示，拖着时不教合成（#619）。
        const string Idle = "#51000935";
        var magnet = Demo(Rules(Magnet, Styler), Magnet);
        AssertMagnetDemo(magnet, 0, 3, [2, 3], "拿起之前");
        magnet.Logic.SetDragging(true);
        Check.Equal(Idle, magnet.Logic.InfoNote(null), "拿起普通棋子：说明收起");
        Check.True(!magnet.Logic.CanSkipToolGuide, "拿起普通棋子：没有跳过");
        magnet.Logic.SetDragging(false);
        AssertMagnetDemo(magnet, 0, 3, [2, 3], "放下普通棋子后恢复");
        magnet.Logic.LiftTool(0);
        Check.True(magnet.Logic.ToolAim != null, "拿起磁铁");
        magnet.Logic.SetDragging(true);
        AssertHidden(magnet, Idle, "刚拿起，还在原格");
        Aim(magnet, 2);
        AssertFollows(magnet, 51000917, "#51000803(name5,2)", "磁铁到同款上", Cell(2));
        var said = magnet.Logic.GuideLine;
        magnet.Tick();
        Check.True(ReferenceEquals(said, magnet.Logic.GuideLine), "落点没变就不换句");
        Aim(magnet, 3);
        AssertFollows(magnet, 51000917, "#51000803(name5,2)", "换到另一件", Cell(3));
        Aim(magnet, 5);
        AssertHidden(magnet, "#51000804", "磁铁到没有同款的单品上");
        Aim(magnet, 7);
        AssertHidden(magnet, magnet.Logic.ToolAim.Message, "磁铁到造型机上");
        Check.True(magnet.Logic.InfoNote(null) != null, "组合照常预览");
        Aim(magnet, -1);
        AssertHidden(magnet, Idle, "磁铁到背包上");
        TickFor(magnet, 10);
        magnet.Logic.ReleaseTool();
        magnet.Logic.SetDragging(false);
        magnet.Tick();
        AssertMagnetDemo(magnet, 0, 3, [2, 3], "放回后恢复，拖着时没有计时");
        magnet.Logic.LiftTool(7);
        Aim(magnet, 12);
        AssertHidden(magnet, magnet.Logic.ToolAim.Message, "拿着另一件道具");

        var butterfly = Demo(Rules(Butterfly, Magnet), Butterfly);
        AssertButterflyDemo(butterfly, 0, 9, "拿起之前");
        butterfly.Logic.LiftTool(0);
        Aim(butterfly, 9);
        AssertFollows(butterfly, 51000916, "#51000860(name8)", "发夹到材料上", Cell(9));
        Aim(butterfly, 2);
        AssertHidden(butterfly, "#51000864", "发夹到用不上的单品上");
        Aim(butterfly, -1, DemoOrder);
        AssertHidden(butterfly, "#51000860(name8)", "发夹到订单卡上");
        Aim(butterfly, 7);
        AssertHidden(butterfly, butterfly.Logic.ToolAim.Message, "发夹到磁铁上");
        butterfly.Logic.ReleaseTool();
        AssertButterflyDemo(butterfly, 0, 9, "放回后恢复");

        var styler = Demo(Rules(Styler, Magnet), Styler);
        string demo = styler.Logic.GuideLine.Key;
        styler.Logic.LiftTool(0);
        MergeGuideTarget Area(int first, int last) => new(MergeGuideTargetKind.Area, first, last);
        Aim(styler, 12);
        AssertFollows(styler, 51000918, "#51000801(1)", "造型机到有单品的地方", Area(4, 13));
        string key = styler.Logic.GuideLine.Key;
        Aim(styler, 10);
        AssertFollows(styler, 51000918, styler.Logic.ToolAim.Message, "范围跟着走", Area(2, 11));
        Check.Equal(key, styler.Logic.GuideLine.Key, "范围移动时还是同一句");
        Aim(styler, 0);
        AssertFollows(styler, 51000919, "#51000802", "造型机到没有单品的地方", Area(0, 8));
        Aim(styler, 7);
        AssertHidden(styler, styler.Logic.ToolAim.Message, "造型机到磁铁上");
        Aim(styler, -1);
        styler.Logic.SetDragging(true);
        AssertHidden(styler, Idle, "造型机到背包上");
        styler.Logic.SetDragging(false);
        styler.Logic.ReleaseTool();
        Check.Equal(demo, styler.Logic.GuideLine.Key, "放回后恢复示范");

        var ready = Demo(Rules(Styler, Styler, last: "8N"), Styler, notice: true);
        ready.Logic.LiftTool(0);
        Aim(ready, 12);
        AssertFollows(ready, 51000920, "#51000802", "说明时没有缺件", Area(4, 13));
        Aim(ready, 7);
        ready.Logic.HoldTool(1, 0.25f);
        Aim(ready, 12);
        Check.True(ready.Logic.ToolAim.Joined, "两台合为一体");
        AssertHidden(ready, ready.Logic.ToolAim.Message, "两台合为一体之后");
    }

    /// <summary>
    /// 对话在高亮上方时逐行上移，让开有能操作的棋子的行；满盘让不开时停在棋盘上沿；在高亮下方时不动。短屏棋盘缩小时一样。
    /// 要让开的行由教学给出：普通、气泡和半遮罩的棋子算，看不见的遮罩不算。
    /// </summary>
    private static void ToolGuideDialogueKeepsClearOfPieces()
    {
        const float BoardTop = 900;
        foreach (float scale in new[] { 1f, 0.8f })
        {
            float row = 148 * scale;
            MergeGuideBox Box(int line) => new(96 * scale, BoardTop + (line + 0.5f) * row, 153 * scale, 153 * scale, scale);
            float Place(int target, params int[] rows)
            {
                var box = Box(target);
                float above = MergeBoardGuideLayout.DialogueTop([box], false, 0, 2400);
                Check.True(above < box.Top, "先放在高亮上方");
                return MergeBoardGuideLayout.KeepClear(above, box, Box(0), rows);
            }

            float free = Place(7);
            float shifted = Place(7, 5, 7);
            Check.True(shifted < free && shifted >= BoardTop, "往上移，还在棋盘里");
            Check.True(shifted + MergeBoardGuideLayout.DIALOGUE_HEIGHT <= BoardTop + 5 * row, "让开第 5 行");
            AssertNear(2 * row, free - shifted, "按整行移动，让开就停");
            AssertNear(free, Place(7, 0, 7, 8), "没盖住就不动");
            AssertNear(BoardTop, Place(7, 0, 1, 2, 3, 4, 5, 6, 7, 8), "满盘停在棋盘上沿");
            var under = Box(0);
            AssertNear(under.Bottom + 45, MergeBoardGuideLayout.KeepClear(under.Bottom + 45, under, Box(0), [0, 1, 2, 3]), "在下方时不动");
        }

        var board = Demo(DemoRules(5, "0E 0E 0E 0E 0E 0E 5B 0E 0E 0E 0E 0E 5H 0E 0E 5M 5M 5M 5M 5M 0E 0E 0E 0E 80N", new PieceCount(8, 1)),
            Magnet, notice: true);
        AssertNotice(board, Magnet, 24, "说明磁铁");
        Check.Sequence([1, 2, 4], board.Logic.GuideLine.KeepClearRows, "要让开的行");
    }

    /// <summary>手指每一轮先停在道具上，再滑到目标停住，到点从头来；轮长和起止时刻都取传入的值。</summary>
    private static void ToolGuideHandSlidesToTheTarget()
    {
        foreach (var (period, begin, end) in new[] { (2.25f, 0.5f, 1.5f), (4f, 1f, 2f) })
        {
            float At(float age) => MergeBoardGuideLayout.Slide(age, period, begin, end);
            foreach (float round in new[] { 0, period, 3 * period })
            {
                AssertNear(0, At(round + begin / 2), "先停在道具上");
                AssertNear(0.5f, At(round + (begin + end) / 2), "滑到一半");
                AssertNear(1, At(round + (end + period) / 2), "停在目标上");
            }
            Check.True(At(begin + 0.1f) < 0.1f && At(end - 0.1f) > 0.9f, "两头慢");
        }
        var middle = MergeBoardGuideLayout.Between(new MergeGuideBox(100, 1000, 153, 153), new MergeGuideBox(300, 1400, 153, 153), 0.5f);
        Check.Equal((200f, 1200f), (middle.X, middle.Y), "沿直线走");
    }
}
