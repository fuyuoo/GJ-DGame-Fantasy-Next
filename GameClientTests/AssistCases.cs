using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 右上角应援礼盒入口与订单星标（spec #588）：进度等星星落地才加、什么时候待领、点了做什么。
/// 受控订单都要一件 6（二级），首盒发的一级材料是 5；目标取 <see cref="OpenAssist"/>：首盒 2 星，之后 3 星。
/// </summary>
internal static class AssistCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(AssistEntryFollowsTheProgress), AssistEntryFollowsTheProgress),
        (nameof(AssistOrderStarsShowOnlyWhenTheyCount), AssistOrderStarsShowOnlyWhenTheyCount),
        (nameof(AssistReadyEntryClaimsWithOneTap), AssistReadyEntryClaimsWithOneTap),
        (nameof(AssistOnlyTheFillingStarIsDrawnAsLast), AssistOnlyTheFillingStarIsDrawnAsLast),
        (nameof(AssistEntryHoldsBackWhenTheGiftCannotBeClaimed), AssistEntryHoldsBackWhenTheGiftCannotBeClaimed),
        (nameof(AssistNoticeWaitsForAClearBoard), AssistNoticeWaitsForAClearBoard),
        (nameof(AssistPopupExplainsEveryState), AssistPopupExplainsEveryState),
        (nameof(AssistPopupPreviewsTheRewards), AssistPopupPreviewsTheRewards),
        (nameof(AssistPopupShownFullIsNotOpenedAgain), AssistPopupShownFullIsNotOpenedAgain),
        (nameof(AssistPopupDoesNotWaitForProducts), AssistPopupDoesNotWaitForProducts),
        (nameof(AssistPopupOpensOnceWhenFull), AssistPopupOpensOnceWhenFull),
        (nameof(AssistPopupWaitsForPartyAndTools), AssistPopupWaitsForPartyAndTools),
        (nameof(AssistGiftedToolWorksOnceItLands), AssistGiftedToolWorksOnceItLands),
        (nameof(AssistGiftsAreScheduledFromTheConfig), AssistGiftsAreScheduledFromTheConfig),
        (nameof(AssistGiftsCountWhenTheyLand), AssistGiftsCountWhenTheyLand)
    ];

    private const int Need = 6;
    // 首盒之后的示意棋子，由宿主传入。
    private static readonly int[] Samples = [1, 2, 3];

    /// <summary>应援弹窗此刻的内容。</summary>
    private static MergeAssistPopupView Popup(Board board) => board.Logic.AssistPopup(Samples);

    private static void ExpectPopup(Board board, string intro, bool ready, string what)
    {
        var popup = Popup(board);
        var entry = board.View.Data.Assist;
        Check.Equal((intro, ready), (popup.Intro, popup.Ready), $"{what}：说明、能不能领取");
        Check.Equal((entry.Stars, entry.Target), (popup.Stars, popup.Target), $"{what}：进度与入口一致");
    }

    /// <summary>每个经营日 <paramref name="ordersPerDay"/> 单，订单 ID 从 101 起连续；棋盘上有 <paramref name="pieces"/> 件 6，一行。</summary>
    private static Board Open(MergeAssistSettings assist, int pieces, params int[] ordersPerDay)
    {
        int id = 100;
        var days = ordersPerDay.Select((count, day) =>
            new MergeDay(day + 1, [Gold(1)], Enumerable.Range(0, count).Select(_ => ++id).ToArray())).ToArray();
        return new Board(Build(8, string.Join(' ', Enumerable.Range(0, 8).Select(cell => cell < pieces ? $"{Need}N" : "0E")),
            orders: days.SelectMany(day => day.OrderIds).Select(order => new MergeOrder(order, [new(Need, 1)], [])).ToArray(),
            days: days, assist: assist));
    }

    private static void Expect(Board board, int stars, int target, bool ready, string what)
    {
        var entry = board.View.Data.Assist;
        Check.True(entry.Shown, $"{what}：入口显示");
        Check.Equal((stars, target, ready), (entry.Stars, entry.Target, entry.Ready), $"{what}：星数、目标、待领");
    }

    private static IEnumerable<FakePlayback> Playing(Board board, MergeEventKind kind) =>
        board.View.Pending.Where(play => play.Event.Kind == kind);

    /// <summary>交付一单，推进到棋子已送到、订单完成和星星正在同时播。</summary>
    private static void DeliverUntilTheStarFlies(Board board, int index)
    {
        board.Logic.DeliverOrder(index);
        Playing(board, MergeEventKind.PieceDelivered).Single().Complete();
        Check.Equal(1, Playing(board, MergeEventKind.OrderDelivered).Count(), "订单完成在播");
        Check.Equal(1, Playing(board, MergeEventKind.AssistStarAdded).Count(), "星星与订单完成同时起飞");
    }

    /// <summary>
    /// 第 2 天解锁：换天全部播完前没有入口；交付后星星落地前进度不变，落地就加 1，不等订单的其余表现；
    /// 星星比其余表现慢时也等它落地任务才结束；跳到终态直接是最新值。最后一天领奖播完后入口隐藏。
    /// </summary>
    private static void AssistEntryFollowsTheProgress()
    {
        var board = Open(OpenAssist(unlockDay: 2), 3, 1, 3);
        var data = board.View.Data;
        Check.True(!data.Assist.Shown, "解锁前隐藏");
        board.Logic.TapAssist();
        Check.Equal(0, board.View.AssistPopups, "没有入口时点击无效");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.True(!data.Assist.Shown && !data.Orders.Any(order => order.AssistStar), "第 1 天交单不攒星");

        board.Logic.TapProgressCard();
        Check.Equal(2, board.Session.State.Day, "逻辑已是第 2 天");
        Check.True(!data.Assist.Shown, "换天播完前仍隐藏");
        board.View.CompleteAll();
        Expect(board, 0, 2, false, "第 2 天");

        DeliverUntilTheStarFlies(board, 0);
        Check.Equal(1, board.Session.State.AssistStars, "逻辑立即加星");
        Expect(board, 0, 2, false, "星星还在飞");
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Expect(board, 1, 2, false, "星星落地");
        Check.True(!board.Logic.Idle && data.ProgressDone == 0, "订单的表现还在播");
        board.View.CompleteAll();
        Expect(board, 1, 2, false, "全部播完");

        DeliverUntilTheStarFlies(board, 1);
        while (board.View.Pending.FirstOrDefault(play => play.Event.Kind != MergeEventKind.AssistStarAdded) is { } other)
            other.Complete();
        Check.True(!board.Logic.Idle, "其余播完仍等星星");
        Expect(board, 1, 2, false, "只剩星星在飞");
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Check.True(board.Logic.Idle, "星星落地后结束");
        Check.Equal(2, data.Assist.Stars, "满星");

        board.Logic.TapAssist();
        Put(board, Need);
        DeliverUntilTheStarFlies(board, 2);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Expect(board, 1, 3, false, "跳到终态");

        board.Logic.TapProgressCard();
        board.View.CompleteAll();
        Check.True(board.Session.State.AllDaysCompleted, "全部完成");
        Check.True(!data.Assist.Shown, "全部完成后隐藏");
    }

    /// <summary>
    /// 星标只在交付会加星时出现：正在交付的那张留着自己的星，逻辑一满，其余订单的星立即消失；领取后重新出现。
    /// </summary>
    private static void AssistOrderStarsShowOnlyWhenTheyCount()
    {
        var board = Open(OpenAssist(), 3, 4);
        var data = board.View.Data;
        bool Star(int order) => data.Orders.Single(item => item.OrderId == order).AssistStar;
        Check.True(data.Orders.All(order => order.AssistStar), "开局每张订单都有星标");
        board.Logic.DeliverOrder(0);
        Check.True(Star(101) && Star(102) && Star(103), "差一颗满：都有");
        board.Logic.DeliverOrder(1);
        Check.True(Star(101) && Star(102), "交付中的两张留着自己的星");
        Check.True(!Star(103) && !Star(104), "已满，其余订单没有");
        board.View.CompleteAll();
        Check.True(!data.Orders.Any(order => order.AssistStar), "满星期间没有");
        board.Logic.DeliverOrder(2);
        Check.True(!Star(103) && !Playing(board, MergeEventKind.AssistStarAdded).Any(), "满星时交付不出星");
        board.View.CompleteAll();
        board.Logic.TapAssist();
        Check.True(data.Orders.Single().AssistStar, "领取后重新攒星");
    }

    /// <summary>最后一颗星落地才待领；待领时连点只提交一次领取、不打开弹窗，星数清零、目标换成后续的；没满时点击只打开弹窗。</summary>
    private static void AssistReadyEntryClaimsWithOneTap()
    {
        var board = Open(OpenAssist(), 2, 4);
        int Claims() => board.Session.Submitted.Count(item => item.Command.Kind == MergeCommandType.ClaimAssistBox);
        board.Logic.TapAssist();
        Check.Equal((1, 0), (board.View.AssistPopups, board.View.Tips.Count), "没满时打开弹窗，不出提示");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        DeliverUntilTheStarFlies(board, 1);
        Expect(board, 1, 2, false, "最后一颗还在飞");
        board.Logic.TapAssist();
        Check.Equal(0, Claims(), "星星落地前不能领");
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Expect(board, 2, 2, true, "满星待领");

        int popups = board.View.AssistPopups;
        board.Session.CanSubmit = false;
        board.Logic.TapAssist();
        Check.Equal((0, SubmitEntryCases.TextCannotOperate), (Claims(), board.View.Tips.Single()), "会话不能提交时点领取：不提交，提示一句");
        board.Session.CanSubmit = true;
        board.Logic.TapAssist();
        Check.Equal(popups, board.View.AssistPopups, "待领时直接领取，不打开弹窗");
        board.Logic.TapAssist();
        board.Logic.TapAssist();
        Check.Equal(1, Claims(), "连点只提交一次");
        Check.Equal(1, board.Session.State.AssistBoxes, "领到一盒");
        Expect(board, 0, 3, false, "领取后");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "全部播完");
    }

    /// <summary>连交两单攒满：两颗星同时在飞，只有后一颗按攒满画；当天到了领取上限时都不按攒满画。</summary>
    private static void AssistOnlyTheFillingStarIsDrawnAsLast()
    {
        IEnumerable<bool> Last(Board board) => Playing(board, MergeEventKind.AssistStarAdded)
            .Select(play => MergeAssistView.FillsBox(board.Session.Rules, board.Session.State, play.Event));

        var board = Open(OpenAssist(), 2, 4);
        DeliverUntilTheStarsFly(board, 0, 1);
        Check.Equal(2, board.Session.State.AssistStars, "前一颗还在飞，逻辑已满星");
        Check.Sequence([false, true], Last(board), "只有后一颗攒满");

        board = Open(OpenAssist(limits: [new(1, 1)]), 0, 5);
        AddStars(board, 2);
        Check.True(board.Logic.ClaimAssist(), "领到当日上限");
        AddStars(board, 1);
        Put(board, Need);
        Put(board, Need);
        DeliverUntilTheStarsFly(board, 0, 1);
        Check.Sequence([false, false], Last(board), "到了当日上限");
    }

    private static void DeliverUntilTheStarsFly(Board board, params int[] orders)
    {
        foreach (int index in orders)
            board.Logic.DeliverOrder(index);
        foreach (var piece in Playing(board, MergeEventKind.PieceDelivered).ToArray())
            piece.Complete();
        Check.Equal(orders.Length, Playing(board, MergeEventKind.AssistStarAdded).Count(), "星星都在飞");
    }

    /// <summary>
    /// 满星但当天到上限、后续礼盒没有缺件时不显示待领，点击打开弹窗，不提交；首盒没有可发的材料时照策划版仍显示待领，点了才提示，星数不变。
    /// </summary>
    private static void AssistEntryHoldsBackWhenTheGiftCannotBeClaimed()
    {
        var board = Open(OpenAssist(limits: [new(1, 1)]), 0, 2);
        AddStars(board, 2);
        Expect(board, 2, 2, true, "没到上限");
        board.Logic.TapAssist();
        AddStars(board, 3);
        Expect(board, 3, 3, false, "到了当日上限");
        board.Logic.TapAssist();
        Check.Equal((1, 1), (board.View.AssistPopups, board.Session.State.AssistBoxes), "到了上限：打开弹窗，没有领取");

        board = Open(OpenAssist(needMissingFromDay: 1), 0, 1);
        AddStars(board, 2);
        board.Logic.TapAssist();
        Put(board, Need);
        AddStars(board, 3);
        Expect(board, 3, 3, false, "没有缺件");
        board.Logic.TapAssist();
        Check.Equal((1, 1), (board.View.AssistPopups, board.Session.State.AssistBoxes), "没有缺件：打开弹窗，没有领取");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.True(!board.View.Data.Assist.Ready, "没有在场订单也不待领");

        // 首盒：唯一的订单已经备齐，棋盘上也没有发射器，没有可发的一级材料。
        board = Open(OpenAssist(), 1, 1);
        AddStars(board, 2);
        Expect(board, 2, 2, true, "首盒没有可发的材料");
        board.Logic.TapAssist();
        Check.Equal($"#{MergeAssistView.TEXT_NO_FIRST_PIECE}", board.View.Tips[^1], "点了才提示");
        Expect(board, 2, 2, true, "被拒后星数不变");
    }

    /// <summary>待领气泡：交单的表现播完、上面没有弹窗时才露出来；弹窗和换天期间提醒也不开始计时。</summary>
    private static void AssistNoticeWaitsForAClearBoard()
    {
        var board = Open(OpenAssist(), 1, 2);
        board.Tick();
        Check.True(!board.Logic.AssistNoticeClear, "没满星没有气泡");
        AddStars(board, 1);
        DeliverUntilTheStarFlies(board, 0);
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Check.True(board.View.Data.Assist.Ready && board.Logic.AssistAwake, "满星，开始计时");
        Check.True(!board.Logic.AssistNoticeClear, "交单还在播，气泡让开");
        board.View.CompleteAll();
        Check.True(board.Logic.AssistNoticeClear, "播完后露出来");
        board.OverlayOpen = true;
        board.Tick();
        Check.True(!board.Logic.AssistNoticeClear && !board.Logic.AssistAwake, "弹窗开着");
        board.OverlayOpen = false;
        // 第一帧自动弹出应援弹窗，下一帧起才没有弹窗。
        board.Tick(2);
        Check.True(board.Logic.AssistNoticeClear, "弹窗关掉后恢复");
    }

    /// <summary>五种说明：还差几单、首盒可领、后续可领、今日已领（不管攒没攒满）、委托已备齐。弹窗里领取被拒时星数不变，说明不变。</summary>
    private static void AssistPopupExplainsEveryState()
    {
        var board = Open(OpenAssist(limits: [new(1, 2)], needMissingFromDay: 1), 0, 2);
        ExpectPopup(board, $"#{MergeAssistView.TEXT_NEED_ORDERS}(2)", false, "还差 2 单");
        AddStars(board, 1);
        ExpectPopup(board, $"#{MergeAssistView.TEXT_NEED_ORDERS}(1)", false, "还差 1 单");
        Check.True(!board.Logic.ClaimAssist(), "没满时领取被拒");
        AddStars(board, 1);
        ExpectPopup(board, $"#{MergeAssistPopupView.TEXT_FIRST_READY}(1)", true, "首盒可领");
        Check.True(board.Logic.ClaimAssist(), "弹窗里领取首盒");
        board.View.CompleteAll();

        AddStars(board, 3);
        ExpectPopup(board, $"#{MergeAssistPopupView.TEXT_LATER_READY}", true, "后续可领");
        Put(board, Need);
        Put(board, Need);
        ExpectPopup(board, $"#{MergeAssistPopupView.TEXT_ORDERS_SET}", false, "委托已备齐");
        Check.True(!board.Logic.ClaimAssist(), "没有缺件时领取被拒");
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        ExpectPopup(board, $"#{MergeAssistPopupView.TEXT_ORDERS_SET}", false, "仍没有缺件");

        board = Open(OpenAssist(limits: [new(1, 1)]), 0, 2);
        AddStars(board, 2);
        Check.True(board.Logic.ClaimAssist(), "领到当日上限");
        ExpectPopup(board, $"#{MergeAssistPopupView.TEXT_CLAIMED_TODAY}", false, "今日已领，还没攒满");
        AddStars(board, 3);
        ExpectPopup(board, $"#{MergeAssistPopupView.TEXT_CLAIMED_TODAY}", false, "今日已领，又攒满");
    }

    /// <summary>
    /// 奖励预览：首盒显示固定道具、真的会发的材料和件数；第二盒显示第二件固定道具和件数范围；之后显示抽得到的道具，权重不同时写出权重。
    /// 权重为 0 的抽不到，不显示、不算进范围；件数只有一种时不写范围。
    /// </summary>
    private static void AssistPopupPreviewsTheRewards()
    {
        void ExpectRewards(MergeAssistSettings assist, int boxes, int[] tools, string toolLabel, int[] materials, string materialLabel)
        {
            var board = Open(assist, 0, 2);
            for (int box = 0; box < boxes; box++)
            {
                AddStars(board, 99);
                Check.True(board.Logic.ClaimAssist(), $"领第 {box + 1} 盒");
                board.View.CompleteAll();
            }
            var popup = Popup(board);
            string what = $"领过 {boxes} 盒";
            Check.Sequence(tools, popup.Tools, $"{what}：道具");
            Check.Equal(toolLabel, popup.ToolLabel, $"{what}：道具说明");
            Check.Sequence(materials, popup.Materials, $"{what}：材料图标");
            Check.Equal(materialLabel, popup.MaterialLabel, $"{what}：材料件数");
        }

        MergeAssistSettings Settings(int firstCount, WeightedPiece[] weights, params WeightedValue[] counts) => new(unlockDay: 1,
            firstTarget: 1, laterTarget: 1, firstMaterialCount: firstCount, fixedTools: [Styler, Styler], toolWeights: weights,
            laterCounts: counts, laterLevels: [new(1, 1)], dayClaimLimits: [], needMissingFromDay: 99);
        var range = Settings(3, [new(Styler, 1), new(Styler, 1)], new(2, 1), new(4, 5), new(9, 0));
        ExpectRewards(range, 0, [Styler], $"#{MergeAssistPopupView.TEXT_FIRST_TOOL}(name{Styler})", [Plain],
            $"#{MergeAssistPopupView.TEXT_FIRST_MATERIALS}(3)");
        ExpectRewards(range, 1, [Styler], $"#{MergeAssistPopupView.TEXT_FIXED_TOOL}(2,name{Styler})", Samples,
            $"#{MergeAssistPopupView.TEXT_MATERIAL_RANGE}(2,4)");
        ExpectRewards(range, 2, [Styler, Styler], $"#{MergeAssistPopupView.TEXT_EQUAL_TOOLS}", Samples,
            $"#{MergeAssistPopupView.TEXT_MATERIAL_RANGE}(2,4)");
        ExpectRewards(Settings(5, [new(Styler, 3), new(Styler, 0), new(Styler, 1)], new WeightedValue(6, 1)), 2, [Styler, Styler],
            $"#{MergeAssistPopupView.TEXT_WEIGHTED_TOOLS}(3∶1)", Samples, $"#{MergeAssistPopupView.TEXT_MATERIALS}(6)");
    }

    /// <summary>星星还在飞时玩家自己打开弹窗：星星落地后弹窗已显示满星，关掉不再自动弹。只取内容、没有显示的不算。</summary>
    private static void AssistPopupShownFullIsNotOpenedAgain()
    {
        int Popups(bool shown)
        {
            var board = Open(OpenAssist(), 1, 2);
            AddStars(board, 1);
            DeliverUntilTheStarFlies(board, 0);
            board.Logic.AssistPopupShown();
            board.View.CompleteAll();
            Popup(board);
            if (shown)
                board.Logic.AssistPopupShown();
            board.Tick(3);
            return board.View.AssistPopups;
        }
        Check.Equal(0, Popups(shown: true), "已经显示过满星");
        Check.Equal(1, Popups(shown: false), "只取内容");
    }

    /// <summary>攒满后玩家一直点发射器：产物还在飞也弹；卖棋子的金币还没落地时等它落地。</summary>
    private static void AssistPopupDoesNotWaitForProducts()
    {
        Board Filled(int piece)
        {
            var board = Open(OpenAssist(), 1, 4);
            AddStars(board, 1);
            Put(board, piece);
            board.Logic.DeliverOrder(0);
            board.View.CompleteAll();
            return board;
        }

        var board = Filled(Emitter);
        board.Logic.Tap(1);
        board.Logic.Tap(1);
        Check.True(Playing(board, MergeEventKind.PieceSpawned).Any(), "产物在飞");
        board.Tick();
        Check.Equal(1, board.View.AssistPopups, "产物在飞也弹");
        Check.True(!board.Logic.AssistAwake, "弹出的那一帧待领提醒就不计时");

        board = Filled(Sellable);
        board.Logic.Tap(1);
        board.Logic.Sell();
        Playing(board, MergeEventKind.PieceDisposed).Single().Complete();
        Check.True(Playing(board, MergeEventKind.ResourceChanged).Any(), "金币在飞");
        board.Tick();
        Check.Equal(0, board.View.AssistPopups, "收益还没落地");
        board.View.CompleteAll();
        board.Tick();
        Check.Equal(1, board.View.AssistPopups, "收益落地后弹");
    }

    /// <summary>
    /// 交付攒满后，交付的表现播完、上面没有弹窗、手指离开棋盘时弹一次，之后不再自动弹；GM 加满不弹。
    /// “必须有缺件”那天之前最后一单攒满照样弹，从那天起不弹；当日到上限不弹；委托全备齐、暂不能领时照策划版弹一次说明原因。
    /// 等待期间已经领掉、快照恢复后都不弹。
    /// </summary>
    private static void AssistPopupOpensOnceWhenFull()
    {
        int Popups(Board board)
        {
            board.Tick(3);
            return board.View.AssistPopups;
        }

        var board = Open(OpenAssist(), 2, 4);
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.Equal(0, Popups(board), "没满不弹");
        DeliverUntilTheStarFlies(board, 1);
        Playing(board, MergeEventKind.AssistStarAdded).Single().Complete();
        Check.Equal(0, Popups(board), "星星到了，奖励还在飞");
        board.View.CompleteAll();
        board.OverlayOpen = true;
        Check.Equal(0, Popups(board), "有别的弹窗");
        board.OverlayOpen = false;
        board.Logic.OnCellPressed();
        Check.Equal(0, Popups(board), "手指按着棋盘");
        board.Logic.OnGestureEnded();
        Check.Equal(1, Popups(board), "弹出一次");
        Put(board, Need);
        board.Logic.DeliverOrder(2);
        board.View.CompleteAll();
        Check.Equal(1, Popups(board), "没领，再交单也不再弹");

        board = Open(OpenAssist(), 0, 2);
        AddStars(board, 2);
        Check.Equal(0, Popups(board), "GM 加满不弹");

        // 只有两单：第二单攒满，也是当天最后一单。
        int LastOrder(int needMissingFromDay)
        {
            var last = Open(OpenAssist(needMissingFromDay: needMissingFromDay), 2, 2);
            last.Logic.DeliverOrder(0);
            last.Logic.DeliverOrder(1);
            last.View.CompleteAll();
            return Popups(last);
        }
        Check.Equal(1, LastOrder(2), "第 1 天还不要求缺件：最后一单攒满照样弹");
        Check.Equal(0, LastOrder(1), "要求缺件：最后一单不弹");

        // 领过首盒，再交三单攒满：一次到上限，一次其余委托全备齐。
        int Later(MergeAssistSettings assist)
        {
            var later = Open(assist, 0, 5);
            AddStars(later, 2);
            Check.True(later.Logic.ClaimAssist(), "领首盒");
            AddStars(later, 2);
            for (int i = 0; i < 5; i++)
                Put(later, Need);
            later.Logic.DeliverOrder(0);
            later.View.CompleteAll();
            return Popups(later);
        }
        Check.Equal(0, Later(OpenAssist(limits: [new(1, 1)])), "当日到上限不弹");
        Check.Equal(1, Later(OpenAssist(needMissingFromDay: 1)), "委托全备齐：弹一次说明星星已保留");

        board = Open(OpenAssist(), 2, 4);
        board.Logic.DeliverOrder(0);
        board.Logic.DeliverOrder(1);
        board.View.CompleteAll();
        board.Logic.TapAssist();
        board.View.CompleteAll();
        Check.Equal((1, 0), (board.Session.State.AssistBoxes, Popups(board)), "已经领掉就不弹");

        board = Open(OpenAssist(), 2, 4);
        board.Logic.DeliverOrder(0);
        board.Logic.DeliverOrder(1);
        board.Session.Restore(board.Session.Game);
        Check.Equal(0, Popups(board), "快照恢复后不弹");
    }

    /// <summary>
    /// 攒满星后紧接着开了升级派对，或在弹窗轮到之前用掉一件道具：弹窗等锁整盘的那一段播完才弹，只弹一次。
    /// 星星还在飞时道具用不了，只提示稍后。
    /// </summary>
    private static void AssistPopupWaitsForPartyAndTools()
    {
        void Expect(Board board, StageCases.TimelineStage stage, string what)
        {
            Check.True(stage.Run != null && !board.Logic.CanOpenPanels, $"{what}：在播，锁住整盘");
            board.View.CompleteAll();
            board.Tick(3);
            Check.Equal((2, 0), (board.View.Data.Assist.Stars, board.View.AssistPopups), $"{what}：星星已落地，不弹");
            stage.Run.Complete();
            board.Tick(3);
            Check.Equal(1, board.View.AssistPopups, $"{what}：播完弹一次");
        }

        Board Filling(int extra)
        {
            var board = Open(OpenAssist(), 2, 4);
            Put(board, extra);
            Put(board, extra);
            board.Logic.DeliverOrder(0);
            board.View.CompleteAll();
            DeliverUntilTheStarFlies(board, 1);
            return board;
        }

        // 派对由拖动合成触发，规则与画面的衔接见 PartyPlanCases；这里只取它锁整盘、推迟可交付反馈的一段。
        var party = new StageCases.TimelineStage { LocksBoard = true, DelaysDeliverable = true };
        var merging = Filling(Produced);
        merging.View.Stage = party;
        Check.True(merging.Session.TrySubmit(MergeCommand.Drag(2, 3), out var rejection) && rejection == MergeRejection.None, "合成被接受");
        Expect(merging, party, "派对");

        var tool = new StageCases.TimelineStage { LocksBoard = true, DelaysDeliverable = true };
        var holding = Filling(Magnet);
        holding.Logic.LiftTool(2);
        Check.True(!holding.Logic.DropTool(3, 0), "星星在飞，道具用不了");
        Check.Equal("#51000809", holding.View.Tips[^1], "提示稍后");
        Put(holding, Plain);
        Put(holding, Plain);
        holding.View.Stage = tool;
        holding.Logic.LiftTool(2);
        Check.True(holding.Logic.DropTool(3, 0), "播完就能用");
        Expect(holding, tool, "道具");
    }

    /// <summary>礼盒发到棋盘的道具：发奖期间拿不起来，播完就能瞄准；礼盒的一段和道具的一段先后接上，棋盘与逻辑一致。</summary>
    private static void AssistGiftedToolWorksOnceItLands()
    {
        // 棋盘先放一枚磁铁和一对同款：首盒固定发磁铁，两枚叠放必定有效。
        var assist = new MergeAssistSettings(unlockDay: 1, firstTarget: 1, laterTarget: 1, firstMaterialCount: 1, fixedTools: [Magnet],
            toolWeights: [new(Magnet, 1)], laterCounts: [new(1, 1)], laterLevels: [new(1, 1)], dayClaimLimits: [], needMissingFromDay: 99);
        var board = Open(assist, 0, 2);
        foreach (int piece in new[] { Magnet, Produced, Produced })
            Put(board, piece);
        AddStars(board, 1);
        var gifts = new StageCases.TimelineStage { LocksBoard = true };
        board.View.Stage = gifts;
        board.Logic.TapAssist();
        int gifted = board.Session.Committed[^1].Events.Single(item => item.Kind == MergeEventKind.AssistGiftGiven && item.Piece == Magnet).Target;
        Check.Equal((3, 0), (gifted, board.View.Data.Cells[gifted].Piece), "道具发到第一个空格，落地前不显示");
        for (int index = 1; index < gifts.Run.Events.Count; index++)
            gifts.Run.Land(index);
        Check.Equal(Magnet, board.View.Data.Cells[gifted].Piece, "落地后显示");
        Check.True(!board.Logic.CanDrag(gifted) && !board.Logic.Tap(gifted), "整段没播完，拿不起来");

        var used = new StageCases.TimelineStage { LocksBoard = true, DelaysDeliverable = true };
        gifts.Run.Complete();
        board.View.Stage = used;
        Check.True(board.Logic.CanDrag(gifted), "播完就能拿");
        board.Logic.LiftTool(gifted);
        Check.True(board.Logic.DropTool(0, 0), "叠到另一枚磁铁上用掉");
        Check.True(used.Run != null && !board.Logic.CanOpenPanels, "道具的一段接上");
        used.Run.Complete();
        Check.True(board.Logic.Idle, "播完解锁");
        board.AssertShows(board.Session.State, "播完");
    }

    /// <summary>排期：第 i 件在起飞时刻加 i 个间隔起飞，落点越低飞得越久（有上限），落到棋盘的道具闪光更久；两组时刻各算一次。</summary>
    private static void AssistGiftsAreScheduledFromTheConfig()
    {
        // 首盒发道具和一件材料：棋盘只剩一格时，道具落格、材料入仓。
        var board = new Board(Build(1, "0E", assist: OpenAssist()));
        AddStars(board, 2);
        Check.True(board.Logic.ClaimAssist(), "领取");
        var events = board.Session.Committed[^1].Events;

        void Expect(float launch, float interval, float flight, float far)
        {
            var times = new MergeAssistGiftTimes
            {
                Launch = launch, Interval = interval, Flight = flight, FlightFar = far, FarDistance = 1000, Settle = 0.3f, ToolSettle = 0.7f
            };
            MergeAssistGiftPlan Plan(float cellY) => new(times, board.Session.Rules, events, 200, cell => cell < 0 ? 700 : cellY);
            void Near(float expected, float actual, string what) => Check.True(Math.Abs(expected - actual) < 1e-4f, $"{what}：{expected}，实际 {actual}");

            var plan = Plan(5000);
            Check.Sequence([(0, Styler, true), (-1, Produced, false)], plan.Gifts.Select(gift => (gift.Cell, gift.Piece, gift.Tool)), "发放次序");
            Check.Sequence([1, 2], plan.Gifts.Select(gift => gift.Event), "对应的事件");
            Check.Equal(1, plan.Stored, "入仓件数");
            Near(launch, plan.Gifts[0].Launch, "第一件起飞");
            Near(launch + interval, plan.Gifts[1].Launch, "第二件起飞");
            Near(launch + flight + far, plan.Gifts[0].Land, "最远的一件多飞的时长有上限");
            Near(launch + interval + flight + far / 2, plan.Gifts[1].Land, "落点低一半，多飞一半");
            Near(Math.Max(plan.Gifts[0].Land + 0.7f, plan.Gifts[1].Land + 0.3f), plan.End, "结束");
            Near(launch + flight, Plan(100).Gifts[0].Land, "落点比礼盒高时不多飞");
        }
        Expect(2.73f, 0.16f, 0.58f, 0.09f);
        Expect(1f, 0.5f, 0.3f, 0.2f);
    }

    /// <summary>
    /// 发奖期间整盘锁定。落一件，棋盘、订单的已有数量和临时奖励仓才各加一件，最后一件缺的落地时订单才刚变为可交付；
    /// 中途跳到终态时直接是最新值，可交付不再补播。
    /// </summary>
    private static void AssistGiftsCountWhenTheyLand()
    {
        // 订单要两件 5。发射器占一格，首盒（道具和发射器那条链的一件）占两格；第二盒发道具和三件 5，剩三格，最后一件入仓。
        Board Claimed(out StageCases.TimelineStage stage)
        {
            var assist = new MergeAssistSettings(unlockDay: 1, firstTarget: 1, laterTarget: 1, firstMaterialCount: 1, fixedTools: [Styler, Styler],
                toolWeights: [new(Styler, 1)], laterCounts: [new(3, 1)], laterLevels: [new(1, 1)], dayClaimLimits: [], needMissingFromDay: 99);
            var board = new Board(Build(6, $"{Emitter}N 0E 0E 0E 0E 0E", orders: [new MergeOrder(101, [new(Plain, 2)], [])],
                days: [new MergeDay(1, [Gold(1)], [101])], assist: assist));
            AddStars(board, 1);
            board.Logic.TapAssist();
            AddStars(board, 1);
            board.View.Stage = stage = new StageCases.TimelineStage { LocksBoard = true };
            board.Logic.TapAssist();
            Check.Equal(2, board.Session.State.AssistBoxes, "领到第二盒");
            return board;
        }

        void Shows(Board board, int pieces, int owned, int depot, bool deliverable, string what)
        {
            var data = board.View.Data;
            Check.Equal(3 + pieces, data.Cells.Count(cell => cell.Piece != 0), $"{what}：棋盘件数");
            Check.Equal((owned, deliverable), (data.Orders.Single().Owned.Single(), data.Orders.Single().Deliverable), $"{what}：订单");
            Check.Equal(depot, data.DepotCount, $"{what}：临时奖励仓");
        }

        var board = Claimed(out var stage);
        Shows(board, 0, 0, 0, false, "开盒");
        board.Logic.TapAssist();
        Check.True(!board.View.Data.CanInteract && !board.Logic.CanOpenPanels && board.View.AssistPopups == 0, "整盘锁定");
        stage.Run.Land(1);
        Shows(board, 1, 0, 0, false, "道具落地");
        stage.Run.Land(2);
        Shows(board, 2, 1, 0, false, "第一件 5 落地");
        Check.Equal(0, board.View.BecameDeliverable.Count, "还没凑齐");
        stage.Run.Land(3);
        Shows(board, 3, 2, 0, true, "第二件 5 落地");
        Check.Sequence([101], board.View.BecameDeliverable, "刚变为可交付");
        stage.Run.Land(4);
        Shows(board, 3, 2, 1, true, "入仓件落地");
        stage.Run.Complete();
        Check.True(board.Logic.Idle && board.View.Data.CanInteract, "播完解锁");
        board.AssertShows(board.Session.State, "播完");
        Check.Sequence([101], board.View.BecameDeliverable, "可交付只播一次");

        board = Claimed(out stage);
        stage.Run.Land(1);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Shows(board, 3, 2, 1, true, "跳到终态");
        Check.Equal(0, board.View.BecameDeliverable.Count, "可交付不补播");
        Check.True(stage.Run.Token.IsCancellationRequested && board.Logic.Idle, "整段作废");
    }

    private static void AddStars(Board board, int count)
    {
        board.View.CompleteAll();
        Check.True(board.Session.TrySubmit(MergeCommand.GmAddAssistStars(count), out var rejection) && rejection == MergeRejection.None,
            $"GM 加 {count} 颗星（{rejection}）");
        board.View.CompleteAll();
    }

    private static void Put(Board board, int piece)
    {
        board.View.CompleteAll();
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, piece, 0), out _), $"GM 放 {piece}");
        board.View.CompleteAll();
    }
}
