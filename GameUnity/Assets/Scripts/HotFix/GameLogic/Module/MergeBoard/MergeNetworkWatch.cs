using System;

namespace GameLogic
{
    internal enum MergeNetworkKind
    {
        None,
        Wifi,
        Mobile
    }

    /// <summary>
    /// 判断旧连接该不该立即放弃：Wi-Fi 与移动网络互变、从无网变为有网，或在后台待了 <see cref="LONG_PAUSE"/> 以上才回来。
    /// 变为无网时不放弃，等恢复或心跳超时。
    /// </summary>
    internal sealed class MergeNetworkWatch
    {
        private static readonly TimeSpan LONG_PAUSE = TimeSpan.FromSeconds(5);
        private MergeNetworkKind m_kind;
        private DateTime? m_pausedAt;

        public MergeNetworkWatch(MergeNetworkKind kind)
        {
            m_kind = kind;
        }

        /// <returns>网络已换，旧连接该放弃。</returns>
        public bool Sample(MergeNetworkKind kind)
        {
            bool switched = kind != MergeNetworkKind.None && kind != m_kind;
            m_kind = kind;
            return switched;
        }

        public void Pause(DateTime now) => m_pausedAt = now;

        /// <summary>回到前台时同时看一次网络，免得随后的定时检测对同一次变化再报一遍。</summary>
        /// <returns>离开太久或网络已换，旧连接该放弃。</returns>
        public bool Resume(DateTime now, MergeNetworkKind kind)
        {
            bool switched = Sample(kind);
            bool longPause = now - m_pausedAt >= LONG_PAUSE;
            m_pausedAt = null;
            return switched || longPause;
        }
    }
}
