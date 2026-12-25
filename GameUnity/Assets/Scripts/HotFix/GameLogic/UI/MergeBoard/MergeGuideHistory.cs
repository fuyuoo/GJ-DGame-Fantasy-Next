using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>
    /// 棋盘引导的记录与撤回：操作一生效就记进本机记录，没确认的操作被快照丢弃时，把它们记下的事撤回来。
    /// 不由操作记下的事（跳过、看完）直接写 <see cref="MergeGuideRecords"/>，不撤回。不引用 Unity。
    /// </summary>
    internal sealed class MergeGuideHistory
    {
        private readonly MergeGuideRecords m_records;
        // 看到过的提交数。
        private int m_commits;
        // 还没确认的操作记下的事，和它是第几次提交。
        private readonly List<(MergeGuideFact Fact, int Commit)> m_unsynced = new();

        public MergeGuideHistory(MergeGuideRecords records) => m_records = records;

        /// <summary>一条提交生效了；之后的 <see cref="Mark"/> 都算它记下的。</summary>
        public void OnCommitted() => m_commits++;

        /// <summary>记下最近一条提交做过的事；已记过的不重复记，也不会因这条提交被丢弃而撤回。</summary>
        public void Mark(MergeGuideFact fact)
        {
            if (m_records.Has(fact))
                return;
            m_records.Mark(fact);
            m_unsynced.Add((fact, m_commits));
        }

        /// <summary>
        /// 会话里还有 <paramref name="pending"/> 条提交没确认。确认按提交的先后来，更早的都已确认，它们记下的事之后不再撤回。
        /// </summary>
        public void OnPendingChanged(int pending)
        {
            while (m_unsynced.Count > 0 && m_unsynced[0].Commit <= m_commits - pending)
                m_unsynced.RemoveAt(0);
        }

        /// <summary>换成另一局（快照恢复、读档、清空），换上的状态不记任何事。</summary>
        /// <param name="discarded">没同步完的操作被丢弃了，它们记下的事一并撤回。</param>
        public void OnRestored(bool discarded)
        {
            if (discarded)
            {
                foreach (var (fact, _) in m_unsynced)
                    m_records.Unmark(fact);
            }
            m_unsynced.Clear();
        }

        /// <summary>忘掉全部记录；之前的操作之后再被丢弃，也不会撤回清空后新记下的事。</summary>
        public void Clear()
        {
            m_unsynced.Clear();
            m_records.Clear();
        }
    }
}
