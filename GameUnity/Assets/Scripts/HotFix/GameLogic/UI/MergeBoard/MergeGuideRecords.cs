using System;

namespace GameLogic
{
    /// <summary>棋盘引导记录存在本机哪里，由宿主实现；不引用 Unity。</summary>
    internal interface IMergeGuideStorage
    {
        /// <summary>读一个值；没有存过或读不到时必须返回 0。</summary>
        int Load(string key);

        void Save(string key, int value);

        void Delete(string key);
    }

    /// <summary>
    /// 玩家做过、但逻辑状态里读不出的事。值是存档里的位，不改已有的值。
    /// </summary>
    [Flags]
    internal enum MergeGuideFact
    {
        /// <summary>用过双层衣箱。</summary>
        UsedDoubleSuitcase = 1,
        /// <summary>用过化妆包。</summary>
        UsedMakeupPouch = 2,
        /// <summary>产出过第一个包袋。</summary>
        MadeFirstBag = 4,
        /// <summary>看过化妆品订单。</summary>
        SawMakeupOrder = 8,
        /// <summary>用过背包。</summary>
        UsedBag = 16
    }

    /// <summary>
    /// 棋盘引导的本机记录，按账号隔离：每个归属一个键，离线棋盘用单独的键。
    /// 记录丢失（换设备、重装）等于什么都没做过。
    /// </summary>
    internal sealed class MergeGuideRecords
    {
        private const string PREFIX = "BoardGuide.";

        private readonly IMergeGuideStorage m_storage;
        private readonly string m_key;
        private MergeGuideFact m_facts;

        private MergeGuideRecords(IMergeGuideStorage storage, string owner)
        {
            m_storage = storage;
            m_key = PREFIX + owner;
            m_facts = (MergeGuideFact)storage.Load(m_key);
        }

        /// <summary>联机棋盘的记录：按区服与角色隔离，同一角色 ID 在不同区服也互不影响。</summary>
        public static MergeGuideRecords Online(IMergeGuideStorage storage, int server, ulong role) =>
            new(storage, $"{server}.{role}");

        /// <summary>GM 离线棋盘的记录。</summary>
        public static MergeGuideRecords Offline(IMergeGuideStorage storage) => new(storage, "local");

        public bool Has(MergeGuideFact fact) => (m_facts & fact) != 0;

        /// <summary>记下一件事并立即存本机；已记过的不重复写。</summary>
        public void Mark(MergeGuideFact fact)
        {
            if (Has(fact))
                return;

            m_facts |= fact;
            m_storage.Save(m_key, (int)m_facts);
        }

        /// <summary>撤回几件事并立即存本机：记下它们的操作没有真正生效。</summary>
        public void Unmark(MergeGuideFact facts)
        {
            if (!Has(facts))
                return;

            m_facts &= ~facts;
            m_storage.Save(m_key, (int)m_facts);
        }

        /// <summary>忘掉这个归属的全部记录，清空离线存档时调用。</summary>
        public void Clear()
        {
            m_facts = 0;
            m_storage.Delete(m_key);
        }
    }
}
