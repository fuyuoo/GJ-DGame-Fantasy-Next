using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 领日奖励的表现时机（spec #167 Q6–Q8，取代原 <c>BoardStaysModalUntilTheDayAdvanceLands</c>）：领取后先只播换天（奖励弹窗）；
/// 界面对换天调 land 即放行，同一次调用里起播其余全部事件（日奖励收益、经营日遮罩），各自落地时各自兑现或显示；
/// 换天与其余事件全部播完后请求新一天弹窗（spec #216），界面回报完成时换天的显示变化（经营日、新一天订单与入场、解除模态）才生效，
/// 整个过程整盘不可操作。
/// </summary>
internal static class DayClaimCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ScheduleRequiresPhotoConfirmation), ScheduleRequiresPhotoConfirmation),
        (nameof(StarBoardDataFollowsTheDay), StarBoardDataFollowsTheDay),
        (nameof(ClaimReleasesRewardsAndMasksTogether), ClaimReleasesRewardsAndMasksTogether),
        (nameof(ClaimRewardsLandOneByOne), ClaimRewardsLandOneByOne),
        (nameof(NewDayPlaysAfterTheWholeClaim), NewDayPlaysAfterTheWholeClaim),
        (nameof(DayAdvanceShowsAfterTheNewDayPopup), DayAdvanceShowsAfterTheNewDayPopup),
        (nameof(NewDayFailureStillAdvancesTheDay), NewDayFailureStillAdvancesTheDay),
        (nameof(InterruptingTheNewDayPopupShowsTheNextDay), InterruptingTheNewDayPopupShowsTheNextDay),
        (nameof(RestoringDuringTheNewDayPopupShowsTheRestoredDay), RestoringDuringTheNewDayPopupShowsTheRestoredDay),
        (nameof(ClosedWithoutReleaseStillPlaysTheRest), ClosedWithoutReleaseStillPlaysTheRest),
        (nameof(SkippingMidClaimShowsTheNextDay), SkippingMidClaimShowsTheNextDay),
        (nameof(RestoringMidClaimShowsTheRestoredDay), RestoringMidClaimShowsTheRestoredDay),
        (nameof(TappingTheProgressCardDependsOnItsState), TappingTheProgressCardDependsOnItsState),
        (nameof(RestoringBeforeTheClaimShowsClaimableAgain), RestoringBeforeTheClaimShowsClaimableAgain),
        (nameof(FinalDayClaimEndsWithoutANewDay), FinalDayClaimEndsWithoutANewDay)
    ];

    /// <summary>
    /// 最后一个配置日，没有日程和有日程各一组：领取后先只播“全部完成”、整盘不可操作；放行即显示已完结，两条奖励各自落地时到账；
    /// 播完不请求新一天弹窗，经营日不变、棋盘可操作，进度卡是已完结而不是日程入口，点它打开进度弹窗；有日程时相册可以打开。
    /// 播完后请求界面收尾（打开相册）一次。领取表现中途恢复到同一状态的快照，直接显示已完结，不再收尾。
    /// </summary>
    private static void FinalDayClaimEndsWithoutANewDay()
    {
        foreach (bool scheduled in new[] { false, true })
        {
            string what = scheduled ? "有日程" : "没有日程";
            foreach (bool restored in new[] { false, true })
            {
                var board = new Board(Build(3, "5N 5N 0E 0E 0E 0E", orders: [new(DayOrder, [new(Plain, 1)], [])],
                    days: [new(1, [new(RewardType.Diamond, 0, DayDiamond), Gold(9)], [DayOrder])],
                    schedules: scheduled ? [new MergeSchedule(82, 1, [2, 4])] : []));
                var data = board.View.Data;
                board.Logic.DeliverOrder(0);
                board.View.CompleteAll();
                if (scheduled)
                {
                    Check.Equal(MergeProgressCard.Schedule, data.ProgressCard, $"{what}：做完后是日程入口");
                    Check.True(board.Logic.Photograph(1, 4), $"{what}：拍照");
                    board.View.CompleteAll();
                    Check.True(board.Logic.ClaimSchedule(), $"{what}：领取");
                }
                else
                {
                    board.Logic.TapProgressCard();
                }
                Check.True(board.Session.State.AllDaysCompleted, $"{what}：逻辑立即全部完成");
                Check.Sequence([MergeEventKind.AllDaysCompleted], board.View.Pending.Select(play => play.Event.Kind),
                    $"{what}：领取后只有全部完成在播");
                Check.Equal(MergeProgressCard.Claiming, data.ProgressCard, $"{what}：放行前领取中");
                Check.True(!data.CanInteract, $"{what}：放行前整盘不可操作");

                int diamond = data.Diamond, gold = data.Gold;
                board.View.Pending.Single().Land();
                Check.Equal(MergeProgressCard.Finished, data.ProgressCard, $"{what}：放行即已完结");
                Check.True(!data.CanInteract && data.Diamond == diamond && data.Gold == gold, $"{what}：奖励落地前没有到账");
                GainPlay(board, RewardType.Diamond).Land();
                Check.True(data.Diamond == diamond + DayDiamond && data.Gold == gold, $"{what}：钻石落地时到账，金币还没有");
                Check.Equal(0, board.View.Finales.Count, $"{what}：金币还没落地，不收尾");
                if (restored)
                    board.Session.Restore(board.Session.Game.Clone());
                board.View.CompleteAll();

                Check.Equal(0, board.View.NewDays.Count, $"{what}：不请求新一天弹窗");
                Check.Sequence(restored ? [] : [(1, true)], board.View.Finales, $"{what}：全部播完、棋盘可操作后收尾一次，被打断不收尾");
                board.AssertShows(board.Session.State, $"{what}：播完");
                board.AssertProgress(MergeProgressCard.Finished, 1, 1, $"{what}：播完");
                Check.True(data.Day == 1 && data.CanInteract && board.Logic.Idle, $"{what}：经营日不变，棋盘可操作");
                Check.Equal(scheduled, board.View.Data.CanOpenAlbum, $"{what}：唯一的照片是最后一天的，领取后就能看相册");
                board.Logic.TapProgressCard();
                Check.True(board.View.ProgressPopups == 1 && board.View.SchedulesOpened == 0, $"{what}：点进度卡打开进度弹窗");
                Check.True(board.Logic.Drag(1, 2), $"{what}：拖拽被接受");
            }
        }
    }

    private static void ScheduleRequiresPhotoConfirmation()
    {
        var board = FirstDay([new MergeSchedule(82, 1, [2, 4])]);
        board.Logic.DeliverOrder(0);
        board.Logic.TapProgressCard();
        Check.Equal(0, board.View.SchedulesOpened, "最后一单落地前没有开演");
        board.View.CompleteAll();
        board.Logic.TapProgressCard();
        Check.Equal(1, board.View.SchedulesOpened, "完成后点进度卡开演");
        Check.Equal(false, board.Session.State.DayRewardReady, "不能直接领取");
        Check.Equal(true, board.Logic.Photograph(1, 4), "拍照");
        board.View.CompleteAll();
        board.Session.PendingCount = 1;
        Check.Equal(false, board.Logic.ClaimSchedule(), "等待快门确认");
        board.Session.PendingCount = 0;
        board.Logic.OnStateRestored(board.Session);
        Check.Equal(4, board.Session.State.Photos.Single().Choice, "纠正后取快照");
        Check.Equal(false, board.View.Data.CanOpenAlbum, "只有待领取的照片时没有相册入口");
        Check.Equal(true, board.Logic.ClaimSchedule(), "确认后可领取");
        Check.Equal(false, board.Logic.ClaimSchedule(), "连点不再领取");
        board.View.CompleteAll();
        Check.Equal(2, board.Session.State.Day, "只换一天");
        Check.Equal(1, board.Session.State.Photos.Count, "收藏只增加一次");
        Check.Equal(true, board.View.Data.CanOpenAlbum, "换天后照片已收藏");
    }

    /// <summary>
    /// 第 1 天有日程、第 2 天没有、第 3 天（最后一天）有：入口在订单落地后才出现、领取即收起；换景等放行，大厅曲领取时就跟到新一天；
    /// 拍下还没领取时入口接着照片、不算收藏；收藏过照片又没有未确认的操作才能开相册；全部完成后留在最后一天。
    /// </summary>
    private static void StarBoardDataFollowsTheDay()
    {
        const int first = 82, last = 84;
        var rules = Build(3, "5N 5N 5N 0E 0E 0E",
            orders: [new(101, [new(Plain, 1)], []), new(102, [new(Plain, 1)], []), new(103, [new(Plain, 1)], [])],
            days: [new(1, [Gold(1)], [101]), new(2, [Gold(1)], [102]), new(3, [Gold(1)], [103])],
            schedules: [new MergeSchedule(first, 1, [2, 4]), new MergeSchedule(last, 3, [2, 4])]);
        var board = new Board(rules);
        var data = board.View.Data;

        Shows("第 1 天开局", scenery: first, entry: 0, lobby: first);
        board.Logic.DeliverOrder(0);
        Shows("第 1 天订单还没落地", scenery: first, entry: 0, lobby: first);
        board.View.CompleteAll();
        Shows("第 1 天订单落地", scenery: first, entry: first, lobby: first);
        Check.True(board.Logic.Photograph(1, 4), "第 1 天拍照");
        board.View.CompleteAll();
        Shows("第 1 天待领取", scenery: first, entry: first, lobby: first, resumes: true);
        board.Session.Restore(board.Session.Game.Clone());
        Shows("待领取时恢复快照", scenery: first, entry: first, lobby: first, resumes: true);

        Check.True(board.Logic.ClaimSchedule(), "第 1 天领取");
        Shows("第 1 天领取、还没放行", scenery: first, entry: 0, lobby: 0, album: true);
        board.View.Pending.Single().Land();
        Shows("放行到没有日程的第 2 天", scenery: 0, entry: 0, lobby: 0, album: true);
        board.View.CompleteAll();
        Shows("第 2 天开局", scenery: 0, entry: 0, lobby: 0, album: true);
        board.Session.PendingCount = 1;
        board.Logic.OnBoardChanged(board.Session);
        Shows("有未确认的操作", scenery: 0, entry: 0, lobby: 0);
        board.Session.PendingCount = 0;
        board.Logic.OnBoardChanged(board.Session);
        Shows("全部确认", scenery: 0, entry: 0, lobby: 0, album: true);

        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.Equal(MergeProgressCard.Claimable, data.ProgressCard, "第 2 天直接领取，没有入口");
        Shows("第 2 天订单落地", scenery: 0, entry: 0, lobby: 0, album: true);
        board.Logic.TapProgressCard();
        Shows("第 2 天领取、还没放行", scenery: 0, entry: 0, lobby: last, album: true);
        board.View.Pending.Single().Land();
        Shows("放行到第 3 天", scenery: last, entry: 0, lobby: last, album: true);
        board.View.CompleteAll();

        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Shows("最后一天订单落地", scenery: last, entry: last, lobby: last, album: true);
        Check.True(board.Logic.Photograph(3, 2), "最后一天拍照");
        board.View.CompleteAll();
        Shows("最后一天待领取", scenery: last, entry: last, lobby: last, resumes: true, album: true);
        Check.True(board.Logic.ClaimSchedule(), "最后一天领取");
        board.View.CompleteAll();
        Shows("全部完成", scenery: last, entry: 0, lobby: last, album: true);

        // 界面在恢复后按入口判断要不要丢掉选到一半的日程：订单表现被打断也要当场显示入口。
        board = new Board(rules);
        data = board.View.Data;
        board.Logic.DeliverOrder(0);
        board.Session.Restore(board.Session.Game.Clone());
        Shows("订单还没落地时恢复快照", scenery: first, entry: first, lobby: first);

        void Shows(string what, int scenery, int entry, int lobby, bool resumes = false, bool album = false) =>
            Check.Equal((scenery, entry, lobby, resumes, album),
                (data.SceneryScheduleId, data.EntryScheduleId, data.LobbyScheduleId, data.EntryResumesPhoto, data.CanOpenAlbum),
                $"{what}：换景、入口、大厅曲、接着照片、能开相册");
    }

    private const int DayOrder = 101, NextOrder = 102;
    private const int DayDiamond = 4, DayPieces = 2, DayStamina = 6;
    // 格 1、2 是第 2 天解锁的经营日遮罩，格 3 第 3 天。交付后格 8 的 5 还在，格 4 空着。
    private const int MaskA = 1, MaskB = 2, LaterMask = 3, LeftoverPlain = 8, EmptyCell = 4;

    /// <summary>
    /// 4×3：5 在格 0、8，9 在格 9。第 1 天一单要 5×1，按等级算得 1 金币；日奖励 4 钻石、棋子 7×2、6 体力（三条收益）。
    /// 第 2 天（最后一个配置日）一单要 5×1。开局体力 50，日奖励的体力不碰上限。还没交付。
    /// </summary>
    private static Board FirstDay(MergeSchedule[]? schedules = null) =>
        new(Build(4, "5N 9D 9D 9D 0E 0E 0E 0E 5N 9N 0E 0E", Settings(initialStamina: 50),
            unlockDays: new() { [MaskA] = 2, [MaskB] = 2, [LaterMask] = 3 },
            orders: [new(DayOrder, [new(Plain, 1)], []), new(NextOrder, [new(Plain, 1)], [])],
            schedules: schedules, days:
            [
                new(1, [new(RewardType.Diamond, 0, DayDiamond), new(RewardType.Piece, Other, DayPieces),
                    new(RewardType.Stamina, 0, DayStamina)], [DayOrder]),
                new(2, [Gold(9)], [NextOrder])
            ]));

    /// <summary><see cref="FirstDay"/> 交付并播完后，停在进度卡可领取。</summary>
    private static Board ClaimableDay()
    {
        var board = FirstDay();
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.AssertProgress(MergeProgressCard.Claimable, 1, 1, "交付后进度卡可领取");
        return board;
    }

    /// <summary>点可领取的进度卡领取日奖励：返回领取前与领取后的逻辑状态，以及这次领取的事件。</summary>
    private static (IMergeQuery Ready, IMergeQuery Advanced, MergeEvent[] Events) Claim(Board board)
    {
        var ready = board.Session.State;
        board.Logic.TapProgressCard();
        var claim = board.Session.Committed[^1];
        Check.Equal(MergeCommandType.ClaimDayReward, claim.Command.Kind, "领取被接受");
        var advanced = board.Session.State;
        Check.Equal(2, advanced.Day, "领取时逻辑立即换天");
        Check.Sequence([false], advanced.OrderDone, "装入新一天的订单");
        Check.Equal(ready.Diamond + DayDiamond, advanced.Diamond, "日奖励的钻石取日奖励表");
        Check.Equal(ready.Stamina + DayStamina, advanced.Stamina, "日奖励的体力取日奖励表");
        Check.Equal(ready.RewardDepot.Count + DayPieces, advanced.RewardDepot.Count, "日奖励的棋子进临时奖励仓");
        Check.Equal(CellState.HalfMask, advanced.States[MaskA], "到解锁日的经营日遮罩变成格子状态表配置的下一状态");
        Check.Equal(CellState.HalfMask, advanced.States[MaskB], "同一天解锁的另一格也解开");
        Check.Equal(CellState.DayMask, advanced.States[LaterMask], "没到解锁日的经营日遮罩不变");
        return (ready, advanced, claim.Events);
    }

    private static FakePlayback PlayOf(Board board, Func<MergeEvent, bool> match, string what) =>
        board.View.Pending.SingleOrDefault(play => match(play.Event)) ?? throw new CheckFailed($"{what}不在播");

    private static FakePlayback GainPlay(Board board, RewardType type) =>
        PlayOf(board, item => item.Kind == MergeEventKind.ResourceChanged && item.ResourceType == type, $"{type} 收益");

    private static FakePlayback MaskPlay(Board board, int cell) =>
        PlayOf(board, item => item.Kind == MergeEventKind.CellStateChanged && item.Target == cell, $"格 {cell} 的遮罩");

    /// <summary>界面仍停在前一天：经营日、订单栏、两格遮罩是旧值，整盘不可操作，拖拽和点格子都不生效。</summary>
    private static void AssertStillThePreviousDay(Board board, string what)
    {
        var data = board.View.Data;
        Check.Equal(1, data.Day, $"{what}：顶栏还是前一天");
        Check.Equal(0, data.Orders.Count, $"{what}：不显示新一天的订单");
        Check.True(!data.CanInteract, $"{what}：整盘不可操作");
        int submitted = board.Session.Submitted.Count;
        int selected = data.Selected;
        board.Logic.Drag(LeftoverPlain, EmptyCell);
        board.Logic.Tap(LeftoverPlain);
        Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：拖拽不提交");
        Check.Equal(selected, board.View.Data.Selected, $"{what}：点格子不选中");
    }

    /// <summary>换天已经生效：显示等于逻辑状态，新一天的订单入场一次，棋盘恢复操作、拖拽被接受。</summary>
    private static void AssertTheNextDay(Board board, IMergeQuery advanced, string what)
    {
        var data = board.View.Data;
        board.AssertShows(advanced, what);
        Check.Sequence([NextOrder], data.Orders.Select(order => order.OrderId), $"{what}：显示新一天的订单");
        Check.Sequence([NextOrder], board.View.OrdersEntered, $"{what}：新一天的订单播放一次入场");
        Check.True(data.CanInteract && board.Logic.Idle, $"{what}：棋盘恢复操作");
        board.Logic.Drag(LeftoverPlain, EmptyCell);
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, $"{what}：拖拽被接受");
    }

    /// <summary>
    /// 领取后只有换天在播，界面停在前一天、进度卡是领取中；放行即切到已放行，同一次调用里全部收益与两格遮罩按事件顺序都开始播放，
    /// 经营日、订单栏、遮罩、钻石、体力、临时奖励仓仍是旧值，整盘不可操作。
    /// </summary>
    private static void ClaimReleasesRewardsAndMasksTogether()
    {
        var board = ClaimableDay();
        var data = board.View.Data;
        var (ready, _, events) = Claim(board);
        Check.Sequence([MergeEventKind.DayAdvanced], board.View.Pending.Select(play => play.Event.Kind), "领取后只有换天在播");
        AssertStillThePreviousDay(board, "放行前");
        Check.Equal(MergeProgressCard.Claiming, data.ProgressCard, "放行前（弹窗还没点领取）进度卡是领取中");

        int plays = board.View.Plays.Count;
        board.View.Pending.Single().Land();
        Check.Equal(MergeProgressCard.Released, data.ProgressCard, "放行即切到已放行（来源点领取即收起完成长条）");
        Check.Sequence(events, board.View.Plays.Skip(plays - 1).Select(play => play.Event),
            "放行的同一次调用里其余事件按事件顺序全部开始");
        Check.Sequence([MergeEventKind.DayAdvanced, MergeEventKind.ResourceChanged, MergeEventKind.RewardStored,
                MergeEventKind.ResourceChanged, MergeEventKind.CellStateChanged, MergeEventKind.CellStateChanged],
            board.View.Pending.Select(play => play.Event.Kind), "换天、三条收益与两格遮罩同时在播");

        AssertStillThePreviousDay(board, "放行后");
        Check.Equal(CellState.DayMask, data.Cells[MaskA].State, "放行后遮罩还盖着");
        Check.Equal(CellState.DayMask, data.Cells[MaskB].State, "放行后另一格遮罩还盖着");
        Check.Equal(ready.Diamond, data.Diamond, "放行后钻石还没入账显示");
        Check.Equal(ready.Stamina, data.Stamina, "放行后体力还没入账显示");
        Check.Equal(ready.RewardDepot.Count, data.DepotCount, "放行后临时奖励仓还没加");
    }

    /// <summary>
    /// 放行后收益与遮罩同时在播：每条收益在自己落地（中途落地或播完）时兑现，每格遮罩在自己落地时显示为半遮罩，
    /// 没落地的不变；全部落地前换天不生效。
    /// </summary>
    private static void ClaimRewardsLandOneByOne()
    {
        var board = ClaimableDay();
        var data = board.View.Data;
        var (ready, advanced, _) = Claim(board);
        board.View.Pending.Single().Land();
        var diamond = GainPlay(board, RewardType.Diamond);
        var stamina = GainPlay(board, RewardType.Stamina);
        var stored = PlayOf(board, item => item.Kind == MergeEventKind.RewardStored, "棋子入仓");
        var maskA = MaskPlay(board, MaskA);
        var maskB = MaskPlay(board, MaskB);

        diamond.Land();
        Check.Equal(advanced.Diamond, data.Diamond, "钻石落地后入账");
        Check.Equal(ready.Stamina, data.Stamina, "钻石落地时体力不变");
        Check.Equal(ready.RewardDepot.Count, data.DepotCount, "钻石落地时临时奖励仓不变");
        Check.Equal(CellState.DayMask, data.Cells[MaskA].State, "钻石落地时遮罩不变");

        maskA.Land();
        Check.Equal(CellState.HalfMask, data.Cells[MaskA].State, "这格遮罩落地后显示为半遮罩");
        Check.Equal(CellState.DayMask, data.Cells[MaskB].State, "另一格遮罩没落地，不变");
        Check.Equal(CellState.DayMask, data.Cells[LaterMask].State, "没到解锁日的遮罩不变");
        Check.Equal(ready.Stamina, data.Stamina, "遮罩落地时体力不变");

        stored.Complete();
        Check.Equal(ready.RewardDepot.Count + DayPieces, data.DepotCount, "入仓播完时落地，临时奖励仓加上日奖励的棋子");
        Check.Equal(ready.Stamina, data.Stamina, "入仓落地时体力不变");

        maskB.Complete();
        Check.Equal(CellState.HalfMask, data.Cells[MaskB].State, "另一格遮罩播完时落地");
        Check.Equal(ready.Stamina, data.Stamina, "遮罩落地时体力不变");

        stamina.Land();
        Check.Equal(advanced.Stamina, data.Stamina, "体力落地后入账");
        AssertStillThePreviousDay(board, "收益和遮罩都落地、表现没播完");
    }

    /// <summary>放行并播完领取的全部表现（奖励弹窗、收益、遮罩），返回随之而来的那一次新一天弹窗请求。</summary>
    private static FakeNewDay PlayUntilTheNewDay(Board board)
    {
        board.View.Pending.First().Land();
        while (board.View.Pending.FirstOrDefault() is { } play)
            play.Complete();
        return board.View.PendingNewDays.Single();
    }

    /// <summary>
    /// 奖励弹窗关闭在先、在后两种顺序：奖励飞行、遮罩翻开、奖励弹窗关闭全部完成之前都不请求新一天弹窗；
    /// 最后一条完成的同一次调用里请求一次，带旧天数与新天数。
    /// </summary>
    private static void NewDayPlaysAfterTheWholeClaim()
    {
        foreach (bool popupFirst in new[] { true, false })
        {
            string what = popupFirst ? "奖励弹窗先关" : "奖励弹窗最后关";
            var board = ClaimableDay();
            Claim(board);
            var dayAdvance = board.View.Pending.Single();
            dayAdvance.Land();
            Check.Equal(0, board.View.NewDays.Count, $"{what}：放行时不请求新一天弹窗");
            var order = board.View.Pending.Where(play => play != dayAdvance).ToList();
            if (popupFirst)
                order.Insert(0, dayAdvance);
            else
                order.Add(dayAdvance);
            foreach (var play in order.SkipLast(1))
            {
                play.Complete();
                Check.Equal(0, board.View.NewDays.Count, $"{what}：{play.Event.Kind} 播完、还有没播完的，不请求");
            }
            order[^1].Complete();
            var request = board.View.NewDays.Single();
            Check.True(request is { OldDay: 1, NewDay: 2, Completed: false }, $"{what}：全部播完后请求一次，从第 1 天翻到第 2 天");
        }
    }

    /// <summary>
    /// 取代原 <c>DayAdvanceShowsAfterTheWholeClaim</c>：领取表现全部播完、新一天弹窗播放期间，经营日、订单栏仍是旧值、整盘模态，
    /// 进度卡已是新一天；界面回报完成才显示新一天、新订单入场、恢复操作。
    /// </summary>
    private static void DayAdvanceShowsAfterTheNewDayPopup()
    {
        var board = ClaimableDay();
        var data = board.View.Data;
        var (_, advanced, _) = Claim(board);
        var request = PlayUntilTheNewDay(board);
        Check.Equal(advanced.Diamond, data.Diamond, "新一天弹窗播放时日奖励已入账");
        Check.Equal(CellState.HalfMask, data.Cells[MaskA].State, "新一天弹窗播放时遮罩已解开");
        Check.Equal(MergeProgressCard.Released, data.ProgressCard, "新一天弹窗播放时进度卡仍是已放行（新一天）");
        Check.True(!board.Logic.Idle, "新一天弹窗播放时棋盘不空闲");
        AssertStillThePreviousDay(board, "新一天弹窗还没结束");

        request.Complete();
        AssertTheNextDay(board, advanced, "新一天弹窗结束后");
        Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, "新一天弹窗结束后进度卡是新一天的进行中");
    }

    /// <summary>
    /// 新一天弹窗打开失败或播放出错：界面在请求的同一次调用里直接回报完成，换天照样生效；重复回报被忽略。
    /// </summary>
    private static void NewDayFailureStillAdvancesTheDay()
    {
        var board = ClaimableDay();
        var (_, advanced, _) = Claim(board);
        board.View.Pending.Single().Land();
        while (board.View.Pending.Skip(1).Any())
            board.View.Pending.First().Complete();
        // 失败的界面在请求里同步回报完成。
        board.View.CompletesAtOnce = true;
        board.View.Pending.Single().Complete();
        board.View.CompletesAtOnce = false;
        var request = board.View.NewDays.Single();
        Check.True(request.Completed, "请求时已直接回报完成");
        AssertTheNextDay(board, advanced, "直接回报完成后");

        int renders = board.View.Renders;
        request.Complete();
        Check.Equal(renders, board.View.Renders, "重复回报不重新显示");
        Check.Sequence([NextOrder], board.View.OrdersEntered, "重复回报不再播入场");
    }

    /// <summary>
    /// 新一天弹窗播放中跳到终态（关页、切后台）：补间直接完成，显示等于逻辑状态（新一天），不播入场、可以操作；
    /// 迟到的完成回报被忽略，也不再请求。
    /// </summary>
    private static void InterruptingTheNewDayPopupShowsTheNextDay()
    {
        var board = ClaimableDay();
        var data = board.View.Data;
        var (_, advanced, _) = Claim(board);
        var request = PlayUntilTheNewDay(board);

        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.Equal(1, board.View.CompletedAnimations, "补间直接完成");
        Check.True(board.Logic.Idle && data.CanInteract, "跳到终态后没有任务、可以操作");
        board.AssertShows(advanced, "跳到终态后");
        Check.Sequence([NextOrder], data.Orders.Select(order => order.OrderId), "跳到终态后显示新一天的订单");
        Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, "跳到终态后进度卡是新一天的进行中");

        int renders = board.View.Renders;
        request.Complete();
        Check.Equal(renders, board.View.Renders, "迟到的回报不重新显示");
        Check.Sequence([], board.View.OrdersEntered, "跳到终态与迟到的回报都不播入场");
        Check.Equal(1, board.View.NewDays.Count, "不再请求新一天弹窗");
        board.AssertShows(advanced, "迟到的回报之后");
    }

    /// <summary>
    /// 新一天弹窗播放中快照恢复：(a) 恢复回领取之前（积压被丢弃）：回到前一天、进度卡重新可领取，可以再领并再走一遍新一天弹窗；
    /// (b) 恢复到含领取的快照：直接是新一天、不播入场。两种情况迟到的完成回报都被忽略。
    /// </summary>
    private static void RestoringDuringTheNewDayPopupShowsTheRestoredDay()
    {
        foreach (bool replay in new[] { true, false })
        {
            string what = replay ? "恢复回领取之前" : "恢复到含领取";
            var board = ClaimableDay();
            var data = board.View.Data;
            var beforeClaim = board.Session.Game.Clone();
            var (ready, advanced, _) = Claim(board);
            var request = PlayUntilTheNewDay(board);

            board.Session.NeedsReplay = replay;
            board.Session.Restore(replay ? beforeClaim : board.Session.Game.Clone());
            var restored = replay ? ready : advanced;
            Check.True(board.Logic.Idle && data.CanInteract, $"{what}：没有任务、解除模态");
            board.AssertShows(restored, $"{what}后");
            Check.Equal(replay ? MergeProgressCard.Claimable : MergeProgressCard.InProgress, data.ProgressCard,
                $"{what}：进度卡按恢复后的状态");

            int renders = board.View.Renders;
            request.Complete();
            Check.Equal(renders, board.View.Renders, $"{what}：迟到的回报不重新显示");
            Check.Sequence([], board.View.OrdersEntered, $"{what}：不播入场");
            board.AssertShows(restored, $"{what}：迟到的回报之后");

            if (replay)
            {
                Claim(board);
                var again = PlayUntilTheNewDay(board);
                Check.True(again is { OldDay: 1, NewDay: 2 }, $"{what}：再领一次又请求新一天弹窗");
                again.Complete();
                AssertTheNextDay(board, board.Session.State, $"{what}：再领一次、新一天弹窗结束后");
            }
        }
    }

    /// <summary>换天的表现没放行就播完（弹窗被关）：视为放行加播完，其余事件在这次调用里照常起播，全部播完后换天生效。</summary>
    private static void ClosedWithoutReleaseStillPlaysTheRest()
    {
        var board = ClaimableDay();
        var data = board.View.Data;
        var (ready, advanced, events) = Claim(board);
        int plays = board.View.Plays.Count;
        board.View.Pending.Single().Complete();
        Check.Sequence(events.Skip(1), board.View.Plays.Skip(plays).Select(play => play.Event),
            "换天播完的同一次调用里其余事件按事件顺序全部开始");
        Check.Equal(events.Length - 1, board.View.Pending.Count(), "其余事件都在播");
        Check.Equal(MergeProgressCard.Released, data.ProgressCard, "没放行就关窗也视为放行：进度卡已放行");
        Check.Equal(ready.Diamond, data.Diamond, "其余事件落地前钻石不变");
        AssertStillThePreviousDay(board, "其余事件还在播");

        board.View.CompleteAll();
        AssertTheNextDay(board, advanced, "全部播完后");
    }

    /// <summary>
    /// 放行后、部分收益落地时跳到终态（关页、切后台）：任务丢弃、补间直接完成，显示等于逻辑状态（新一天、订单、遮罩、资源），
    /// 跳到终态不播入场；之后旧表现的落地与完成回调一律忽略。
    /// </summary>
    private static void SkippingMidClaimShowsTheNextDay()
    {
        var board = ClaimableDay();
        var data = board.View.Data;
        var (_, advanced, _) = Claim(board);
        board.View.Pending.Single().Land();
        GainPlay(board, RewardType.Diamond).Land();
        MaskPlay(board, MaskA).Complete();
        var stale = board.View.Pending.ToArray();

        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.Equal(1, board.View.CompletedAnimations, "补间直接完成");
        Check.True(board.Logic.Idle && data.CanInteract, "跳到终态后没有任务、可以操作");
        board.AssertShows(advanced, "跳到终态后");
        Check.Sequence([NextOrder], data.Orders.Select(order => order.OrderId), "跳到终态后显示新一天的订单");
        Check.Sequence([], board.View.OrdersEntered, "跳到终态不播入场");

        int renders = board.View.Renders;
        foreach (var play in stale)
        {
            play.Land();
            play.Complete();
        }
        Check.Equal(renders, board.View.Renders, "旧表现的回调不重新显示");
        Check.True(board.Logic.Idle, "旧回调不产生任务");
        board.AssertShows(advanced, "旧回调之后");
    }

    /// <summary>
    /// 放行后、部分收益落地时快照恢复（重连后有分歧，打断领取表现）：(a) 恢复到含领取的快照（补发已确认）：补间直接完成，
    /// 显示新一天（订单、遮罩、资源）、不播入场、解除模态，说明栏是恢复提示；(b) 恢复到领取前的快照（积压被丢弃、需要重放）：
    /// 回到前一天，进度卡重新可领取、可以再领，说明栏是需要重放的恢复提示。两种情况之后旧表现的落地与完成回调一律忽略。
    /// </summary>
    private static void RestoringMidClaimShowsTheRestoredDay()
    {
        foreach (bool replay in new[] { false, true })
        {
            string what = replay ? "恢复到领取前" : "恢复到含领取";
            var board = ClaimableDay();
            var data = board.View.Data;
            var beforeClaim = board.Session.Game.Clone();
            var (ready, advanced, _) = Claim(board);
            board.View.Pending.Single().Land();
            GainPlay(board, RewardType.Diamond).Land();
            var stale = board.View.Pending.ToArray();

            board.Session.NeedsReplay = replay;
            board.Session.Restore(replay ? beforeClaim : board.Session.Game.Clone());
            var restored = replay ? ready : advanced;
            Check.Equal(1, board.View.CompletedAnimations, $"{what}：补间直接完成（弹窗被关）");
            Check.True(board.Logic.Idle && data.CanInteract, $"{what}：没有任务、解除模态");
            board.AssertShows(restored, $"{what}后");
            Check.Equal(replay ? SubmitEntryCases.TextRestoredReplay : SubmitEntryCases.TextRestored, data.Description,
                $"{what}：说明栏是对应的恢复提示");
            if (replay)
            {
                Check.Equal(0, data.Orders.Count, $"{what}：订单栏是前一天的（已交付完）");
                Check.Equal(MergeProgressCard.Claimable, data.ProgressCard, $"{what}：进度卡重新可领取");
            }
            else
            {
                Check.Sequence([NextOrder], data.Orders.Select(order => order.OrderId), $"{what}：显示新一天的订单");
                Check.Sequence([], board.View.OrdersEntered, $"{what}：不播入场");
                Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, $"{what}：进度卡是新一天的进行中");
            }

            int renders = board.View.Renders;
            foreach (var play in stale)
            {
                play.Land();
                play.Complete();
            }
            Check.Equal(renders, board.View.Renders, $"{what}：旧表现的回调不重新显示");
            Check.True(board.Logic.Idle, $"{what}：旧回调不产生任务");
            board.AssertShows(restored, $"{what}：旧回调之后");

            if (replay)
            {
                Claim(board);
                board.View.CompleteAll();
                Check.Equal(2, data.Day, $"{what}：再领一次后换天");
            }
        }
    }

    /// <summary>
    /// 进度卡在进行中与已完结时打开进度弹窗，可领取时提交领取并进入整盘模态，不可提交时无效。
    /// 头像星标只打开进度弹窗。领取中、已放行时两个入口都无效。
    /// </summary>
    private static void TappingTheProgressCardDependsOnItsState()
    {
        var board = FirstDay();
        var data = board.View.Data;
        var view = board.View;
        Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, "开局进行中");
        board.Logic.TapProgressCard();
        Check.Equal(1, view.ProgressPopups, "进行中：点进度卡打开进度弹窗");
        board.Logic.TapDay();
        Check.Equal(2, view.ProgressPopups, "点头像星标打开进度弹窗");
        board.Session.CanSubmit = false;
        board.Logic.TapProgressCard();
        Check.Equal(3, view.ProgressPopups, "不可提交时进行中照常打开进度弹窗");
        board.Session.CanSubmit = true;
        Check.Equal(0, board.Session.Submitted.Count, "进行中点进度卡不提交");

        board.Logic.DeliverOrder(0);
        view.CompleteAll();
        Check.Equal(MergeProgressCard.Claimable, data.ProgressCard, "交付后可领取");
        int submitted = board.Session.Submitted.Count;
        board.Session.CanSubmit = false;
        board.Logic.TapProgressCard();
        Check.Equal(submitted, board.Session.Submitted.Count, "不可提交时点可领取的进度卡不提交");
        Check.Equal(3, view.ProgressPopups, "不可提交时点可领取的进度卡也不打开进度弹窗");
        board.Session.CanSubmit = true;
        board.Logic.TapDay();
        Check.Equal(4, view.ProgressPopups, "可领取时点头像星标打开进度弹窗");
        Check.Equal(submitted, board.Session.Submitted.Count, "点头像星标不领取奖励");

        board.Logic.TapProgressCard();
        Check.Equal(MergeCommandType.ClaimDayReward, board.Session.Committed[^1].Command.Kind, "可领取：点进度卡提交领取");
        Check.True(!data.CanInteract, "提交领取后整盘模态");
        Check.Equal(MergeProgressCard.Claiming, data.ProgressCard, "领取中");
        AssertTapsIgnored(board, "领取中");

        view.Pending.Single().Land();
        Check.Equal(MergeProgressCard.Released, data.ProgressCard, "已放行");
        AssertTapsIgnored(board, "已放行");

        view.CompleteAll();
        Check.Equal(MergeProgressCard.InProgress, data.ProgressCard, "换天生效后新一天进行中");
        board.Logic.DeliverOrder(0);
        view.CompleteAll();
        Check.Equal(MergeProgressCard.Claimable, data.ProgressCard, "最后一个配置日做完后可领取");
        board.Logic.TapProgressCard();
        view.CompleteAll();
        Check.Equal(MergeProgressCard.Finished, data.ProgressCard, "最后一个配置日领取后已完结");
        submitted = board.Session.Submitted.Count;
        board.Session.CanSubmit = false;
        board.Logic.TapProgressCard();
        Check.Equal(5, view.ProgressPopups, "已完结：点进度卡打开进度弹窗（不可提交时照常）");
        Check.Equal(submitted, board.Session.Submitted.Count, "已完结：点进度卡不提交");
    }

    /// <summary>点进度卡和头像星标都不提交、不打开进度弹窗。</summary>
    private static void AssertTapsIgnored(Board board, string what)
    {
        int popups = board.View.ProgressPopups;
        int submitted = board.Session.Submitted.Count;
        board.Logic.TapProgressCard();
        board.Logic.TapDay();
        Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：点进度卡不提交");
        Check.Equal(popups, board.View.ProgressPopups, $"{what}：点进度卡和头像星标都不打开进度弹窗");
    }

    /// <summary>
    /// 领取中、已放行时恢复到领取前（有分歧的快照恢复、服务器纠正丢掉领取）：进度卡按逻辑状态重新可领取（满进度），点它可以再领；
    /// 恢复到交付前则回到进行中。
    /// </summary>
    private static void RestoringBeforeTheClaimShowsClaimableAgain()
    {
        foreach (bool released in new[] { false, true })
        {
            string what = released ? "已放行时恢复" : "领取中恢复";
            var board = ClaimableDay();
            var data = board.View.Data;
            var beforeClaim = board.Session.Game.Clone();
            Claim(board);
            if (released)
                board.View.Pending.Single().Land();
            Check.Equal(released ? MergeProgressCard.Released : MergeProgressCard.Claiming, data.ProgressCard, $"{what}前");

            board.Session.Restore(beforeClaim.Clone());
            board.AssertProgress(MergeProgressCard.Claimable, 1, 1, $"{what}到领取前");
            Check.Equal(1, data.Day, $"{what}：经营日回到前一天");
            Claim(board);
            Check.Equal(MergeProgressCard.Claiming, data.ProgressCard, $"{what}：再点进度卡可以领取");
        }

        var day = FirstDay();
        var beforeDelivery = day.Session.Game.Clone();
        day.Logic.DeliverOrder(0);
        day.View.CompleteAll();
        Claim(day);
        day.Session.Restore(beforeDelivery);
        day.AssertProgress(MergeProgressCard.InProgress, 0, 1, "恢复到交付前回到进行中");
    }
}
