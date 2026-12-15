using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 一个前台可见区间里发射器的自然恢复：跟踪全部层都不可用的发射器（<see cref="IMergeQuery.ChargeEndTime"/> 不为 0），
    /// 会话逻辑时间走到它最早一层的截止秒时报一次。尚有余量的发射器单层恢复不跟踪。
    /// 每条提交后按生效后的状态重建：移动、交换时充能状态跟着棋子走；合成、耗尽、同格换入的棋子没有旧计时，跳过充能后已可用，都不再跟踪。
    /// 只跟踪截止秒晚于已走到的时间（区间起点或最近一次推进）的：已错过的不补，已报过的不会因为重算、延迟或重复的提交通知再报。
    /// 隐藏、切后台、恢复时由界面逻辑 <see cref="Stop"/>，回到前台后从新的起点重新 <see cref="Start"/>。
    /// </summary>
    internal sealed class MergeChargeWatch
    {
        // 跟踪中的发射器：格子 → 截止秒。
        private readonly Dictionary<int, long> m_ends = new();
        private readonly List<int> m_due = new();
        // 已走到的逻辑时间。
        private long m_reached;

        /// <summary>正在一个可见区间里观察。</summary>
        public bool Observing { get; private set; }

        /// <summary>开始一个可见区间：起点是 <paramref name="now"/>（已结算到当前逻辑时间）的时间，之前到期的不算。</summary>
        public void Start(IMergeQuery now)
        {
            Observing = true;
            m_reached = now.LogicalTime;
            Track(now);
        }

        /// <summary>结束当前区间，丢掉跟踪。</summary>
        public void Stop()
        {
            Observing = false;
            m_ends.Clear();
        }

        /// <summary>逻辑时间走到 <paramref name="time"/>：返回截止秒不晚于它的发射器所在格（升序），各只报这一次。</summary>
        public IReadOnlyList<int> Advance(long time)
        {
            m_due.Clear();
            if (!Observing || time <= m_reached)
                return m_due;

            m_reached = time;
            foreach (var (cell, end) in m_ends)
            {
                if (end <= time)
                    m_due.Add(cell);
            }
            m_due.Sort();
            foreach (int cell in m_due)
                m_ends.Remove(cell);
            return m_due;
        }

        /// <summary>按一条提交生效后的状态重建跟踪。</summary>
        public void Track(IMergeQuery state)
        {
            if (!Observing)
                return;

            m_ends.Clear();
            for (int cell = 0; cell < state.Cells.Count; cell++)
            {
                long end = state.ChargeEndTime(cell);
                if (end > m_reached)
                    m_ends[cell] = end;
            }
        }
    }
}
