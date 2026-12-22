using GameLogic;

/// <summary>
/// 版本协商的棋盘页说明行（spec #291「同版、错版与积压」）：会话停在各个版本处置上时，说明行给出对应的整版热更提示，
/// 保留账本提示重连时带上待确认数；可重试的处置显示重试按钮。同一说明行的同步状态文字也在这里核对。
/// </summary>
internal static class PatchNegotiationCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(PatchNegotiationStatusLinesNameEachDisposition), PatchNegotiationStatusLinesNameEachDisposition),
        (nameof(SyncStatusLinesShowThePendingCount), SyncStatusLinesShowThePendingCount),
        (nameof(SyncWaitTimesTheOldestPendingCommand), SyncWaitTimesTheOldestPendingCommand),
        (nameof(SlowSyncShowsThePendingCountUntilConfirmed), SlowSyncShowsThePendingCountUntilConfirmed)
    ];

    /// <summary>按最早一条待确认操作计时，时限取配置：确认后改按下一条，全部确认后不再计时。</summary>
    private static void SyncWaitTimesTheOldestPendingCommand()
    {
        foreach (double limit in new[] { 1.0, 5.0 })
        {
            var wait = new MergeSyncWait();
            Check.True(!wait.Exceeds(limit, 100), "没有待确认");
            wait.Track(1, 100);
            wait.Track(2, 100 + limit / 2);
            Check.True(!wait.Exceeds(limit, 100 + limit), $"没有超过 {limit} 秒");
            Check.True(wait.Exceeds(limit, 100.1 + limit), $"第一条超过 {limit} 秒");
            wait.Track(1, 100.1 + limit);
            Check.True(!wait.Exceeds(limit, 100.1 + limit), "第一条确认后按第二条算");
            Check.True(wait.Exceeds(limit, 100.1 + limit * 1.5), "第二条也超过了");
            wait.Track(0, 100.1 + limit * 1.5);
            Check.True(!wait.Exceeds(limit, 200), "全部确认");
        }
    }

    /// <summary>连接正常时，同步变慢的那一帧起说明行显示待同步数量，存完恢复原来的说明。</summary>
    private static void SlowSyncShowsThePendingCountUntilConfirmed()
    {
        var board = new Board(ControlledRules.Build(2, "11B 0E"));
        board.Logic.Tap(0);
        string before = board.View.Data.Description;
        board.Session.PendingCount = 2;
        board.Logic.OnBoardChanged(board.Session);
        board.Tick();
        Check.Equal(before, board.View.Data.Description, "还没有变慢时不显示");
        board.Session.SyncDelayed = true;
        board.Tick();
        Check.Equal("#51000032(2)", board.View.Data.Description, "变慢后显示待同步数量");
        board.Session.PendingCount = 0;
        board.Session.SyncDelayed = false;
        board.Logic.OnBoardChanged(board.Session);
        Check.Equal(before, board.View.Data.Description, "全部确认后消失");
    }

    /// <summary>等待确认和恢复失败时，说明行都带上待同步数量，数量变化后跟着更新（spec #520）。</summary>
    private static void SyncStatusLinesShowThePendingCount()
    {
        var board = new Board(ControlledRules.Build(2, "11B 0E"));
        foreach (var (status, text) in new[]
                 {
                     (EMergeSessionStatus.AwaitingCommandRetry, "#51000032"),
                     (EMergeSessionStatus.RecoveryFailed, "#51000034")
                 })
        {
            board.Session.Status = status;
            foreach (int pending in new[] { 1, 3 })
            {
                board.Session.PendingCount = pending;
                board.Logic.OnBoardChanged(board.Session);
                Check.Equal($"{text}({pending})", board.View.Data.Description, $"{status} 待同步 {pending} 的说明行");
            }
        }
    }

    private static void PatchNegotiationStatusLinesNameEachDisposition()
    {
        var board = new Board(ControlledRules.Build(2, "11B 0E"));
        foreach (var (status, pending, canRetry, expected) in new[]
                 {
                     (EMergeSessionStatus.UpdateRequired, 0, false, $"#{PatchTexts.UPDATE_RELOGIN}"),
                     (EMergeSessionStatus.HostUpgradeRequired, 0, false, $"#{PatchTexts.UPGRADE_HOST}"),
                     (EMergeSessionStatus.VersionUnknown, 0, true, $"#{PatchTexts.VERSION_UNKNOWN}"),
                     (EMergeSessionStatus.ReconnectRequired, 2, true, $"#{PatchTexts.RECONNECT_KEPT}(2)")
                 })
        {
            board.Session.Status = status;
            board.Session.PendingCount = pending;
            board.Session.CanRetry = canRetry;
            board.Logic.OnBoardChanged(board.Session);
            Check.Equal(expected, board.View.Data.Description, $"{status} 的说明行");
            Check.Equal(canRetry, board.View.Data.CanRetry, $"{status} 的重试按钮");
        }
    }
}
