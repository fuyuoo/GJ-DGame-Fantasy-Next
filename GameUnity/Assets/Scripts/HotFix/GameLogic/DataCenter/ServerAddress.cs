using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Cysharp.Threading.Tasks;

namespace GameLogic
{
    /// <summary>
    /// 服务器地址解析：主机名在后台线程解析，画面不停；本次运行内解析成功过的地址直接用，连不上时由调用方 <see cref="Forget"/> 后重新解析。
    /// 除 <see cref="Lookup"/> 外都在主线程调用。
    /// </summary>
    internal static class ServerAddress
    {
        private static readonly Dictionary<string, IPAddress> s_resolved = new();

        /// <summary>系统解析，在后台线程执行；联机 PlayMode 换成受控值。</summary>
        public static Func<string, IPAddress[]> Lookup = Dns.GetHostAddresses;

        /// <returns>可以直接连接的“IP:端口”；解析失败抛出异常。</returns>
        public static async UniTask<string> ResolveAsync(string host, int port)
        {
            if (!IPAddress.TryParse(host, out var address) && !s_resolved.TryGetValue(host, out address))
            {
                IPAddress[] found = null;
                Exception failure = null;
                await UniTask.SwitchToThreadPool();
                try
                {
                    found = Lookup(host);
                }
                catch (Exception error)
                {
                    failure = error;
                }
                await UniTask.SwitchToMainThread();
                if (failure != null)
                    throw failure;

                // 与 Fantasy 的解析一致：优先 IPv4。
                address = Array.Find(found, item => item.AddressFamily == AddressFamily.InterNetwork) ??
                          Array.Find(found, item => item.AddressFamily == AddressFamily.InterNetworkV6) ??
                          throw new SocketException((int)SocketError.HostNotFound);
                s_resolved[host] = address;
            }

            return new IPEndPoint(address, port).ToString();
        }

        public static void Forget(string host) => s_resolved.Remove(host);
    }
}
