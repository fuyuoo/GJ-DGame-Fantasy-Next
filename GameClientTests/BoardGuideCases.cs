using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 棋盘引导（spec #570、票 #573）第 1 天的内容：按棋盘状态给出“当前这句”，开局教学只接受教学的一对，记录按账号隔离。
/// 用例只经界面逻辑断言现在显示哪一句（编号、文本 ID、高亮目标）和提交了哪些指令；配置是受控值。
/// 对应关系：开局三步 61→62→63，手提衣箱 64（手动发射器，产出 5），帽子 5（合成 6）和 1（合成 2）。
/// </summary>
internal static class BoardGuideCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardGuideOpeningOnlyAcceptsTheTaughtPair), BoardGuideOpeningOnlyAcceptsTheTaughtPair),
        (nameof(BoardGuideOpeningRestrictsWhileAnimationsPlay), BoardGuideOpeningRestrictsWhileAnimationsPlay),
        (nameof(BoardGuideOpeningAcceptsTapsAndReversedDrags), BoardGuideOpeningAcceptsTapsAndReversedDrags),
        (nameof(BoardGuideGesturesAreUnchangedAfterTheFirstDay), BoardGuideGesturesAreUnchangedAfterTheFirstDay),
        (nameof(BoardGuideFollowsTheFirstDay), BoardGuideFollowsTheFirstDay),
        (nameof(BoardGuideJumpsAheadWhenAStepIsAlreadyDone), BoardGuideJumpsAheadWhenAStepIsAlreadyDone),
        (nameof(BoardGuidePicksTheHatPairToTeach), BoardGuidePicksTheHatPairToTeach),
        (nameof(BoardGuideSuitcaseNeedsStaminaSpaceAndCharge), BoardGuideSuitcaseNeedsStaminaSpaceAndCharge),
        (nameof(BoardGuideFirstOrderTipLastsTheConfiguredSeconds), BoardGuideFirstOrderTipLastsTheConfiguredSeconds),
        (nameof(BoardGuideStaysHiddenWhileTheBoardIsBusy), BoardGuideStaysHiddenWhileTheBoardIsBusy),
        (nameof(BoardGuideRecordsStayWithTheAccount), BoardGuideRecordsStayWithTheAccount),
        (nameof(BoardGuideSubmitsNoCommands), BoardGuideSubmitsNoCommands),
        (nameof(BoardGuideAttractsOnlyTheTaughtPairOrNothing), BoardGuideAttractsOnlyTheTaughtPairOrNothing)
    ];

    private const int Low = PrerequisiteLow, Middle = PrerequisiteLow + 1, High = PrerequisiteLow + 2;
    private const int Suitcase = FirstStageEmitter;
    private const int FirstOrder = 101, SecondOrder = 102, ThirdOrder = 103, DayTwoOrder = 104, DayThreeOrder = 105;
    private const float TipSeconds = 2;

    /// <summary>计时用例的帧间隔（秒）：二进制可精确表示，累计不产生误差。</summary>
    private const float Step = 0.5f;

    /// <summary>开局三步都还没做：格 0、1 是 61，格 2 是 62，格 3 是半遮罩的 63；格 5 有一顶 5。</summary>
    private const string OpeningCells = "61N 61N 62N 63H 0E 5N 0E 0E 0E 0E";

    /// <summary>三天：第 1 天三单（6、8、8），第 2 天一单（5），第 3 天一单（5）。第 1、2 天有日程。</summary>
    private static MergeRules Rules(string cells, int stamina = StaminaMax, bool schedules = true) =>
        Build(5, cells, Settings(initialStamina: stamina),
            orders:
            [
                new(FirstOrder, [new(6, 1)], [Gold(1)]), new(SecondOrder, [new(8, 1)], [Gold(1)]),
                new(ThirdOrder, [new(8, 1)], [Gold(1)]), new(DayTwoOrder, [new(Plain, 1)], [Gold(1)]),
                new(DayThreeOrder, [new(Plain, 1)], [Gold(1)])
            ],
            days:
            [
                new(1, [Gold(1)], [FirstOrder, SecondOrder, ThirdOrder]), new(2, [Gold(1)], [DayTwoOrder]),
                new(3, [], [DayThreeOrder])
            ],
            schedules: schedules ? [new(1, 1, [1]), new(2, 2, [1])] : []);

    private static MergeGuideWatch Guide(float tipSeconds = TipSeconds) => new(new MergeGuideParameters
    {
        OpeningPieceIds = [Low, Middle, High], HatPieceIds = [Plain, Produced], SuitcaseId = Suitcase,
        FirstOrderTipSeconds = tipSeconds
    }, MergeGuideRecords.Offline(new FakeStorage()), new FakeTexts());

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
        var line = board.Logic.GuideLine ?? throw new CheckFailed($"{what}：没有显示引导");
        Check.Equal(number, line.Key.Split(':')[0], $"{what}：编号");
        Check.Equal($"#{lead}", line.Lead, $"{what}：上行");
        Check.Equal($"#{text}", line.Text, $"{what}：下行");
        Check.Sequence(focus.Select(target => (target.Kind, target.Id)), line.Focus.Select(target => (target.Kind, target.Id)),
            $"{what}：高亮目标");
        Check.Equal(focus.Length == 2, line.Arrow, $"{what}：两格才有箭头");
        Check.True(line.Hand == null, $"{what}：第 1 天的对白不带手指");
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

    /// <summary>
    /// 三步依次出现；每一步里拖别的棋子、反常地拖教学的棋子、入包、点别的格子、点订单、取临时奖励仓都不提交指令并重新强调，
    /// 选中不变；顶栏买体力和扩容照常。三步做完后不再限制。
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
            AssertBlocked(board, text, "入包", () => Check.True(!board.Logic.StoreToBag(5), "入包不生效"));
            AssertBlocked(board, text, "点别的格子", () => Check.True(!board.Logic.Tap(5), "点别的格子无效"));
            AssertBlocked(board, text, "点空格", () => Check.True(!board.Logic.Tap(9), "点空格无效"));
            AssertBlocked(board, text, "交付已备齐的订单", () => board.Logic.DeliverOrder(0));
            AssertBlocked(board, text, "点订单需求", () => board.Logic.OpenDetail(8, MergeDetailContext.Order));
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
    }

    /// <summary>限制只看还能不能合：合成表现播放中、上面开着弹窗时对话不显示，限制照样有效；教学的格子还在播放时不能抢先合。</summary>
    private static void BoardGuideOpeningRestrictsWhileAnimationsPlay()
    {
        var board = Open(OpeningCells);
        Check.True(board.Logic.Drag(0, 1), "第一步合成");
        board.Tick();
        AssertSilent(board, "合成表现播放中");
        AssertBlocked(board, "#51000484", "表现播放中拖别的棋子", () => board.Logic.Drag(5, 9));
        AssertBlocked(board, "#51000484", "表现播放中入包", () => board.Logic.StoreToBag(5));
        int submitted = board.Session.Submitted.Count;
        Check.True(!board.Logic.Drag(1, 2), "教学的格子还在播放，不能合");
        Check.Equal(submitted, board.Session.Submitted.Count, "还在播放时不提交");
        board.View.CompleteAll();

        board.OverlayOpen = true;
        board.Tick();
        AssertSilent(board, "弹窗开着");
        AssertBlocked(board, "#51000484", "弹窗开着时拖别的棋子", () => board.Logic.Drag(5, 9));
    }

    /// <summary>先后点选两格（两种顺序）、从目标格往源格拖都提交正向指令；第三步的半遮罩格也能拿起，别的格子不因此能合。</summary>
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
        AssertSilent(Open("64N 7N 9N 12N 40N"), "没有空格");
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

        var restored = Open("6N 0E 0E 0E 0E");
        restored.Logic.DeliverOrder(0);
        restored.View.CompleteAll();
        restored.Session.Restore(restored.Session.Game);
        restored.Tick();
        AssertSilent(restored, "快照恢复后");
    }

    /// <summary>表现、开局入场、弹窗（含开场视频和全屏窗口）、详情页、戳破确认、页面不在前台、不能提交时都不显示；结束后恢复同一句。</summary>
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
        AssertHides("详情页", () => board.Logic.OpenDetail(Plain, MergeDetailContext.Order), board.Logic.CloseDetail);
        AssertHides("不在前台", () => board.Logic.SetForeground(false), () => board.Logic.SetForeground(true));
        AssertHides("会话不能提交", () => { board.Session.CanSubmit = false; board.Logic.Refresh(); },
            () => { board.Session.CanSubmit = true; board.Logic.Refresh(); });
        AssertHides("戳破确认", () => { board.Logic.Tap(4); board.Logic.RequestPopBubble(); },
            () => board.Logic.PendingBubble.Cancel());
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

        var guided = Play(Guide());
        Check.Sequence(Play(null), guided, "引导开和关提交的指令与结果");
        Check.True(guided.Any(item => item.Item1.Kind == MergeCommandType.DeliverOrder && item.Item2 == MergeRejection.None),
            "这串操作走到了交单");
    }

    /// <summary>开局教学期间按原间隔只播教学的那一对，即使别处有优先组合；其他引导显示时停播；没有引导后恢复轮播。</summary>
    private static void BoardGuideAttractsOnlyTheTaughtPairOrNothing()
    {
        const float interval = 2;
        var board = Open("61N 61N 65N 65N 0E 5N 5N 0E 0E 0E");
        board.AttractInterval = interval;
        board.Tick((int)(interval / Step) - 1, Step);
        Check.Equal(0, board.View.Attracts.Count, "不满一个间隔不播");
        board.Tick(1, Step);
        board.Tick(1, interval);
        Check.Sequence([(0, 1), (0, 1)], board.View.Attracts, "只播教学的一对");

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

    /// <summary>把同一套规则推进到第 <paramref name="day"/> 天，再在打开引导的棋盘上恢复出来（没有任何本机记录）。</summary>
    private static Board OnDay(int day, MergeRules rules)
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

        var board = new Board(rules, guide: Guide());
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
