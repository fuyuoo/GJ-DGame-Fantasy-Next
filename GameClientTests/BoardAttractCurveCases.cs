using GameLogic;

/// <summary>
/// 合成吸引一轮脉冲的进度曲线（spec #495）：拉出、收回、脉冲间隔、拉出、收回、尾停。拉出先快后慢（OutQuad，走到一半时间已到 3/4），
/// 收回先慢后快（InQuad，走到一半时间只退 1/4）。时长是受控值，取二进制可精确表示的秒数；棋子的实际位移和大小由 PlayMode BoardAttract 用例覆盖。
/// </summary>
internal static class BoardAttractCurveCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardAttractCurvePulsesTwiceThenRests), BoardAttractCurvePulsesTwiceThenRests),
        (nameof(BoardAttractCurveFollowsTheGivenSeconds), BoardAttractCurveFollowsTheGivenSeconds),
        (nameof(BoardAttractCurveStartsOnlyTheFirstPullFromTheCurrentPose), BoardAttractCurveStartsOnlyTheFirstPullFromTheCurrentPose),
        (nameof(BoardAttractCurveSkipsEmptySegments), BoardAttractCurveSkipsEmptySegments)
    ];

    // 拉出 0–1、收回 1–3、间隔 3–3.5、拉出 3.5–4.5、收回 4.5–6.5、尾停 6.5–7.5。
    private static readonly MergeAttractSeconds s_seconds = new(pull: 1f, back: 2f, gap: 0.5f, tail: 1f);

    private static void AssertProgress(MergeAttractSeconds seconds, float from, params (float Time, float Progress)[] expected)
    {
        foreach (var (time, progress) in expected)
            Check.Equal(progress, MergeBoardAttract.Progress(seconds, time, from), $"从 {from} 起播，第 {time} 秒的进度");
    }

    private static void BoardAttractCurvePulsesTwiceThenRests()
    {
        Check.Equal(7.5f, MergeBoardAttract.RoundSeconds(s_seconds), "一轮的秒数");
        AssertProgress(s_seconds, 0f,
            (0f, 0f), (0.5f, 0.75f), (1f, 1f), (2f, 0.75f), (3f, 0f), (3.25f, 0f),
            (3.5f, 0f), (4f, 0.75f), (4.5f, 1f), (5.5f, 0.75f), (6.5f, 0f), (7f, 0f), (7.5f, 0f));
    }

    private static void BoardAttractCurveFollowsTheGivenSeconds()
    {
        // 拉出 0–2、收回 2–3、间隔 3–5、拉出 5–7、收回 7–8、尾停 8–8.25。
        var seconds = new MergeAttractSeconds(pull: 2f, back: 1f, gap: 2f, tail: 0.25f);
        Check.Equal(8.25f, MergeBoardAttract.RoundSeconds(seconds), "换一组时长后一轮的秒数");
        AssertProgress(seconds, 0f, (1f, 0.75f), (2f, 1f), (2.5f, 0.75f), (4f, 0f), (6f, 0.75f), (7f, 1f), (7.5f, 0.75f), (8.125f, 0f));
    }

    /// <summary>从半途姿态 0.5 起播：第一次拉出走剩下的一半（到半程已走其中 3/4），第二次仍从 0 起。</summary>
    private static void BoardAttractCurveStartsOnlyTheFirstPullFromTheCurrentPose() =>
        AssertProgress(s_seconds, 0.5f, (0f, 0.5f), (0.5f, 0.875f), (1f, 1f), (2f, 0.75f), (3.25f, 0f), (3.5f, 0f), (4f, 0.75f), (5.5f, 0.75f));

    /// <summary>没有脉冲间隔和尾停时，第一次收回后立即第二次拉出，第二次收回后就是一轮的终点。</summary>
    private static void BoardAttractCurveSkipsEmptySegments()
    {
        var seconds = new MergeAttractSeconds(pull: 1f, back: 2f, gap: 0f, tail: 0f);
        Check.Equal(6f, MergeBoardAttract.RoundSeconds(seconds), "没有间隔和尾停的一轮");
        AssertProgress(seconds, 0f, (3f, 0f), (3.5f, 0.75f), (4f, 1f), (5f, 0.75f), (6f, 0f));
    }
}
