using System.Buffers.Binary;
using DGame.SharedGameplay;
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
        (nameof(RejectedEntriesShowTheirTips), RejectedEntriesShowTheirTips),
        (nameof(UnmappedRejectionsShowNoTip), UnmappedRejectionsShowNoTip),
        (nameof(EveryPlayerSubmitClearsTheRestoreNotice), EveryPlayerSubmitClearsTheRestoreNotice),
        (nameof(BlockedEntriesKeepTheRestoreNotice), BlockedEntriesKeepTheRestoreNotice),
        (nameof(AutoEmitKeepsTheRestoreNoticeAndShowsNoTip), AutoEmitKeepsTheRestoreNoticeAndShowsNoTip)
    ];

    internal const string TextCharging = "#51000018", TextNoDiamond = "#51000020",
        TextBoardFull = "#51000021", TextBagFull = "#51000024", TextNoGold = "#51000025", TextUndoOccupied = "#51000026",
        TextCannotStore = "#51000027";
    /// <summary>快照恢复后说明栏的恢复提示：不需要重放、需要重放。</summary>
    internal const string TextRestored = "#51000035", TextRestoredReplay = "#51000036";
    // 存档里金币的字节位置，布局同 GameHeadless/CaseFixture.Changed。
    private const int SavedGoldOffset = 28;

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
    /// 点击发射器体力不足不提示，打开体力不足弹窗。
    /// </summary>
    private static void RejectedEntriesShowTheirTips()
    {
        // 点击发射器：体力不足（有空格、不在充能）。
        var board = new Board(Build(2, "20N 0E", Settings(initialStamina: 0)));
        board.Logic.Tap(0);
        ExpectTip(board, "体力不足时点击发射器", () => board.Logic.Tap(0), MergeRejection.NotEnoughStamina, null);
        Check.Equal(1, board.View.StaminaPopups, "体力不足时点击发射器：打开体力不足弹窗");

        // 点击发射器：满盘。
        board = new Board(Build(2, "20N 5N"));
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
        PutByGm(board, MergeCommand.GmPutPiece(0, StaminaResource, 600));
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
        orders: [new(1, [new(3, 1)], [Gold(10)]), new(2, [new(Plain, 1)], [Gold(5)])],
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
        board = new Board(Build(4, "12N 5N 5N 0E 0E 0E 0E 0E", orders: [new(1, [new(3, 1)], [Gold(10)])]));
        board.Logic.DeliverOrder(0);
        Check.Equal(MergeRejection.NotEnoughPieces, board.Session.Submitted[^1].Rejection, "棋子不够时交付被拒");
        Check.Equal(0, board.View.Tips.Count, "交付订单被拒不提示");

        board = EntryBoard();
        board.Session.LogicalTime = Fixture.OpeningTime + 10;
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        Check.True(board.View.Data.CanClaimDay, "出现领取入口");
        board.Session.LogicalTime = Fixture.OpeningTime;
        board.Logic.ClaimDayReward();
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
            ("领日奖励", board => board.Logic.DeliverOrder(0), board => board.Logic.ClaimDayReward(), MergeRejection.None)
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

    /// <summary>不可操作、格子锁定、订单卡锁定或已完成、换天表现未落地、领取入口未显示时调入口：不提交，恢复提示保留。</summary>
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
        board.Logic.Drag(1, 2);
        board.Logic.StoreToBag(1);
        board.Logic.TakeFromBag(0);
        board.Logic.ExpandBag();
        board.Logic.ClaimReward();
        board.Logic.DeliverOrder(0);
        AssertKept(board, notice, submitted, "不可操作");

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

        // 领取入口未显示：当天订单还没交付。
        board = EntryBoard();
        notice = Restore(board, replay: true);
        Check.True(!board.View.Data.CanClaimDay, "还没有领取入口");
        submitted = board.Session.Submitted.Count;
        board.Logic.ClaimDayReward();
        AssertKept(board, notice, submitted, "领取入口未显示");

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
}
