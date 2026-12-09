using System;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 指令逻辑时间：时间锚点（Unix 秒）加上本机单调时钟走过的秒数，只增不减。
    /// 在线棋盘的锚点是打开玩法时服务器下发的时间，断网期间照常前进；GM 离线棋盘用本机时间作锚点。
    /// </summary>
    internal sealed class MergeClock
    {
        private long m_anchor;
        private double m_anchoredAt;
        private long m_latest;

        /// <param name="notBefore">已经用过的最晚逻辑时间（存档时间、待确认指令的时间），重新对时后不会早于它。</param>
        public void Anchor(long unixSeconds, long notBefore)
        {
            m_anchor = unixSeconds;
            m_anchoredAt = Time.realtimeSinceStartupAsDouble;
            m_latest = Math.Max(m_latest, notBefore);
        }

        public long Now
        {
            get
            {
                long now = m_anchor + (long)(Time.realtimeSinceStartupAsDouble - m_anchoredAt);
                if (now > m_latest)
                    m_latest = now;
                return m_latest;
            }
        }
    }
}
