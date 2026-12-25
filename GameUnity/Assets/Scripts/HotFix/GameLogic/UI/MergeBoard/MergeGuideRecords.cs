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
        UsedBag = 16,
        /// <summary>应援教过：看完、跳过，或关着引导时到了该教的时候。</summary>
        TaughtAssist = 32,
        /// <summary>造型机说明过，接下来等着示范。</summary>
        IntroducedStyler = 64,
        /// <summary>造型机教完：用过、看完示范、跳过，或关着引导时得到。</summary>
        TaughtStyler = 128,
        /// <summary>蝴蝶发夹说明过，接下来等着示范。</summary>
        IntroducedButterfly = 256,
        /// <summary>蝴蝶发夹教完，情形同造型机。</summary>
        TaughtButterfly = 512,
        /// <summary>爱心磁铁说明过，接下来等着示范。</summary>
        IntroducedMagnet = 1024,
        /// <summary>爱心磁铁教完，情形同造型机。</summary>
        TaughtMagnet = 2048
    }

    /// <summary>
    /// 棋盘引导的本机记录，按账号隔离：每个归属一个键，离线棋盘用单独的键。
    /// 记录丢失（换设备、重装）等于什么都没做过。
    /// </summary>
    internal sealed class MergeGuideRecords
    {
        private const string PREFIX = "BoardGuide.";

        private readonly IMergeGuideStorage m_storage;
        private readonly string m_key, m_handDayKey, m_handCountKey;
        private MergeGuideFact m_facts;
        // 发射器手指最近出现的经营日，和那天出现的次数。
        private int m_handDay, m_handCount;

        private MergeGuideRecords(IMergeGuideStorage storage, string owner)
        {
            m_storage = storage;
            m_key = PREFIX + owner;
            m_handDayKey = m_key + ".HandDay";
            m_handCountKey = m_key + ".HandCount";
            m_facts = (MergeGuideFact)storage.Load(m_key);
            m_handDay = storage.Load(m_handDayKey);
            m_handCount = storage.Load(m_handCountKey);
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

        /// <summary>第 <paramref name="day"/> 个经营日里，发射器手指出现过几次；换了天从 0 起。</summary>
        public int HandCount(int day) => m_handDay == day ? m_handCount : 0;

        /// <summary>发射器手指在第 <paramref name="day"/> 个经营日又出现了一次，立即存本机。</summary>
        public void CountHand(int day)
        {
            m_handCount = HandCount(day) + 1;
            m_handDay = day;
            m_storage.Save(m_handDayKey, m_handDay);
            m_storage.Save(m_handCountKey, m_handCount);
        }

        /// <summary>忘掉这个归属的全部记录，清空离线存档时调用。</summary>
        public void Clear()
        {
            m_facts = 0;
            m_handDay = m_handCount = 0;
            m_storage.Delete(m_key);
            m_storage.Delete(m_handDayKey);
            m_storage.Delete(m_handCountKey);
        }
    }
}
