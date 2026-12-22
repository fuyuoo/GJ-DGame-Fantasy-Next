using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>每条待确认操作从提交到现在等了多久。确认按先后顺序，所以只看待确认数量的增减。</summary>
    internal sealed class MergeSyncWait
    {
        private readonly Queue<double> m_submittedAt = new();

        /// <summary>待确认数量变化后调用一次；<paramref name="now"/> 是单调时钟的秒数。</summary>
        public void Track(int pending, double now)
        {
            while (m_submittedAt.Count > pending)
                m_submittedAt.Dequeue();
            while (m_submittedAt.Count < pending)
                m_submittedAt.Enqueue(now);
        }

        /// <summary>最早的一条等了超过 <paramref name="seconds"/> 秒。</summary>
        public bool Exceeds(double seconds, double now) => m_submittedAt.Count > 0 && now - m_submittedAt.Peek() > seconds;
    }
}
