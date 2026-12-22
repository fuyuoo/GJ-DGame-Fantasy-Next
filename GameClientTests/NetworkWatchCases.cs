using GameLogic;
using static GameLogic.MergeNetworkKind;

/// <summary>什么时候放弃旧连接立即重连（spec #520「切网与切回前台」）。</summary>
internal static class NetworkWatchCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(NetworkWatchReportsEachSwitchOnce), NetworkWatchReportsEachSwitchOnce),
        (nameof(NetworkWatchReportsAReturnAfterFiveSeconds), NetworkWatchReportsAReturnAfterFiveSeconds)
    ];

    private static readonly DateTime s_start = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Wi-Fi 与移动网络互变、从无网变为有网各报一次；变为无网和没有变化不报。</summary>
    private static void NetworkWatchReportsEachSwitchOnce()
    {
        var watch = new MergeNetworkWatch(Wifi);
        var samples = new[] { Wifi, Mobile, Mobile, Wifi, None, None, Wifi, None, Mobile };
        Check.Sequence([false, true, false, true, false, false, true, false, true], samples.Select(watch.Sample), "逐次检测");
    }

    /// <summary>后台满 5 秒回来要重连，不足 5 秒不用；期间换了网络不论多久都要，且随后的检测不再报同一次变化。</summary>
    private static void NetworkWatchReportsAReturnAfterFiveSeconds()
    {
        var watch = new MergeNetworkWatch(Wifi);
        bool Away(double seconds, MergeNetworkKind kind)
        {
            watch.Pause(s_start);
            return watch.Resume(s_start.AddSeconds(seconds), kind);
        }

        Check.True(!Away(4.9, Wifi), "不足 5 秒");
        Check.True(Away(5, Wifi), "满 5 秒");
        Check.True(Away(1, Mobile), "后台期间换了网络");
        Check.True(!watch.Sample(Mobile), "同一次变化只报一次");
        Check.True(!watch.Resume(s_start.AddSeconds(60), Mobile), "没有切过后台");
    }
}
