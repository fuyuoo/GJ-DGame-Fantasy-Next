using System.Text.Json;
using Fantasy;
using GameLogic;

/// <summary>
/// 失败原因与版本处置的提示（spec #668）：同一个原因在登录页和棋盘页是同一句，每种原因、每种处置都有下一步；
/// 没有待确认操作时不说“有 0 项操作待确认”。
/// </summary>
internal static class SessionFailureCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(SessionFailureNamesEveryReason), SessionFailureNamesEveryReason),
        (nameof(SessionFailureReadsTheOpeningResult), SessionFailureReadsTheOpeningResult),
        (nameof(SessionFailureReadsTheOpeningDrop), SessionFailureReadsTheOpeningDrop),
        (nameof(SessionFailureTellsAnOutageFromARefusal), SessionFailureTellsAnOutageFromARefusal),
        (nameof(SessionFailureTextsAreExported), SessionFailureTextsAreExported)
    ];

    private sealed record Row(EMergeSessionStatus Status, string Expected, ESessionFailure Failure = ESessionFailure.None,
        int Pending = 0, bool Paused = false, bool Replay = false, bool Dropped = false);

    // 文本编号取自 spec #668 的对照表和整版热更文本。
    private static readonly Row[] s_rows =
    [
        new(EMergeSessionStatus.OpenFailed, "#51000401", ESessionFailure.NetworkUnavailable),
        new(EMergeSessionStatus.OpenFailed, "#51000402", ESessionFailure.TimedOut),
        new(EMergeSessionStatus.OpenFailed, "#51000470", ESessionFailure.EnterFailed),
        new(EMergeSessionStatus.OpenFailed, "#51000235", ESessionFailure.LoginExpired),
        new(EMergeSessionStatus.OpenFailed, "#51000228", ESessionFailure.NoServer),
        new(EMergeSessionStatus.OpenFailed, "#51000236", ESessionFailure.ProgressUnavailable),
        new(EMergeSessionStatus.OpenFailed, "#51000472", ESessionFailure.ProgressMismatch),
        new(EMergeSessionStatus.OpenFailed, "#51000470"),
        new(EMergeSessionStatus.VersionUnknown, "#51000430"),
        new(EMergeSessionStatus.VersionUnknown, "#51000430", Pending: 2),
        new(EMergeSessionStatus.HostUpgradeRequired, "#51000435"),
        new(EMergeSessionStatus.HostUpgradeRequired, "#51000435", Pending: 2),
        new(EMergeSessionStatus.ReconnectRequired, "#51000430"),
        new(EMergeSessionStatus.ReconnectRequired, "#51000431(1)", Pending: 1),
        new(EMergeSessionStatus.ReconnectRequired, "#51000431(3)", Pending: 3),
        new(EMergeSessionStatus.UpdateRequired, "#51000434"),
        new(EMergeSessionStatus.UpdateRequired, "#51000036\n#51000434", Paused: true, Replay: true),
        new(EMergeSessionStatus.SwitchSettled, "#51000433", Paused: true),
        new(EMergeSessionStatus.SwitchSettled, "#51000447", Paused: true, Replay: true),
        new(EMergeSessionStatus.SwitchSettled, "#51000036\n#51000433", Paused: true, Replay: true, Dropped: true)
    ];

    // 这些状态不是失败，也不是版本处置：棋盘页用自己的说明行。
    private static readonly EMergeSessionStatus[] s_quiet =
    [
        EMergeSessionStatus.Idle, EMergeSessionStatus.Opening, EMergeSessionStatus.Ready, EMergeSessionStatus.Disconnected,
        EMergeSessionStatus.AwaitingCommandRetry, EMergeSessionStatus.Recovering, EMergeSessionStatus.RecoveryFailed
    ];

    private static void SessionFailureNamesEveryReason()
    {
        // 新增会话状态或失败原因时，必须在上面补一行。
        Check.Sequence(Enum.GetValues<EMergeSessionStatus>().Order(), s_rows.Select(row => row.Status).Concat(s_quiet).Distinct().Order(), "列出每种会话状态");
        Check.Sequence(Enum.GetValues<ESessionFailure>().Order(), s_rows.Select(row => row.Failure).Distinct().Order(), "列出每种失败原因");

        var texts = new FakeTexts();
        var board = new Board(ControlledRules.Build(2, "11B 0E"));
        foreach (var row in s_rows)
        {
            var session = board.Session;
            (session.Status, session.Failure, session.PendingCount) = (row.Status, row.Failure, row.Pending);
            (session.SwitchPaused, session.NeedsReplay, session.DroppedPending) = (row.Paused, row.Replay, row.Dropped);
            Check.Equal(row.Expected, SessionFailure.Describe(session, texts.Text), $"{row}");

            board.Logic.OnBoardChanged(session);
            Check.Equal(row.Expected, board.View.Data.Description, $"棋盘页：{row}");
        }

        foreach (var status in s_quiet)
        {
            (board.Session.Status, board.Session.Failure) = (status, ESessionFailure.TimedOut);
            Check.Equal(null, SessionFailure.Describe(board.Session, texts.Text), $"{status} 不归这里说");
        }
    }

    private static void SessionFailureReadsTheOpeningResult()
    {
        foreach (var (errorCode, status, expected) in new[]
                 {
                     (0u, MergePlayStatus.NotAuthenticated, ESessionFailure.LoginExpired),
                     (0u, MergePlayStatus.SaveUnavailable, ESessionFailure.ProgressUnavailable),
                     (1u, MergePlayStatus.SaveUnavailable, ESessionFailure.ProgressUnavailable),
                     (1u, MergePlayStatus.Success, ESessionFailure.ProgressUnavailable),
                     (0u, MergePlayStatus.BranchClosed, ESessionFailure.ProgressUnavailable),
                     (0u, MergePlayStatus.Success, ESessionFailure.ProgressMismatch)
                 })
            Check.Equal(expected, SessionFailure.OfOpen(errorCode, status), $"错误码 {errorCode}，{status}");
    }

    /// <summary>首次开局没有回包：服务器主动断开时不说登录超时，免得玩家去查自己的网络；等满期限的不看断开原因。</summary>
    private static void SessionFailureReadsTheOpeningDrop()
    {
        (SessionDisconnectReason? Reason, ESessionFailure Expected)[] rows =
        [
            (null, ESessionFailure.TimedOut),
            (SessionDisconnectReason.Local, ESessionFailure.TimedOut),
            (SessionDisconnectReason.RemoteClosed, ESessionFailure.EnterFailed),
            (SessionDisconnectReason.NetworkError, ESessionFailure.TimedOut),
            (SessionDisconnectReason.ProtocolError, ESessionFailure.EnterFailed),
            (SessionDisconnectReason.HeartbeatTimeout, ESessionFailure.TimedOut)
        ];
        Check.Sequence(Enum.GetValues<SessionDisconnectReason>().Order(), rows.Where(row => row.Reason != null).Select(row => row.Reason!.Value).Order(),
            "列出每种断开原因");
        foreach (var (reason, expected) in rows)
        {
            Check.Equal(expected, SessionFailure.OfOpenDrop(timedOut: false, reason), $"断开原因 {reason}");
            Check.Equal(ESessionFailure.TimedOut, SessionFailure.OfOpenDrop(timedOut: true, reason), $"等满期限，断开原因 {reason}");
        }
    }

    /// <summary>进入 Gate 等回包途中断开：只有断网直接说超时，服务器主动断开等仍要重新认证一次。</summary>
    private static void SessionFailureTellsAnOutageFromARefusal()
    {
        SessionDisconnectReason[] outages = [SessionDisconnectReason.HeartbeatTimeout, SessionDisconnectReason.NetworkError];
        foreach (var reason in Enum.GetValues<SessionDisconnectReason>())
            Check.Equal(outages.Contains(reason), SessionFailure.IsOutage(reason), $"{reason}");
        Check.Equal(false, SessionFailure.IsOutage(null), "没有记到原因");
    }

    /// <summary>每句失败提示都有英文，英文界面不会显示中文；代码里不再写死中文由 PlayerTextIsNotHardCodedInGameLogic 核对。</summary>
    private static void SessionFailureTextsAreExported()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../GameUnity/Configs/Json/tbtextconfig.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var rows = document.RootElement.EnumerateArray().ToDictionary(row => row.GetProperty("ID").GetInt32(),
            row => row.GetProperty("Content").EnumerateArray().Select(text => text.GetString()).ToArray());
        // 不锁定措辞。Content 按界面语言取：第 0 条中文，第 1 条英文。
        foreach (int id in Enum.GetValues<ESessionFailure>().Select(SessionFailure.TextOf).Append(SessionFailure.CONNECTION_LOST).Distinct())
        {
            Check.True(rows.TryGetValue(id, out var content) && content.Length == 2 && content.All(text => !string.IsNullOrWhiteSpace(text)), $"文本 {id} 中英文都已导出");
            Check.True(content![0]!.Any(IsChinese) && !content[1]!.Any(IsChinese), $"文本 {id} 英文界面显示英文");
        }

        static bool IsChinese(char c) => c is >= '\u3400' and <= '\u9fff';
    }
}
