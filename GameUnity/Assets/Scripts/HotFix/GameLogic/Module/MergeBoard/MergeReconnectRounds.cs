namespace GameLogic
{
    /// <summary>
    /// 断线重连的安排：第几时开始下一轮、要不要作废重来、这次断线提示过没有。时间都由调用方传入（真实秒）；
    /// 等帧、开局、发送和改状态由会话负责。
    /// </summary>
    internal sealed class MergeReconnectRounds
    {
        private readonly double m_interval;
        private double m_nextRoundAt;
        // 断线后还没恢复；这次断线已经提示过。
        private bool m_lost;
        private bool m_lostShown;

        /// <param name="interval">两轮之间隔多少秒。</param>
        public MergeReconnectRounds(double interval)
        {
            m_interval = interval;
        }

        /// <summary>正在一轮接一轮地重连。</summary>
        public bool Running { get; private set; }
        /// <summary>正在进行或等着间隔的一轮作废，要立即重来；下一轮开始时清掉。没在重连时作废的，留给接下来的第一轮。</summary>
        public bool Abandoned { get; private set; }

        /// <summary>开始重连：已断线时第一轮立即开始；连接还在（重新开局失败）时先等一个间隔。</summary>
        public void Begin(bool connected, double now)
        {
            Running = true;
            m_nextRoundAt = connected ? now + m_interval : 0;
        }

        public void End() => Running = false;

        /// <summary>下一轮能不能开始；还有操作在发送时等它先收尾。</summary>
        public bool IsDue(bool sending, double now) => !sending && (Abandoned || now >= m_nextRoundAt);

        public void StartRound() => Abandoned = false;

        public void FinishRound(double now) => m_nextRoundAt = now + m_interval;

        /// <summary>不等间隔，下一轮立即开始；进行中的一轮不作废。</summary>
        public void SkipInterval() => m_nextRoundAt = 0;

        public void Abandon() => Abandoned = true;

        /// <returns>上次恢复后第一次断线。</returns>
        public bool Lose()
        {
            bool justLost = !m_lost;
            m_lost = true;
            return justLost;
        }

        /// <returns>这次断线还没提示过，现在该提示；每次断线只有第一次为 true。</returns>
        public bool TakeLostTip()
        {
            if (!m_lost || m_lostShown)
                return false;

            m_lostShown = true;
            return true;
        }

        /// <summary>已恢复，下次断线重新算。</summary>
        public void Recover() => m_lost = m_lostShown = false;
    }
}
