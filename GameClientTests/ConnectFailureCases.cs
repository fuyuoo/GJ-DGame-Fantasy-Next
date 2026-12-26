using System.Net.Sockets;
using System.Text.Json;
using GameLogic;

/// <summary>
/// 连接失败的提示（spec #282「触屏双入口」、#668）：设备没有网络或套接字报网络不可达时提示联网，
/// 连接超时提示登录超时，连接被拒等其余情况提示进入服务器失败；提示文本行在本批客户端导出里。
/// </summary>
internal static class ConnectFailureCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ConnectFailureAsksToGoOnlineOnlyWhenTheNetworkIsUnavailable), ConnectFailureAsksToGoOnlineOnlyWhenTheNetworkIsUnavailable),
        (nameof(ConnectFailureNamesThreeKinds), ConnectFailureNamesThreeKinds),
        (nameof(ConnectFailureNetworkTipIsExported), ConnectFailureNetworkTipIsExported)
    ];

    /// <summary>没有可用网络、连接超时、其他三种分开说（spec #668）；设备没有网络时不管异常是什么都先提示联网。</summary>
    private static void ConnectFailureNamesThreeKinds()
    {
        var unreachable = new SocketException((int)SocketError.NetworkUnreachable);
        foreach (var (offline, error, expected, what) in new (bool, Exception, ESessionFailure, string)[]
                 {
                     (true, new TimeoutException(), ESessionFailure.NetworkUnavailable, "设备没有网络"),
                     (false, new Exception("connect", unreachable), ESessionFailure.NetworkUnavailable, "包在外层异常里的网络不可达"),
                     (false, new TimeoutException(), ESessionFailure.TimedOut, "连接或握手超时"),
                     (false, new Exception("connect", new TimeoutException()), ESessionFailure.TimedOut, "包在外层异常里的超时"),
                     (false, new SocketException((int)SocketError.TimedOut), ESessionFailure.TimedOut, "套接字超时"),
                     (false, new SocketException((int)SocketError.ConnectionRefused), ESessionFailure.EnterFailed, "服务器拒绝连接"),
                     (false, new ObjectDisposedException("Session"), ESessionFailure.EnterFailed, "握手完成前被断开"),
                     (false, new SocketException((int)SocketError.HostNotFound), ESessionFailure.EnterFailed, "主机名解析失败"),
                     (false, null, ESessionFailure.EnterFailed, "没有异常信息")
                 })
            Check.Equal(expected, SessionFailure.OfConnect(offline, error), what);
    }

    private static void ConnectFailureAsksToGoOnlineOnlyWhenTheNetworkIsUnavailable()
    {
        var unreachable = new SocketException((int)SocketError.NetworkUnreachable);
        Check.Equal(true, ConnectFailure.IsNetworkUnavailable(true, new TimeoutException()), "设备没有网络");
        Check.Equal(true, ConnectFailure.IsNetworkUnavailable(false, unreachable), "套接字报网络不可达");
        Check.Equal(true, ConnectFailure.IsNetworkUnavailable(false, new Exception("connect", unreachable)), "包在外层异常里的网络不可达");
        Check.Equal(true, ConnectFailure.IsNetworkUnavailable(false, new SocketException((int)SocketError.NetworkDown)), "网络已断开");
        Check.Equal(false, ConnectFailure.IsNetworkUnavailable(false, new TimeoutException()), "有网时连接超时");
        Check.Equal(false, ConnectFailure.IsNetworkUnavailable(false, new SocketException((int)SocketError.ConnectionRefused)), "服务器拒绝连接");
        Check.Equal(false, ConnectFailure.IsNetworkUnavailable(false, null), "没有异常信息");
    }

    private static void ConnectFailureNetworkTipIsExported()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../GameUnity/Configs/Json/tbtextconfig.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var row = document.RootElement.EnumerateArray().Single(item => item.GetProperty("ID").GetInt32() == 51000401);
        var content = row.GetProperty("Content").EnumerateArray().Select(text => text.GetString()).ToArray();
        // 只核对导出了中英文两条且都非空，不锁定文案措辞（文案改动不该让测试失败）。
        Check.Equal(2, content.Length, "中英文各一条");
        Check.True(content.All(text => !string.IsNullOrWhiteSpace(text)), "中英文都非空");
    }
}
