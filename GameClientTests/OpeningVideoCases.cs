using GameLogic;

/// <summary>
/// 开场视频流程规则（spec #472）：该不该播、“跳过”何时出现、哪些结束原因写“已播放”标记。
/// 延迟取两组不同的受控值，证明规则采用输入而不是某个固定秒数。
/// </summary>
internal static class OpeningVideoCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(OpeningVideoPlaysOnlyWhenNotPlayedYet), OpeningVideoPlaysOnlyWhenNotPlayedYet),
        (nameof(OpeningVideoSkipAppearsOnceTheDelayHasPassed), OpeningVideoSkipAppearsOnceTheDelayHasPassed),
        (nameof(OpeningVideoCompletedSkippedAndFailedAllRequestTheMarkOnce), OpeningVideoCompletedSkippedAndFailedAllRequestTheMarkOnce),
        (nameof(OpeningVideoInterruptionClosesWithoutTheMark), OpeningVideoInterruptionClosesWithoutTheMark),
        (nameof(OpeningVideoIgnoresEverythingAfterTheFirstEnd), OpeningVideoIgnoresEverythingAfterTheFirstEnd)
    ];

    private static void OpeningVideoPlaysOnlyWhenNotPlayedYet()
    {
        Check.Equal(true, OpeningVideoFlow.ShouldPlay(0), "没播过");
        Check.Equal(false, OpeningVideoFlow.ShouldPlay(1), "播过");
    }

    private static void OpeningVideoSkipAppearsOnceTheDelayHasPassed()
    {
        foreach (int delay in new[] { 3000, 1200 })
        {
            Check.Equal(false, OpeningVideoFlow.SkipVisible(0, delay), $"延迟 {delay}：刚开始");
            Check.Equal(false, OpeningVideoFlow.SkipVisible(delay - 1, delay), $"延迟 {delay}：差一毫秒");
            Check.Equal(true, OpeningVideoFlow.SkipVisible(delay, delay), $"延迟 {delay}：刚好到点");
            Check.Equal(true, OpeningVideoFlow.SkipVisible(delay + 5000, delay), $"延迟 {delay}：之后一直显示");
        }
    }

    private static void OpeningVideoCompletedSkippedAndFailedAllRequestTheMarkOnce()
    {
        foreach (var reason in new[] { OpeningVideoEnd.Completed, OpeningVideoEnd.Skipped, OpeningVideoEnd.Failed })
        {
            var flow = new OpeningVideoFlow();
            Check.Equal(false, flow.Ended, $"{reason}：结束前");
            Check.Equal(true, flow.End(reason), $"{reason}：第一次结束要求写标记");
            Check.Equal(true, flow.Ended, $"{reason}：结束后");
            Check.Equal(false, flow.End(reason), $"{reason}：重复结束不再写");
        }
    }

    private static void OpeningVideoInterruptionClosesWithoutTheMark()
    {
        var flow = new OpeningVideoFlow();
        Check.Equal(false, flow.End(OpeningVideoEnd.Interrupted), "被打断不写标记");
        Check.Equal(true, flow.Ended, "被打断后流程已结束");
    }

    private static void OpeningVideoIgnoresEverythingAfterTheFirstEnd()
    {
        var interrupted = new OpeningVideoFlow();
        interrupted.End(OpeningVideoEnd.Interrupted);
        Check.Equal(false, interrupted.End(OpeningVideoEnd.Completed), "先被打断，之后的播完不再写标记");

        var completed = new OpeningVideoFlow();
        completed.End(OpeningVideoEnd.Completed);
        Check.Equal(false, completed.End(OpeningVideoEnd.Interrupted), "先播完，窗口随后被关闭不影响");
        Check.Equal(false, completed.End(OpeningVideoEnd.Skipped), "先播完，之后的跳过不再写标记");
    }
}
