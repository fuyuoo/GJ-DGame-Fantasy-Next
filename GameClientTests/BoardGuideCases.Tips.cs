using System.Reflection;
using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

// 常驻提示（spec #615、票 #619）：没有别的内容时信息栏按棋盘现状显示哪一句，断言都经信息栏的短句 InfoNote。
internal static partial class BoardGuideCases
{
    private const string TipAllDone = "#51000928", TipShoot = "#51000929", TipLimited = "#51000843", TipGift = "#51000844",
        TipFull = "#51000932", TipDepotOnly = "#51000933", TipDepot = "#51000934", TipDefault = "#51000935";
    private const float NoHand = 3600;

    private static string TipDeliver(int piece) => $"#51000930(name{piece})";
    private static string TipProduce(int piece) => $"#51000931(name{piece})";
    private static string TipMerge(int piece) => $"#51000539(name{piece})";

    private static MergeOrder[] Wants(int piece) => Wants([[new(piece, 1)]]);

    private static MergeOrder[] Wants(PieceCount[][] orders) =>
        orders.Select((needs, index) => new MergeOrder(103 + index, needs, [])).ToArray();

    /// <summary>
    /// 最后一天是第 3 天的棋盘，5 × 2 格，依次放上 <paramref name="pieces"/>。没有别的引导可说：背包用过，三种道具都教过；
    /// 发射器手指等 <paramref name="hand"/> 秒。
    /// </summary>
    private static Board TipBoard(MergeOrder[] orders, (int Cell, int Piece)[] pieces, float hand = NoHand,
        MergeAssistSettings? assist = null, int layers = 5)
    {
        var parameters = Parameters();
        parameters.HandLastDay = 9;
        parameters.EmitterHandWaitSeconds = [hand];
        parameters.DepotHandIdleSeconds = NoHand;
        var guide = Guide(parameters, Remembering(MergeGuideFact.UsedBag, MergeGuideFact.TaughtStyler, MergeGuideFact.TaughtButterfly,
            MergeGuideFact.TaughtMagnet));
        var rules = Build(5, EmptyCells, emitterLayers: layers, assist: assist,
            orders: [new(101, [new(SingleLevel, 1)], []), new(102, [new(SingleLevel, 1)], []), .. orders],
            days: [new(1, [], [101]), new(2, [], [102]), new(3, [], orders.Select(order => order.Id).ToArray())]);
        var board = OnDay(3, rules, guide);
        foreach (var (cell, piece) in pieces)
            Put(board, cell, piece);
        board.Tick();
        return board;
    }

    private static void AssertTip(Board board, string? tip, string what) => Check.Equal(tip, board.Logic.InfoNote(null), what);

    private static void Give(Board board, MergeCommand command)
    {
        Check.True(board.Session.TrySubmit(command, out var rejection) && rejection == MergeRejection.None, $"{command.Kind} 被接受（{rejection}）");
        board.View.CompleteAll();
        board.Tick();
    }

    /// <summary>
    /// 十二条各成立一次；能同时成立的取前一条，互斥的切换一次。手动和自动发射器都算，充能中的不算，充能结束后换成它。
    /// </summary>
    private static void BoardTipPicksTheFirstThatApplies()
    {
        // 第一张订单造不出来，第二张备齐：先说应援，再说第二张订单的第一项；另有能合的一对 7。
        var board = TipBoard(Wants([[new(StageProductTop, 1)], [new(8, 1), new(SingleLevel, 1)]]),
            [(0, 8), (1, SingleLevel), (2, Other), (3, Other)], assist: OpenAssist(unlockDay: 3, limits: [new(3, 1)]));
        AssertTip(board, TipDeliver(8), "可交付，先于能合的一对");
        Give(board, MergeCommand.GmAddAssistStars(1));
        AssertTip(board, TipDeliver(8), "星还没满");
        Give(board, MergeCommand.GmAddAssistStars(1));
        AssertTip(board, TipGift, "礼盒待领，先于可交付");
        Give(board, MergeCommand.ClaimAssistBox());
        AssertTip(board, TipDeliver(8), "领取后");
        Give(board, MergeCommand.GmAddAssistStars(3));
        AssertTip(board, TipLimited, "到了当日上限，先于可交付");
        board.Logic.DeliverOrder(1);
        board.View.CompleteAll();
        Put(board, 9, StageProductTop);
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Tick();
        AssertTip(board, TipShoot, "当天没有在场订单，先于应援");
        board.Logic.TapProgressCard();
        board.View.CompleteAll();
        board.Tick();
        Check.True(board.Session.State.AllDaysCompleted && board.View.Data.Orders.Count == 0, "全部完成，也没有在场订单");
        AssertTip(board, TipAllDone, "全部完成");

        // 礼盒留到有缺件时再领：两条应援的都不说。
        var held = TipBoard(Wants(8), [(0, 5)], assist: OpenAssist(unlockDay: 3, needMissingFromDay: 3));
        Give(held, MergeCommand.GmAddAssistStars(2));
        Give(held, MergeCommand.ClaimAssistBox());
        Put(held, 9, 8);
        Give(held, MergeCommand.GmAddAssistStars(3));
        Check.True(!held.View.Data.Assist.Ready && held.View.Data.Assist.Stars == 3, "满星但不待领");
        AssertTip(held, TipDeliver(8), "没有缺件");

        // 发射器手指和一对同时有：手指没出来时说合成。
        var hand = TipBoard(Wants(3), [(0, Emitter), (1, Other), (2, Other)], hand: 1);
        AssertTip(hand, TipMerge(8), "手指还没出现");
        SecondsToHand(hand, "发射器手指");
        AssertTip(hand, TipProduce(Emitter), "手指显示着，先于合成");

        // 满盘，仓里也有东西：有一对时说合成，没有了说满盘，再腾出空格说领取。
        int[] fill = [40, 41, 42, 43, 44, SingleLevel, 12];
        var full = TipBoard(Wants(3), [(0, Emitter), (1, Other), (2, Other),
            .. fill.Select((piece, index) => (index + 3, piece))]);
        Give(full, MergeCommand.GmStoreReward(StageProduct));
        AssertTip(full, TipMerge(8), "满盘但有一对");
        Merge(full, (1, 2));
        Put(full, 1, Plain);
        full.Logic.Tap(1);
        full.Logic.StoreToBag(1);
        full.View.CompleteAll();
        full.Tick();
        AssertTip(full, TipDepotOnly, "没有一对，仓里有东西，先于发射器");
        Give(full, MergeCommand.TakeFromBag(0));
        AssertTip(full, TipFull, "满盘，先于仓里有东西");

        // 仓里有东西：按着时说第 7 条，松开说 6d；领完换成发射器。
        var depot = TipBoard(Wants([[new(8, 1)], [new(3, 1)]]), [(0, Emitter)]);
        AssertTip(depot, TipProduce(Emitter), "第一件缺的造不出来，看下一件");
        Give(depot, MergeCommand.GmStoreReward(SingleLevel));
        AssertTip(depot, TipDepotOnly, "仓里有东西");
        depot.Logic.SetPointerDown(true);
        AssertTip(depot, TipDepot, "按着时");
        depot.Logic.SetPointerDown(false);
        depot.Logic.ClaimReward();
        depot.View.CompleteAll();
        depot.Tick();
        AssertTip(depot, TipProduce(Emitter), "领完");

        var auto = TipBoard(Wants(6), [(1, SingleLevel), (5, 40), (6, 41), (0, AutoEmitter)]);
        AssertTip(auto, TipProduce(AutoEmitter), "自动发射器也算");

        // 每层两次、只有一层：用完进入充能，合掉两件产物后没有别的可说。
        var charging = TipBoard(Wants(3), [(0, Emitter)], layers: 1);
        Produce(charging, 0);
        Produce(charging, 0);
        var made = Enumerable.Range(0, 10).Where(cell => charging.Session.State.Cells[cell] == Produced).ToArray();
        Merge(charging, (made[0], made[1]));
        int empty = charging.Session.State.States.ToList().IndexOf(CellState.Empty);
        charging.Logic.Tap(empty);
        charging.Tick();
        AssertTip(charging, TipDefault, "充能中的不算，其余");
        charging.Session.LogicalTime += 600;
        charging.Tick();
        AssertTip(charging, TipProduce(Emitter), "充能结束");
    }

    /// <summary>
    /// 会话状态、选中棋子、撤销、引导短句、拖着道具的预览、整段表现的说明都优先，结束后恢复；撤销的原格又有了棋子就不再占着信息栏。
    /// 开局入场时先显示开局教学的短句。引导关着或没有启用时不显示，打开后恢复。
    /// </summary>
    private static void BoardTipGivesWayToOtherText()
    {
        var board = TipBoard(Wants(StageProductTop), [(0, Other), (1, Other), (2, Sellable), (3, Magnet)]);
        string tip = TipMerge(8);
        AssertTip(board, tip, "平时");
        Check.Equal("派对", board.Logic.InfoNote("派对"), "整段表现的说明");

        board.Session.Notice = "恢复了";
        board.Logic.Refresh();
        AssertTip(board, null, "会话状态");
        Check.Equal("恢复了", board.View.Data.Description, "写着会话状态");
        board.Session.Notice = "";
        board.Logic.Refresh();
        AssertTip(board, tip, "状态消失");

        board.Logic.Tap(2);
        AssertTip(board, null, "选中棋子");
        board.Logic.Tap(9);
        AssertTip(board, tip, "取消选中");

        board.Logic.LiftTool(3);
        board.Logic.AimTool(0, 0);
        AssertTip(board, "#51000803(name7,2)", "道具预览");
        board.Logic.ReleaseTool();
        AssertTip(board, tip, "放回");

        board.Logic.Tap(2);
        board.Logic.Sell();
        board.View.CompleteAll();
        board.Tick();
        Check.True(board.View.Data.CanUndo, "刚出售，能撤销");
        AssertTip(board, null, "撤销提示");
        Put(board, 2, SingleLevel);
        AssertTip(board, tip, "原格有了棋子，撤不了");

        var guide = Open(OpeningCells);
        AssertTip(guide, "#51000534", "引导短句");
        guide.IntroIdle = false;
        guide.Tick();
        Check.Equal(null, guide.Logic.GuideLine, "入场时不显示引导");
        AssertTip(guide, "#51000534", "入场时先写开局教学的短句");
        guide.Logic.OnCellPressed();
        guide.IntroIdle = true;
        guide.OverlayOpen = true;
        guide.Tick();
        AssertTip(guide, TipDefault, "弹窗开着，引导收起");

        var watch = SecondDayGuide();
        var off = OnDay(3, LaterDays("7N 7N 0E 0E 0E", thirdDayNeed: StageProductTop), watch);
        AssertTip(off, TipMerge(8), "引导开着");
        watch.Enabled = false;
        off.Tick();
        AssertTip(off, null, "引导关着");
        watch.Enabled = true;
        off.Tick();
        AssertTip(off, TipMerge(8), "打开后恢复");
        var none = new Board(Rules("7N 7N 0E 0E 0E"));
        none.Tick();
        AssertTip(none, null, "没有启用引导");
    }

    /// <summary>
    /// 按着、拖动、有弹窗、详情页开着、整盘锁住时不教生产和合成，落到第 7、8 条；结束后不等下一帧、也不等合成吸引第一次检查，马上恢复原来那句。
    /// </summary>
    private static void BoardTipIgnoresHintsWhilePressed()
    {
        int[] fill = [40, 41, 42, 43, 44, SingleLevel, 12, Plain, Other];
        var scenes = new (string Name, Func<Board> Make, string Tip, string Paused)[]
        {
            ("发射器手指", () =>
            {
                var board = TipBoard(Wants(3), [(0, Emitter)], hand: 1);
                SecondsToHand(board, "手指");
                return board;
            }, TipProduce(Emitter), TipDefault),
            ("合成", () => TipBoard(Wants(3), [(0, Emitter), (1, Other), (2, Other)]), TipMerge(8), TipDefault),
            ("满盘", () => TipBoard(Wants(3), [(0, Emitter), .. fill.Select((piece, index) => (index + 1, piece))]), TipFull, TipDefault),
            ("仓里有东西", () =>
            {
                var board = TipBoard(Wants(3), [(0, Emitter)]);
                Give(board, MergeCommand.GmStoreReward(SingleLevel));
                return board;
            }, TipDepotOnly, TipDepot),
            ("发射器", () => TipBoard(Wants(3), [(0, Emitter)]), TipProduce(Emitter), TipDefault)
        };
        var pauses = new (string Name, Action<Board> Begin, Action<Board> End)[]
        {
            ("按着棋盘格", board => board.Logic.OnCellPressed(), board => board.Logic.OnGestureEnded()),
            ("按着别处", board => board.Logic.SetPointerDown(true), board => board.Logic.SetPointerDown(false)),
            ("拖动", board => board.Logic.SetDragging(true), board => board.Logic.SetDragging(false)),
            ("有弹窗", board => { board.OverlayOpen = true; board.Tick(); }, board => { board.OverlayOpen = false; board.Tick(); }),
            ("详情页", board => board.Logic.OpenDetail(Other, MergeDetailContext.Shop), board => board.Logic.CloseDetail())
        };
        foreach (var scene in scenes)
        {
            foreach (var pause in pauses)
            {
                var board = scene.Make();
                string what = $"{scene.Name}、{pause.Name}";
                AssertTip(board, scene.Tip, $"{what}：之前");
                pause.Begin(board);
                AssertTip(board, scene.Paused, $"{what}：期间");
                board.Tick(4, Step);
                AssertTip(board, scene.Paused, $"{what}：过了一会");
                pause.End(board);
                // 手指要到下一帧、或重新等够才回来，这之前没有一对时说的也是同一台发射器。
                AssertTip(board, scene.Tip, $"{what}：结束后马上恢复");
                board.Tick();
                AssertTip(board, scene.Tip, $"{what}：下一帧");
            }
        }

        var locked = TipBoard(Wants(StageProductTop), [(0, Other), (1, Other)]);
        var stage = new StageCases.TimelineStage { LocksBoard = true };
        locked.View.Stage = stage;
        Check.True(locked.Session.TrySubmit(MergeCommand.GmStoreReward(SingleLevel), out _), "开始一段锁住整盘的表现");
        locked.Tick();
        Check.True(!locked.Logic.CanOpenPanels, "整盘锁住");
        AssertTip(locked, TipDefault, "整盘锁住，仓里的还没落地");
        stage.Run.Complete();
        locked.Tick();
        AssertTip(locked, TipMerge(8), "解锁后");

        var delivering = TipBoard(Wants([[new(8, 1)], [new(StageProductTop, 1)]]), [(0, 8), (1, Other), (2, Other)]);
        AssertTip(delivering, TipDeliver(8), "可交付");
        delivering.Logic.DeliverOrder(0);
        delivering.Tick();
        Check.True(!delivering.Logic.Idle, "交付还在播");
        AssertTip(delivering, TipDefault, "交付动画播放时");
        delivering.View.CompleteAll();
        delivering.Tick();
        AssertTip(delivering, TipMerge(8), "交付播完");
    }

    /// <summary>
    /// 合成的一句跟着合成吸引：第一次检查前是它将要播的一对，播放中和两次播放之间是在播的，按下打断后是下一对；
    /// 有优先组合时只说优先的；有能合的一对时，不会因为没有在播说别的。
    /// </summary>
    private static void BoardTipFollowsTheAttractsTurn()
    {
        var board = TipBoard(Wants(StageProductTop), [(0, Other), (1, Other), (2, 1), (3, 1), (4, Plain), (5, Plain)]);
        board.AttractInterval = 2;
        int[] results = [8, Merged, 6];
        string Playing() => TipMerge(board.Session.Rules.Pieces[board.Session.State.Cells[board.View.Attracts[^1].First]].MergeResultId);
        AssertTip(board, TipMerge(results[0]), "第一次检查前");
        for (int turn = 0; turn < 4; turn++)
        {
            string before = board.Logic.InfoNote(null);
            board.Tick(turn == 0 ? 4 : 1, Step);
            Check.Equal(turn + 1, board.View.Attracts.Count, "轮到下一对");
            AssertTip(board, Playing(), $"第 {turn + 1} 次播放");
            AssertTip(board, TipMerge(results[turn % 3]), $"第 {turn + 1} 次的产物");
            if (turn == 0)
                Check.Equal(before, board.Logic.InfoNote(null), "检查前说的就是它");
            board.Tick(3, Step);
            Check.Equal(turn + 1, board.View.Attracts.Count, "还没到下一次检查");
            AssertTip(board, TipMerge(results[turn % 3]), "两次播放之间");
        }

        board.Logic.OnCellPressed();
        board.Logic.OnGestureEnded();
        string next = board.Logic.InfoNote(null);
        Check.Equal(TipMerge(results[1]), next, "打断后说下一对");
        board.Tick(4, Step);
        Check.Equal(next, Playing(), "之后播的正是它");

        Put(board, 6, Low);
        Put(board, 7, Low);
        Check.True(board.Logic.InfoNote(null).StartsWith("#51000539"), "普通组合之间");
        Put(board, 8, FirstStageEmitter);
        Put(board, 9, FirstStageEmitter);
        board.Logic.OnCellPressed();
        board.Logic.OnGestureEnded();
        AssertTip(board, TipMerge(ProducingEmitter), "发射器是优先组合");
        board.View.LandsOnStart = true;
        Check.True(board.Logic.Drag(0, 1), "合掉一对普通的");
        board.Logic.Tap(0);
        Check.True(!board.Logic.Idle, "合成还在播");
        AssertTip(board, TipMerge(ProducingEmitter), "表现播放中照常说");
    }

    /// <summary>棋盘没变化时，再问多少次都不重新找配对和发射器；棋盘重算后才重找。</summary>
    private static void BoardTipSearchesOnlyWhenTheBoardChanges()
    {
        foreach (var (what, cells, tip) in new[]
        {
            ("有一对", "20N 7N 7N 0E 0E", TipMerge(8)), ("没有一对", "20N 7N 9N 0E 0E", TipProduce(Emitter)),
            ("都没有", "7N 9N 0E 0E 0E", TipDefault)
        })
        {
            var board = new Board(Build(5, cells));
            var rules = board.Session.Rules;
            var now = CountingQuery.Wrap(board.Session.Project());
            var counter = (CountingQuery)(object)now;
            int judged = 0;
            var tips = new MergeBoardTip(new FakeTexts(), new MergeAttractWatch(new FakeView(), (query, source, target) =>
            {
                judged++;
                return MergeCellAccess.CanMerge(rules, query, source, target);
            }));
            tips.Judge(now, rules, board.View.Data, finished: false);
            string first = tips.Text(-1, null, paused: false);
            Check.Equal(tip, first, what);
            int reads = counter.Reads, merges = judged;
            for (int frame = 0; frame < 100; frame++)
            {
                Check.True(ReferenceEquals(first, tips.Text(-1, null, paused: false)), $"{what}：同一句不重新拼");
                tips.Text(-1, null, paused: true);
                first = tips.Text(-1, null, paused: false);
            }
            Check.Equal(merges, judged, $"{what}：不重新找配对");
            // 说合成的那句每次只看一格是什么棋子。
            Check.True(counter.Reads - reads <= 200, $"{what}：不重新遍历棋盘（读了 {counter.Reads - reads} 次）");
            tips.Judge(now, rules, board.View.Data, finished: false);
            reads = counter.Reads;
            tips.Text(-1, null, paused: false);
            Check.True(counter.Reads - reads > 5, $"{what}：重算后重新找");
        }
    }

    /// <summary>
    /// 从临时奖励仓取出的棋子飞向棋盘期间，信息栏写它的名称：连取两件写后取的，落地后换回；先于会话状态、派对和拿着道具的提示。
    /// 引导没有启用时也一样；跳到终态后不再写。
    /// </summary>
    private static void DepotClaimNamesThePiece()
    {
        foreach (bool guided in new[] { true, false })
        {
            var board = guided ? TipBoard(Wants(StageProductTop), [(3, Magnet), (4, Other)])
                : new Board(Build(5, EmptyCells));
            string? before = board.Logic.InfoNote(null);
            StoreReward(board, SingleLevel, Styler);

            board.Logic.ClaimReward();
            Check.Equal($"name{Styler}", board.Logic.InfoNote(null), "道具在飞");
            Check.Equal($"name{Styler}", board.Logic.InfoNote("派对"), "先于派对");
            board.Session.Notice = "恢复了";
            board.Logic.Refresh();
            Check.Equal($"name{Styler}", board.Logic.InfoNote(null), "先于会话状态");
            board.Session.Notice = "";
            board.Logic.Refresh();
            if (guided)
            {
                board.Logic.LiftTool(3);
                board.Logic.AimTool(4, 0);
                Check.True(board.Logic.ToolAim?.Message != null, "拿着道具有提示");
                Check.Equal($"name{Styler}", board.Logic.InfoNote(null), "先于拿着道具的提示");
                board.Logic.ReleaseTool();
            }

            board.Logic.ClaimReward();
            Check.Equal($"name{SingleLevel}", board.Logic.InfoNote(null), "普通棋子也写，写后取的");
            var flights = board.View.Pending.ToArray();
            Check.Equal(2, flights.Length, "两件同时在飞");
            flights[1].Complete();
            Check.Equal($"name{Styler}", board.Logic.InfoNote(null), "后取的先落地，前一件还在飞");
            flights[0].Complete();
            Check.True(board.Logic.InfoNote(null) != $"name{Styler}", "都落地了");
            if (!guided)
                Check.Equal(before, board.Logic.InfoNote(null), "信息栏照旧");

            StoreReward(board, SingleLevel);
            board.Logic.ClaimReward();
            Check.Equal($"name{SingleLevel}", board.Logic.InfoNote(null), "再取一件");
            board.Logic.SkipToLatest();
            board.Logic.Refresh();
            Check.True(board.Logic.InfoNote(null) != $"name{SingleLevel}", "跳到终态");
        }
    }

    /// <summary>数读了多少次状态的代理。</summary>
    public class CountingQuery : DispatchProxy
    {
        private IMergeQuery _inner = null!;

        public int Reads { get; private set; }

        public static IMergeQuery Wrap(IMergeQuery inner)
        {
            var proxy = Create<IMergeQuery, CountingQuery>();
            ((CountingQuery)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Reads++;
            return method!.Invoke(_inner, args);
        }
    }
}
