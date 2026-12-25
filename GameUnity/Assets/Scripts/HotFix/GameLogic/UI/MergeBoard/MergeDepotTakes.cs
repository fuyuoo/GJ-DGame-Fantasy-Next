using System;
using System.Collections.Generic;
using Gift = GameLogic.MergeAssistGiftPlan.Gift;

namespace GameLogic
{
    /// <summary>从临时奖励仓取出一件的时长（秒），界面从 <c>MergeAssistTweenSettings</c> 取值传入。</summary>
    internal struct MergeDepotTakeTimes
    {
        /// <summary>从仓飞到棋盘，不分远近。</summary>
        public float Flight;
        /// <summary>落地效果播多久；道具带闪光，更久。</summary>
        public float Settle;
        public float ToolSettle;
    }

    /// <summary>
    /// 正从临时奖励仓取出的各件，照策划版 <c>support-motion.js</c> 的 <c>startGiftSequence</c>（fromDepot）：连着取时共用一条时间线、各飞各的，
    /// 全部落地效果播完才一起收掉。只管时刻，不锁盘；棋子由表现队列在落地回调里显示。不引用 Unity，由 GameClientTests 覆盖。
    /// </summary>
    internal sealed class MergeDepotTakes
    {
        private readonly List<Gift> m_gifts = new();
        // 各件的落地回调，落地后为空。
        private readonly List<Action> m_landings = new();
        private float m_end;

        /// <summary>从第一件起飞算起的秒数，各件的起飞、落地都用它。</summary>
        public float Age { get; private set; }

        /// <summary>按取出的先后；播完的件也留到最后一起收掉。</summary>
        public IReadOnlyList<Gift> Gifts => m_gifts;

        /// <summary>还有件在飞或在播落地效果。</summary>
        public bool Active => m_gifts.Count > 0;

        /// <summary>信息栏写名称的那一件：最近取出的，没有在播时为 0。</summary>
        public int Piece => Active ? m_gifts[^1].Piece : 0;

        /// <summary>第 <paramref name="index"/> 件已经落地。</summary>
        public bool Landed(int index) => m_landings[index] == null;

        /// <summary>一件现在起飞；<paramref name="landed"/> 在它落地时调用一次，被 <see cref="Cut"/> 收掉的不调用。</summary>
        public void Launch(int cell, int piece, bool tool, MergeDepotTakeTimes times, Action landed)
        {
            if (!Active)
                Age = m_end = 0;
            var gift = new Gift(m_gifts.Count, cell, piece, tool, Age, Age + times.Flight);
            m_gifts.Add(gift);
            m_landings.Add(landed);
            m_end = Math.Max(m_end, gift.End(times.Settle, times.ToolSettle));
        }

        /// <summary>过去 <paramref name="deltaSeconds"/> 秒：到时刻的件落地，全部播完就收掉。</summary>
        public void Advance(float deltaSeconds)
        {
            if (!Active)
                return;
            Age += deltaSeconds;
            // 落地回调里可能起飞下一件（排在末尾），也可能整个收掉。
            for (int i = 0; i < m_gifts.Count; i++)
            {
                if (Landed(i) || Age < m_gifts[i].Land)
                    continue;
                var landed = m_landings[i];
                m_landings[i] = null;
                landed();
            }
            if (Age >= m_end)
                Cut();
        }

        /// <summary>全部当场收掉（跳到终态）。</summary>
        public void Cut()
        {
            m_gifts.Clear();
            m_landings.Clear();
        }
    }
}
