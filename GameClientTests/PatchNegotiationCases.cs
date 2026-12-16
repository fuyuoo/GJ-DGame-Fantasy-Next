using GameLogic;

/// <summary>
/// 版本协商的棋盘页说明行（spec #291「同版、错版与积压」）：会话停在各个版本处置上时，说明行给出对应的整版热更提示，
/// 保留账本提示重连时带上待确认数；可重试的处置显示重试按钮。
/// </summary>
internal static class PatchNegotiationCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(PatchNegotiationStatusLinesNameEachDisposition), PatchNegotiationStatusLinesNameEachDisposition)
    ];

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
