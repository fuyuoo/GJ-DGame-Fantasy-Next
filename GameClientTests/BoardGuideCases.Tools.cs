using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

// 道具教学（spec #615，票 #621）：三种道具各自说明一次、有能用的目标时示范一次。
// 多数用例在第 3 天：那天的订单要一件 8（7 合成 8），没有别的引导内容。
internal static partial class BoardGuideCases
{
    private const float NoticeSeconds = 2, DemoSeconds = 4;
    private const string EmptyCells = "0E 0E 0E 0E 0E 0E 0E 0E 0E 0E";

    private static MergeGuideWatch ToolGuide(FakeStorage? storage = null, float notice = NoticeSeconds, float demo = DemoSeconds)
    {
        var parameters = Parameters();
        parameters.ToolNoticeSeconds = notice;
        parameters.ToolDemoSeconds = demo;
        // 手指提示都开着，用来核对教学期间它们让开。
        parameters.HandLastDay = 9;
        parameters.EmitterHandWaitSeconds = [1];
        parameters.DepotHandIdleSeconds = 1;
        return Guide(parameters, storage ?? new FakeStorage());
    }

    /// <summary>空棋盘的第 3 天，订单栏停稳、临时奖励仓入口完整露出，再依次放上棋子。</summary>
    private static Board ToolBoard(MergeGuideWatch guide, params (int Cell, int Piece)[] pieces)
    {
        var board = OnDay(3, LaterDays(EmptyCells), guide);
        board.Logic.SetOrderBar(sliding: false, depotVisible: true);
        foreach (var (cell, piece) in pieces)
            Put(board, cell, piece);
        return board;
    }

    private static FakeStorage Remembering(params MergeGuideFact[] facts)
    {
        var storage = new FakeStorage();
        var records = MergeGuideRecords.Offline(storage);
        foreach (var fact in facts)
            records.Mark(fact);
        return storage;
    }

    /// <summary>重新打开同一局，记录从本机重读。</summary>
    private static Board Reopen(Board board, FakeStorage storage)
    {
        var again = new Board(board.Session.Rules, guide: ToolGuide(storage));
        again.Session.Restore(board.Session.Game);
        again.Logic.SetOrderBar(sliding: false, depotVisible: true);
        again.Tick();
        return again;
    }

    private static void AssertTeaches(Board board, int tool, int lead, int text, string note, string what, MergeGuideTarget? hand,
        params MergeGuideTarget[] focus)
    {
        AssertSays(board, $"Tool{tool}", $"#{lead}", $"#{text}", what, focus);
        var line = board.Logic.GuideLine;
        Check.True(!line.Arrow, $"{what}：没有箭头，相邻的两个目标不并框");
        Check.Equal(lead == 51000901, line.Cheer, $"{what}：只有棋盘上的说明欢呼");
        Check.Equal(hand is { } want ? (want.Kind, want.Id) : null, HandOf(board), $"{what}：手指");
        Check.Equal(note, board.Logic.InfoNote(null), $"{what}：信息栏");
        Check.True(board.Logic.CanSkipToolGuide, $"{what}：带跳过");
    }

    private static void AssertNotice(Board board, int tool, int cell, string what, bool pointed = false)
    {
        var (text, note) = tool switch
        {
            Styler => (51000902, "#51000922"),
            Butterfly => (51000903, "#51000923"),
            _ => (51000904, "#51000924")
        };
        AssertTeaches(board, tool, 51000901, text, note, what, pointed ? Cell(cell) : null, Cell(cell));
    }

    private static void AssertButterflyDemo(Board board, int cell, int material, string what) =>
        AssertTeaches(board, Butterfly, 51000909, 51000910, $"#51000926(name{Other},name8)", what, Cell(cell), Cell(cell), Cell(material));

    // 道具教学一帧最多算 0.15 秒，按更短的帧走。
    private static void TickFor(Board board, float seconds) => board.Tick((int)(seconds / (Step / 4)), Step / 4);

    /// <summary>切后台回来或卡顿的一帧间隔很长，说明和示范都只算 0.15 秒，不会一帧就算说完、教完；之后照常走到时限。</summary>
    private static void ToolGuideCountsALongFrameAsAShortOne()
    {
        const float longest = 0.15f;
        foreach (bool notice in new[] { true, false })
        {
            var storage = notice ? new FakeStorage() : Remembering(MergeGuideFact.IntroducedButterfly);
            var board = ToolBoard(ToolGuide(storage), (0, Butterfly), (1, Other));
            var recorded = notice ? MergeGuideFact.IntroducedButterfly : MergeGuideFact.TaughtButterfly;
            bool Recorded() => MergeGuideRecords.Offline(storage).Has(recorded);
            void AssertShown(string what)
            {
                if (notice)
                    AssertNotice(board, Butterfly, 0, what, pointed: true);
                else
                    AssertButterflyDemo(board, 0, 1, what);
                Check.True(!Recorded(), $"{what}：没有记");
            }

            board.Tick(1, 30);
            AssertShown("停了 30 秒的一帧");
            float left = (notice ? NoticeSeconds : DemoSeconds) - longest;
            board.Tick((int)(left / (Step / 4)), Step / 4);
            AssertShown("长的一帧只算 0.15 秒，还差一点");
            board.Tick(1, Step / 4);
            Check.True(Recorded(), "到时限照常记下");
        }
    }

    /// <summary>
    /// 三种同时到手：按造型机、发夹、磁铁逐个说明，各停配置的秒数，重新打开后不再说；仓里的说用途之前先说去哪里取。
    /// 按着、有弹窗、订单栏在滑动或入口没露出时不计时；期间合成吸引和两种手指提示都停。
    /// </summary>
    private static void ToolGuideIntroducesEachToolOnce()
    {
        foreach (float seconds in new[] { NoticeSeconds, 3f })
        {
            var storage = new FakeStorage();
            // 一对前置物：合成吸引能播，三种道具都用不上。
            var board = ToolBoard(ToolGuide(storage, seconds), (0, Magnet), (1, Butterfly), (2, Low), (3, Low));
            StoreReward(board, Styler);
            board.AttractInterval = Step;
            void AssertInDepot(string what) =>
                AssertTeaches(board, Styler, 51000905, 51000908, "#51000921", what, null, Depot);

            AssertInDepot("造型机只在仓里");
            Check.True(board.Logic.GuideLine.KeepsInView, "滑走后滑回来");
            board.Logic.SetPointerDown(true);
            TickFor(board, 10);
            AssertInDepot("按着不计时");
            board.Logic.SetPointerDown(false);
            board.OverlayOpen = true;
            TickFor(board, 10);
            AssertSilent(board, "有弹窗");
            board.OverlayOpen = false;
            // 弹窗开着时引导收起，合成吸引照原来的规矩播。
            board.View.Attracts.Clear();
            foreach (var (sliding, visible) in new[] { (true, true), (false, false) })
            {
                board.Logic.SetOrderBar(sliding, visible);
                TickFor(board, 10);
                AssertInDepot("入口没有停稳露出，不计时");
            }
            board.Logic.SetOrderBar(sliding: false, depotVisible: true);
            TickFor(board, seconds - Step);
            AssertInDepot("还差一帧");
            Check.True(!MergeGuideRecords.Offline(storage).Has(MergeGuideFact.IntroducedStyler), "没说完不记");
            TickFor(board, Step);

            AssertNotice(board, Butterfly, 1, "接着是发夹");
            TickFor(board, seconds);
            AssertNotice(board, Magnet, 0, "最后是磁铁");
            Check.Equal(0, board.View.Attracts.Count, "教学期间合成吸引停播");
            TickFor(board, seconds);
            Check.True(board.Logic.GuideLine is not { Tool: not 0 }, "说完了，都没有能用的目标");
            Check.True(!board.Logic.CanSkipToolGuide, "跳过收起");
            TickFor(board, 1);
            Check.True(board.View.Attracts.Count > 0, "合成吸引恢复");

            var again = Reopen(board, storage);
            AssertSilent(again, "重新打开");
            again.Logic.ClaimReward();
            again.View.CompleteAll();
            AssertSilent(again, "从仓里取到棋盘上，不再说明");
        }

        var both = ToolBoard(ToolGuide(), (4, Magnet));
        StoreReward(both, Magnet);
        AssertNotice(both, Magnet, 4, "棋盘上和仓里都有，说棋盘上的");
        Check.True(both.Logic.StoreToBag(4), "收进背包");
        both.View.CompleteAll();
        AssertTeaches(both, Magnet, 51000907, 51000908, "#51000921", "磁铁只在仓里", null, Depot);
        AssertTeaches(WithDepotButterfly(), Butterfly, 51000906, 51000908, "#51000921", "发夹只在仓里", null, Depot);

        static Board WithDepotButterfly()
        {
            var board = ToolBoard(ToolGuide());
            StoreReward(board, Butterfly);
            return board;
        }
    }

    /// <summary>
    /// 说明过的发夹没有材料时安静等着，放上材料才示范；高亮的就是点下去会升级的那件，材料移走跟着变，订单不缺了就收起。
    /// 别的道具要说明时先说明。造型机和磁铁没有示范目标时同样等着。
    /// </summary>
    private static void ToolGuideWaitsForARealTarget()
    {
        var storage = Remembering(MergeGuideFact.IntroducedButterfly);
        var board = ToolBoard(ToolGuide(storage), (0, Butterfly));
        TickFor(board, 10);
        AssertSilent(board, "没有材料");
        Check.True(!MergeGuideRecords.Offline(storage).Has(MergeGuideFact.TaughtButterfly), "等着不算教完");
        Put(board, 1, Other);
        AssertButterflyDemo(board, 0, 1, "材料紧挨着发夹");
        Check.True(board.Logic.Drag(1, 8), "移走材料");
        board.View.CompleteAll();
        AssertButterflyDemo(board, 0, 8, "跟着材料");

        Put(board, 4, Magnet);
        AssertNotice(board, Magnet, 4, "先说明别的道具");
        TickFor(board, NoticeSeconds);
        AssertButterflyDemo(board, 0, 8, "说明完回到示范");

        Check.True(!board.Logic.Tap(0), "点发夹是使用");
        Check.Equal(MergeCommand.UseButterfly(0, 0), board.Session.Committed[^1].Command, "照做一次");
        var filled = board.Session.Committed[^1].Events.Single(item => item.Kind == MergeEventKind.ButterflyFilled);
        Check.Equal((8, 8), (filled.Source, filled.Piece), "升级的就是高亮的那件，结果同信息栏");
        board.View.CompleteAll();
        AssertSilent(board, "用过之后");

        var ready = ToolBoard(ToolGuide(Remembering(MergeGuideFact.IntroducedButterfly)), (0, Butterfly), (1, Other));
        AssertButterflyDemo(ready, 0, 1, "订单缺一件");
        Put(ready, 2, 8);
        AssertSilent(ready, "订单不缺了");

        AssertNotice(ToolBoard(ToolGuide(), (1, Other), (0, Butterfly)), Butterfly, 0, "说明时已有目标", pointed: true);
        var others = ToolBoard(ToolGuide(Remembering(MergeGuideFact.IntroducedStyler, MergeGuideFact.IntroducedMagnet)),
            (0, Styler), (1, Magnet));
        TickFor(others, 10);
        AssertSilent(others, "造型机和磁铁没有示范目标");
    }

    /// <summary>
    /// 看完、跳过、用过（含组合里的每一件）都算教完，重新打开不再出现。没同步的使用被丢弃后撤回，跳过和看完不撤回。
    /// 开关关着时得到的、关掉时已经开始教的也算教完。
    /// </summary>
    private static void ToolGuideEndsWhenUsedSkippedOrSeen()
    {
        (int, int)[] pieces = [(0, Butterfly), (1, Other)];
        FakeStorage Introduced() => Remembering(MergeGuideFact.IntroducedButterfly);
        bool Has(FakeStorage saved, MergeGuideFact fact) => MergeGuideRecords.Offline(saved).Has(fact);
        // 没同步的操作被丢弃，回到操作之前的棋盘。
        void Discard(Board target)
        {
            target.Session.NeedsReplay = true;
            target.Session.Restore(ToolBoard(ToolGuide(), pieces).Session.Game);
            target.Session.Notice = "";
            target.Logic.Tap(9);
            target.Tick();
        }

        foreach (float seconds in new[] { DemoSeconds, 3f })
        {
            var storage = Introduced();
            var seen = ToolBoard(ToolGuide(storage, demo: seconds), pieces);
            TickFor(seen, 1);
            Put(seen, 9, SingleLevel);
            TickFor(seen, seconds - 1 - Step);
            AssertButterflyDemo(seen, 0, 1, "棋盘变了接着计时，还差一帧");
            seen.Session.PendingCount = 1;
            TickFor(seen, Step);
            AssertSilent(seen, "看完");
            AssertSilent(Reopen(seen, storage), "看完后重新打开");
            Discard(seen);
            Check.True(Has(storage, MergeGuideFact.TaughtButterfly), "看完不撤回");
        }

        var skippedStorage = Introduced();
        var skipped = ToolBoard(ToolGuide(skippedStorage), [.. pieces, (4, Magnet)]);
        AssertNotice(skipped, Magnet, 4, "磁铁先说明");
        skipped.Session.PendingCount = 1;
        skipped.Logic.SkipToolGuide();
        AssertButterflyDemo(skipped, 0, 1, "跳过磁铁只结束磁铁");
        Check.True(Has(skippedStorage, MergeGuideFact.TaughtMagnet) && !Has(skippedStorage, MergeGuideFact.TaughtButterfly), "只记磁铁");
        skipped.Logic.SkipToolGuide();
        AssertSilent(skipped, "发夹也跳过");
        skipped.Logic.SkipToolGuide();
        Discard(skipped);
        AssertSilent(skipped, "跳过不撤回");

        var usedStorage = Introduced();
        var used = ToolBoard(ToolGuide(usedStorage), pieces);
        used.Session.PendingCount = 1;
        used.Logic.Tap(0);
        used.View.CompleteAll();
        Check.True(Has(usedStorage, MergeGuideFact.TaughtButterfly), "用过发夹");
        Discard(used);
        Check.True(!Has(usedStorage, MergeGuideFact.TaughtButterfly), "没同步的使用撤回");
        AssertButterflyDemo(used, 0, 1, "撤回后接着示范");
        used.Logic.Tap(0);
        used.View.CompleteAll();
        used.Session.PendingCount = 0;
        used.Logic.OnBoardChanged(used.Session);
        Discard(used);
        Check.True(Has(usedStorage, MergeGuideFact.TaughtButterfly), "已同步的使用不撤回");

        // 还没说明就先用了的组合，两件都算。
        foreach (var (source, target, facts) in new[]
        {
            (Magnet, Styler, new[] { MergeGuideFact.TaughtStyler, MergeGuideFact.TaughtMagnet }),
            (Butterfly, Styler, [MergeGuideFact.TaughtStyler, MergeGuideFact.TaughtButterfly])
        })
        {
            var storage = new FakeStorage();
            // 发夹加造型机要能放下完整的 3×3，用三行的棋盘。
            var combo = OnDay(3, LaterDays(EmptyCells + " 0E 0E 0E 0E 0E"), ToolGuide(storage));
            foreach (var (cell, piece) in new[] { (0, source), (4, target), (6, Other), (7, Other), (8, SingleLevel) })
                Put(combo, cell, piece);
            combo.Logic.LiftTool(0);
            Check.True(combo.Logic.DropTool(4, 0), $"{source} 叠到 {target} 上用掉");
            combo.View.CompleteAll();
            Check.Sequence(facts, s_assistAndToolFacts.Where(fact => Has(storage, fact)), $"{source} 加 {target}：两件都算用过");
        }

        var offStorage = new FakeStorage();
        var guide = ToolGuide(offStorage);
        guide.Enabled = false;
        var off = ToolBoard(guide, (0, Styler));
        StoreReward(off, Magnet);
        AssertSilent(off, "关着");
        guide.Enabled = true;
        off.Tick();
        AssertSilent(off, "关着时得到的不补教");
        Put(off, 1, Butterfly);
        AssertNotice(off, Butterfly, 1, "打开后得到的照常教");

        var midStorage = Introduced();
        var midGuide = ToolGuide(midStorage);
        var mid = ToolBoard(midGuide, pieces);
        AssertButterflyDemo(mid, 0, 1, "示范中");
        midGuide.Enabled = false;
        AssertSilent(mid, "关掉立即收起");
        midGuide.Enabled = true;
        mid.Tick();
        AssertSilent(mid, "示范中关掉算教完");
        Check.True(Has(midStorage, MergeGuideFact.TaughtButterfly), "记下教完");
    }

    /// <summary>
    /// 开局教学、新包袋在前，化妆包、满盘在后；有可交付订单、满盘时照样显示。选中另一件道具时让开、不计时，选中教的这件时还在、
    /// 也不弹用法提示。
    /// </summary>
    private static void ToolGuideKeepsItsPlaceInTheOrder()
    {
        var opening = new Board(Rules("61N 61N 81N 0E 0E"), guide: ToolGuide());
        opening.Tick();
        Check.Equal("G1", opening.Logic.GuideLine?.Key.Split(':')[0], "开局教学在前");

        var parameters = Parameters();
        parameters.OpeningPieceIds = [Middle, High, Box];
        parameters.SuitcaseId = ProducingEmitter;
        parameters.ToolNoticeSeconds = NoticeSeconds;
        // 产出的包袋订单也要一件，造型机卷不走它，说明时没有能用的目标。
        var bag = OnDay(2, LaterDays("66N 81N 0E 0E 0E", secondDayAlso: StageProduct), Guide(parameters, new FakeStorage()));
        AssertNotice(bag, Styler, 1, "先于点双层衣箱");
        Produce(bag, 0);
        bag.Tick(3, Step);
        Check.Equal("G3", bag.Logic.GuideLine?.Key.Split(':')[0], "新包袋在前");
        bag.Logic.SetPointerDown(true);
        bag.Logic.SetPointerDown(false);
        AssertNotice(bag, Styler, 1, "新包袋结束后");
        TickFor(bag, NoticeSeconds - Step);
        AssertNotice(bag, Styler, 1, "新包袋显示时没有计时");

        var makeup = OnDay(4, LaterDays("81N 0E 0E 0E 0E"), ToolGuide());
        AssertNotice(makeup, Styler, 0, "先于化妆包");
        TickFor(makeup, NoticeSeconds);
        Check.Equal("G4", makeup.Logic.GuideLine?.Key.Split(':')[0], "说完轮到化妆包");

        var ready = ToolBoard(ToolGuide(), (0, Styler), (1, 8));
        Check.True(ready.View.Data.Orders.Exists(order => order.Deliverable), "有可交付订单");
        AssertNotice(ready, Styler, 0, "有可交付订单");

        // 能卷入的只有一件 84，换出来的还是 84，造型机没有能用的目标。
        var full = OnDay(3, LaterDays("81N 84N 61N 62N 0E", thirdDayNeed: DeepLow + 2), ToolGuide());
        Put(full, 4, High);
        AssertNotice(full, Styler, 0, "满盘");
        TickFor(full, NoticeSeconds);
        Check.Equal("G6", full.Logic.GuideLine?.Key.Split(':')[0], "说完轮到满盘");

        var board = ToolBoard(ToolGuide(), (0, Styler), (1, Magnet), (2, Low));
        board.Logic.Tap(1);
        AssertSilent(board, "选中了磁铁");
        Check.Sequence(["#51000811"], board.View.Tips, "没在教磁铁，照常提示用法");
        TickFor(board, 10);
        board.Logic.Tap(9);
        AssertNotice(board, Styler, 0, "取消选中");
        board.Logic.Tap(2);
        AssertNotice(board, Styler, 0, "选中普通棋子，信息栏仍是教学的说明");
        board.Logic.Tap(0);
        AssertNotice(board, Styler, 0, "选中教的这件");
        Check.Equal(1, board.View.Tips.Count, "正在教造型机，不再提示用法");
        board.Logic.Tap(9);
        TickFor(board, NoticeSeconds);
        AssertNotice(board, Magnet, 1, "轮到磁铁");
        board.Logic.Tap(1);
        AssertNotice(board, Magnet, 1, "选中磁铁");
        Check.Equal(1, board.View.Tips.Count, "正在教磁铁，不再提示用法");
        board.Session.Notice = "恢复了";
        board.Logic.Refresh();
        Check.True(board.Logic.InfoNote(null) == null && !board.Logic.CanSkipToolGuide, "会话状态文字优先");
    }
}
