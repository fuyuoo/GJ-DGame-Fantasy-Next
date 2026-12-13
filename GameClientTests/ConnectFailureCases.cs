using System.Net.Sockets;
using System.Text.Json;
using GameLogic;

/// <summary>
/// 连接失败的提示（spec #282「触屏双入口」：断网时普通登录提示联网）：设备没有网络或套接字报网络不可达时提示联网，
/// 超时、连接被拒等仍提示进入服务器失败；提示文本行在本批客户端导出里。
/// </summary>
internal static class ConnectFailureCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ConnectFailureAsksToGoOnlineOnlyWhenTheNetworkIsUnavailable), ConnectFailureAsksToGoOnlineOnlyWhenTheNetworkIsUnavailable),
        (nameof(ConnectFailureNetworkTipIsExported), ConnectFailureNetworkTipIsExported)
    ];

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
        Check.Equal(2, content.Length, "中英文各一条");
        Check.True(content[0].Contains("联网"), "中文提示联网");
        Check.True(content[1].Contains("connect", StringComparison.OrdinalIgnoreCase), "英文提示联网");
    }
}
