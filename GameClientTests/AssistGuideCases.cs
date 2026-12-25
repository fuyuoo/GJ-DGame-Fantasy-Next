using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 应援教学（spec #615「应援教学」，票 #620）：第 3 天开工弹解锁弹窗、演出、三句话，跳过和打断。
/// 受控规则：应援第 3 天解锁、首盒 2 星；第 3 天三张订单都要一件 6，另有一台自动发射器、到期的货架和一对能合成的 7，
/// 平时一空闲就会自动补位、结算商城、播合成吸引，用来核对教学期间都停着。
/// </summary>
internal static class AssistGuideCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(AssistGuideOpensOnlyOnce), AssistGuideOpensOnlyOnce),
        (nameof(AssistGuideWaitsForAClearBoard), AssistGuideWaitsForAClearBoard),
        (nameof(AssistGuideWalksThroughThreeLines), AssistGuideWalksThroughThreeLines),
        (nameof(AssistGuideNeverSubmitsACommand), AssistGuideNeverSubmitsACommand),
        (nameof(AssistGuideStarsLandOnEveryOrder), AssistGuideStarsLandOnEveryOrder),
        (nameof(AssistGuideSkipEndsItForGood), AssistGuideSkipEndsItForGood),
        (nameof(AssistGuideStartsOverWhenInterrupted), AssistGuideStartsOverWhenInterrupted)
    ];

    private const int Day = 3, Need = 6;
    // 帧间隔，二进制可精确表示。
    private const float Step = 0.125f;
    private const float Reveal = 4.25f, Delay = 0.25f;

    /// <summary>一盘开着引导的棋盘，和它的应援教学、本机记录、收到的声音。</summary>
    private sealed class Lesson
    {
        public Board Board { get; }
        public MergeGuideWatch Watch { get; }
        public List<(float At, int Sound, float Volume)> Sounds { get; } = [];
        private readonly Dictionary<string, int> _saved;

        public MergeBoardViewLogic Logic => Board.Logic;
        public MergeAssistGuide Guide { get; }
        /// <summary>重新读本机记录。</summary>
        public bool Taught => MergeGuideRecords.Offline(new Storage(_saved)).Has(MergeGuideFact.TaughtAssist);

        public Lesson(MergeRules rules, MergeGame game, Dictionary<string, int>? saved = null, float reveal = Reveal, float delay = Delay,
            bool enabled = true)
        {
            _saved = saved ?? [];
            var records = MergeGuideRecords.Offline(new Storage(_saved));
            Watch = new MergeGuideWatch(new MergeGuideParameters
            {
                OpeningPieceIds = [61, 62, 63], HatPieceIds = [Plain, Need], BrushPieceIds = [61, 62, 63], EmitterHandWaitSeconds = [1],
                SuitcaseId = FirstStageEmitter, DoubleSuitcaseId = TopStageEmitter, FirstBagId = StageProduct, MakeupPouchId = FirstStageEmitter
            }, records, new FakeTexts()) { Enabled = enabled };
            Guide = new MergeAssistGuide(new MergeAssistGuideParameters { RevealSeconds = reveal, TapDelaySeconds = delay }, records,
                new FakeTexts(), (sound, volume) => Sounds.Add((Guide!.Age, sound, volume)));
            Board = new Board(rules, guide: Watch, assistGuide: Guide) { AttractInterval = Step };
            Board.Session.Restore(game);
        }

        /// <summary>走一帧；弹窗开着就告知棋盘被盖住，直到 <see cref="ClosePopup"/>。</summary>
        public void Tick(int frames = 1)
        {
            for (int i = 0; i < frames; i++)
            {
                int popups = Board.View.AssistPopups;
                Board.Tick(1, Step);
                if (Board.View.AssistPopups > popups)
                    Board.OverlayOpen = true;
            }
        }

        public void ClosePopup() => Board.OverlayOpen = false;

        public void Look()
        {
            ClosePopup();
            Logic.StartAssistReveal();
        }

        /// <summary>从弹窗走到 <paramref name="stage"/>。</summary>
        public Lesson GoTo(MergeAssistGuideStage stage)
        {
            Tick();
            Check.Equal(MergeAssistGuideStage.Popup, Guide.Stage, "弹出解锁弹窗");
            if (stage > MergeAssistGuideStage.Popup)
                Look();
            if (stage > MergeAssistGuideStage.Reveal)
                Tick((int)(Reveal / Step));
            while (Guide.Stage < stage)
            {
                Tick((int)(Delay / Step));
                Logic.NextAssistLine();
            }
            Check.Equal(stage, Guide.Stage, "走到这一步");
            return this;
        }

        private sealed class Storage(Dictionary<string, int> values) : IMergeGuideStorage
        {
            public int Load(string key) => values.GetValueOrDefault(key);
            public void Save(string key, int value) => values[key] = value;
            public void Delete(string key) => values.Remove(key);
        }
    }

    private static readonly MergeAssistGuideStage[] s_playing =
        [MergeAssistGuideStage.Reveal, MergeAssistGuideStage.Entry, MergeAssistGuideStage.Order, MergeAssistGuideStage.Gift];

    /// <summary>四天，前两天和第 4 天各一单，第 3 天三单；都要一件 6。</summary>
    private static MergeRules Rules(int unlockDay = Day)
    {
        int id = 100;
        var days = new[] { 1, 1, 3, 1 }.Select((count, day) =>
            new MergeDay(day + 1, [Gold(1)], Enumerable.Range(0, count).Select(_ => ++id).ToArray())).ToArray();
        return Build(6, $"{AutoEmitter}N 0E {Other}N {Other}N {Emitter}N {Sellable}N 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E",
            orders: days.SelectMany(day => day.OrderIds).Select(order => new MergeOrder(order, [new(Need, 1)], [])).ToArray(), days: days,
            shop: ShelfShop(unlockDay: Day), assist: OpenAssist(unlockDay: unlockDay));
    }

    /// <summary>只按指令走到第 <paramref name="day"/> 天开工。</summary>
    private static MergeGame GameOn(MergeRules rules, int day)
    {
        var source = new Board(rules);
        for (int current = 1; current < day; current++)
        {
            foreach (int order in rules.Days[current - 1].OrderIds)
            {
                source.Session.SubmitUnseen(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Need, 0));
                source.Session.SubmitUnseen(MergeCommand.DeliverOrder(order));
            }
            source.Session.SubmitUnseen(MergeCommand.ClaimDayReward());
        }
        return source.Session.Game;
    }

    private static Lesson Open(int day = Day, Dictionary<string, int>? saved = null, bool enabled = true, params MergeCommand[] before)
    {
        var rules = Rules();
        var game = GameOn(rules, day);
        var arranged = new Board(rules);
        arranged.Session.Restore(game);
        foreach (var command in before)
            arranged.Session.SubmitUnseen(command);
        return new Lesson(rules, arranged.Session.Game, saved, enabled: enabled);
    }

    private static void AssertQuiet(Lesson lesson, string what)
    {
        lesson.Tick(4);
        lesson.Board.View.CompleteAll();
        lesson.Tick(4);
        Check.Equal(0, lesson.Board.View.AssistPopups, $"{what}：不弹");
        Check.True(!lesson.Logic.TeachesAssist, $"{what}：不教");
    }

    /// <summary>
    /// 第 3 天开工弹一次解锁弹窗，标题以外的内容换成解锁的；交过单、有星、领过盒、教过、其他天都不弹；
    /// 开关关着时不弹并记为教过，别的天关着不记。
    /// </summary>
    private static void AssistGuideOpensOnlyOnce()
    {
        var saved = new Dictionary<string, int>();
        var lesson = Open(saved: saved);
        lesson.Tick();
        Check.Equal(1, lesson.Board.View.AssistPopups, "第一帧就弹");
        var popup = lesson.Logic.AssistPopup([1]);
        Check.Equal((true, false, "#51000891", 0, 2), (popup.Unlock, popup.Ready, popup.Intro, popup.Stars, popup.Target), "解锁弹窗的内容");
        lesson.Tick(20);
        Check.Equal(1, lesson.Board.View.AssistPopups, "开着时不再弹");
        Check.True(!lesson.Taught, "还没关不记");
        lesson.ClosePopup();
        lesson.Tick(20);
        Check.True(lesson.Taught, "关掉弹窗等于跳过");
        Check.Equal(1, lesson.Board.View.AssistPopups, "不再弹");
        Check.True(!lesson.Logic.AssistPopup([1]).Unlock, "之后是平时的弹窗");
        AssertQuiet(Open(saved: saved), "教过，重新打开");

        AssertQuiet(Open(before: [MergeCommand.GmAddAssistStars(1)]), "有星");
        AssertQuiet(Open(before: [MergeCommand.GmAddAssistStars(2), MergeCommand.ClaimAssistBox()]), "领过盒");
        int first = Rules().Days[Day - 1].OrderIds[0];
        var delivered = Open(before: [MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Need, 0), MergeCommand.DeliverOrder(first)]);
        AssertQuiet(delivered, "交过单");
        foreach (int day in new[] { 1, 2, 4 })
        {
            AssertQuiet(Open(day), $"第 {day} 天");
            var off = Open(day, enabled: false);
            AssertQuiet(off, $"第 {day} 天关着");
            Check.True(!off.Taught, $"第 {day} 天关着也不记");
        }

        var closed = Open(enabled: false);
        AssertQuiet(closed, "开关关着");
        Check.True(closed.Taught, "记为教过");
        closed.Watch.Enabled = true;
        AssertQuiet(closed, "再打开");
        closed.Board.View.CompleteAll();
        closed.Watch.Replay();
        closed.Tick();
        Check.Equal(1, closed.Board.View.AssistPopups, "GM 重看，下一帧重新弹");
    }

    /// <summary>换天的表现和新一天弹窗播完、入场结束、没有弹窗、没按着、页面在前台、会话能提交时才弹，条件齐了立刻弹。</summary>
    private static void AssistGuideWaitsForAClearBoard()
    {
        var lesson = Open(day: 2, before: [MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Need, 0)]);
        var view = lesson.Board.View;
        lesson.Tick();
        view.CompleteAll();
        lesson.Logic.DeliverOrder(0);
        view.CompleteAll();
        lesson.Logic.TapProgressCard();
        Check.Equal(Day, lesson.Board.Session.State.Day, "逻辑已是第 3 天");
        while (view.Pending.FirstOrDefault() is { } play)
        {
            lesson.Tick(2);
            Check.Equal(0, view.AssistPopups, "换天的表现还在播");
            play.Complete();
        }
        lesson.Tick(2);
        Check.Equal(0, view.AssistPopups, "新一天弹窗还开着");
        view.PendingNewDays.Single().Complete();
        lesson.Tick();
        Check.Equal(1, view.AssistPopups, "过场播完就弹");

        foreach (var (what, block, clear) in new (string, Action<Board>, Action<Board>)[]
                 {
                     ("入场没结束", board => board.IntroIdle = false, board => board.IntroIdle = true),
                     ("开着弹窗", board => board.OverlayOpen = true, board => board.OverlayOpen = false),
                     ("按着棋盘", board => board.Logic.OnCellPressed(), board => board.Logic.OnGestureEnded()),
                     ("按着订单栏", board => board.Logic.SetPointerDown(true), board => board.Logic.SetPointerDown(false)),
                     ("页面在后台", board => board.Logic.SetForeground(false), board => board.Logic.SetForeground(true)),
                     ("会话不能提交", board => board.Session.CanSubmit = false, board => board.Session.CanSubmit = true)
                 })
        {
            var waiting = Open();
            // 自动补位和商城结算会让棋盘忙起来，这里只看教学。
            waiting.Board.Session.SubmitUnseen(MergeCommand.AutoEmit());
            block(waiting.Board);
            waiting.Tick(4);
            Check.Equal(0, waiting.Board.View.AssistPopups, $"{what}：不弹");
            Check.True(!waiting.Taught, $"{what}：不记");
            waiting.Board.View.CompleteAll();
            clear(waiting.Board);
            for (int i = 0; i < 50 && waiting.Board.View.AssistPopups == 0; i++)
            {
                waiting.Tick();
                waiting.Board.View.CompleteAll();
            }
            Check.Equal(1, waiting.Board.View.AssistPopups, $"{what}：结束后弹");
        }
    }

    private static void AssertLine(Lesson lesson, MergeAssistGuideStage stage, string lead, string text, MergeGuideTarget focus, bool gift, string what)
    {
        Check.Equal(stage, lesson.Guide.Stage, $"{what}：第几句");
        var line = lesson.Logic.GuideLine;
        Check.Equal((lead, text), (line.Lead, line.Text), $"{what}：两行");
        Check.Equal((focus.Kind, focus.Id), (line.Focus.Single().Kind, line.Focus.Single().Id), $"{what}：高亮");
        Check.Equal(gift, line.Hand is { Kind: MergeGuideTargetKind.AssistEntry }, $"{what}：手指");
        Check.Equal((gift, !gift), (line.DialogueLeft, line.NextMark), $"{what}：对话在左边，或带“▼”");
        Check.Equal(stage == MergeAssistGuideStage.Gift, line.Cheer, $"{what}：第三句欢呼");
        Check.True(lesson.Guide.Playing, $"{what}：信息栏、背包入口和右下角按钮收起");
        lesson.Tick();
        Check.True(ReferenceEquals(line, lesson.Logic.GuideLine), $"{what}：同一句不换对象");
    }

    /// <summary>
    /// 演出播完依次三句：前两句点任意处继续、点礼盒没有用；第三句只接受点礼盒，点后记为教过并打开平时的应援弹窗。
    /// 每句出现配置的秒数内点击无效，演出全长也取配置。引导画面的手指出现不算发射器手指的次数。
    /// </summary>
    private static void AssistGuideWalksThroughThreeLines()
    {
        foreach (var (reveal, delay) in new[] { (Reveal, Delay), (6f, 0.5f) })
        {
            var rules = Rules();
            var lesson = new Lesson(rules, GameOn(rules, Day), reveal: reveal, delay: delay);
            var logic = lesson.Logic;
            var view = lesson.Board.View;
            lesson.Tick();
            Check.True(logic.GuideLine == null && !lesson.Guide.Playing, "弹窗开着时不说话，底部不收起");
            logic.NextAssistLine();
            logic.TapAssistGuideGift();
            Check.Equal(MergeAssistGuideStage.Popup, lesson.Guide.Stage, "弹窗开着时别的点击无效");

            lesson.Look();
            Check.True(lesson.Guide.Playing && logic.GuideLine == null, "演出时不说话，底部收起");
            lesson.Tick((int)(reveal / Step) - 1);
            logic.NextAssistLine();
            logic.TapAssistGuideGift();
            Check.Equal(MergeAssistGuideStage.Reveal, lesson.Guide.Stage, "演出时点击无效，还差一帧");
            lesson.Tick();

            var entry = new MergeGuideTarget(MergeGuideTargetKind.AssistEntry);
            var order = new MergeGuideTarget(MergeGuideTargetKind.Order, view.Data.Orders[0].OrderId);
            void TapsWait(Action tap, string what)
            {
                // AssertLine 里走过一帧。
                for (float age = Step; age < delay; age += Step)
                {
                    var stage = lesson.Guide.Stage;
                    tap();
                    Check.Equal(stage, lesson.Guide.Stage, $"{what}：出现 {age} 秒，点击无效");
                    lesson.Tick();
                }
            }

            AssertLine(lesson, MergeAssistGuideStage.Entry, "#51000895", "#51000896", entry, true, "第一句");
            logic.OnGuideHandShown();
            Check.Equal(0, lesson.Watch.Records.HandCount(Day), "不算发射器手指");
            TapsWait(logic.NextAssistLine, "第一句");
            logic.TapAssistGuideGift();
            Check.Equal(MergeAssistGuideStage.Entry, lesson.Guide.Stage, "第一句不认礼盒专用的点击");
            logic.NextAssistLine();
            AssertLine(lesson, MergeAssistGuideStage.Order, "#51000897", "#51000898", order, false, "第二句");
            TapsWait(logic.NextAssistLine, "第二句");
            logic.NextAssistLine();
            AssertLine(lesson, MergeAssistGuideStage.Gift, "#51000899(2)", "#51000900", entry, true, "第三句");
            TapsWait(logic.TapAssistGuideGift, "第三句");
            lesson.Tick(40);
            logic.NextAssistLine();
            Check.Equal(MergeAssistGuideStage.Gift, lesson.Guide.Stage, "第三句点别处没有反应");
            Check.True(!lesson.Taught && view.AssistPopups == 1, "还没看完");

            logic.TapAssistGuideGift();
            Check.True(lesson.Taught && !logic.TeachesAssist && logic.GuideLine == null, "点礼盒后教完");
            Check.Equal(2, view.AssistPopups, "打开应援弹窗");
            Check.True(!logic.AssistPopup([1]).Unlock, "是平时的弹窗");
            lesson.Board.OverlayOpen = true;
            lesson.Tick(4);
            lesson.ClosePopup();
            view.CompleteAll();
            lesson.Tick(4);
            Check.Equal(2, view.AssistPopups, "之后不再弹");
        }
    }

    /// <summary>
    /// 从弹窗到第三句，点订单、棋盘、发射器、背包、商城、顶栏都不提交、不提示、不打开别的窗口，发射器和道具不被选中；
    /// 自动补位、商城结算和合成吸引停着，结束后恢复。
    /// </summary>
    private static void AssistGuideNeverSubmitsACommand()
    {
        foreach (var stage in s_playing.Prepend(MergeAssistGuideStage.Popup))
        {
            var lesson = Open(before: [MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Need, 0), MergeCommand.GmStoreReward(Need)])
                .GoTo(stage);
            var (logic, view) = (lesson.Logic, lesson.Board.View);
            var state = lesson.Board.Session.State;
            Check.True(view.Data.Orders[0].Deliverable, "有能交付的订单");
            int popups = view.AssistPopups;
            for (int cell = 0; cell < state.Cells.Count; cell++)
            {
                Check.True(!logic.Tap(cell) && !logic.Tap(cell), $"{stage}：点格 {cell}");
                Check.True(!logic.CanDrag(cell), $"{stage}：格 {cell} 拿不起来");
                Check.True(!logic.Drag(cell, (cell + 1) % state.Cells.Count) && !logic.StoreToBag(cell), $"{stage}：拖格 {cell}");
            }
            Check.True(!logic.CanMerge(2, 3), $"{stage}：不提示会合成");
            for (int order = 0; order < view.Data.Orders.Count; order++)
            {
                logic.DeliverOrder(order);
                logic.OpenOrderDetail(view.Data.Orders[order].OrderId, Need);
            }
            logic.ClaimReward();
            logic.TakeFromBag(0);
            logic.ExpandBag();
            logic.TapAssist();
            logic.TapDay();
            logic.TapDay(() => throw new CheckFailed($"{stage}：顶栏打开了拍摄预告"));
            logic.TapProgressCard();
            logic.OpenSelectedDetail();
            logic.OpenDetail(Need, MergeDetailContext.Shop);
            logic.OnShopOpened();
            Check.True(!logic.BuyStamina(out _) && !logic.BuyShelfPiece(0, out _) && !logic.RefreshShelf(out _), $"{stage}：买东西");
            Check.True(!logic.CanOpenPanels, $"{stage}：背包、商城和体力入口打不开");
            Check.Equal(null, view.Data.Detail, $"{stage}：没有详情页");

            // 不换到下一步，停在原地等。
            view.Attracts.Clear();
            for (int i = 0; i < 3 && lesson.Guide.Stage == stage; i++)
                lesson.Tick();
            Check.Equal(stage, lesson.Guide.Stage, "还在这一步");
            Check.Equal(0, lesson.Board.Session.Submitted.Count, $"{stage}：没有提交任何指令，自动补位和商城结算暂停");
            Check.Equal((0, popups, 0, 0, 0), (view.Tips.Count, view.AssistPopups, view.ProgressPopups, view.ShopOpens, view.SchedulesOpened),
                $"{stage}：没有提示和别的窗口");
            Check.Equal(0, view.Attracts.Count, $"{stage}：合成吸引停播");
            Check.True(!logic.Idle && view.Data.Selected < 0, $"{stage}：棋盘不接受输入，没有选中");

            lesson.ClosePopup();
            logic.SkipAssistGuide();
            for (int i = 0; i < 20; i++)
            {
                lesson.Tick();
                view.CompleteAll();
            }
            var kinds = lesson.Board.Session.Submitted.Select(item => item.Command.Kind).ToArray();
            Check.True(kinds.Contains(MergeCommandType.SettleShop) && kinds.Contains(MergeCommandType.AutoEmit), $"{stage}：结束后结算商城、自动补位");
            view.Attracts.Clear();
            lesson.Tick(20);
            Check.True(view.Attracts.Count > 0, $"{stage}：结束后合成吸引恢复");
            Check.True(logic.CanOpenPanels, $"{stage}：入口能打开");
        }
    }

    /// <summary>
    /// 演出里三张订单的星标都先藏起来，逐张在自己的时刻出现，入口在礼盒飞到时出现；换一组时刻和音量照样跟着变。
    /// 五处声音的时刻和音量照 spec。离屏的卡不飞星星，星标照样按时出现。
    /// </summary>
    private static void AssistGuideStarsLandOnEveryOrder()
    {
        var custom = new MergeAssistRevealTimes
        {
            FirstStar = 1.5f, StarInterval = 0.25f, EntryShown = 3f,
            GlitterVolume = 0.1f, StarVolume = 0.2f, GiftVolume = 0.3f, OrderVolume = 0.5f, ChimeVolume = 0.6f
        };
        foreach (var times in new[] { new MergeAssistRevealTimes(), custom })
        {
            var rules = Rules();
            var plan = new MergeAssistRevealPlan(times);
            var lesson = Open();
            var orders = lesson.Board.View.Data.Orders;
            var volumes = new List<float>();
            var guide = new MergeAssistGuide(new MergeAssistGuideParameters { RevealSeconds = 4.05f, Times = () => times },
                lesson.Watch.Records, new FakeTexts(), (_, volume) => volumes.Add(volume));
            var board = new Board(rules, guide: lesson.Watch, assistGuide: guide);
            board.Session.Restore(GameOn(rules, Day));
            board.Tick();
            Check.True(!guide.HidesEntry && board.View.Data.Orders.All(order => order is { AssistStar: true, AssistStarHidden: false }),
                "弹窗开着时入口和星标都在");
            board.Logic.StartAssistReveal();
            Check.True(guide.HidesEntry && board.View.Data.Orders.All(order => order.AssistStarHidden), "演出开始时都藏起来");
            Check.True(board.View.Data.Orders.All(order => order.AssistStar), "星标占着位置");
            const float frame = 1f / 64;
            while (guide.Stage == MergeAssistGuideStage.Reveal)
            {
                float age = guide.Age;
                for (int i = 0; i < 3; i++)
                    Check.Equal(age < plan.Lands(i), board.View.Data.Orders[i].AssistStarHidden, $"{age:0.000} 秒：第 {i + 1} 张订单的星标");
                Check.Equal(age < times.EntryShown, guide.HidesEntry, $"{age:0.000} 秒：礼盒入口");
                board.Tick(1, frame);
            }
            Check.Equal(3, orders.Count, "三张订单");
            Check.True(!guide.HidesEntry && board.View.Data.Orders.All(order => !order.AssistStarHidden), "演出之后都在");
            board.Logic.NextAssistLine();
            board.Logic.NextAssistLine();
            Check.Sequence(times == custom ? [0.1f, 0.2f, 0.3f, 0.5f, 0.6f] : [0.42f, 0.4f, 0.35f, 0.38f, 0.4f], volumes, "音量照传入的值");
        }

        var formal = new MergeAssistRevealPlan(new MergeAssistRevealTimes());
        for (int i = 0; i < 5; i++)
            Check.True(Math.Abs(1.16f + i * 0.19f - formal.Lands(i)) < 1e-4f, $"第 {i + 1} 颗星 1.16 秒起每 0.19 秒落下");
        foreach (var (x, flies) in new[] { (540f, true), (0f, true), (-20f, true), (-21f, false), (1100f, true), (1101f, false) })
            Check.Equal(flies, MergeAssistRevealPlan.Flies(x, 1080f), $"星标在 {x}：离屏的不飞");

        var heard = Open().GoTo(MergeAssistGuideStage.Gift).Sounds;
        Check.Sequence([(1100207, 0.42f), (1100057, 0.4f), (1100061, 0.35f), (1100057, 0.38f), (1100209, 0.4f)],
            heard.Select(item => (item.Sound, item.Volume)), "五处声音的先后和音量");
        foreach (var (at, wanted) in heard.Select(item => item.At).Zip([0f, 1.1f, 2.33f, 0f, 0f]))
            Check.True(at >= wanted && at < wanted + Step, $"声音在 {at} 秒，应在 {wanted} 秒");
    }

    /// <summary>任何一步点跳过（系统返回同一个入口）都结束并记为教过，藏起来的都回来，之后不再出现；没有在教时跳过不记。</summary>
    private static void AssistGuideSkipEndsItForGood()
    {
        var idle = Open(day: 2);
        idle.Tick();
        idle.Logic.SkipAssistGuide();
        Check.True(!idle.Taught, "没有在教时跳过无效");

        foreach (var stage in s_playing)
        {
            var saved = new Dictionary<string, int>();
            var lesson = Open(saved: saved).GoTo(stage);
            lesson.Logic.SkipAssistGuide();
            Check.True(lesson.Taught, $"{stage}：记为教过");
            AssertRestored(lesson, $"{stage}：跳过后");
            Check.Equal(1, lesson.Board.View.AssistPopups, $"{stage}：跳过不打开弹窗");
            int heard = lesson.Sounds.Count;
            lesson.Tick(40);
            lesson.Board.View.CompleteAll();
            Check.Equal((1, heard), (lesson.Board.View.AssistPopups, lesson.Sounds.Count), $"{stage}：不再弹，也没有补播的声音");
            AssertQuiet(Open(saved: saved), $"{stage}：重新打开");
        }
    }

    private static void AssertRestored(Lesson lesson, string what)
    {
        Check.True(!lesson.Logic.TeachesAssist && lesson.Logic.GuideLine is not { Key: "AssistEntry" or "AssistOrder" or "AssistGift" },
            $"{what}：不再说话");
        Check.True(!lesson.Guide.HidesEntry && !lesson.Guide.Playing, $"{what}：入口和底部都回来");
        Check.True(lesson.Board.View.Data.Orders.All(order => order is { AssistStar: true, AssistStarHidden: false }), $"{what}：星标都在");
    }

    /// <summary>
    /// 演出或三句话中途切后台、恢复快照、会话不能提交、关页：当场收干净、不记；重新满足条件时从弹窗重来。
    /// 解锁弹窗开着时切后台不关、照旧能点；恢复快照时弹窗由界面关掉，再弹一次。
    /// </summary>
    private static void AssistGuideStartsOverWhenInterrupted()
    {
        void Pause(Lesson lesson)
        {
            lesson.Logic.SetForeground(false);
            lesson.Logic.SkipToLatest();
            lesson.Logic.Refresh();
        }

        foreach (var stage in s_playing)
        {
            foreach (var (what, interrupt, resume) in new (string, Action<Lesson>, Action<Lesson>)[]
                     {
                         ("切后台", Pause, lesson => lesson.Logic.SetForeground(true)),
                         ("恢复快照", lesson => lesson.Board.Session.Restore(GameOn(lesson.Board.Session.Rules, Day)), _ => { }),
                         ("会话不能提交", lesson =>
                         {
                             lesson.Board.Session.CanSubmit = false;
                             lesson.Tick();
                         }, lesson => lesson.Board.Session.CanSubmit = true)
                     })
            {
                var lesson = Open().GoTo(stage);
                interrupt(lesson);
                AssertRestored(lesson, $"{stage} {what}");
                Check.True(!lesson.Taught, $"{stage} {what}：不记");
                resume(lesson);
                lesson.Tick();
                Check.Equal((2, MergeAssistGuideStage.Popup), (lesson.Board.View.AssistPopups, lesson.Guide.Stage), $"{stage} {what}：从弹窗重来");
                lesson.Sounds.Clear();
                lesson.Look();
                Check.Equal(1, lesson.Sounds.Count, $"{stage} {what}：演出从头播");
                Check.True(lesson.Guide.HidesEntry, $"{stage} {what}：入口重新藏起来");
            }

            var closed = Open().GoTo(stage);
            closed.Logic.Dispose();
            Check.True(!closed.Taught, $"{stage} 关页：不记");
        }

        var popup = Open().GoTo(MergeAssistGuideStage.Popup);
        Pause(popup);
        popup.Logic.SetForeground(true);
        popup.Tick(4);
        Check.Equal((1, MergeAssistGuideStage.Popup, false), (popup.Board.View.AssistPopups, popup.Guide.Stage, popup.Taught), "弹窗开着时切后台：照旧");
        popup.ClosePopup();
        popup.Board.Session.Restore(GameOn(popup.Board.Session.Rules, Day));
        Check.True(!popup.Taught, "弹窗开着时恢复快照：不算关掉弹窗");
        popup.Tick();
        Check.Equal(2, popup.Board.View.AssistPopups, "再弹一次");
        popup.Look();
        Check.Equal(MergeAssistGuideStage.Reveal, popup.Guide.Stage, "接着能演");
    }
}
