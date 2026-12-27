using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 棋盘引导（spec #570、票 #573～#575）：按棋盘状态给出“当前这句”和手指提示，开局教学只接受教学的一对，记录按账号隔离。
/// 用例只经界面逻辑断言现在显示哪一句（编号、文本 ID、高亮目标）和提交了哪些指令；配置是受控值。
/// 对应关系：开局三步 61→62→63，手提衣箱 64（手动发射器，产出 5），帽子 5（合成 6）和 1（合成 2）；
/// 第 2 天见 <see cref="SecondDayGuide"/>，化妆品见 <see cref="Parameters"/>。
/// </summary>
internal static partial class BoardGuideCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardGuideOpeningOnlyAcceptsTheTaughtPair), BoardGuideOpeningOnlyAcceptsTheTaughtPair),
        (nameof(BoardGuideOpeningBlocksTakingOutAndUndo), BoardGuideOpeningBlocksTakingOutAndUndo),
        (nameof(BoardGuideOpeningBlocksTools), BoardGuideOpeningBlocksTools),
        (nameof(BoardGuideSwitchTurnsEverythingOff), BoardGuideSwitchTurnsEverythingOff),
        (nameof(BoardGuideOpeningRestrictsWhileAnimationsPlay), BoardGuideOpeningRestrictsWhileAnimationsPlay),
        (nameof(BoardGuideOpeningBlocksTheButterfly), BoardGuideOpeningBlocksTheButterfly),
        (nameof(BoardGuideOpeningAcceptsTapsAndReversedDrags), BoardGuideOpeningAcceptsTapsAndReversedDrags),
        (nameof(BoardGuideOpeningIgnoresHoldingAnEmitter), BoardGuideOpeningIgnoresHoldingAnEmitter),
        (nameof(BoardGuideGesturesAreUnchangedAfterTheFirstDay), BoardGuideGesturesAreUnchangedAfterTheFirstDay),
        (nameof(BoardGuideFollowsTheFirstDay), BoardGuideFollowsTheFirstDay),
        (nameof(BoardGuideJumpsAheadWhenAStepIsAlreadyDone), BoardGuideJumpsAheadWhenAStepIsAlreadyDone),
        (nameof(BoardGuidePicksTheHatPairToTeach), BoardGuidePicksTheHatPairToTeach),
        (nameof(BoardGuideSuitcaseNeedsStaminaSpaceAndCharge), BoardGuideSuitcaseNeedsStaminaSpaceAndCharge),
        (nameof(BoardGuideFirstOrderTipLastsTheConfiguredSeconds), BoardGuideFirstOrderTipLastsTheConfiguredSeconds),
        (nameof(BoardGuideStaysHiddenWhileTheBoardIsBusy), BoardGuideStaysHiddenWhileTheBoardIsBusy),
        (nameof(BoardGuideRecordsStayWithTheAccount), BoardGuideRecordsStayWithTheAccount),
        (nameof(BoardGuideSubmitsNoCommands), BoardGuideSubmitsNoCommands),
        (nameof(BoardGuideAttractsOnlyTheTaughtPairOrNothing), BoardGuideAttractsOnlyTheTaughtPairOrNothing),
        (nameof(BoardGuideFollowsTheSecondDay), BoardGuideFollowsTheSecondDay),
        (nameof(BoardGuideNewBagTipEndsOnTimeOrPress), BoardGuideNewBagTipEndsOnTimeOrPress),
        (nameof(BoardGuideNewBagNeedsAnOrderAndTheFirstTime), BoardGuideNewBagNeedsAnOrderAndTheFirstTime),
        (nameof(BoardGuideFollowsTheMakeupCase), BoardGuideFollowsTheMakeupCase),
        (nameof(BoardGuideMakeupTakesBrushesFromTheBagFirst), BoardGuideMakeupTakesBrushesFromTheBagFirst),
        (nameof(BoardGuideMakeupSkipsWhatIsDone), BoardGuideMakeupSkipsWhatIsDone),
        (nameof(BoardGuideTeachesTheBagOnceWhenFull), BoardGuideTeachesTheBagOnceWhenFull),
        (nameof(BoardGuideTreatsSparesOfAnOrderedPieceAsFree), BoardGuideTreatsSparesOfAnOrderedPieceAsFree),
        (nameof(BoardGuideBagWaitsForIdleOrRejection), BoardGuideBagWaitsForIdleOrRejection),
        (nameof(BoardGuideRailSlidesWithoutTakingOver), BoardGuideRailSlidesWithoutTakingOver),
        (nameof(BoardGuideLaterDaysKeepThePriority), BoardGuideLaterDaysKeepThePriority),
        (nameof(BoardGuideOnlyTeachesTheShootOnceOrdersAreDone), BoardGuideOnlyTeachesTheShootOnceOrdersAreDone),
        (nameof(BoardGuideCountsOnlyTheTaughtOrderAsSeen), BoardGuideCountsOnlyTheTaughtOrderAsSeen),
        (nameof(BoardGuideRemembersOnlyCommittedDeeds), BoardGuideRemembersOnlyCommittedDeeds),
        (nameof(BoardGuideKeepsDeedsOnceConfirmed), BoardGuideKeepsDeedsOnceConfirmed),
        (nameof(BoardGuideReadsRecordsSavedByEarlierBuilds), BoardGuideReadsRecordsSavedByEarlierBuilds),
        (nameof(BoardGuideTakesBackOnlyToolUse), BoardGuideTakesBackOnlyToolUse),
        (nameof(BoardGuideReplayStartsOver), BoardGuideReplayStartsOver),
        (nameof(BoardGuideReplayWhileOffKeepsHeldToolsTaught), BoardGuideReplayWhileOffKeepsHeldToolsTaught),
        (nameof(BoardGuideEmitterHandWaitsLongerEachTime), BoardGuideEmitterHandWaitsLongerEachTime),
        (nameof(BoardGuideEmitterHandKeepsWaitingThroughOtherMoves), BoardGuideEmitterHandKeepsWaitingThroughOtherMoves),
        (nameof(BoardGuideEmitterHandPicksTheFirstUnfinishedOrder), BoardGuideEmitterHandPicksTheFirstUnfinishedOrder),
        (nameof(BoardGuideEmitterHandNeedsStaminaSpaceAndAnEarlyDay), BoardGuideEmitterHandNeedsStaminaSpaceAndAnEarlyDay),
        (nameof(BoardGuideDepotHandWaitsForIdle), BoardGuideDepotHandWaitsForIdle),
        (nameof(BoardGuideHandsJoinOnlyTheirOwnLesson), BoardGuideHandsJoinOnlyTheirOwnLesson),
        (nameof(BoardGuideEmitterHandComesBeforeTheDepot), BoardGuideEmitterHandComesBeforeTheDepot),
        (nameof(BoardGuideHandCountStaysWithTheDayAndAccount), BoardGuideHandCountStaysWithTheDayAndAccount),
        (nameof(BoardGuideHandsTakeTurnsWithAttracts), BoardGuideHandsTakeTurnsWithAttracts),
        (nameof(BoardGuideInfoBarFollowsTheLine), BoardGuideInfoBarFollowsTheLine),
        (nameof(InfoBarPriorityTable), InfoBarPriorityTable),
        (nameof(ToolGuideIntroducesEachToolOnce), ToolGuideIntroducesEachToolOnce),
        (nameof(ToolGuideWaitsForARealTarget), ToolGuideWaitsForARealTarget),
        (nameof(ToolGuideEndsWhenUsedSkippedOrSeen), ToolGuideEndsWhenUsedSkippedOrSeen),
        (nameof(ToolGuideCountsALongFrameAsAShortOne), ToolGuideCountsALongFrameAsAShortOne),
        (nameof(ToolGuideKeepsItsPlaceInTheOrder), ToolGuideKeepsItsPlaceInTheOrder),
        (nameof(ToolGuidePicksTheMagnetTarget), ToolGuidePicksTheMagnetTarget),
        (nameof(ToolGuidePicksTheStylerTarget), ToolGuidePicksTheStylerTarget),
        (nameof(ToolGuideFollowsTheDrag), ToolGuideFollowsTheDrag),
        (nameof(ToolGuideDialogueKeepsClearOfPieces), ToolGuideDialogueKeepsClearOfPieces),
        (nameof(ToolGuideHandSlidesToTheTarget), ToolGuideHandSlidesToTheTarget),
        (nameof(BoardTipPicksTheFirstThatApplies), BoardTipPicksTheFirstThatApplies),
        (nameof(BoardTipGivesWayToOtherText), BoardTipGivesWayToOtherText),
        (nameof(DepotTakeFliesLikeAGift), DepotTakeFliesLikeAGift),
        (nameof(DepotTakeKeepsTheGuideQuiet), DepotTakeKeepsTheGuideQuiet),
        (nameof(BoardTipIgnoresHintsWhilePressed), BoardTipIgnoresHintsWhilePressed),
        (nameof(BoardTipFollowsTheAttractsTurn), BoardTipFollowsTheAttractsTurn),
        (nameof(BoardTipSearchesOnlyWhenTheBoardChanges), BoardTipSearchesOnlyWhenTheBoardChanges)
    ];

    private const int Low = PrerequisiteLow, Middle = PrerequisiteLow + 1, High = PrerequisiteLow + 2;
    private const int Suitcase = FirstStageEmitter;
    private const int FirstOrder = 101, SecondOrder = 102, ThirdOrder = 103, DayTwoOrder = 104, DayThreeOrder = 105;
    private const int MakeupOrder = 106;
    private const int Box = FirstStageEmitter;
    private const float TipSeconds = 2, BagTipSeconds = 3, FullIdleSeconds = 2;
    private static readonly MergeGuideTarget Depot = new(MergeGuideTargetKind.Depot), Bag = new(MergeGuideTargetKind.Bag);

    /// <summary>计时用例的帧间隔（秒）：二进制可精确表示，累计不产生误差。</summary>
    private const float Step = 0.5f;

    /// <summary>开局三步都还没做：格 0、1 是 61，格 2 是 62，格 3 是半遮罩的 63；格 5 有一顶 5。</summary>
    private const string OpeningCells = "61N 61N 62N 63H 0E 5N 0E 0E 0E 0E";

    /// <summary>三天：第 1 天三单（6、8、8），第 2 天一单（5），第 3 天一单（5）。第 1、2 天有日程。</summary>
    private static MergeRules Rules(string cells, int stamina = StaminaMax, bool schedules = true) =>
        Build(5, cells, Settings(initialStamina: stamina),
            orders:
            [
                new(FirstOrder, [new(6, 1)], []), new(SecondOrder, [new(8, 1)], []),
                new(ThirdOrder, [new(8, 1)], []), new(DayTwoOrder, [new(Plain, 1)], []),
                new(DayThreeOrder, [new(Plain, 1)], [])
            ],
            days:
            [
                new(1, [Gold(1)], [FirstOrder, SecondOrder, ThirdOrder]), new(2, [Gold(1)], [DayTwoOrder]),
                new(3, [], [DayThreeOrder])
            ],
            schedules: schedules ? [new(1, 1, [1]), new(2, 2, [1])] : []);

    /// <summary>双层衣箱 66（只产出 70，即第一个包袋），化妆刷 61→62→63，化妆包 64（只产出 5，所以要 5、6 的是化妆品订单）。</summary>
    private static MergeGuideParameters Parameters(float tipSeconds = TipSeconds) => new()
    {
        OpeningPieceIds = [Low, Middle, High], HatPieceIds = [Plain, Produced], SuitcaseId = Suitcase,
        DoubleSuitcaseId = TopStageEmitter, FirstBagId = StageProduct, BrushPieceIds = [Low, Middle, High],
        MakeupPouchId = FirstStageEmitter, FirstOrderTipSeconds = tipSeconds, NewBagTipSeconds = BagTipSeconds,
        BoardFullIdleSeconds = FullIdleSeconds
    };

    private static MergeGuideWatch Guide(float tipSeconds = TipSeconds) => Guide(Parameters(tipSeconds), new FakeStorage());

    private static MergeGuideWatch Guide(MergeGuideParameters parameters, FakeStorage storage) =>
        new(parameters, MergeGuideRecords.Offline(storage), new FakeTexts());

    /// <summary>第 2 天的内容：收纳盒 64→手提衣箱 65→双层衣箱 66→产出包袋 70（合成 71）。</summary>
    private static MergeGuideWatch SecondDayGuide(FakeStorage? storage = null)
    {
        var parameters = Parameters();
        parameters.OpeningPieceIds = [Middle, High, Box];
        parameters.SuitcaseId = ProducingEmitter;
        return Guide(parameters, storage ?? new FakeStorage());
    }

    /// <summary>
    /// 四天，每天第一单依次要 8、<paramref name="secondDayNeed"/>（给出 <paramref name="secondDayAlso"/> 时再要一件它）、
    /// <paramref name="thirdDayNeed"/>、6；第 4 天另有一单要两件 8，不是化妆品。
    /// </summary>
    private static MergeRules LaterDays(string cells, int secondDayNeed = StageProductTop, int stamina = StaminaMax,
        int? secondDayAlso = null, int thirdDayNeed = 8) =>
        Build(5, cells, Settings(initialStamina: stamina),
            orders:
            [
                new(FirstOrder, [new(8, 1)], []),
                new(DayTwoOrder, secondDayAlso is { } also ? [new(secondDayNeed, 1), new(also, 1)] : [new(secondDayNeed, 1)], []),
                new(DayThreeOrder, [new(thirdDayNeed, 1)], []), new(SecondOrder, [new(8, 2)], []),
                new(MakeupOrder, [new(6, 1)], [])
            ],
            days:
            [
                new(1, [Gold(1)], [FirstOrder]), new(2, [Gold(1)], [DayTwoOrder]), new(3, [Gold(1)], [DayThreeOrder]),
                new(4, [], [SecondOrder, MakeupOrder])
            ]);

    /// <summary>打开引导的棋盘，已走过一帧。</summary>
    private static Board Open(MergeRules rules, float tipSeconds = TipSeconds)
    {
        var board = new Board(rules, guide: Guide(tipSeconds));
        board.Tick();
        return board;
    }

    private static Board Open(string cells, int stamina = StaminaMax) => Open(Rules(cells, stamina));

    private static MergeGuideTarget Cell(int cell) => new(MergeGuideTargetKind.Cell, cell);

    /// <summary>现在显示的是编号 <paramref name="number"/> 的这句：两行文本 ID 和高亮目标（含顺序）都对。</summary>
    private static void AssertSays(Board board, string number, int lead, int text, string what, params MergeGuideTarget[] focus)
    {
        AssertSays(board, number, $"#{lead}", $"#{text}", what, focus);
        Check.Equal(focus.Length == 2, board.Logic.GuideLine.Arrow, $"{what}：两格才有箭头");
        Check.True(board.Logic.GuideLine.Hand == null, $"{what}：不带手指");
    }

    /// <summary>同上，两行按带参数的文本比较，不看箭头和手指。</summary>
    private static void AssertSays(Board board, string number, string lead, string text, string what, params MergeGuideTarget[] focus)
    {
        var line = board.Logic.GuideLine ?? throw new CheckFailed($"{what}：没有显示引导");
        Check.Equal(number, line.Key.Split(':')[0], $"{what}：编号");
        Check.Equal(lead, line.Lead, $"{what}：上行");
        Check.Equal(text, line.Text, $"{what}：下行");
        Check.Sequence(focus.Select(target => (target.Kind, target.Id)), line.Focus.Select(target => (target.Kind, target.Id)),
            $"{what}：高亮目标");
    }

    /// <summary>化妆品引导里带手指的一句：唯一的高亮目标也是手指的目标。</summary>
    private static void AssertPointsAt(Board board, string lead, string text, string what, MergeGuideTarget target)
    {
        AssertSays(board, "G4", lead, text, what, target);
        Check.True(!board.Logic.GuideLine.Arrow, $"{what}：没有箭头");
        Check.Equal<(MergeGuideTargetKind, int)?>((target.Kind, target.Id),
            board.Logic.GuideLine.Hand is { } hand ? (hand.Kind, hand.Id) : null, $"{what}：手指目标");
    }

    private static void AssertSilent(Board board, string what) =>
        Check.True(board.Logic.GuideLine == null, $"{what}：不显示引导（实际 {board.Logic.GuideLine?.Key}）");

    private static void Put(Board board, int cell, int piece)
    {
        board.Session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var rejection);
        Check.Equal(MergeRejection.None, rejection, $"GM 在格 {cell} 放 {piece}");
        board.View.CompleteAll();
    }

    /// <summary>依次拖拽合成，每步播完。</summary>
    private static void Merge(Board board, params (int From, int To)[] drags)
    {
        foreach (var (from, to) in drags)
        {
            Check.True(board.Logic.Drag(from, to), $"格 {from} 合到格 {to} 被接受");
            board.View.CompleteAll();
        }
    }

    /// <summary>做一次操作：不能提交任何指令，并把当前这句再提示一遍。</summary>
    private static void AssertBlocked(Board board, string text, string what, Action action)
    {
        int submitted = board.Session.Submitted.Count, tips = board.View.Tips.Count;
        action();
        Check.Equal(submitted, board.Session.Submitted.Count, $"{what}不提交指令");
        Check.Sequence([text], board.View.Tips.Skip(tips), $"{what}后重新强调当前对白");
    }

    /// <summary>做一次操作：不能提交任何指令，也不提示。</summary>
    private static void AssertIgnored(Board board, string what, Action action)
    {
        int submitted = board.Session.Submitted.Count, tips = board.View.Tips.Count;
        action();
        Check.Equal(submitted, board.Session.Submitted.Count, $"{what}不提交指令");
        Check.Equal(tips, board.View.Tips.Count, $"{what}不提示");
    }

    /// <summary>
    /// 三步依次出现；每一步里拖别的棋子、反常地拖教学的棋子、点别的棋子、点订单、取临时奖励仓都不提交指令并重新强调；
    /// 入包、放回原处、松手在棋盘外只是不生效，点空格取消选中。顶栏买体力照常。三步做完后不再限制，再凑出能合的开局棋子也不重来。
    /// </summary>
    private static void BoardGuideOpeningOnlyAcceptsTheTaughtPair()
    {
        var board = Open(OpeningCells);
        Put(board, 6, 6);
        board.Session.TrySubmit(MergeCommand.GmStoreReward(Low), out _);
        board.View.CompleteAll();

        void AssertOnlyThePair(int from, string text)
        {
            AssertBlocked(board, text, "拖别的棋子", () => Check.True(!board.Logic.Drag(5, 9), "拖别的棋子不生效"));
            AssertBlocked(board, text, "把教学的棋子拖到空格", () => Check.True(!board.Logic.Drag(from, 9), "移开不生效"));
            AssertIgnored(board, "入包", () => Check.True(!board.Logic.StoreToBag(5), "入包不生效"));
            AssertIgnored(board, "放回原处", () => Check.True(!board.Logic.Drag(from, from), "放回原处不算移动"));
            AssertIgnored(board, "松手在棋盘外", () => Check.True(!board.Logic.Drag(from, -1), "棋盘外没有落点"));
            AssertBlocked(board, text, "点别的棋子", () => Check.True(!board.Logic.Tap(5), "点别的棋子无效"));
            board.Logic.Tap(from);
            AssertIgnored(board, "点空格", () => board.Logic.Tap(9));
            Check.Equal(-1, board.View.Data.Selected, "点空格取消选中");
            AssertBlocked(board, text, "交付已备齐的订单", () => board.Logic.DeliverOrder(0));
            AssertBlocked(board, text, "点订单需求", () => board.Logic.OpenOrderDetail(SecondOrder, 8));
            Check.True(board.View.Data.Detail == null, "点订单不打开详情");
            AssertBlocked(board, text, "取临时奖励仓", board.Logic.ClaimReward);
            Check.True(!board.Logic.CanMerge(5, 6), "别的棋子不提示合成");
        }

        AssertSays(board, "G1", 51000481, 51000482, "第一步", Cell(0), Cell(1));
        AssertOnlyThePair(0, "#51000482");
        Merge(board, (0, 1));
        AssertSays(board, "G1", 51000483, 51000484, "第二步", Cell(1), Cell(2));
        AssertOnlyThePair(1, "#51000484");
        Merge(board, (1, 2));
        AssertSays(board, "G1", 51000485, 51000486, "第三步", Cell(2), Cell(3));
        AssertOnlyThePair(2, "#51000486");

        Check.True(board.Logic.BuyStamina(out _), "顶栏买体力照常");
        board.View.CompleteAll();
        AssertSays(board, "G1", 51000485, 51000486, "买体力后仍是第三步", Cell(2), Cell(3));

        Merge(board, (2, 3));
        AssertSays(board, "G5", 51000511, 51000512, "三步做完后",
            new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, FirstOrder));
        Check.True(board.Logic.Drag(5, 9), "三步做完后别的棋子可以移动");
        Put(board, 0, Low);
        Put(board, 1, Low);
        Check.True(!board.Logic.GuideLine.Key.StartsWith("G1"), "再凑出开局棋子不重来");
        Check.True(board.Logic.Drag(9, 5), "也不再限制");
    }

    /// <summary>开局教学期间，从背包取出和撤销出售都不提交指令并重新强调。</summary>
    private static void BoardGuideOpeningBlocksTakingOutAndUndo()
    {
        var board = Open($"7N {Sellable}N 0E 0E 0E");
        Check.True(board.Logic.StoreToBag(0), "先入包一件");
        board.View.CompleteAll();
        Put(board, 2, Low);
        Put(board, 3, Low);
        board.Session.TrySubmit(MergeCommand.Sell(1), out var sold);
        Check.Equal(MergeRejection.None, sold, "不经界面卖掉一件");
        board.View.CompleteAll();
        Check.True(board.View.Data.CanUndo && board.View.Data.BagCount == 1, "可以撤销，背包里有东西");

        AssertSays(board, "G1", 51000481, 51000482, "开局教学", Cell(2), Cell(3));
        AssertBlocked(board, "#51000482", "从背包取出", () => board.Logic.TakeFromBag(0));
        AssertBlocked(board, "#51000482", "撤销", board.Logic.Undo);
    }

    /// <summary>
    /// 开局教学期间，造型机和磁铁都用不了：拖到有效果的格子松手、点选都不提交并重新强调，道具与棋盘不变；教学照常进到下一步。
    /// 同一局面关掉引导就能用，说明挡下来的不是没有效果。
    /// </summary>
    private static void BoardGuideOpeningBlocksTools()
    {
        const int near = 6, other = 7;
        foreach (int tool in new[] { Styler, Magnet })
        {
            var guide = Guide();
            var board = new Board(Rules(OpeningCells), guide: guide);
            Put(board, near, Plain);
            Put(board, other, tool);
            board.Tick();
            AssertSays(board, "G1", 51000481, 51000482, "第一步", Cell(0), Cell(1));
            var cells = board.Session.State.Cells.ToArray();

            Check.True(board.Logic.CanDrag(other), "道具拿得起来");
            board.Logic.LiftTool(other);
            board.Logic.AimTool(near, 0);
            Check.True(board.Logic.ToolAim.Plan.Effective, "松手处有效果");
            AssertBlocked(board, "#51000482", "拖动道具松手", () => Check.True(!board.Logic.DropTool(near, 0), "没有用掉，退回原格"));
            Check.True(board.Logic.ToolAim == null, "预览收起");
            AssertBlocked(board, "#51000482", "点选道具", () => Check.True(!board.Logic.Tap(other), "点道具无效"));
            Check.Equal(-1, board.View.Data.Selected, "道具没有被选中");
            Check.Sequence(cells, board.Session.State.Cells, "道具还在，棋盘不变");
            board.Tick();
            AssertSays(board, "G1", 51000481, 51000482, "仍是第一步", Cell(0), Cell(1));
            Merge(board, (0, 1));
            AssertSays(board, "G1", 51000483, 51000484, "照常进到第二步", Cell(1), Cell(2));

            guide.Enabled = false;
            board.Logic.LiftTool(other);
            Check.True(board.Logic.DropTool(near, 0), "关掉引导就能用");
        }
    }

    /// <summary>GM 开关：关着时没有对白、限制和手指，合成吸引照常轮播，做过的事照样记下；开关都立即生效。</summary>
    private static void BoardGuideSwitchTurnsEverythingOff()
    {
        var storage = new FakeStorage();
        var guide = Guide(Parameters(), storage);
        guide.Enabled = false;
        var board = new Board(Rules(OpeningCells), guide: guide) { AttractInterval = 1 };
        board.Tick(40, Step);
        AssertSilent(board, "关着");
        Check.True(board.Logic.Drag(5, 9), "关着时不限制");
        Check.True(board.Logic.StoreToBag(9), "关着时可以入包");
        board.View.CompleteAll();
        Check.True(MergeGuideRecords.Offline(storage).Has(MergeGuideFact.UsedBag), "关着时照样记下");

        guide.Enabled = true;
        board.Tick();
        AssertSays(board, "G1", 51000481, 51000482, "打开后立即显示", Cell(0), Cell(1));
        AssertBlocked(board, "#51000482", "打开后限制生效", () => board.Logic.Tap(3));
        guide.Enabled = false;
        AssertSilent(board, "再关掉");
        Check.True(board.Logic.Drag(0, 9), "再关掉后不限制");
    }

    /// <summary>限制只看还能不能合：合成表现播放中、上面开着弹窗时对话不显示，限制照样有效；教学的格子还在播放时不能抢先合。</summary>
    private static void BoardGuideOpeningRestrictsWhileAnimationsPlay()
    {
        var board = Open(OpeningCells);
        Check.True(board.Logic.Drag(0, 1), "第一步合成");
        board.Tick();
        AssertSilent(board, "合成表现播放中");
        AssertBlocked(board, "#51000484", "表现播放中拖别的棋子", () => board.Logic.Drag(5, 9));
        AssertIgnored(board, "表现播放中入包", () => board.Logic.StoreToBag(5));
        int submitted = board.Session.Submitted.Count;
        Check.True(!board.Logic.Drag(1, 2), "教学的格子还在播放，不能合");
        Check.Equal(submitted, board.Session.Submitted.Count, "还在播放时不提交");
        board.View.CompleteAll();

        board.OverlayOpen = true;
        board.Tick();
        AssertSilent(board, "弹窗开着");
        AssertBlocked(board, "#51000484", "弹窗开着时拖别的棋子", () => board.Logic.Drag(5, 9));
    }

    /// <summary>
    /// 开局教学期间蝴蝶发夹用不了：拖到材料上、拖到订单卡上、叠到另一只发夹上、点选都不提交并重新强调，发夹与棋盘不变；教学照常进到下一步。
    /// 同一局面关掉引导就能用，说明挡下来的不是没有效果。
    /// </summary>
    private static void BoardGuideOpeningBlocksTheButterfly()
    {
        const int material = 5, hairpin = 7, twin = 8;
        foreach (var (target, order, what) in new[]
        {
            (material, MergeCommand.AnyOrder, "拖到材料上"), (-1, FirstOrder, "拖到订单卡上"), (twin, MergeCommand.AnyOrder, "叠到另一只上")
        })
        {
            var guide = Guide();
            var board = new Board(Rules(OpeningCells), guide: guide);
            Put(board, hairpin, Butterfly);
            Put(board, twin, Butterfly);
            board.Tick();
            AssertSays(board, "G1", 51000481, 51000482, "第一步", Cell(0), Cell(1));
            var cells = board.Session.State.Cells.ToArray();

            board.Logic.LiftTool(hairpin);
            board.Logic.AimTool(target, 0, order);
            Check.True(board.Logic.ToolAim.Plan.Effective, $"{what}：松手处有效果");
            AssertBlocked(board, "#51000482", what, () => Check.True(!board.Logic.DropTool(target, 0, order), $"{what}：没有用掉"));
            AssertBlocked(board, "#51000482", "点发夹", () => Check.True(!board.Logic.Tap(hairpin), "点发夹无效"));
            Check.Sequence(cells, board.Session.State.Cells, $"{what}：发夹还在，棋盘不变");
            Merge(board, (0, 1));
            AssertSays(board, "G1", 51000483, 51000484, "照常进到第二步", Cell(1), Cell(2));

            guide.Enabled = false;
            board.Logic.LiftTool(hairpin);
            Check.True(board.Logic.DropTool(target, 0, order), $"{what}：关掉引导就能用");
        }
    }

    /// <summary>开局教学中长按发射器不计时、不发射，松手照旧提示教学的一句；同一局面关掉引导就能长按。</summary>
    private static void BoardGuideOpeningIgnoresHoldingAnEmitter()
    {
        const int emitter = 4;
        var guide = Guide();
        var board = new Board(Rules($"61N 61N 62N 63H {Emitter}N 0E 0E 0E 0E 0E"), guide: guide);
        board.Tick();
        var pointer = EmitterHoldCases.Press(board, emitter);
        Check.True(!pointer.Holding, "教学中不计时");
        Check.Equal(MergeHoldStep.None, pointer.Hold(5, EmitterHoldCases.Times), "按多久都不发");
        AssertBlocked(board, "#51000482", "松手", () => pointer.Up(1));

        guide.Enabled = false;
        board.Tick();
        pointer = EmitterHoldCases.Press(board, emitter);
        Check.Equal(MergeHoldStep.Emitted, pointer.Hold(EmitterHoldCases.Full, EmitterHoldCases.Times), "关掉引导就能长按");
    }

    /// <summary>先后点选两格（两种顺序）、从目标格往源格拖都提交正向指令；第三步的半遮罩格也能这样拖，只是棋子不跟手。</summary>
    private static void BoardGuideOpeningAcceptsTapsAndReversedDrags()
    {
        MergeCommand Last(Board board) => board.Session.Submitted[^1].Command;

        var forward = Open(OpeningCells);
        Check.True(forward.Logic.Tap(0) && forward.Logic.Tap(1), "先点源格再点目标格");
        Check.Equal(MergeCommand.Drag(0, 1), Last(forward), "点选提交正向合成");
        forward.View.CompleteAll();
        Check.Equal(Middle, forward.Session.State.Cells[1], "合成在目标格");

        var backward = Open(OpeningCells);
        Check.True(backward.Logic.Tap(1) && backward.Logic.Tap(0), "先点目标格再点源格");
        Check.Equal(MergeCommand.Drag(0, 1), Last(backward), "倒着点选也提交正向合成");
        Check.Equal(1, backward.Session.Submitted.Count, "两次点选只提交一条");

        var reversed = Open(OpeningCells);
        foreach (var (from, to) in new[] { (0, 1), (1, 2), (2, 3) })
        {
            var pointer = new MergeBoardPointer(reversed.Logic);
            pointer.Down(1, to, 0, 0, 10);
            Check.Equal(MergePointerStep.Lifted, pointer.Move(1, 20, 0), $"目标格 {to} 能拿起");
            Check.Equal(to != 3, reversed.Logic.Floats(to), $"目标格 {to} 的棋子是否跟手");
            Check.True(reversed.Logic.CanMerge(to, from), $"拖到源格 {from} 上提示合成");
            Check.Equal(MergePointerStep.Dropped, pointer.Up(1), "放下");
            Check.True(reversed.Logic.Drag(to, from), "反向拖被接受");
            Check.Equal(MergeCommand.Drag(from, to), Last(reversed), "反向拖提交正向合成");
            reversed.View.CompleteAll();
        }
        Check.Equal(Suitcase, reversed.Session.State.Cells[3], "三步后得到手提衣箱");
    }

    /// <summary>第 1 天之后还有能合的开局棋子：先后点选只是换选中，反向拖按原方向提交，半遮罩格拿不起来，也不限制别的操作。</summary>
    private static void BoardGuideGesturesAreUnchangedAfterTheFirstDay()
    {
        var board = OnDay(2, Rules("61N 61N 63N 63H 5N 5N 5N 7N 0E 0E", schedules: false));
        Check.True(board.Logic.Tap(0) && board.Logic.Tap(1), "点选两格");
        Check.Equal(0, board.Session.Submitted.Count, "先后点选不合成");
        Check.Equal(1, board.View.Data.Selected, "只是换了选中");
        Check.True(!board.Logic.CanDrag(3), "半遮罩格拿不起来");
        Check.True(board.Logic.Drag(1, 0), "反向拖被接受");
        Check.Equal(MergeCommand.Drag(1, 0), board.Session.Submitted[^1].Command, "按原方向提交");
        board.View.CompleteAll();
        Check.True(board.Logic.Drag(7, 9), "别的棋子可以移动");
        Check.Equal(0, board.View.Tips.Count, "没有引导提示");
    }

    /// <summary>
    /// 开局三步之后：点衣箱（没选中、选中两种说法）→ 合帽子 → 交付 → 首单提示 → 集满后拍照 → 拍完领奖；换天后不再重复第 1 天的内容。
    /// </summary>
    private static void BoardGuideFollowsTheFirstDay()
    {
        var board = Open(OpeningCells);
        Merge(board, (0, 1), (1, 2), (2, 3));
        AssertSays(board, "G9", 51000520, 51000522, "刚合出的衣箱已选中", Cell(3));
        board.Logic.Tap(9);
        AssertSays(board, "G9", 51000520, 51000521, "衣箱没选中", Cell(3));

        board.Logic.Tap(3);
        board.Logic.Tap(3);
        board.View.CompleteAll();
        var hats = board.Session.State.Cells.Select((piece, cell) => (piece, cell)).Where(item => item.piece == Plain)
            .Select(item => item.cell).ToArray();
        Check.Equal(2, hats.Length, "产出一顶后有两顶帽子");
        AssertSays(board, "G8", 51000517, 51000518, "两顶帽子", Cell(hats[0]), Cell(hats[1]));

        Merge(board, (hats[0], hats[1]));
        AssertSays(board, "G5", 51000511, 51000512, "首单备齐", new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, FirstOrder));
        Check.True(board.Logic.GuideLine.Cheer, "备齐时欢呼");

        board.Logic.DeliverOrder(0);
        board.Tick();
        AssertSilent(board, "交付表现播放中");
        board.View.CompleteAll();
        AssertSays(board, "G7", 51000515, 51000516, "刚交完第一单", new MergeGuideTarget(MergeGuideTargetKind.ProgressCard));

        Put(board, 0, 8);
        AssertSilent(board, "第二单备齐时首单提示让位，且不再教交付");
        Put(board, 1, 8);
        board.Logic.DeliverOrder(1);
        board.Logic.DeliverOrder(2);
        board.View.CompleteAll();
        var schedule = new MergeGuideTarget(MergeGuideTargetKind.Schedule);
        AssertSays(board, "G2", 51000487, 51000488, "当天集满", schedule);
        string photoKey = board.Logic.GuideLine.Key;
        Check.True(board.Logic.Photograph(1, 1), "拍照被接受");
        board.View.CompleteAll();
        AssertSays(board, "G2", 51000487, 51000489, "照片待领奖", schedule);
        Check.True(photoKey != board.Logic.GuideLine.Key, "换了说法就是另一句，收起过也会再出现");

        Check.True(board.Logic.ClaimSchedule(), "领奖被接受");
        board.Tick();
        AssertSilent(board, "换天过场中");
        board.View.CompleteAll();
        Check.Equal(2, board.View.Data.Day, "到第 2 天");
        AssertSilent(board, "第 2 天不重复第 1 天的衣箱与帽子");
    }

    /// <summary>玩家提前做掉某一步时直接到下一句：开局只剩第三步、帽子已合好、衣箱旁边已有两顶帽子。</summary>
    private static void BoardGuideJumpsAheadWhenAStepIsAlreadyDone()
    {
        AssertSays(Open("63N 63H 0E 0E 0E"), "G1", 51000485, 51000486, "只剩第三步", Cell(0), Cell(1));
        AssertSays(Open("64N 6N 5N 5N 0E"), "G5", 51000511, 51000512, "帽子已合好",
            new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, FirstOrder));
        AssertSays(Open("64N 5N 5N 0E 0E"), "G8", 51000517, 51000518, "已有两顶帽子", Cell(1), Cell(2));

        var board = Open("64N 5N 0E 0E 0E");
        AssertSays(board, "G9", 51000520, 51000521, "只有一顶帽子", Cell(0));
        Put(board, 2, 6);
        AssertSays(board, "G5", 51000511, 51000512, "没点衣箱就备齐了",
            new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, FirstOrder));
    }

    /// <summary>有几对帽子时：目标取下标较大的一格；半遮罩格必为目标，说法不同，并且优先；都一样时取最近的；选中其中一格时教含它的一对。</summary>
    private static void BoardGuidePicksTheHatPairToTeach()
    {
        AssertSays(Open("5H 0E 5N 0E 0E"), "G8", 51000517, 51000519, "半遮罩格下标较小也是目标", Cell(2), Cell(0));
        AssertSays(Open("5N 5N 0E 1H 1N"), "G8", 51000517, 51000519, "半遮罩的一对优先", Cell(4), Cell(3));

        var board = Open("5N 0E 0E 5N 5N");
        AssertSays(board, "G8", 51000517, 51000518, "取最近的一对", Cell(3), Cell(4));
        board.Logic.Tap(0);
        AssertSays(board, "G8", 51000517, 51000518, "选中另一顶后教含它的一对", Cell(0), Cell(3));
    }

    /// <summary>没有体力、没有空格、正在充能时不教点衣箱；充能结束后恢复。</summary>
    private static void BoardGuideSuitcaseNeedsStaminaSpaceAndCharge()
    {
        AssertSilent(Open("64N 7N 0E 0E 0E", stamina: 0), "没有体力");
        AssertSays(Open("64N 7N 9N 12N 40N"), "G6", 51000513, 51000514, "没有空格时教腾位", Cell(1), Bag);
        AssertSilent(Open("64H 7N 0E 0E 0E"), "衣箱还盖着半遮罩");

        // 用完一层的 2 次进入充能；产出的帽子随即删掉，只看衣箱这一句。
        var board = Open("64N 0E 0E 0E 0E");
        board.Logic.Tap(0);
        for (int i = 0; i < 2; i++)
        {
            board.Logic.Tap(0);
            board.View.CompleteAll();
            int hat = board.Session.State.Cells.ToList().IndexOf(Plain);
            board.Logic.Tap(hat);
            board.Logic.Delete();
            board.View.CompleteAll();
            board.Logic.Tap(0);
        }
        long end = board.Session.State.ChargeEndTime(0);
        Check.True(end > board.Session.LogicalTime, "用完两次后在充能");
        board.Tick();
        AssertSilent(board, "充能中");
        board.Session.LogicalTime = end;
        board.Tick();
        AssertSays(board, "G9", 51000520, 51000522, "充能结束", Cell(0));
    }

    /// <summary>首单提示从交付表现播完起算，停留配置的秒数（两组受控值）；快照恢复后不再出现。</summary>
    private static void BoardGuideFirstOrderTipLastsTheConfiguredSeconds()
    {
        foreach (float seconds in new[] { 1.5f, 3f })
        {
            var board = Open(Rules("6N 0E 0E 0E 0E"), seconds);
            board.Logic.DeliverOrder(0);
            board.Tick(20, Step);
            AssertSilent(board, $"{seconds} 秒：交付表现播放中");
            board.View.CompleteAll();
            board.Tick(1, Step);
            board.Tick((int)(seconds / Step) - 1, Step);
            AssertSays(board, "G7", 51000515, 51000516, $"{seconds} 秒：还没到时间",
                new MergeGuideTarget(MergeGuideTargetKind.ProgressCard));
            board.Tick(1, Step);
            AssertSilent(board, $"{seconds} 秒：到时间");
        }

        // 按着时让开，松手恢复；选中了别的棋子就让开，取消选中恢复。
        var touched = Open(Rules("6N 7N 0E 0E 0E"), 10);
        touched.Logic.DeliverOrder(0);
        touched.View.CompleteAll();
        touched.Tick(2, Step);
        var card = new MergeGuideTarget(MergeGuideTargetKind.ProgressCard);
        AssertSays(touched, "G7", 51000515, 51000516, "没碰棋盘", card);
        touched.Logic.OnCellPressed();
        AssertSilent(touched, "按着");
        touched.Logic.OnGestureEnded();
        touched.Tick();
        AssertSays(touched, "G7", 51000515, 51000516, "松手", card);
        touched.Logic.Tap(1);
        AssertSilent(touched, "选中了棋子");
        touched.Logic.Tap(2);
        AssertSays(touched, "G7", 51000515, 51000516, "取消选中", card);

        var restored = Open("6N 0E 0E 0E 0E");
        restored.Logic.DeliverOrder(0);
        restored.View.CompleteAll();
        restored.Session.Restore(restored.Session.Game);
        restored.Tick();
        AssertSilent(restored, "快照恢复后");
    }

    /// <summary>表现（含锁住整盘的整段表现）、开局入场、弹窗（含开场视频和全屏窗口）、详情页、戳破确认、页面不在前台、不能提交时都不显示；结束后恢复同一句。</summary>
    private static void BoardGuideStaysHiddenWhileTheBoardIsBusy()
    {
        var board = Open("64N 5N 5N 7N 5B 0E 0E 0E 0E 0E");
        string key = board.Logic.GuideLine.Key;

        void AssertHides(string what, Action begin, Action end)
        {
            begin();
            board.Tick();
            AssertSilent(board, what);
            end();
            board.Tick();
            Check.Equal(key, board.Logic.GuideLine?.Key, $"{what}结束后恢复同一句");
        }

        AssertHides("开局入场", () => board.IntroIdle = false, () => board.IntroIdle = true);
        AssertHides("弹窗", () => board.OverlayOpen = true, () => board.OverlayOpen = false);
        AssertHides("详情页", () => board.Logic.OpenDetail(Plain, MergeDetailContext.InfoBar), board.Logic.CloseDetail);
        AssertHides("不在前台", () => board.Logic.SetForeground(false), () => board.Logic.SetForeground(true));
        AssertHides("会话不能提交", () => { board.Session.CanSubmit = false; board.Logic.Refresh(); },
            () => { board.Session.CanSubmit = true; board.Logic.Refresh(); });
        AssertHides("戳破确认", () => { board.Logic.Tap(4); board.Logic.RequestPopBubble(); },
            () => board.Logic.PendingBubble.Cancel());
        var stage = new StageCases.TimelineStage { LocksBoard = true, Script = [(1, run => run.Complete())] };
        AssertHides("锁住整盘的整段表现", () =>
        {
            board.View.Stage = stage;
            board.Session.TrySubmit(MergeCommand.GmPutPiece(9, 9, 0), out _);
            board.View.Stage = null;
        }, () => stage.Advance(1));
        AssertHides("产物飞行", () => { board.Logic.Tap(0); board.Logic.Tap(0); }, board.View.CompleteAll);

        var opening = new Board(Rules(OpeningCells), guide: Guide());
        AssertSilent(opening, "第一帧之前");
    }

    /// <summary>
    /// 两个账号、同一角色在不同区服、离线棋盘各记各的，重新打开后还在，清空只清自己的；
    /// 没有记录且已到第 3 天时，不出现第 1、2 天的内容，第 2 天的同一局面会出现。
    /// </summary>
    private static void BoardGuideRecordsStayWithTheAccount()
    {
        var storage = new FakeStorage();
        MergeGuideRecords First() => MergeGuideRecords.Online(storage, 1, 7);
        MergeGuideRecords[] Others() =>
            [MergeGuideRecords.Online(storage, 1, 8), MergeGuideRecords.Online(storage, 2, 7), MergeGuideRecords.Offline(storage)];

        First().Mark(MergeGuideFact.UsedBag);
        Check.True(First().Has(MergeGuideFact.UsedBag), "重新打开后还记得");
        Check.True(!First().Has(MergeGuideFact.MadeFirstBag), "没做过的不算");
        Check.True(Others().All(records => !records.Has(MergeGuideFact.UsedBag)), "别的账号、别的区服和离线棋盘不受影响");

        var offline = MergeGuideRecords.Offline(storage);
        offline.Mark(MergeGuideFact.MadeFirstBag);
        offline.Mark(MergeGuideFact.UsedBag);
        offline.Clear();
        Check.True(!offline.Has(MergeGuideFact.MadeFirstBag) && !MergeGuideRecords.Offline(storage).Has(MergeGuideFact.UsedBag),
            "清空离线记录");
        Check.True(First().Has(MergeGuideFact.UsedBag), "清空离线记录不影响账号");

        const string everything = "61N 61N 63N 63H 5N 5N 64N 5N 0E 0E";
        AssertSays(OnDay(2, Rules(everything, schedules: false)), "G5", 51000511, 51000512, "第 2 天",
            new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, DayTwoOrder));
        var third = OnDay(3, Rules(everything, schedules: false));
        AssertSilent(third, "第 3 天");
        Check.True(third.Logic.Drag(7, 9), "第 3 天不限制操作");
    }

    /// <summary>同一串操作在引导开和关时提交的指令完全相同，光是显示引导、到时换句也不提交。</summary>
    private static void BoardGuideSubmitsNoCommands()
    {
        (MergeCommand, MergeRejection)[] Play(MergeGuideWatch? guide)
        {
            var board = new Board(Rules("61N 61N 62N 63H 0E 5N 7N 0E 30N 0E"), guide: guide) { AttractInterval = 1 };
            void Wait() { board.View.CompleteAll(); board.Tick(10, Step); }

            Wait();
            foreach (var (from, to) in new[] { (0, 1), (1, 2), (2, 3) })
            {
                board.Logic.Drag(from, to);
                Wait();
            }
            board.Logic.Tap(3);
            board.Logic.Tap(3);
            Wait();
            int[] hats = Enumerable.Range(0, 10).Where(cell => board.Session.State.Cells[cell] == Plain).Take(2).ToArray();
            board.Logic.Drag(hats[1], hats[0]);
            Wait();
            board.Logic.DeliverOrder(0);
            Wait();
            board.Logic.Tap(6);
            board.Logic.StoreToBag(6);
            Wait();
            return board.Session.Submitted.ToArray();
        }

        var guided = Play(HandGuide());
        Check.Sequence(Play(null), guided, "引导开和关提交的指令与结果");
        Check.True(guided.Any(item => item.Item1.Kind == MergeCommandType.DeliverOrder && item.Item2 == MergeRejection.None),
            "这串操作走到了交单");

        // 其余几天：引导开着时确实说过 said 里的每一句，提交的与关着时相同。
        void AssertSame(string what, int day, MergeRules rules, Func<MergeGuideWatch> open, string[] said, Action<Board, Action> steps)
        {
            var seen = new HashSet<string>();
            var submitted = new[] { false, true }.Select(on =>
            {
                var guide = open();
                guide.Enabled = on;
                var board = OnDay(day, rules, guide);
                board.AttractInterval = 1;
                board.Logic.SetOrderBar(sliding: false, depotVisible: true);
                steps(board, () =>
                {
                    board.View.CompleteAll();
                    for (int i = 0; i < 10; i++)
                    {
                        board.Tick(1, Step);
                        if (board.Logic.GuideLine is { } line)
                            seen.Add(line.Text == null ? $"Hand:{line.Hand?.Kind}" : line.Key.Split(':')[0]);
                    }
                });
                return board.Session.Submitted.ToArray();
            }).ToArray();
            Check.Sequence(submitted[0], submitted[1], $"{what}：引导开和关提交的指令与结果");
            Check.True(said.All(seen.Contains), $"{what}：都说过（实际 {string.Join(",", seen)}）");
        }

        AssertSame("第 2 天", 2, LaterDays("64N 65N 0E 0E 0E 0E 0E 0E 0E 0E"), () => SecondDayGuide(), ["G12", "G11", "G10", "G3"],
            (board, wait) =>
            {
                StoreReward(board, Box);
                wait();
                board.Logic.ClaimReward();
                wait();
                board.Logic.Drag(0, 2);
                wait();
                board.Logic.Drag(1, 2);
                wait();
                Produce(board, 2);
                wait();
            });
        AssertSame("第 4 天", 4, LaterDays("61N 61N 0E 0E 0E"), () => Guide(), ["G4"], (board, wait) =>
        {
            wait();
            board.Logic.OpenOrderDetail(MakeupOrder, 6);
            board.Logic.CloseDetail();
            wait();
            board.Logic.Drag(0, 1);
            wait();
        });
        AssertSame("满盘", 3, LaterDays("7N 9N 40N 41N 0E"), () => Guide(), ["G6"], (board, wait) =>
        {
            Put(board, 4, 43);
            wait();
            board.Logic.StoreToBag(0);
            wait();
        });
        AssertSame("临时奖励仓手指", 2, HandRules("7N 9N 0E 0E 0E", [new(8, 1)]), () => HandGuide(), ["Hand:Depot"], (board, wait) =>
        {
            StoreReward(board, SingleLevel);
            wait();
            board.Logic.ClaimReward();
            wait();
        });
    }

    /// <summary>
    /// 开局教学的对白显示时合成吸引停播，没有显示时（盖着弹窗、表现播放中）按原间隔只播教学的那一对，即使别处有优先组合；其他引导显示时停播；没有引导后恢复轮播。
    /// </summary>
    private static void BoardGuideAttractsOnlyTheTaughtPairOrNothing()
    {
        const float interval = 2;
        var board = Open("61N 61N 13H 13N 0E 5N 5N 0E 0E 0E");
        board.AttractInterval = interval;
        board.Tick(3, interval);
        Check.Equal(0, board.View.Attracts.Count, "开局教学显示时停播");
        board.OverlayOpen = true;
        board.Tick();
        board.Tick((int)(interval / Step) - 1, Step);
        Check.Equal(0, board.View.Attracts.Count, "不满一个间隔不播");
        board.Tick(1, Step);
        board.Tick(1, interval);
        Check.Sequence([(0, 1), (0, 1)], board.View.Attracts, "对白没有显示时只播教学的一对");
        board.OverlayOpen = false;
        board.Tick(2);
        Check.Equal(1, board.View.AttractStops, "对白再出现时停下");

        Merge(board, (0, 1));
        AssertSays(board, "G8", 51000517, 51000518, "开局教学之后", Cell(5), Cell(6));
        board.View.Attracts.Clear();
        board.Tick(3, interval);
        Check.Equal(0, board.View.Attracts.Count, "其他引导显示时停播");

        Merge(board, (5, 6));
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Tick(3, interval);
        AssertSilent(board, "首单提示之后");
        board.View.Attracts.Clear();
        board.Tick(1, interval);
        Check.Sequence([(2, 3)], board.View.Attracts, "没有引导时恢复原来的轮播");
    }

    private static void StoreReward(Board board, params int[] pieces)
    {
        foreach (int piece in pieces)
            board.Session.TrySubmit(MergeCommand.GmStoreReward(piece), out _);
        board.View.CompleteAll();
    }

    /// <summary>选中 <paramref name="emitter"/> 并产出一件，播完。</summary>
    private static void Produce(Board board, int emitter)
    {
        if (board.View.Data.Selected != emitter)
            board.Logic.Tap(emitter);
        board.Logic.Tap(emitter);
        Check.Equal(MergeCommand.TapEmitter(emitter), board.Session.Committed[^1].Command, "产出被接受");
        board.View.CompleteAll();
    }

    /// <summary>
    /// 从临时奖励仓取收纳盒（在最上面、压在别的下面两种说法）→ 合收纳盒 → 合衣箱（吸引只播这一对）→ 点双层衣箱 → 看到新包袋；
    /// 用过双层衣箱后都不再出现。
    /// </summary>
    private static void BoardGuideFollowsTheSecondDay()
    {
        var board = OnDay(2, LaterDays("64N 65N 0E 0E 0E 7N 7N 0E 0E 0E"), SecondDayGuide());
        AssertSilent(board, "没有可做的");
        StoreReward(board, Box);
        AssertSays(board, "G12", 51000529, 51000530, "收纳盒在最上面", Depot);
        StoreReward(board, SingleLevel);
        AssertSays(board, "G12", 51000529, 51000531, "收纳盒压在下面", Depot);
        board.Logic.ClaimReward();
        board.View.CompleteAll();
        board.Logic.ClaimReward();
        board.View.CompleteAll();
        AssertSays(board, "G11", 51000527, 51000528, "两个收纳盒", Cell(0), Cell(3));

        board.AttractInterval = 1;
        board.Tick(2, 1);
        Check.Equal(0, board.View.Attracts.Count, "收纳盒这一句显示时停播");
        Merge(board, (0, 3));
        AssertSays(board, "G11", 51000525, 51000526, "两台衣箱", Cell(1), Cell(3));
        board.Tick(2, 1);
        Check.Sequence([(1, 3), (1, 3)], board.View.Attracts, "只播两台衣箱这一对");
        board.AttractInterval = float.PositiveInfinity;

        Merge(board, (1, 3));
        AssertSays(board, "G10", 51000523, 51000524, "新的双层衣箱", Cell(3));
        board.Logic.Tap(3);
        board.Tick();
        AssertSilent(board, "包袋还在飞");
        board.View.CompleteAll();
        int bag = board.Session.State.Cells.ToList().IndexOf(StageProduct);
        AssertSays(board, "G3", $"#51000490(name{StageProduct})", "#51000491", "新包袋落地", Cell(bag),
            new MergeGuideTarget(MergeGuideTargetKind.OrderNeed, DayTwoOrder));
        Check.True(board.Logic.GuideLine.Cheer && !board.Logic.GuideLine.Arrow && board.Logic.GuideLine.Hand == null,
            "新包袋：欢呼，没有箭头和手指");
        board.Tick(1 + (int)(BagTipSeconds / Step), Step);
        AssertSilent(board, "双层衣箱已用过");
        StoreReward(board, Box);
        AssertSilent(board, "有了双层衣箱，不再教取收纳盒");
    }

    /// <summary>打开第 2 天、有一台双层衣箱的棋盘。</summary>
    private static Board WithDoubleSuitcase(FakeStorage? storage = null, int need = StageProductTop) =>
        OnDay(2, LaterDays("66N 0E 0E 0E 0E", need), SecondDayGuide(storage));

    /// <summary>新包袋提示从落地起停留配置的秒数；落地前的按下不算，落地后按下立即结束；快照恢复后不出现。</summary>
    private static void BoardGuideNewBagTipEndsOnTimeOrPress()
    {
        var timed = WithDoubleSuitcase();
        timed.Logic.Tap(0);
        timed.Logic.Tap(0);
        timed.Tick(20, Step);
        timed.Logic.OnCellPressed();
        timed.Logic.OnGestureEnded();
        timed.View.CompleteAll();
        timed.Tick(1, Step);
        timed.Tick((int)(BagTipSeconds / Step) - 1, Step);
        Check.Equal("G3", timed.Logic.GuideLine?.Key.Split(':')[0], "还没到时间");
        timed.Tick(1, Step);
        AssertSilent(timed, "到时间");

        var pressed = WithDoubleSuitcase();
        Produce(pressed, 0);
        pressed.Tick();
        Check.Equal("G3", pressed.Logic.GuideLine?.Key.Split(':')[0], "落地后");
        pressed.Logic.OnCellPressed();
        AssertSilent(pressed, "按下");
        pressed.Logic.OnGestureEnded();
        pressed.Tick();
        AssertSilent(pressed, "抬起后不恢复");

        var restored = WithDoubleSuitcase();
        Produce(restored, 0);
        restored.Session.Restore(restored.Session.Game);
        restored.Tick();
        AssertSilent(restored, "快照恢复后");
    }

    /// <summary>没有订单缺包袋、以前产出过、包袋已被挪走时都不出现。</summary>
    private static void BoardGuideNewBagNeedsAnOrderAndTheFirstTime()
    {
        var other = WithDoubleSuitcase(need: 8);
        Produce(other, 0);
        AssertSilent(other, "没有缺包袋的订单");

        var storage = new FakeStorage();
        MergeGuideRecords.Offline(storage).Mark(MergeGuideFact.MadeFirstBag);
        var again = WithDoubleSuitcase(storage);
        Produce(again, 0);
        AssertSilent(again, "以前产出过");

        var moved = WithDoubleSuitcase();
        Produce(moved, 0);
        int bag = moved.Session.State.Cells.ToList().IndexOf(StageProduct);
        Check.True(moved.Logic.Drag(bag, 4), "挪走包袋");
        moved.View.CompleteAll();
        AssertSilent(moved, "包袋不在落点");
    }

    /// <summary>
    /// 看订单 → 取出压着刷子的奖励 → 取刷子 → 再取一把 → 三次合成（含半遮罩格）→ 选中化妆包 → 点它生产；
    /// 点开的不是化妆品订单时不算看过。
    /// </summary>
    private static void BoardGuideFollowsTheMakeupCase()
    {
        var board = OnDay(4, LaterDays("0E 0E 0E 0E 0E 0E 0E 0E 0E 63H"));
        StoreReward(board, Low, Low, SingleLevel);
        var order = new MergeGuideTarget(MergeGuideTargetKind.Order, MakeupOrder);
        AssertPointsAt(board, "#51000492(name6)", "#51000493", "化妆品订单", order);
        Check.Equal(MakeupOrder, board.Logic.GuideLine.OrderToOpen, "整张卡能点开的是这张订单");
        board.Logic.OpenOrderDetail(SecondOrder, 8);
        board.Logic.CloseDetail();
        board.Logic.OpenDetail(6, MergeDetailContext.InfoBar);
        board.Logic.CloseDetail();
        AssertPointsAt(board, "#51000492(name6)", "#51000493", "看的不是这张订单", order);
        board.Logic.OpenOrderDetail(MakeupOrder, 6);
        AssertSilent(board, "详情开着");
        board.Logic.CloseDetail();

        void Claim() { board.Logic.ClaimReward(); board.View.CompleteAll(); }
        AssertPointsAt(board, "#51000502", "#51000503", "刷子压在别的奖励下面", Depot);
        Check.Equal(null, board.Logic.GuideLine.OrderToOpen, "看过之后没有整张卡能点开的订单");
        Claim();
        AssertPointsAt(board, "#51000506", $"#51000507(name{Low})", "刷子在最上面", Depot);
        Claim();
        AssertPointsAt(board, "#51000504", "#51000505", "还差一把", Depot);
        Claim();
        AssertSays(board, "G4", 51000494, 51000495, "两把刷子", Cell(1), Cell(2));

        Merge(board, (1, 2));
        AssertSilent(board, "只有一件，别处也没有");
        Put(board, 1, Middle);
        AssertSays(board, "G4", 51000496, 51000497, "两件 62", Cell(1), Cell(2));
        Merge(board, (1, 2));
        AssertSays(board, "G4", 51000498, 51000499, "目标是半遮罩格", Cell(2), Cell(9));
        Put(board, 1, High);
        board.Logic.Tap(1);
        AssertSays(board, "G4", 51000498, 51000499, "三件 63 时先教含选中的", Cell(1), Cell(9));
        Merge(board, (1, 9));

        AssertPointsAt(board, "#51000508", "#51000510", "刚合出的化妆包已选中", Cell(9));
        board.Logic.Tap(3);
        AssertPointsAt(board, "#51000508", "#51000509", "化妆包没选中", Cell(9));
        Check.True(board.Logic.GuideLine.Cheer, "化妆包：欢呼");
        Produce(board, 9);
        AssertSilent(board, "用过化妆包后");
        Put(board, 1, High);
        AssertSilent(board, "用过化妆包后不再教合刷子");
    }

    /// <summary>刷子在背包：先说背包，手指指着它；取出后再说临时奖励仓。棋盘满时不教取刷子，让给满盘。</summary>
    private static void BoardGuideMakeupTakesBrushesFromTheBagFirst()
    {
        var board = OnDay(4, LaterDays("62N 0E 0E 0E 0E"));
        board.Logic.OpenOrderDetail(MakeupOrder, 6);
        board.Logic.CloseDetail();
        StoreReward(board, Middle);
        Check.True(board.Logic.StoreToBag(0), "刷子入包");
        board.View.CompleteAll();
        AssertPointsAt(board, "#51000500", $"#51000501(name{Middle})", "刷子在背包", Bag);
        board.Logic.TakeFromBag(0);
        board.View.CompleteAll();
        AssertPointsAt(board, "#51000506", $"#51000507(name{Middle})", "手上有别级的刷子，不说还差一把", Depot);

        var full = OnDay(4, LaterDays("7N 9N 40N 41N 0E"));
        full.Logic.OpenOrderDetail(MakeupOrder, 6);
        full.Logic.CloseDetail();
        StoreReward(full, Low);
        Put(full, 4, 42);
        AssertSays(full, "G6", 51000513, 51000514, "棋盘满时先腾位", Cell(0), Bag);
    }

    /// <summary>提前做完的步骤跳过：看过订单、已有化妆包时直接教点它，没看过时两样都不教；订单已备齐、别的日子都不出现。</summary>
    private static void BoardGuideMakeupSkipsWhatIsDone()
    {
        AssertSilent(OnDay(4, LaterDays("64N 61N 61N 0E 0E")), "没看过订单就有了化妆包");
        AssertSays(OnDay(4, LaterDays("61N 61N 0E 0E 0E")), "G4", "#51000492(name6)", "#51000493", "没看过订单",
            new MergeGuideTarget(MergeGuideTargetKind.Order, MakeupOrder));
        AssertSilent(OnDay(4, LaterDays("61N 61N 6N 0E 0E")), "化妆品订单已备齐");
        AssertSilent(OnDay(4, LaterDays("65N 61N 61N 0E 0E")), "已有更高级的化妆包");
        AssertSilent(OnDay(3, LaterDays("64N 61N 61N 0E 0E")), "第 3 天");

        var storage = new FakeStorage();
        MergeGuideRecords.Offline(storage).Mark(MergeGuideFact.SawMakeupOrder);
        AssertSays(OnDay(4, LaterDays("61N 61N 0E 0E 0E"), Guide(Parameters(), storage)), "G4", 51000494, 51000495, "看过订单", Cell(0), Cell(1));
        AssertPointsAt(OnDay(4, LaterDays("64N 61N 61N 0E 0E"), Guide(Parameters(), storage)), "#51000508", "#51000509", "已有没用过的化妆包",
            Cell(0));
    }

    /// <summary>棋盘上只有一件 8 被订单标出（要两件，不能交付），其余 7 以外都不成对。</summary>
    private static MergeRules FullRules(string cells) => Build(5, cells,
        orders: [new(FirstOrder, [new(8, 2)], [])], days: [new(1, [], [FirstOrder])]);

    /// <summary>
    /// 满盘又没有可合的一对时立即出现，不选订单标出的格子；用过背包后再满也不出现。背包也满、只剩订单要的产品时不出现。
    /// </summary>
    private static void BoardGuideTeachesTheBagOnceWhenFull()
    {
        var board = Open(FullRules("8N 5N 9N 12N 0E"));
        AssertSilent(board, "还有空格");
        Put(board, 4, 40);
        AssertSays(board, "G6", 51000513, 51000514, "满盘", Cell(1), Bag);
        Check.True(board.Logic.StoreToBag(1), "照做");
        board.View.CompleteAll();
        AssertSilent(board, "腾出空位");
        board.Logic.TakeFromBag(0);
        board.View.CompleteAll();
        board.Tick(10, Step);
        AssertSilent(board, "用过背包后再满");

        var source = new Board(FullRules("8N 5N 9N 12N 7N"));
        source.Session.SubmitUnseen(MergeCommand.StoreToBag(1));
        source.Session.SubmitUnseen(MergeCommand.GmPutPiece(1, 40, 0));
        var bagFull = new Board(source.Session.Rules, guide: Guide());
        bagFull.Session.Restore(source.Session.Game);
        bagFull.Tick(10, Step);
        AssertSilent(bagFull, "背包也满");

        var needed = Open(FullRules("8N 64N 11N 13N 61N"));
        needed.Tick(10, Step);
        AssertSilent(needed, "只有订单要的产品");
    }

    /// <summary>
    /// 订单要一件 7：多出来的 7 可以选来入包，保留的那件不选；多出来的一件只能和保留的合时不算可合的一对，两件多出来的才算。
    /// 指着订单时选中保留的 6 才说明已备齐，多出来的 6 照旧。
    /// </summary>
    private static void BoardGuideTreatsSparesOfAnOrderedPieceAsFree()
    {
        // 还缺两件 41，这张订单不能交付，免得引导改教交付。
        static MergeRules Rules7(string cells) => Build(5, cells,
            orders: [new(FirstOrder, [new(Other, 1), new(41, 2)], [])], days: [new(1, [], [FirstOrder])]);

        AssertSays(Open(Rules7("7N 7N 64N 61N 13N")), "G6", 51000513, 51000514, "多出来的一件可以入包，不用等", Cell(1), Bag);
        var pair = Open(Rules7("7N 7N 7N 61N 13N"));
        AssertSilent(pair, "多出来的两件能合，先等玩家动手");
        pair.Tick((int)(FullIdleSeconds / Step), Step);
        AssertSays(pair, "G6", 51000513, 51000514, "停手够久", Cell(1), Bag);

        var deliver = Open("6N 6N 0E 0E 0E");
        deliver.Logic.Tap(0);
        deliver.Tick();
        Check.Equal("#51000541", deliver.Logic.GuideSelectedNote, "保留的一件");
        deliver.Logic.Tap(1);
        deliver.Tick();
        Check.Equal(1, deliver.View.Data.Selected, "选中了多出来的一件");
        Check.Equal(null, deliver.Logic.GuideSelectedNote, "多出来的一件照旧");
    }

    /// <summary>
    /// 还有可合的一对时，停手满配置的秒数才出现，按下重新计时，选没有同款的一件；出现后再按下也不消失，被详情挡住后重新等。
    /// 只剩订单标出的一对时不等。被满盘拒绝时立即出现，当天腾出空位后再满也不用等。
    /// </summary>
    private static void BoardGuideBagWaitsForIdleOrRejection()
    {
        const string cells = "64N 7N 7N 8N 12N";
        int steps = (int)(FullIdleSeconds / Step);
        var idle = Open(FullRules(cells));
        idle.Tick(steps - 1, Step);
        AssertSilent(idle, "停手不够久");
        idle.Logic.OnCellPressed();
        idle.Tick(steps, Step);
        AssertSilent(idle, "按住不算停手");
        idle.Logic.OnGestureEnded();
        idle.Tick(steps - 1, Step);
        AssertSilent(idle, "抬起后重新计时");
        idle.Tick(1, Step);
        AssertSays(idle, "G6", 51000513, 51000514, "停手够久", Cell(4), Bag);
        idle.Logic.OnCellPressed();
        idle.Tick(1, Step);
        AssertSays(idle, "G6", 51000513, 51000514, "出现后按下不消失", Cell(4), Bag);
        idle.Logic.OnGestureEnded();
        idle.Logic.OpenDetail(8, MergeDetailContext.InfoBar);
        idle.Tick(1, Step);
        idle.Logic.CloseDetail();
        idle.Tick(steps - 1, Step);
        AssertSilent(idle, "关掉详情后重新等");
        idle.Tick(1, Step);
        AssertSays(idle, "G6", 51000513, 51000514, "又停手够久", Cell(4), Bag);

        AssertSays(Open(FullRules("8N 8H 64N 12N 40N")), "G6", 51000513, 51000514, "只剩订单标出的一对", Cell(3), Bag);

        var rejected = Open(FullRules(cells));
        rejected.Logic.Tap(0);
        rejected.Logic.Tap(0);
        Check.Equal(MergeRejection.BoardFull, rejected.Session.Submitted[^1].Rejection, "满盘拒绝");
        AssertSays(rejected, "G6", 51000513, 51000514, "被满盘拒绝", Cell(4), Bag);
        rejected.Logic.Tap(4);
        rejected.Logic.Sell();
        rejected.View.CompleteAll();
        Put(rejected, 4, Sellable);
        AssertSays(rejected, "G6", 51000513, 51000514, "当天再满不用等", Cell(4), Bag);
    }

    /// <summary>
    /// 目标在订单栏里时换一句就滑；玩家按着或订单栏在动时不滑，松手停稳后补上。会滑回来的句子（第 2 天新包袋、第 4 天）在玩家自己滑走后，
    /// 停手够久才再滑，引导消失过再出现时重新滑；其余只滑一次，中断过也不再滑，说过别的再说它才算刚出现。目标不在订单栏里时不滑。
    /// </summary>
    private static void BoardGuideRailSlidesWithoutTakingOver()
    {
        const float back = 2;
        MergeGuideLine Line(string key, params MergeGuideTargetKind[] kinds) =>
            new() { Key = key, Text = key, KeepsInView = true, Focus = kinds.Select(kind => new MergeGuideTarget(kind, 7)).ToArray() };
        var rail = new MergeGuideRail();
        MergeGuideTargetKind? Slide(MergeGuideLine? line, bool pressed = false, bool sliding = false) =>
            rail.Advance(line, pressed, sliding, Step, back)?.Kind;

        var order = Line("order", MergeGuideTargetKind.Order);
        Check.Equal(null, Slide(order, pressed: true), "玩家按着");
        Check.Equal(null, Slide(order, sliding: true), "订单栏在动");
        Check.Equal(MergeGuideTargetKind.Order, Slide(order), "停稳后滑");
        Check.Equal(null, Slide(order), "同一句不重复滑");
        Slide(order, pressed: true);
        for (float rest = Step; rest <= back; rest += Step)
            Check.Equal(null, Slide(order), $"松手 {rest} 秒");
        Check.Equal(MergeGuideTargetKind.Order, Slide(order), "停手够久滑回来");

        Slide(order, pressed: true);
        Check.Equal(MergeGuideTargetKind.Depot, Slide(Line("depot", MergeGuideTargetKind.Depot)), "换一句");
        Check.Equal(null, Slide(null), "没有引导");
        Check.Equal(MergeGuideTargetKind.Depot, Slide(Line("depot", MergeGuideTargetKind.Depot)), "同一句再出现");
        Check.Equal(MergeGuideTargetKind.OrderNeed, Slide(Line("bag", MergeGuideTargetKind.Cell, MergeGuideTargetKind.OrderNeed)),
            "新包袋滑到订单的需求格");
        Check.Equal(null, Slide(Line("cells", MergeGuideTargetKind.Cell, MergeGuideTargetKind.Bag)), "目标不在订单栏里");
        Check.Equal(null, Slide(Line("schedule", MergeGuideTargetKind.Schedule)), "日程入口不在订单栏里");

        var once = new MergeGuideLine { Key = "once", Text = "once", Focus = [new(MergeGuideTargetKind.OrderDeliver, 7)] };
        Check.Equal(null, Slide(once, pressed: true), "刚出现时玩家按着");
        Check.Equal(MergeGuideTargetKind.OrderDeliver, Slide(once), "松手后滑这一次");
        Slide(once, pressed: true);
        for (float rest = Step; rest <= 3 * back; rest += Step)
            Check.Equal(null, Slide(once), $"玩家滑走后停手 {rest} 秒也不滑");
        Slide(null);
        Slide(new MergeGuideLine { Key = "hand" });
        Check.Equal(null, Slide(once), "被弹窗打断后再出现不滑");
        Slide(Line("cells", MergeGuideTargetKind.Cell));
        Check.Equal(MergeGuideTargetKind.OrderDeliver, Slide(once), "说过别的之后再说它");

        // 哪些句子会滑回来：第 4 天的会，交付、首单、临时奖励仓不会。
        Check.True(OnDay(4, LaterDays("0E 0E 0E 0E 0E")).Logic.GuideLine.KeepsInView, "第 4 天看订单");
        var depot = OnDay(2, LaterDays("0E 0E 0E 0E 0E"), SecondDayGuide());
        StoreReward(depot, Box);
        Check.True(!depot.Logic.GuideLine.KeepsInView, "第 2 天取奖励");
        Put(depot, 0, StageProductTop);
        Check.True(depot.Logic.GuideLine is { KeepsInView: false } line && line.Key.StartsWith("G5"), "交付");
    }

    /// <summary>
    /// 同时成立时取靠前的：新包袋在交付之前；有可交付订单时第 2 天的其余内容让位；点双层衣箱先于合成，合成先于取奖励。
    /// 没有体力时不教点发射器。
    /// </summary>
    private static void BoardGuideLaterDaysKeepThePriority()
    {
        var board = OnDay(2, LaterDays("66N 65N 65N 0E 0E 0E 0E 0E 0E 0E"), SecondDayGuide());
        StoreReward(board, Box);
        AssertSays(board, "G10", 51000523, 51000524, "已有双层衣箱", Cell(0));

        var merge = OnDay(2, LaterDays("65N 65N 0E 0E 0E"), SecondDayGuide());
        StoreReward(merge, Box);
        AssertSays(merge, "G11", 51000525, 51000526, "合成先于取奖励", Cell(0), Cell(1));
        Put(merge, 4, StageProductTop);
        AssertSays(merge, "G5", 51000511, 51000512, "备齐时让位给交付",
            new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, DayTwoOrder));

        var full = OnDay(2, LaterDays("9N 0E 40N 41N 42N"), SecondDayGuide());
        StoreReward(full, Box);
        AssertSays(full, "G12", 51000529, 51000530, "有空格时教取奖励", Depot);
        Put(full, 1, 43);
        AssertSays(full, "G6", 51000513, 51000514, "满盘先于取奖励", Cell(0), Bag);

        AssertSilent(OnDay(2, LaterDays("66N 0E 0E 0E 0E", stamina: 0), SecondDayGuide()), "没有体力");
        AssertSilent(OnDay(4, LaterDays("64N 0E 0E 0E 0E", stamina: 0)), "第 4 天没有体力");

        var reveal = OnDay(2, OrdersOn(2, "66N 0E 0E 0E 0E", new(DayTwoOrder, [new(StageProductTop, 1)], []),
            new(SecondOrder, [new(8, 1)], [])), SecondDayGuide());
        Put(reveal, 4, 8);
        var ready = new MergeGuideTarget(MergeGuideTargetKind.OrderDeliver, SecondOrder);
        AssertSays(reveal, "G5", 51000511, 51000512, "另一单可交付", ready);
        Produce(reveal, 0);
        reveal.Tick();
        Check.Equal("G3", reveal.Logic.GuideLine?.Key.Split(':')[0], "新包袋先于交付");
        reveal.Logic.OnCellPressed();
        AssertSays(reveal, "G5", 51000511, 51000512, "新包袋提示结束后回到交付", ready);

        var makeup = OnDay(4, LaterDays("0E 0E 0E 0E 0E"));
        Put(makeup, 0, 8);
        Put(makeup, 1, 8);
        Check.True(makeup.View.Data.Orders.Exists(order => order.Deliverable), "第 4 天另一单可交付");
        AssertPointsAt(makeup, "#51000492(name6)", "#51000493", "化妆品不让位给交付",
            new MergeGuideTarget(MergeGuideTargetKind.Order, MakeupOrder));
    }

    /// <summary>第 <paramref name="day"/> 天的订单是 <paramref name="orders"/>，之前每天一单要一件 8。</summary>
    private static MergeRules OrdersOn(int day, string cells, params MergeOrder[] orders)
    {
        var earlier = Enumerable.Range(1, day - 1).Select(id => new MergeOrder(id, [new(8, 1)], [])).ToArray();
        return Build(5, cells, orders: [.. earlier, .. orders],
            days: [.. earlier.Select(order => new MergeDay(order.Id, [Gold(1)], [order.Id])),
                new(day, [], orders.Select(order => order.Id).ToArray())]);
    }

    /// <summary>当天订单都交完后只说去拍照：没用过背包又满盘、看过订单又有没用过的化妆包时都不说话。</summary>
    private static void BoardGuideOnlyTeachesTheShootOnceOrdersAreDone()
    {
        var full = OnDay(3, LaterDays("7N 9N 40N 41N 0E"));
        Put(full, 4, 8);
        full.Logic.DeliverOrder(0);
        full.View.CompleteAll();
        Put(full, 4, 43);
        full.Tick(10, Step);
        Check.Equal(0, full.View.Data.Orders.Count, "第 3 天交完了");
        AssertSilent(full, "交完后满盘");

        var storage = new FakeStorage();
        MergeGuideRecords.Offline(storage).Mark(MergeGuideFact.SawMakeupOrder);
        var makeup = OnDay(4, LaterDays("64N 6N 8N 8N 0E 0E 0E 0E 0E 0E"), Guide(Parameters(), storage));
        AssertPointsAt(makeup, "#51000508", "#51000509", "交完之前教点化妆包", Cell(0));
        foreach (int order in new[] { 0, 1 })
        {
            makeup.Logic.DeliverOrder(order);
            makeup.View.CompleteAll();
        }
        Check.Equal(0, makeup.View.Data.Orders.Count, "第 4 天交完了");
        AssertSilent(makeup, "交完后不再教化妆包");
    }

    /// <summary>两张订单要同一种化妆品时，点开没在教的那张不算看过。</summary>
    private static void BoardGuideCountsOnlyTheTaughtOrderAsSeen()
    {
        var storage = new FakeStorage();
        bool Seen() => MergeGuideRecords.Offline(storage).Has(MergeGuideFact.SawMakeupOrder);
        var board = OnDay(4, OrdersOn(4, "0E 0E 0E 0E 0E", new(MakeupOrder, [new(6, 1)], []),
            new(SecondOrder, [new(6, 2)], [])), Guide(Parameters(), storage));
        Check.Equal(MakeupOrder, board.Logic.GuideLine?.OrderToOpen, "教的是第一张");
        board.Logic.OpenOrderDetail(SecondOrder, 6);
        Check.True(board.View.Data.Detail != null, "另一张照样能点开");
        board.Logic.CloseDetail();
        Check.True(!Seen(), "点开的是另一张");
        board.Logic.OpenOrderDetail(MakeupOrder, 6);
        Check.True(Seen(), "点开了教的这张");
    }

    /// <summary>
    /// 只有被接受的操作才记下，存进本机。状态被快照替换不会记下任何事；没同步完的操作被快照丢弃时撤回它们记下的，已同步的保留。
    /// </summary>
    private static void BoardGuideRemembersOnlyCommittedDeeds()
    {
        var storage = new FakeStorage();
        bool Has(MergeGuideFact fact) => MergeGuideRecords.Offline(storage).Has(fact);
        var board = OnDay(2, LaterDays("66N 64N 0E 0E 0E 0E 0E 0E 0E 0E"), SecondDayGuide(storage));
        Check.True(!Has(MergeGuideFact.UsedDoubleSuitcase) && !Has(MergeGuideFact.UsedMakeupPouch), "恢复出来的棋盘什么都不记");
        Put(board, 9, StageProduct);
        Check.True(!Has(MergeGuideFact.MadeFirstBag), "不是产出来的不算");

        board.Session.PendingCount = 1;
        Produce(board, 0);
        Check.True(Has(MergeGuideFact.UsedDoubleSuitcase) && Has(MergeGuideFact.MadeFirstBag), "用过双层衣箱、产出过包袋");
        board.Session.PendingCount = 0;
        board.Logic.OnBoardChanged(board.Session);
        board.Session.PendingCount = 2;
        Produce(board, 1);
        Check.True(board.Logic.StoreToBag(9), "入包");
        Check.True(Has(MergeGuideFact.UsedMakeupPouch) && Has(MergeGuideFact.UsedBag), "用过化妆包、用过背包");

        board.Session.NeedsReplay = true;
        board.Session.Restore(board.Session.Game);
        Check.True(!Has(MergeGuideFact.UsedMakeupPouch) && !Has(MergeGuideFact.UsedBag), "没同步完就被丢弃的撤回");
        Check.True(Has(MergeGuideFact.UsedDoubleSuitcase) && Has(MergeGuideFact.MadeFirstBag), "已同步的保留");

        Produce(board, 1);
        board.Session.NeedsReplay = false;
        board.Session.Restore(board.Session.Game);
        Check.True(Has(MergeGuideFact.UsedMakeupPouch), "没有丢弃操作的恢复不撤回");
    }

    /// <summary>
    /// 玩家一直在操作、待确认数从没回到 0 时，已确认的那几步照样算同步了：之后的恢复只撤回还没确认的。
    /// 页面被盖住没有每帧调用时，确认也算数。
    /// </summary>
    private static void BoardGuideKeepsDeedsOnceConfirmed()
    {
        foreach (bool ticks in new[] { true, false })
        {
            var storage = new FakeStorage();
            var records = () => MergeGuideRecords.Offline(storage);
            var board = OnDay(2, LaterDays("66N 64N 7N 9N 0E 0E 0E 0E 0E 0E"), SecondDayGuide(storage));
            string what = ticks ? "每帧推进" : "页面被盖住";

            // 会话里等确认的指令数变成 count，和联机会话一样通知一次。
            void Pending(int count)
            {
                board.Session.PendingCount = count;
                board.Logic.OnBoardChanged(board.Session);
                if (ticks)
                    board.Tick();
            }

            board.Session.PendingCount = 1;
            Check.True(board.Logic.StoreToBag(3), "入包");
            board.View.CompleteAll();
            board.Session.PendingCount = 2;
            Produce(board, 1);
            Pending(1);
            board.Session.PendingCount = 2;
            Check.True(board.Logic.Drag(2, 9), "移动");
            board.View.CompleteAll();

            board.Session.PendingCount = 0;
            board.Session.NeedsReplay = true;
            board.Session.Restore(board.Session.Game);
            Check.True(records().Has(MergeGuideFact.UsedBag), $"{what}：入包已确认，不撤回");
            Check.True(!records().Has(MergeGuideFact.UsedMakeupPouch), $"{what}：点化妆包没确认，撤回");
        }
    }

    // 应援和三种道具的记录，这些位在旧版存档里都是 0。
    private static readonly MergeGuideFact[] s_assistAndToolFacts =
    [
        MergeGuideFact.TaughtAssist, MergeGuideFact.IntroducedStyler, MergeGuideFact.TaughtStyler,
        MergeGuideFact.IntroducedButterfly, MergeGuideFact.TaughtButterfly, MergeGuideFact.IntroducedMagnet, MergeGuideFact.TaughtMagnet
    ];

    /// <summary>
    /// 旧版存下的数（位值写死，是存档格式）照原来的意思读出，新加的都算没教过；新加的各占一位，存下再读只有它自己，清空离线记录时一起清。
    /// </summary>
    private static void BoardGuideReadsRecordsSavedByEarlierBuilds()
    {
        var earlier = new[]
        {
            (1, MergeGuideFact.UsedDoubleSuitcase), (2, MergeGuideFact.UsedMakeupPouch), (4, MergeGuideFact.MadeFirstBag),
            (8, MergeGuideFact.SawMakeupOrder), (16, MergeGuideFact.UsedBag)
        };
        var all = earlier.Select(item => item.Item2).Concat(s_assistAndToolFacts).ToArray();
        void Holds(FakeStorage storage, string what, params MergeGuideFact[] facts) =>
            Check.Sequence(facts, all.Where(MergeGuideRecords.Offline(storage).Has), what);

        foreach (var (saved, fact) in earlier)
        {
            var storage = new FakeStorage();
            storage.Save("BoardGuide.local", saved);
            Holds(storage, $"旧存档 {saved}", fact);
        }
        var full = new FakeStorage();
        full.Save("BoardGuide.local", 31);
        MergeGuideRecords.Offline(full).Mark(MergeGuideFact.TaughtAssist);
        Holds(full, "旧存档上再记新的", [.. earlier.Select(item => item.Item2), MergeGuideFact.TaughtAssist]);

        foreach (var fact in s_assistAndToolFacts)
        {
            var storage = new FakeStorage();
            MergeGuideRecords.Offline(storage).Mark(fact);
            Holds(storage, $"存下 {fact} 再读", fact);
            MergeGuideRecords.Offline(storage).Clear();
            Holds(storage, $"清空 {fact}");
        }
    }

    /// <summary>用过道具由操作记下，操作没同步完就被丢弃时撤回；跳过和看完不由操作记下，不撤回。</summary>
    private static void BoardGuideTakesBackOnlyToolUse()
    {
        var storage = new FakeStorage();
        var records = MergeGuideRecords.Offline(storage);
        var history = new MergeGuideHistory(records);
        bool Has(MergeGuideFact fact) => MergeGuideRecords.Offline(storage).Has(fact);

        records.Mark(MergeGuideFact.IntroducedStyler);
        records.Mark(MergeGuideFact.TaughtMagnet);
        history.OnCommitted();
        history.Mark(MergeGuideFact.TaughtStyler);
        history.Mark(MergeGuideFact.TaughtMagnet);
        Check.True(Has(MergeGuideFact.TaughtStyler), "用过造型机");
        history.OnRestored(discarded: true);
        Check.True(!Has(MergeGuideFact.TaughtStyler) && Has(MergeGuideFact.IntroducedStyler), "没同步的使用撤回，回到等着示范");
        Check.True(Has(MergeGuideFact.TaughtMagnet), "跳过之后又用，丢弃时仍算教完");

        history.OnCommitted();
        history.Mark(MergeGuideFact.TaughtStyler);
        history.OnPendingChanged(0);
        history.OnRestored(discarded: true);
        Check.True(Has(MergeGuideFact.TaughtStyler), "已同步的使用不撤回");
    }

    /// <summary>
    /// GM 重看：只清这个账号的记录，棋盘不变，没做过的那句立即回来，手指次数从头算；重看之前没同步的操作再被丢弃，不影响之后记下的。
    /// </summary>
    private static void BoardGuideReplayStartsOver()
    {
        var storage = new FakeStorage();
        MergeGuideRecords.Online(storage, 1, 7).Mark(MergeGuideFact.UsedDoubleSuitcase);
        var guide = SecondDayGuide(storage);
        // 当天的订单不要包袋，产出后不会先说新包袋。
        var board = OnDay(2, LaterDays("66N 0E 0E 0E 0E 0E 0E 0E 0E 0E", secondDayNeed: 8), guide);
        AssertSays(board, "G10", 51000523, 51000524, "没用过双层衣箱", Cell(0));
        board.Session.PendingCount = 1;
        Produce(board, 0);
        board.Tick();
        AssertSilent(board, "用过之后");
        guide.Records.CountHand(2);
        foreach (var fact in s_assistAndToolFacts)
            guide.Records.Mark(fact);

        int[] cells = board.Session.State.Cells.ToArray();
        int committed = board.Session.Committed.Count;
        guide.Replay();
        board.Tick();
        AssertSays(board, "G10", 51000523, 51000524, "重看", Cell(0));
        var saved = MergeGuideRecords.Offline(storage);
        Check.True(!s_assistAndToolFacts.Append(MergeGuideFact.UsedDoubleSuitcase).Append(MergeGuideFact.MadeFirstBag).Any(saved.Has),
            "离线棋盘的记录都清空");
        Check.Equal(0, saved.HandCount(2), "手指次数从头算");
        Check.True(MergeGuideRecords.Online(storage, 1, 7).Has(MergeGuideFact.UsedDoubleSuitcase), "别的账号不变");
        Check.Sequence(cells, board.Session.State.Cells, "不改棋盘");
        Check.Equal(committed, board.Session.Committed.Count, "不提交指令");

        guide.Records.Mark(MergeGuideFact.UsedDoubleSuitcase);
        board.Session.NeedsReplay = true;
        board.Session.Restore(board.Session.Game);
        Check.True(MergeGuideRecords.Offline(storage).Has(MergeGuideFact.UsedDoubleSuitcase), "重看之前的操作被丢弃，不撤回之后记下的");
    }

    /// <summary>引导关着时重看：别的记录照样清空，棋盘上和临时奖励仓里的道具仍算教完，没有的不算；开着时手上的道具也重新教。</summary>
    private static void BoardGuideReplayWhileOffKeepsHeldToolsTaught()
    {
        foreach (bool enabled in new[] { false, true })
        {
            var storage = new FakeStorage();
            var guide = SecondDayGuide(storage);
            guide.Enabled = enabled;
            var board = OnDay(2, LaterDays("66N 0E 0E 0E 0E 0E 0E 0E 0E 0E"), guide);
            Put(board, 3, Styler);
            board.Session.TrySubmit(MergeCommand.GmStoreReward(Magnet), out var rejection);
            Check.Equal(MergeRejection.None, rejection, "GM 往临时奖励仓放磁铁");
            board.View.CompleteAll();
            foreach (var fact in s_assistAndToolFacts.Append(MergeGuideFact.UsedBag))
                guide.Records.Mark(fact);

            guide.Replay();
            var saved = MergeGuideRecords.Offline(storage);
            Check.Sequence(enabled ? [] : [MergeGuideFact.TaughtStyler, MergeGuideFact.TaughtMagnet],
                s_assistAndToolFacts.Append(MergeGuideFact.UsedBag).Where(saved.Has), enabled ? "开着" : "关着");
        }
    }

    private const float DepotIdleSeconds = 2;

    /// <summary>开着手指提示的引导：默认发射器等 1、2、3 秒，临时奖励仓停手 2 秒，开放到第 2 天。</summary>
    private static MergeGuideWatch HandGuide(FakeStorage? storage = null, int lastDay = 2, params float[] waits)
    {
        var parameters = Parameters();
        parameters.HandLastDay = lastDay;
        parameters.EmitterHandWaitSeconds = waits.Length > 0 ? waits : [1, 2, 3];
        parameters.DepotHandIdleSeconds = DepotIdleSeconds;
        return Guide(parameters, storage ?? new FakeStorage());
    }

    /// <summary>三天，每天依次两单：要 <paramref name="first"/>、要一件 2（发射器 20 造）。</summary>
    private static MergeRules HandRules(string cells, PieceCount[] first, int stamina = StaminaMax)
    {
        MergeOrder[] orders = Enumerable.Range(1, 6).Select(id =>
            new MergeOrder(100 + id, id % 2 == 1 ? first : [new(Merged, 1)], [])).ToArray();
        return Build(5, cells, Settings(initialStamina: stamina), emitterLayers: 5, orders: orders,
            days: [new(1, [Gold(1)], [101, 102]), new(2, [Gold(1)], [103, 104]), new(3, [], [105, 106])]);
    }

    /// <summary>发射器 20 在格 0 的棋盘，第一单要一件 3；格 1、3 是能合的一对普通棋子，没有别的引导。</summary>
    private static MergeRules OneEmitter() => HandRules("20N 7N 9N 7N 0E 0E 0E 0E 0E 0E", [new(3, 1)]);

    private static Board WithHands(MergeRules rules, MergeGuideWatch? guide = null)
    {
        var board = new Board(rules, guide: guide ?? HandGuide());
        board.Tick();
        return board;
    }

    /// <summary>现在手指指着什么，没有手指为空。</summary>
    private static (MergeGuideTargetKind, int)? HandOf(Board board) =>
        board.Logic.GuideLine?.Hand is { } hand ? (hand.Kind, hand.Id) : null;

    /// <summary>只有手指，没有对白、高亮和箭头。</summary>
    private static void AssertOnlyHand(Board board, MergeGuideTarget target, string what)
    {
        Check.Equal<(MergeGuideTargetKind, int)?>((target.Kind, target.Id), HandOf(board), $"{what}：手指目标");
        var line = board.Logic.GuideLine;
        Check.True(line.Text == null && line.Lead == null && line.Focus.Count == 0 && !line.Arrow, $"{what}：只有手指");
    }

    private static void AssertNoHand(Board board, string what) => Check.Equal(null, HandOf(board), $"{what}：没有手指");

    /// <summary>再过几秒手指出现。</summary>
    private static float SecondsToHand(Board board, string what)
    {
        for (int steps = 1; steps <= 40; steps++)
        {
            board.Tick(1, Step);
            if (HandOf(board) != null)
                return steps * Step;
        }
        throw new CheckFailed($"{what}：手指一直没有出现");
    }

    /// <summary>点一下发射器所在格但不生产：先选中别的格。</summary>
    private static void TapEmitterOnly(Board board, int emitter, int other)
    {
        board.Logic.Tap(other);
        board.Logic.Tap(emitter);
    }

    /// <summary>
    /// 等待按次循环（1、2、3、1 秒），点发射器（选中或生产）后重新计时；手指没真正出现过不算一次；换天从头。
    /// </summary>
    private static void BoardGuideEmitterHandWaitsLongerEachTime()
    {
        var storage = new FakeStorage();
        var board = WithHands(OneEmitter(), HandGuide(storage));
        foreach (float expected in new[] { 1f, 2f, 3f, 1f })
        {
            Check.Equal(expected, SecondsToHand(board, $"等 {expected} 秒"), "这次的等待");
            AssertOnlyHand(board, Cell(0), $"等 {expected} 秒");
            board.Logic.OnGuideHandShown();
            board.Logic.OnGuideHandShown();
            TapEmitterOnly(board, 0, 1);
            AssertSilent(board, "点了发射器");
        }

        Check.Equal(2f, SecondsToHand(board, "第五次"), "第五次的等待");
        TapEmitterOnly(board, 0, 1);
        Check.Equal(2f, SecondsToHand(board, "没告知出现"), "上一次没真正出现，不计次");
        board.Logic.OnGuideHandShown();
        Produce(board, 0);
        Check.Equal(3f, SecondsToHand(board, "生产之后"), "生产后重新计时");

        var next = OnDay(2, OneEmitter(), HandGuide(storage));
        Check.Equal(1f, SecondsToHand(next, "第 2 天"), "换天从头");
    }

    /// <summary>
    /// 按下、选中、合成普通棋子只暂时藏起手指，不重新等、不多计次，等待中途也照常走；按在别处同样立刻藏起。
    /// 弹窗、切到后台、快照恢复后从头等。
    /// </summary>
    private static void BoardGuideEmitterHandKeepsWaitingThroughOtherMoves()
    {
        var storage = new FakeStorage();
        var board = WithHands(OneEmitter(), HandGuide(storage, waits: [2, 4]));
        board.Tick(2, Step);
        board.Logic.OnCellPressed();
        board.Logic.Tap(1);
        board.Tick(1, Step);
        board.Logic.OnGestureEnded();
        AssertNoHand(board, "还没到时间");
        board.Tick(1, Step);
        AssertOnlyHand(board, Cell(0), "中途操作普通棋子不重新等");
        board.Logic.OnGuideHandShown();

        board.Logic.OnCellPressed();
        AssertSilent(board, "按下棋盘格立刻藏起");
        board.Tick(4, Step);
        AssertSilent(board, "按着");
        board.Logic.OnGestureEnded();
        board.Logic.Drag(1, 3);
        board.Tick();
        AssertSilent(board, "合成表现播放中");
        board.View.CompleteAll();
        board.Tick();
        AssertOnlyHand(board, Cell(0), "合成普通棋子之后");
        board.Logic.SetPointerDown(true);
        AssertSilent(board, "按下别处立刻藏起");
        board.Tick();
        AssertSilent(board, "按着别处");
        board.Logic.SetPointerDown(false);
        board.Tick();
        AssertOnlyHand(board, Cell(0), "抬起后");
        board.Logic.SetOrderBar(sliding: true, depotVisible: false);
        board.Tick();
        AssertSilent(board, "订单栏滑动时让开");
        board.Logic.SetOrderBar(sliding: false, depotVisible: false);
        board.Tick();
        AssertOnlyHand(board, Cell(0), "订单栏停稳后");
        board.Logic.OnGuideHandShown();
        Check.Equal(1, MergeGuideRecords.Offline(storage).HandCount(1), "只算一次");

        void AssertRestarts(string what, Action interrupt)
        {
            interrupt();
            board.Tick();
            AssertNoHand(board, what);
            Check.Equal(4f, SecondsToHand(board, what), $"{what}后从头等");
        }

        AssertRestarts("弹窗", () => { board.OverlayOpen = true; board.Tick(); board.OverlayOpen = false; });
        AssertRestarts("切到后台", () => { board.Logic.SetForeground(false); board.Logic.SetForeground(true); });
        AssertRestarts("快照恢复", () => board.Session.Restore(board.Session.Game));

        // 交付的表现播完才开始等。
        var deliver = OnDay(3, HandRules("20N 3N 0E 0E 0E 0E 0E 0E 0E 0E", [new(3, 1)]), HandGuide(lastDay: 3, waits: [2]));
        deliver.Tick(3, Step);
        deliver.Logic.DeliverOrder(0);
        deliver.Tick(10, Step);
        AssertSilent(deliver, "交付表现播放中");
        deliver.View.CompleteAll();
        Check.Equal(2f, SecondsToHand(deliver, "交付"), "交付播完后从头等");
    }

    /// <summary>
    /// 只看第一张没备齐的订单：跳过备齐的，按需求顺序取第一项造得出来的，等级高的发射器优先，充能中、盖着、自动的不算；
    /// 那张订单造不出来时不指向后面订单的发射器。
    /// </summary>
    private static void BoardGuideEmitterHandPicksTheFirstUnfinishedOrder()
    {
        PieceCount[] bag = [new(StageProductTop, 1)], hat = [new(6, 1)], none = [new(8, 1)];
        void AssertPicks(string cells, PieceCount[] first, int expected, string what)
        {
            var board = WithHands(HandRules(cells, first));
            SecondsToHand(board, what);
            AssertOnlyHand(board, Cell(expected), what);
        }

        AssertPicks("65N 20N 66N 66N 0E", bag, 2, "等级高的优先，同级取靠前的");
        AssertPicks("65N 20N 66H 0E 0E", bag, 0, "盖着的不算");
        AssertPicks("66N 20N 0E 0E 0E", [new(8, 1), new(Merged, 1)], 1, "第一项造不出来看下一项");
        AssertPicks("65N 66N 6N 0E 0E", [new(6, 1), new(StageProductTop, 1)], 1, "已经够了的一项不看");

        // 第 1、2 天有可交付订单时先教交付（G5），所以在第 3 天看。
        var ready = OnDay(3, HandRules("66N 20N 71N 0E 0E", bag), HandGuide(lastDay: 3));
        SecondsToHand(ready, "第一单备齐后");
        AssertOnlyHand(ready, Cell(1), "第一单备齐后看第二单");

        foreach (var (cells, first, what) in new[]
                 {
                     ("20N 0E 0E 0E 0E", none, "第一单没有能造的发射器"), ("20N 64N 0E 0E 0E", bag, "同链但造不出来"),
                     ("20N 30N 0E 0E 0E", hat, "自动发射器")
                 })
        {
            var board = WithHands(HandRules(cells, first));
            board.Tick(20, Step);
            AssertNoHand(board, what);
        }

        var charging = WithHands(HandRules("65N 66N 0E 0E 0E 0E 0E 0E 0E 0E", [new(StageProductTop, 3)]));
        charging.ProduceTwice(1);
        charging.View.CompleteAll();
        SecondsToHand(charging, "充能中");
        AssertOnlyHand(charging, Cell(0), "等级高的在充能时指向低一级的");
    }

    /// <summary>没有体力、没有空格、过了最后开放日时不出现；最后一天还出现。</summary>
    private static void BoardGuideEmitterHandNeedsStaminaSpaceAndAnEarlyDay()
    {
        PieceCount[] need = [new(Merged, 2)];
        void AssertNever(Board board, string what)
        {
            board.Tick(20, Step);
            AssertNoHand(board, what);
        }

        AssertNever(WithHands(HandRules("20N 7N 0E 0E 0E", need, stamina: 0)), "没有体力");
        AssertNever(WithHands(HandRules("20N 7N 9N 12N 40N", need)), "没有空格");
        AssertNever(OnDay(3, OneEmitter(), HandGuide(lastDay: 2)), "过了最后开放日");
        var last = OnDay(2, OneEmitter(), HandGuide(lastDay: 2));
        SecondsToHand(last, "最后开放日");
        AssertOnlyHand(last, Cell(0), "最后开放日");

        var closed = OnDay(3, OneEmitter(), HandGuide(lastDay: 2));
        StoreReward(closed, Other);
        closed.Logic.SetOrderBar(sliding: false, depotVisible: true);
        AssertNever(closed, "过了最后开放日，临时奖励仓也不出现");
    }

    /// <summary>临时奖励仓里有东西、没有可用发射器的棋盘，入口完整可见。</summary>
    private static Board WithReward(string cells = "7N 9N 0E 0E 0E", int piece = SingleLevel)
    {
        var board = WithHands(HandRules(cells, [new(8, 1)]));
        StoreReward(board, piece);
        board.Logic.SetOrderBar(sliding: false, depotVisible: true);
        return board;
    }

    /// <summary>停手满配置的秒数才出现，按下立刻藏起并重新等；入口没完整露出、仓空、满盘、有别的引导时不出现。</summary>
    private static void BoardGuideDepotHandWaitsForIdle()
    {
        var board = WithReward();
        Check.Equal(DepotIdleSeconds, SecondsToHand(board, "停手"), "停手的秒数");
        AssertOnlyHand(board, Depot, "停手够久");
        board.Logic.SetPointerDown(true);
        AssertSilent(board, "按下立刻藏起");
        board.Tick(10, Step);
        AssertSilent(board, "按着不算停手");
        board.Logic.SetPointerDown(false);
        Check.Equal(DepotIdleSeconds, SecondsToHand(board, "抬起后"), "抬起后重新等");

        board.Logic.SetOrderBar(sliding: false, depotVisible: false);
        board.Tick();
        AssertSilent(board, "入口没完整露出");
        board.Logic.SetOrderBar(sliding: true, depotVisible: true);
        board.Tick();
        AssertSilent(board, "订单栏在滑动");
        board.Logic.SetOrderBar(sliding: false, depotVisible: true);
        board.Tick();
        AssertOnlyHand(board, Depot, "重新完整露出");
        board.Logic.ClaimReward();
        board.View.CompleteAll();
        board.Tick(10, Step);
        AssertSilent(board, "仓空了");

        // 操作生效就重新等，它的表现播放时照常计。
        var moved = WithReward();
        moved.Tick(1, Step);
        moved.Logic.Drag(0, 2);
        moved.Tick((int)(DepotIdleSeconds / Step) - 1, Step);
        moved.View.CompleteAll();
        moved.Tick();
        AssertSilent(moved, "移动后还没停手够久");
        moved.Tick(1, Step);
        AssertOnlyHand(moved, Depot, "从移动生效起算");

        var done = OnDay(3, HandRules("3N 2N 7N 0E 0E", [new(3, 1)]), HandGuide(lastDay: 3));
        StoreReward(done, SingleLevel);
        done.Logic.SetOrderBar(sliding: false, depotVisible: true);
        foreach (int order in new[] { 0, 1 })
        {
            done.Logic.DeliverOrder(order);
            done.View.CompleteAll();
        }
        done.Tick(10, Step);
        AssertSilent(done, "当天订单都交完了");

        var untold = WithHands(HandRules("7N 9N 0E 0E 0E", [new(8, 1)]));
        StoreReward(untold, SingleLevel);
        untold.Tick(10, Step);
        AssertSilent(untold, "画面没告知入口可见");

        var full = WithReward("7N 9N 12N 40N 41N");
        full.Tick(10, Step);
        AssertNoHand(full, "满盘");
        var taught = WithReward("5N 5N 0E 0E 0E");
        taught.Tick(10, Step);
        AssertSays(taught, "G8", 51000517, 51000518, "有别的引导", Cell(0), Cell(1));
    }

    /// <summary>
    /// 教点衣箱的 G9、G10 和取奖励的 G12 显示时，手指加在同一句上，身份不变；手指该指的发射器不是教的那台时不出现。
    /// </summary>
    private static void BoardGuideHandsJoinOnlyTheirOwnLesson()
    {
        void AssertJoins(Board board, string number, MergeGuideTarget target)
        {
            string key = board.Logic.GuideLine.Key, text = board.Logic.GuideLine.Text;
            AssertNoHand(board, $"{number} 刚出现");
            SecondsToHand(board, number);
            Check.Equal(number, key.Split(':')[0], "编号");
            Check.Equal<(MergeGuideTargetKind, int)?>((target.Kind, target.Id), HandOf(board), $"{number}：手指目标");
            Check.Equal(key, board.Logic.GuideLine.Key, $"{number}：还是同一句");
            Check.Equal(text, board.Logic.GuideLine.Text, $"{number}：对白还在");
            board.Logic.OnCellPressed();
            Check.Equal(key, board.Logic.GuideLine.Key, $"{number}：按下后对白还在");
            AssertNoHand(board, $"{number}：按下");
        }

        PieceCount[] hat = [new(6, 1)], bag = [new(StageProductTop, 1)];
        AssertJoins(WithHands(HandRules("7N 64N 0E 0E 0E", hat)), "G9", Cell(1));
        AssertJoins(OnDay(2, HandRules("7N 66N 0E 0E 0E", bag), HandGuide()), "G10", Cell(1));
        var depot = OnDay(2, HandRules("7N 9N 0E 0E 0E", bag), HandGuide());
        StoreReward(depot, High);
        depot.Logic.SetOrderBar(sliding: false, depotVisible: true);
        AssertJoins(depot, "G12", Depot);

        var other = WithHands(HandRules("64N 65N 0E 0E 0E", hat));
        other.Tick(20, Step);
        AssertSays(other, "G9", 51000520, 51000521, "该用的是另一台", Cell(0));
    }

    /// <summary>两种同时成立时显示发射器；临时奖励仓的手指不算发射器的次数。</summary>
    private static void BoardGuideEmitterHandComesBeforeTheDepot()
    {
        var storage = new FakeStorage();
        var board = WithHands(OneEmitter(), HandGuide(storage, waits: [3, 5]));
        StoreReward(board, SingleLevel);
        board.Logic.SetOrderBar(sliding: false, depotVisible: true);
        Check.Equal(DepotIdleSeconds, SecondsToHand(board, "先到临时奖励仓"), "临时奖励仓先等够");
        AssertOnlyHand(board, Depot, "发射器还没等够");
        board.Logic.OnGuideHandShown();
        Check.Equal(0, MergeGuideRecords.Offline(storage).HandCount(1), "临时奖励仓不计次");
        board.Tick(2, Step);
        AssertOnlyHand(board, Cell(0), "发射器等够后换成它");
        board.Logic.OnGuideHandShown();
        Check.Equal(1, MergeGuideRecords.Offline(storage).HandCount(1), "发射器计次");
        TapEmitterOnly(board, 0, 1);
        board.Tick(1, Step);
        AssertOnlyHand(board, Depot, "点过发射器，停手已够久");
    }

    /// <summary>当天次数按账号存本机，重新打开后接着算；清空离线记录后从头。</summary>
    private static void BoardGuideHandCountStaysWithTheDayAndAccount()
    {
        var storage = new FakeStorage();
        var first = WithHands(OneEmitter(), HandGuide(storage));
        SecondsToHand(first, "第一次");
        first.Logic.OnGuideHandShown();
        Check.Equal(2f, SecondsToHand(WithHands(OneEmitter(), HandGuide(storage)), "重新打开"), "重新打开后接着算");

        var account = MergeGuideRecords.Online(storage, 1, 7);
        Check.Equal(0, account.HandCount(1), "离线的次数不算到账号上");
        account.CountHand(3);
        account.CountHand(3);
        Check.Equal(2, MergeGuideRecords.Online(storage, 1, 7).HandCount(3), "账号自己的次数");
        Check.Equal(0, account.HandCount(4), "换天从 0 起");
        account.CountHand(4);
        Check.Equal(1, MergeGuideRecords.Online(storage, 1, 7).HandCount(4), "新一天的次数");

        MergeGuideRecords.Offline(storage).Clear();
        Check.Equal(0, MergeGuideRecords.Offline(storage).HandCount(1), "清空离线记录");
        Check.Equal(1, MergeGuideRecords.Online(storage, 1, 7).HandCount(4), "不影响账号");
    }

    /// <summary>
    /// 发射器手指显示时合成吸引停播，藏起后恢复；临时奖励仓手指和合成吸引轮流，各占一个检查间隔，没有能合的一对时手指一直在；
    /// 手指加在对白上时仍按对白停播。
    /// </summary>
    private static void BoardGuideHandsTakeTurnsWithAttracts()
    {
        var board = WithHands(HandRules("20N 7N 7N 0E 0E", [new(Merged, 1)]), HandGuide(waits: [2]));
        board.AttractInterval = 1;
        board.Tick(3, Step);
        Check.Sequence([(1, 2)], board.View.Attracts, "发射器还没等够时照常播");
        SecondsToHand(board, "发射器");
        board.Tick(4, 1);
        AssertOnlyHand(board, Cell(0), "发射器手指一直在");
        Check.Equal(1, board.View.Attracts.Count, "发射器手指显示时停播");
        TapEmitterOnly(board, 0, 1);
        board.Tick(1, 1);
        Check.Equal(2, board.View.Attracts.Count, "手指藏起后恢复");

        var depot = WithReward("7N 7N 0E 0E 0E");
        depot.AttractInterval = 1;
        for (int turn = 0; turn < 3; turn++)
        {
            depot.Tick(1, 1);
            depot.Tick();
            AssertNoHand(depot, "合成吸引在播");
            Check.Equal(turn + 1, depot.View.Attracts.Count, "轮到合成吸引");
            depot.Tick(1, 1);
            depot.Tick();
            AssertOnlyHand(depot, Depot, "轮到手指");
            Check.Equal(turn + 1, depot.View.AttractStops, "手指出现时吸引停下");
        }

        var alone = WithReward();
        alone.AttractInterval = 1;
        alone.Tick((int)DepotIdleSeconds, 1);
        for (int i = 0; i < 4; i++)
        {
            alone.Tick(1, 1);
            AssertOnlyHand(alone, Depot, "没有能合的一对");
        }

        var taught = WithHands(HandRules("64N 7N 7N 0E 0E", [new(6, 1)]));
        SecondsToHand(taught, "G9 的手指");
        taught.AttractInterval = 1;
        taught.Tick(2, 1);
        Check.Equal(0, taught.View.Attracts.Count, "对白显示时停播");
    }

    /// <summary>
    /// 引导显示时信息栏换成对应的短句；选中棋子、撤销提示、会话状态优先，只有新包袋那一句盖过选中。
    /// 选中着时，指着订单的句子把有订单底板的棋子说明换成已备齐，教合衣箱的句子换掉手提衣箱的说明。只有手指、引导收起或关掉时照旧。
    /// </summary>
    private static void BoardGuideInfoBarFollowsTheLine()
    {
        void AssertNote(Board board, string? note, string what)
        {
            board.Tick();
            Check.Equal(note, board.Logic.GuideNote, what);
        }

        const string usual = "#51000534";
        var board = Open(OpeningCells);
        AssertNote(board, usual, "开局教学");
        board.Logic.Tap(0);
        AssertNote(board, null, "选中了棋子");
        board.Logic.Tap(4);
        AssertNote(board, usual, "取消选中");
        board.OverlayOpen = true;
        AssertNote(board, null, "弹窗开着，引导收起");
        board.OverlayOpen = false;
        board.Session.Notice = "恢复了";
        board.Logic.Refresh();
        AssertNote(board, null, "会话状态优先");
        board.Session.Notice = "";
        board.Logic.Refresh();
        AssertNote(board, usual, "状态消失");

        var hat = Open($"5N 5N {Sellable}N 0E 0E");
        hat.Logic.Tap(2);
        hat.Logic.Sell();
        hat.View.CompleteAll();
        Check.True(hat.View.Data.CanUndo, "刚出售，能撤销");
        AssertNote(hat, null, "撤销提示照旧");

        var photo = Open("6N 8N 8N 0E 0E");
        foreach (int order in new[] { 0, 1, 2 })
        {
            photo.Logic.DeliverOrder(order);
            photo.View.CompleteAll();
        }
        AssertNote(photo, "#51000535", "当天集满");

        AssertNote(Open(FullRules("9N 40N 41N 42N 43N")), "#51000537", "满盘");

        var second = OnDay(2, LaterDays("66N 0E 0E 0E 0E 0E 0E 0E 0E 0E"), SecondDayGuide());
        second.Logic.Tap(0);
        AssertNote(second, null, "选中了双层衣箱");
        second.Logic.Tap(0);
        second.View.CompleteAll();
        Check.Equal(0, second.View.Data.Selected, "双层衣箱还选中着");
        AssertNote(second, $"#51000538(name{StageProduct},name{StageProductTop})", "新包袋盖过选中的衣箱");
        second.Logic.OnCellPressed();
        AssertNote(second, null, "按下后照旧");

        var depot = OnDay(2, LaterDays("0E 0E 0E 0E 0E"), SecondDayGuide());
        StoreReward(depot, Box);
        AssertNote(depot, "#51000536", "临时奖励仓");

        var makeup = OnDay(4, LaterDays("61N 61N 0E 0E 0E"));
        AssertNote(makeup, "#51000540(name64)", "看化妆品订单");
        makeup.Logic.OpenOrderDetail(MakeupOrder, 6);
        makeup.Logic.CloseDetail();
        AssertNote(makeup, $"#51000539(name{Middle})", "合刷子");

        void AssertSelected(Board target, int cell, string? note, string what)
        {
            target.Logic.Tap(cell);
            AssertNote(target, null, $"{what}：没有短句");
            Check.Equal(cell, target.View.Data.Selected, $"{what}：选中了");
            Check.Equal(note, target.Logic.GuideSelectedNote, what);
        }

        const string ready = "#51000541";
        var deliver = Open("6N 9N 6H 0E 0E");
        AssertNote(deliver, usual, "交付");
        Check.Equal(null, deliver.Logic.GuideSelectedNote, "没有选中");
        AssertSelected(deliver, 0, ready, "订单要的棋子");
        deliver.OverlayOpen = true;
        deliver.Tick();
        Check.Equal(null, deliver.Logic.GuideSelectedNote, "引导收起时照旧");
        deliver.OverlayOpen = false;
        AssertSelected(deliver, 1, null, "没有订单要的棋子");
        AssertSelected(deliver, 2, null, "盖着的棋子");
        var wanted = OnDay(4, LaterDays("0E 9N 0E 0E 0E"));
        Put(wanted, 0, 8);
        AssertSelected(wanted, 0, ready, "第 4 天看订单时，别的订单要的棋子");
        AssertSelected(wanted, 1, null, "第 4 天看订单时，没有订单要的棋子");

        var upgrade = OnDay(2, LaterDays("65N 65N 9N 0E 0E"), SecondDayGuide());
        AssertSelected(upgrade, 0, "#51000542(name66)", "合衣箱时选中手提衣箱");
        AssertSelected(upgrade, 2, null, "合衣箱时选中别的");
        AssertSelected(OnDay(2, LaterDays("64N 64N 65N 0E 0E"), SecondDayGuide()), 2, "#51000542(name66)", "合收纳盒时选中手提衣箱");
        AssertSelected(Open("5N 5N 64N 0E 0E"), 2, null, "合帽子时选中手提衣箱");

        var hand = WithHands(OneEmitter());
        SecondsToHand(hand, "只有手指");
        AssertNote(hand, null, "只有手指时照旧");
        AssertNote(new Board(Rules(OpeningCells)), null, "没有启用引导");
    }

    /// <summary>
    /// 把同一套规则推进到第 <paramref name="day"/> 天，再在打开引导的棋盘上恢复出来；
    /// <paramref name="guide"/> 默认没有任何本机记录。
    /// </summary>
    private static Board OnDay(int day, MergeRules rules, MergeGuideWatch? guide = null)
    {
        var source = new Board(rules);
        for (int current = 1; current < day; current++)
        {
            foreach (int order in rules.Days[current - 1].OrderIds)
            {
                foreach (var need in rules.Orders[order].Requirements.Where(need => need.PieceId != Plain))
                    source.Session.SubmitUnseen(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, need.PieceId, 0));
                source.Session.SubmitUnseen(MergeCommand.DeliverOrder(order));
            }
            source.Session.SubmitUnseen(MergeCommand.ClaimDayReward());
        }

        var board = new Board(rules, guide: guide ?? Guide());
        board.Session.Restore(source.Session.Game);
        board.Tick();
        Check.Equal(day, board.View.Data.Day, "恢复到指定的经营日");
        return board;
    }

    /// <summary>内存里的本机存储。</summary>
    private sealed class FakeStorage : IMergeGuideStorage
    {
        private readonly Dictionary<string, int> m_values = [];

        public int Load(string key) => m_values.GetValueOrDefault(key);

        public void Save(string key, int value) => m_values[key] = value;

        public void Delete(string key) => m_values.Remove(key);
    }
}
