using GameLogic;

/// <summary>登录没成时提示哪一句（spec #751）：错误码优先，其次是原因，没有原因不提示。文本编号取自 spec #668 的对照表。</summary>
internal static class LoginFailureCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(LoginFailureNamesEveryReason), LoginFailureNamesEveryReason),
        (nameof(LoginFailurePrefersTheErrorCode), LoginFailurePrefersTheErrorCode),
        (nameof(LoginFailureMergesRefusedAccounts), LoginFailureMergesRefusedAccounts)
    ];

    private static string Tip(LoginFailure failure) => failure.Describe(id => $"#{id}");

    /// <summary>没有错误码时按原因提示；取消、重复连接等没有原因的不提示。</summary>
    private static void LoginFailureNamesEveryReason()
    {
        (ESessionFailure Reason, string Expected)[] rows =
        [
            (ESessionFailure.None, null),
            (ESessionFailure.NetworkUnavailable, "#51000401"),
            (ESessionFailure.TimedOut, "#51000402"),
            (ESessionFailure.EnterFailed, "#51000470"),
            (ESessionFailure.LoginExpired, "#51000235"),
            (ESessionFailure.NoServer, "#51000228"),
            (ESessionFailure.ProgressUnavailable, "#51000236"),
            (ESessionFailure.ProgressMismatch, "#51000472")
        ];
        Check.Sequence(Enum.GetValues<ESessionFailure>().Order(), rows.Select(row => row.Reason).Order(), "列出每种失败原因");
        foreach (var (reason, expected) in rows)
            Check.Equal(expected, Tip(reason), $"{reason}");
        Check.Equal(null, Tip(default), "没有给出原因");
    }

    /// <summary>服务器回了错误码就用它对应的文字；错误码为 0（直接断开）算进入服务器失败。注册和 Gate 的账号错误码保持原样。</summary>
    private static void LoginFailurePrefersTheErrorCode()
    {
        foreach (var (errorCode, expected) in new[] { (0u, "#51000470"), (1u, "#1"), (1005u, "#1005"), (1006u, "#1006"), (51000234u, "#51000234") })
            Check.Equal(expected, Tip(LoginFailure.Refused(errorCode)), $"错误码 {errorCode}");
    }

    /// <summary>登录时账号不存在（1005）和口令错误（1006）都算账号被拒，只说同一句；其余错误码照原样。</summary>
    private static void LoginFailureMergesRefusedAccounts()
    {
        foreach (var (errorCode, refused, expected) in new[]
                 {
                     (0u, false, "#51000470"),
                     (1004u, false, "#1004"),
                     (1005u, true, "#51000400"),
                     (1006u, true, "#51000400"),
                     (1007u, false, "#1007")
                 })
        {
            Check.Equal(refused, LoginFailure.IsAccountRefused(errorCode), $"错误码 {errorCode} 是不是账号被拒");
            Check.Equal(expected, Tip(LoginFailure.LoginRefused(errorCode)), $"登录回错误码 {errorCode}");
        }
    }
}
