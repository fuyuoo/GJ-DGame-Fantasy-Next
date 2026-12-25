using System.Buffers.Binary;
using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 玩家指令的统一提交入口（spec #109 Q10、Q11）：可操作且涉及的格子都不在播放时清掉快照恢复提示、提交，
/// 被拒绝时按原因给提示（点击发射器体力不足改为打开体力不足弹窗）；被前置检查挡下的不算操作，提示保留；
/// 自动补位不是玩家输入，不清提示、不提示。
/// </summary>
internal static class SubmitEntryCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BubbleConfirmationIsConsumedOnce), BubbleConfirmationIsConsumedOnce),
        (nameof(BubbleConfirmationFollowsTheOriginalTargetOnly), BubbleConfirmationFollowsTheOriginalTargetOnly),
        (nameof(BubbleConfirmationEndsWithTheBoard), BubbleConfirmationEndsWithTheBoard),
        (nameof(BubblePreferenceBelongsToOneLoginOrGmRun), BubblePreferenceBelongsToOneLoginOrGmRun),
        (nameof(RejectedEntriesShowTheirTips), RejectedEntriesShowTheirTips),
        (nameof(UnmappedRejectionsShowNoTip), UnmappedRejectionsShowNoTip),
        (nameof(EveryPlayerSubmitClearsTheRestoreNotice), EveryPlayerSubmitClearsTheRestoreNotice),
        (nameof(BlockedEntriesKeepTheRestoreNotice), BlockedEntriesKeepTheRestoreNotice),
        (nameof(CannotOperateTipPointsAtTheReason), CannotOperateTipPointsAtTheReason),
        (nameof(AutoEmitKeepsTheRestoreNoticeAndShowsNoTip), AutoEmitKeepsTheRestoreNoticeAndShowsNoTip),
        (nameof(OpeningTellsWhatHappenedToTheSavedSteps), OpeningTellsWhatHappenedToTheSavedSteps)
    ];

    internal const string TextCharging = "#51000018", TextNoDiamond = "#51000020",
        TextBoardFull = "#51000021", TextBagFull = "#51000024", TextNoGold = "#51000025", TextUndoOccupied = "#51000026",
        TextCannotStore = "#51000027";
    /// <summary>会话不能提交时点任何要提交的按钮：信息栏写着原因，和没有写原因。</summary>
    internal const string TextCannotOperateWhy = "#51000936", TextCannotOperate = "#51000937";
    /// <summary>买货架棋子被拒的提示：已售罄、货架已变化（商城格与详情直购共用）。</summary>
    internal const string TextSoldOut = "#51000052", TextShelfChanged = "#51000053";
    /// <summary>快照恢复后说明栏的恢复提示：不需要重放、需要重放。</summary>
    internal const string TextRestored = "#51000035", TextRestoredReplay = "#51000036";
    // 存档里金币的字节位置，布局同 GameHeadless/CaseFixture.Changed。
    private const int SavedGoldOffset = 28;

    private static MergeBoardViewLogic.BubbleConfirmation RequestBubble(Board board, int cell)
    {
        int before = board.Session.Submitted.Count;
        board.Logic.Tap(cell);
        board.Logic.RequestPopBubble();
        Check.Equal(before, board.Session.Submitted.Count, "显示确认时没有提交");
        return board.Logic.PendingBubble ?? throw new CheckFailed("应弹出打破气泡确认");
    }

    private static void BubblePreferenceBelongsToOneLoginOrGmRun()
    {
        var rules = Build(3, "11B 11B 11B");
        var online = new Board(rules);
        RequestBubble(online, 0).Confirm(skipReminder: true);
        online.Session.Status = EMergeSessionStatus.Disconnected;
        online.Logic.Tap(1);
        online.Logic.RequestPopBubble();
        Check.Equal(CellState.Empty, online.Session.State.States[1], "断网续玩保留免提醒");

        var gm = new Board(rules);
        RequestBubble(gm, 0).Confirm(skipReminder: true);
        gm.Logic.Tap(1);
        gm.Logic.RequestPopBubble();
        Check.Equal(CellState.Empty, gm.Session.State.States[1], "本次 GM 试玩可以免提醒");
        gm.Session.StartGmRun(MergeGame.Create(rules, Fixture.OpeningTime));
        RequestBubble(gm, 0).Confirm(skipReminder: true);
        gm.Session.StartGmRun(gm.Session.Game.Clone());
        RequestBubble(gm, 1).Cancel();

        online.Session.Status = EMergeSessionStatus.Ready;
        online.Session.Restore(online.Session.Game.Clone());
        online.Logic.Tap(2);
        online.Logic.RequestPopBubble();
        Check.Equal(CellState.Empty, online.Session.State.States[2], "GM 清档、重进及联机快照恢复不影响本次登录");
        var relogin = new Board(rules);
        RequestBubble(relogin, 0).Confirm(skipReminder: true);
        var anotherAccount = new Board(rules);
        RequestBubble(anotherAccount, 0).Cancel();
    }

    private static void BubbleConfirmationEndsWithTheBoard()
    {
        var board = new Board(Build(2, "11B 0E"));
        var pending = RequestBubble(board, 0);
        board.Session.Restore(board.Session.Game.Clone());
        Check.True(board.Logic.PendingBubble == null, "相同快照恢复也关闭确认");
        board.Logic.Tap(0);
        pending.Confirm(skipReminder: true);
        pending = RequestBubble(board, 0);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.True(board.Logic.PendingBubble == null, "暂停后关闭确认");
        pending.Confirm(skipReminder: true);
        pending = RequestBubble(board, 0);
        board.Logic.Dispose();
        pending.Confirm(skipReminder: true);
        Check.True(board.Logic.PendingBubble == null, "棋盘销毁后回调失效");
        Check.Equal(0, board.Session.Submitted.Count, "恢复、暂停或销毁后都不提交");
    }

    private static void BubbleConfirmationFollowsTheOriginalTargetOnly()
    {
        var board = new Board(Build(4, "0E 0E 5N 0E", bubbleAsTarget: true));
        PutByGm(board, MergeCommand.GmPutPiece(0, StaminaResource, 1));
        PutByGm(board, MergeCommand.GmPutPiece(1, StaminaResource, 1));
        var request = RequestBubble(board, 0);
        PutByGm(board, MergeCommand.GmStoreReward(Other));
        Check.True(board.Logic.PendingBubble == request, "无关指令不打断确认");
        PutByGm(board, MergeCommand.Drag(1, 0));
        Check.Equal(MergeEventKind.PiecesSwapped, board.Session.Committed[^1].Events.Single().Kind, "两气泡交换");
        Check.Equal(0, board.View.Data.Selected, "交换后仍选中原格");
        Check.Equal(StaminaResource, board.Session.State.Cells[0], "交换后同种");
        Check.True(board.Logic.PendingBubble == null, "交换即作废，不能按最终字段相同复用请求");
        request.Confirm(skipReminder: true);

        request = RequestBubble(board, 0);
        PutByGm(board, MergeCommand.Drag(0, 3));
        PutByGm(board, MergeCommand.Drag(3, 0));
        Check.True(board.Logic.PendingBubble == null, "移出再移回不恢复旧确认");
        request.Confirm(skipReminder: true);

        request = RequestBubble(board, 0);
        PutByGm(board, MergeCommand.Drag(2, 3));
        Check.True(board.Logic.PendingBubble == null, "原格未变但失选也作废");
        board.Logic.Tap(0);
        request.Confirm(skipReminder: true);
        Check.True(!board.Session.Submitted.Any(s => s.Command.Kind == MergeCommandType.PopBubble), "全部过期回调都不能提交");
    }

    private static void BubbleConfirmationIsConsumedOnce()
    {
        var board = new Board(Build(3, "11B 11B 11B"));
        var cancelled = RequestBubble(board, 0);
        board.Logic.RequestPopBubble();
        board.Logic.Tap(2);
        board.Logic.TapProgressCard();
        board.Logic.TapDay();
        board.Logic.ReleaseBubble();
        Check.Equal(0, board.View.Data.Selected, "确认期间点击其他格无效");
        Check.Equal(0, board.View.ProgressPopups, "确认期间不再打开进度弹窗");
        Check.Equal(0, board.Session.Submitted.Count, "确认期间不能发起释放");
        Check.True(cancelled == board.Logic.PendingBubble && !board.View.Data.CanInteract, "连点仍是同一弹窗，棋盘不可操作");
        cancelled.Cancel();
        Check.True(board.Logic.PendingBubble == null && board.View.Data.CanInteract, "取消恢复操作");
        var first = RequestBubble(board, 0);
        cancelled.Confirm(skipReminder: true);
        Check.Equal(0, board.Session.Submitted.Count, "关闭后的回调不能确认新弹窗");
        first.Confirm(skipReminder: false);
        first.Confirm(skipReminder: true);
        Check.Equal(MergeRejection.None, board.Session.Submitted.Single().Rejection, "未勾选连点只提交一次");

        var rejected = RequestBubble(board, 1);
        board.Session.LogicalTime--;
        rejected.Confirm(skipReminder: true);
        rejected.Confirm(skipReminder: true);
        Check.Equal(2, board.Session.Submitted.Count, "被拒后连点不重试");
        Check.Equal(MergeRejection.LogicalTimeRegressed, board.Session.Submitted[^1].Rejection, "指令被本地拒绝");
        board.Session.LogicalTime++;
        RequestBubble(board, 1).Confirm(skipReminder: true);
        board.Logic.Tap(2);
        board.Logic.RequestPopBubble();
        Check.True(board.Logic.PendingBubble == null, "勾选且成功后不再弹窗");
        Check.Sequence([0, 1, 2], board.Session.Committed.Select(commit => commit.Command.A), "只打破已确认和免提醒的目标");
    }

    /// <summary>经 GM 指令直接从会话提交（不经界面入口），并让它的表现全部播完。</summary>
    private static void PutByGm(Board board, MergeCommand command)
    {
        Check.True(board.Session.TrySubmit(command, out var rejection) && rejection == MergeRejection.None, $"GM 指令 {command.Kind}");
        board.View.CompleteAll();
    }

    /// <summary>
    /// 调用入口后恰好提交了一条，被 <paramref name="rejection"/> 拒绝、状态不变，提示为 <paramref name="tip"/>（null 为没有提示）。
    /// </summary>
    internal static void ExpectTip(Board board, string what, Action entry, MergeRejection rejection, string? tip)
    {
        var before = board.Session.State;
        int submitted = board.Session.Submitted.Count;
        int tips = board.View.Tips.Count;
        entry();
        Check.Equal(submitted + 1, board.Session.Submitted.Count, $"{what}：提交了一条");
        Check.Equal(rejection, board.Session.Submitted[^1].Rejection, $"{what}：拒绝原因");
        Check.True(ReferenceEquals(before, board.Session.State), $"{what}：被拒后状态不变");
        Check.Sequence(tip == null ? [] : [tip], board.View.Tips.Skip(tips), $"{what}：提示");
    }

    /// <summary>
    /// 点击发射器、释放气泡、跳过充能、撤销、入包、出包、扩容、领临时奖励仓各造一个映射内的拒绝，提示为对应文本。
    /// 点击发射器体力不足不提示、改为打开体力不足弹窗，见 ShopCases.StaminaShortageOpensThePopup。
    /// </summary>
    private static void RejectedEntriesShowTheirTips()
    {
        // 点击发射器：满盘。
        var board = new Board(Build(2, "20N 5N"));
        board.Logic.Tap(0);
        ExpectTip(board, "满盘时点击发射器", () => board.Logic.Tap(0), MergeRejection.BoardFull, TextBoardFull);

        // 点击发射器：用完一层（2 次）后充能中；没有钻石时跳过充能被拒。
        board = new Board(Build(3, "20N 0E 0E", Settings(initialDiamond: 0)));
        board.Logic.Tap(0);
        board.Logic.Tap(0);
        board.Logic.Tap(0);
        board.View.CompleteAll();
        Check.True(board.Session.State.ChargeEndTime(0) > 0, "发射器用完一层进入充能");
        ExpectTip(board, "充能中点击发射器", () => board.Logic.Tap(0), MergeRejection.EmitterCharging, TextCharging);
        ExpectTip(board, "钻石不足时跳过充能", board.Logic.SkipCharge, MergeRejection.NotEnoughDiamond, TextNoDiamond);

        // 释放气泡：钻石不足。
        board = new Board(Build(2, "0E 5N", Settings(initialDiamond: 0)));
        PutByGm(board, MergeCommand.GmPutPiece(0, StaminaResource, 1));
        board.Logic.Tap(0);
        ExpectTip(board, "钻石不足时释放气泡", board.Logic.ReleaseBubble, MergeRejection.NotEnoughDiamond, TextNoDiamond);

        // 撤销：原格被占。
        board = new Board(Build(3, "12N 5N 0E"));
        board.Logic.Tap(0);
        board.Logic.Sell();
        board.View.CompleteAll();
        board.Logic.Drag(1, 0);
        board.View.CompleteAll();
        Check.Equal(Plain, board.Session.State.Cells[0], "另一个棋子移进了原格");
        ExpectTip(board, "原格被占时撤销", board.Logic.Undo, MergeRejection.CellOccupied, TextUndoOccupied);

        // 撤销：金币不足。出售得到的金币总能撤回，只能改存档里的金币再读回来。
        var rules = Build(2, "12N 0E");
        board = new Board(rules);
        board.Logic.Tap(0);
        board.Logic.Sell();
        board.View.CompleteAll();
        var saved = board.Session.Game.SaveState();
        BinaryPrimitives.WriteInt32LittleEndian(saved.AsSpan(SavedGoldOffset), SellPrice - 1);
        board.Session.Restore(MergeGame.Restore(rules, saved));
        Check.Equal(SellPrice - 1, board.Session.State.Gold, "读回的金币少于撤销要花的");
        ExpectTip(board, "金币不足时撤销", board.Logic.Undo, MergeRejection.NotEnoughGold, TextNoGold);

        // 入包：发射器不能入包；背包（1 格）满。
        board = new Board(Build(3, "20N 5N 7N"));
        ExpectTip(board, "发射器入包", () => board.Logic.StoreToBag(0), MergeRejection.CannotStore, TextCannotStore);
        board.Logic.StoreToBag(1);
        Check.Sequence([Plain], board.Session.State.Backpack, "第一个棋子入包");
        ExpectTip(board, "背包满时入包", () => board.Logic.StoreToBag(2), MergeRejection.BagFull, TextBagFull);

        // 出包：满盘。
        board = new Board(Build(2, "5N 7N"));
        board.Logic.StoreToBag(0);
        PutByGm(board, MergeCommand.GmPutPiece(0, Other, 0));
        ExpectTip(board, "满盘时出包", () => board.Logic.TakeFromBag(0), MergeRejection.BoardFull, TextBoardFull);

        // 扩容：钻石不足。
        board = new Board(Build(2, "5N 0E", Settings(backpackMaxSlots: 2, initialDiamond: 0), expansions: [new(2, 7)]));
        ExpectTip(board, "钻石不足时扩容", board.Logic.ExpandBag, MergeRejection.NotEnoughDiamond, TextNoDiamond);

        // 领临时奖励仓：满盘。
        board = new Board(Build(2, "5N 7N"));
        PutByGm(board, MergeCommand.GmStoreReward(Plain));
        ExpectTip(board, "满盘时领临时奖励仓", board.Logic.ClaimReward, MergeRejection.BoardFull, TextBoardFull);
    }

    /// <summary>两天各一单（第 1 天要 3，第 2 天要 5）；棋盘 4×2：12 在格 0，5 在格 1、2，3 在格 4，其余空格；背包 1 格、可扩到 2 格。</summary>
    private static Board EntryBoard() => new(Build(4, "12N 5N 5N 0E 3N 0E 0E 0E", Settings(backpackMaxSlots: 2),
        expansions: [new(2, 7)],
        orders: [new(1, [new(3, 1)], []), new(2, [new(Plain, 1)], [])],
        days: [new(1, [], [1]), new(2, [], [2])]));

    /// <summary>
    /// 拖拽、交付订单、领日奖励被拒时不提示。领日奖励的入口只在可领取时显示，入口显示时只能因逻辑时间倒退被拒。
    /// </summary>
    private static void UnmappedRejectionsShowNoTip()
    {
        var board = EntryBoard();
        board.Logic.Drag(1, 1);
        Check.Equal(MergeRejection.SameCell, board.Session.Submitted[^1].Rejection, "拖到原格被拒");
        board.Logic.Drag(3, 5);
        Check.Equal(MergeRejection.EmptySource, board.Session.Submitted[^1].Rejection, "拖空格被拒");
        Check.Equal(0, board.View.Tips.Count, "拖拽被拒不提示");

        // 订单要 3，棋盘和背包里都没有。
        board = new Board(Build(4, "12N 5N 5N 0E 0E 0E 0E 0E", orders: [new(1, [new(3, 1)], [])]));
        board.Logic.DeliverOrder(0);
        Check.Equal(MergeRejection.NotEnoughPieces, board.Session.Submitted[^1].Rejection, "棋子不够时交付被拒");
        Check.Equal(0, board.View.Tips.Count, "交付订单被拒不提示");

        board = EntryBoard();
        board.Session.LogicalTime = Fixture.OpeningTime + 10;
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.Equal(MergeProgressCard.Claimable, board.View.Data.ProgressCard, "进度卡可领取");
        board.Session.LogicalTime = Fixture.OpeningTime;
        board.Logic.TapProgressCard();
        Check.Equal(MergeRejection.LogicalTimeRegressed, board.Session.Submitted[^1].Rejection, "逻辑时间倒退时领日奖励被拒");
        Check.Equal(0, board.View.Tips.Count, "领日奖励被拒不提示");
    }

    /// <summary>快照恢复：<paramref name="replay"/> 为需要重放与否；恢复后说明栏是对应的恢复提示。返回这条提示。</summary>
    private static string Restore(Board board, bool replay)
    {
        board.Session.NeedsReplay = replay;
        board.Session.Restore(board.Session.Game.Clone());
        string notice = replay ? TextRestoredReplay : TextRestored;
        Check.Equal(notice, board.View.Data.Description, $"恢复（需要重放：{replay}）后说明栏是恢复提示");
        return notice;
    }

    /// <summary>
    /// 假会话恢复后（需要重放为否、为是交替）说明栏为对应恢复提示；点格子、或经入口提交一条玩家指令（接受或拒绝）后提示消失。
    /// 激活、戳破、释放、跳过充能、出售、删除针对选中的格子：恢复会取消选中，要先点格子选中，提示在点格子时已经清掉。
    /// </summary>
    private static void EveryPlayerSubmitClearsTheRestoreNotice()
    {
        var entries = new (string What, Action<Board> Prepare, Action<Board> Enter, MergeRejection? Expected)[]
        {
            ("点格子", _ => { }, board => board.Logic.Tap(3), null),
            ("拖拽（接受）", _ => { }, board => board.Logic.Drag(1, 2), MergeRejection.None),
            ("拖拽（拒绝）", _ => { }, board => board.Logic.Drag(1, 1), MergeRejection.SameCell),
            ("撤销", board =>
            {
                board.Logic.Tap(0);
                board.Logic.Sell();
            }, board => board.Logic.Undo(), MergeRejection.None),
            ("入包", _ => { }, board => board.Logic.StoreToBag(0), MergeRejection.None),
            ("入包（拒绝）", board => board.Logic.StoreToBag(0), board => board.Logic.StoreToBag(1), MergeRejection.BagFull),
            ("出包", board => board.Logic.StoreToBag(0), board => board.Logic.TakeFromBag(0), MergeRejection.None),
            ("扩容", _ => { }, board => board.Logic.ExpandBag(), MergeRejection.None),
            ("领临时奖励仓", board => PutByGm(board, MergeCommand.GmStoreReward(Other)), board => board.Logic.ClaimReward(),
                MergeRejection.None),
            ("交付订单", _ => { }, board => board.Logic.DeliverOrder(0), MergeRejection.None),
            ("领日奖励", board => board.Logic.DeliverOrder(0), board => board.Logic.TapProgressCard(), MergeRejection.None)
        };
        for (int index = 0; index < entries.Length; index++)
        {
            var (what, prepare, enter, expected) = entries[index];
            var board = EntryBoard();
            prepare(board);
            board.View.CompleteAll();
            string notice = Restore(board, replay: index % 2 == 1);
            int submitted = board.Session.Submitted.Count;
            enter(board);
            if (expected is { } rejection)
            {
                Check.Equal(submitted + 1, board.Session.Submitted.Count, $"{what}：提交了一条");
                Check.Equal(rejection, board.Session.Submitted[^1].Rejection, $"{what}：结果");
            }
            else
            {
                Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：不提交");
            }
            Check.True(board.View.Data.Description != notice, $"{what}后恢复提示消失");
        }
    }

    /// <summary>
    /// 会话的每一种状态下不能提交时点按钮：提示“请看棋盘下方的说明”时，信息栏确实写着这个状态的说明；
    /// 会话正常只是在等快照恢复、弹窗盖着棋盘、信息栏写着刚取出的棋子名称时，只说暂时不能操作。
    /// </summary>
    private static void CannotOperateTipPointsAtTheReason()
    {
        string Tap(Board board)
        {
            int tips = board.View.Tips.Count;
            board.Logic.ExpandBag();
            Check.Equal(tips + 1, board.View.Tips.Count, "提示一句");
            return board.View.Tips[^1];
        }

        foreach (var status in Enum.GetValues<EMergeSessionStatus>())
        {
            var board = EntryBoard();
            board.Tick(1);
            board.Session.CanSubmit = false;
            board.Session.Status = status;
            board.Logic.Refresh();
            bool explained = status != EMergeSessionStatus.Ready;
            Check.Equal(explained, !string.IsNullOrEmpty(board.View.Data.Description), $"{status}：信息栏有没有说明");
            Check.Equal(explained ? TextCannotOperateWhy : TextCannotOperate, Tap(board), $"{status}：提示");

            board.OverlayOpen = true;
            board.Tick(1);
            Check.Equal(TextCannotOperate, Tap(board), $"{status}：弹窗盖着棋盘");
            board.OverlayOpen = false;
            board.Tick(1);
            Check.Equal(explained ? TextCannotOperateWhy : TextCannotOperate, Tap(board), $"{status}：弹窗关掉后");
            board.Logic.DepotTakes.Launch(3, Plain, false, new MergeDepotTakeTimes { Flight = 1, Settle = 1, ToolSettle = 1 }, () => { });
            Check.Equal(TextCannotOperate, Tap(board), $"{status}：信息栏写着取出的棋子");
        }
    }

    /// <summary>不可操作、格子锁定、订单卡锁定或已完成、换天表现未落地、进度卡不可领取时调入口：不提交，恢复提示保留。</summary>
    private static void BlockedEntriesKeepTheRestoreNotice()
    {
        void AssertKept(Board board, string notice, int submitted, string what)
        {
            Check.Equal(submitted, board.Session.Submitted.Count, $"{what}：不提交");
            Check.Equal(notice, board.View.Data.Description, $"{what}：恢复提示保留");
        }

        // 不可操作：会话不能提交。
        var board = EntryBoard();
        board.Logic.StoreToBag(0);
        PutByGm(board, MergeCommand.GmStoreReward(Other));
        string notice = Restore(board, replay: false);
        board.Session.CanSubmit = false;
        int submitted = board.Session.Submitted.Count;
        foreach (var (what, enter) in new (string, Action)[]
                 {
                     ("拖动", () => board.Logic.Drag(1, 2)), ("入包", () => board.Logic.StoreToBag(1)),
                     ("取出背包", () => board.Logic.TakeFromBag(0)), ("扩容", board.Logic.ExpandBag),
                     ("点临时奖励仓", board.Logic.ClaimReward), ("交付", () => board.Logic.DeliverOrder(0))
                 })
        {
            int tips = board.View.Tips.Count;
            enter();
            Check.Equal((tips + 1, TextCannotOperate), (board.View.Tips.Count, board.View.Tips[^1]), $"不可操作时{what}：提示一句");
        }
        AssertKept(board, notice, submitted, "不可操作");
        int before = board.View.Tips.Count;
        board.Logic.Tap(1);
        board.Logic.Refresh();
        board.Tick(5);
        Check.Equal(before, board.View.Tips.Count, "选中棋子、自动补位和重算不提示");

        // 格子锁定：GM 往格 3 放棋子，放置表现还没播完。
        board = EntryBoard();
        notice = Restore(board, replay: true);
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(3, Plain, 0), out _), "GM 放棋子");
        submitted = board.Session.Submitted.Count;
        board.Logic.Drag(3, 5);
        board.Logic.Drag(1, 3);
        board.Logic.StoreToBag(3);
        AssertKept(board, notice, submitted, "格子锁定");

        // 订单卡锁定、换天表现未落地：交付与领取不经界面入口、直接从会话提交，表现还在播。
        board = EntryBoard();
        notice = Restore(board, replay: false);
        Check.True(board.Session.TrySubmit(MergeCommand.DeliverOrder(1), out _), "交付订单");
        submitted = board.Session.Submitted.Count;
        board.Logic.DeliverOrder(0);
        AssertKept(board, notice, submitted, "订单卡锁定");
        board.View.CompleteAll();
        Check.True(board.Session.TrySubmit(MergeCommand.ClaimDayReward(), out _), "领日奖励");
        Check.True(!board.View.Data.CanInteract, "换天表现落地前整盘不可操作");
        submitted = board.Session.Submitted.Count;
        board.Logic.Drag(1, 2);
        board.Logic.ExpandBag();
        board.Logic.Tap(1);
        AssertKept(board, notice, submitted, "换天表现未落地");

        // 进度卡不可领取：当天订单还没交付，点进度卡只打开进度弹窗。
        board = EntryBoard();
        notice = Restore(board, replay: true);
        Check.Equal(MergeProgressCard.InProgress, board.View.Data.ProgressCard, "进度卡是进行中");
        submitted = board.Session.Submitted.Count;
        board.Logic.TapProgressCard();
        Check.Equal(1, board.View.ProgressPopups, "进行中点进度卡打开进度弹窗");
        AssertKept(board, notice, submitted, "进度卡不可领取");

        // 订单卡已完成：交付落地后恢复，再点同一张订单。
        board = EntryBoard();
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        notice = Restore(board, replay: false);
        submitted = board.Session.Submitted.Count;
        board.Logic.DeliverOrder(0);
        AssertKept(board, notice, submitted, "订单卡已完成");
    }

    /// <summary>快照恢复后页面自己提交的自动补位：提交成功，恢复提示保留，没有提示框。</summary>
    private static void AutoEmitKeepsTheRestoreNoticeAndShowsNoTip()
    {
        var board = new Board(Build(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E"));
        string notice = Restore(board, replay: true);
        board.Tick();
        Check.Equal(1, board.AutoEmits.Count(), "空闲后提交了一条自动补位");
        Check.Equal(notice, board.View.Data.Description, "自动补位提交后恢复提示保留");
        board.View.CompleteAll();
        board.Tick();
        Check.Equal(notice, board.View.Data.Description, "自动补位落地后恢复提示保留");
        Check.Equal(0, board.View.Tips.Count, "自动补位不提示");
    }

    /// <summary>登录后打开棋盘：说明栏写接上了几步，或要重做几步（读不出步数时用现有提示）；自动补位不清，玩家操作一次就清。</summary>
    private static void OpeningTellsWhatHappenedToTheSavedSteps()
    {
        var cases = new (MergeSavedProgress Saved, string Notice)[]
        {
            (new(resumed: true, 70), "#51000403(70)"),
            (new(resumed: false, 3), "#51000404(3)"),
            (new(resumed: false, null), TextRestoredReplay)
        };
        foreach (var (saved, notice) in cases)
        {
            var board = new Board(Build(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E"), saved: saved);
            Check.Equal(notice, board.View.Data.Description, "打开后的提示");
            board.Tick();
            board.View.CompleteAll();
            Check.Equal(1, board.AutoEmits.Count(), "空闲后提交了一条自动补位");
            Check.Equal(notice, board.View.Data.Description, "自动补位不清提示");
            board.Logic.Tap(4);
            Check.True(board.View.Data.Description != notice, "玩家点了格子，提示消失");
        }
    }
}
