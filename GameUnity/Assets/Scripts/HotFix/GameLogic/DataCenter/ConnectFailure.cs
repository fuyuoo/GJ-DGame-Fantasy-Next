using System;
using System.Net.Sockets;

namespace GameLogic
{
    /// <summary>
    /// 连接失败的原因：设备没有可用网络时提示联网，其余（超时、服务器不可达或拒绝）仍提示进入服务器失败。
    /// GameClientTests 编译同一份文件，所以这里只用基础类库，不引用 Unity。
    /// </summary>
    public static class ConnectFailure
    {
        /// <param name="deviceOffline">设备报告没有任何可用网络（Unity 的 internetReachability 为 NotReachable）。</param>
        /// <param name="error">连接抛出的异常，沿 InnerException 查找套接字层的网络不可达。</param>
        public static bool IsNetworkUnavailable(bool deviceOffline, Exception error)
        {
            if (deviceOffline)
                return true;
            for (var e = error; e != null; e = e.InnerException)
            {
                if (e is SocketException { SocketErrorCode: SocketError.NetworkUnreachable or SocketError.NetworkDown })
                    return true;
            }

            return false;
        }
    }
}
