using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 信息栏的常驻提示（spec #615「常驻提示」，策划版 <c>board.js</c> 的 <c>tip</c>、<c>productionHint</c>）：没有别的内容时，
    /// 按棋盘现状自上而下取第一条成立的，总有一条。能不能显示、玩家按着没有由界面逻辑判断。不引用 Unity。
    /// 找配对和发射器要遍历棋盘，整体重算后第一次用到时才找，棋盘没变化时不重复找。
    /// </summary>
    internal sealed class MergeBoardTip
    {
        private const int TEXT_ALL_DONE = 51000928;
        private const int TEXT_SHOOT = 51000929;
        private const int TEXT_STARS_LIMITED = 51000843;
        private const int TEXT_GIFT_READY = 51000844;
        private const int TEXT_DELIVER = 51000930;
        private const int TEXT_PRODUCE = 51000931;
        private const int TEXT_MERGE = 51000539;
        private const int TEXT_BOARD_FULL = 51000932;
        private const int TEXT_DEPOT_ONLY = 51000933;
        private const int TEXT_DEPOT = 51000934;
        private const int TEXT_DEFAULT = 51000935;

        private readonly IMergeBoardTexts m_texts;
        private readonly MergeAttractWatch m_attract;
        // 最近一次整体重算的输入。
        private MergeGuideQuery m_query;
        private MergeBoardViewData m_data;
        private bool m_finished, m_limited, m_hasSpace;
        // 按上面的输入找过配对了；找的时候引导指定的一对，和它那时能不能合成。
        private bool m_paired;
        private (int From, int To)? m_guided;
        private bool m_guidedMerges;
        // 能产出缺件的发射器棋子，没有为 0，还没找过为空。
        private int? m_producer;
        // 最近一次给出的一句，内容没变时不重新拼字符串。
        private (int Text, int Piece) m_said;
        private string m_text;

        public MergeBoardTip(IMergeBoardTexts texts, MergeAttractWatch attract)
        {
            m_texts = texts;
            m_attract = attract;
        }

        /// <summary>整体重算了：换成新的输入，配对和发射器要用时重新找。</summary>
        /// <param name="now">结算到当前逻辑时间的状态。</param>
        /// <param name="data">按这个状态填好的显示参数。</param>
        /// <param name="finished">界面已经显示全部完成。</param>
        public void Judge(IMergeQuery now, MergeRules rules, MergeBoardViewData data, bool finished)
        {
            m_query = new MergeGuideQuery(now, rules, data.Selected);
            m_data = data;
            m_finished = finished;
            m_limited = MergeAssist.IsDayLimitReached(rules, now);
            m_hasSpace = m_query.HasSpace;
            m_paired = false;
            m_producer = null;
            m_text = null;
        }

        /// <summary>现在的一句；调用前要 <see cref="Judge"/> 过。</summary>
        /// <param name="hand">发射器手指正指着的格子，没有为 -1。</param>
        /// <param name="guided">引导指定合成吸引只播的一对，没有时为空。</param>
        /// <param name="paused">玩家按着、拖动、有弹窗或整盘不可操作：不教生产和合成。</param>
        public string Text(int hand, (int From, int To)? guided, bool paused)
        {
            var said = Choose(hand, guided, paused);
            if (m_text == null || said != m_said)
            {
                m_said = said;
                m_text = said.Piece == 0 ? m_texts.Text(said.Text) : m_texts.Text(said.Text, m_texts.PieceName(said.Piece));
            }
            return m_text;
        }

        private (int Text, int Piece) Choose(int hand, (int From, int To)? guided, bool paused)
        {
            if (m_finished)
                return (TEXT_ALL_DONE, 0);
            if (m_data.Orders.Count == 0)
                return (TEXT_SHOOT, 0);
            // 星满但没有缺件、礼盒留到下一批时两条都不说。
            var assist = m_data.Assist;
            if (assist.Shown && assist.Stars >= assist.Target && m_limited)
                return (TEXT_STARS_LIMITED, 0);
            if (assist.Ready)
                return (TEXT_GIFT_READY, 0);
            foreach (var order in m_data.Orders)
            {
                if (order.Deliverable)
                    return (TEXT_DELIVER, order.Requirements[0].PieceId);
            }
            if (!paused && Hint(hand, guided) is { } hint)
                return hint;
            return (m_data.DepotCount > 0 && m_hasSpace ? TEXT_DEPOT : TEXT_DEFAULT, 0);
        }

        /// <summary>教生产或合成的一句，没有时为空。</summary>
        private (int Text, int Piece)? Hint(int hand, (int From, int To)? guided)
        {
            var now = m_query.Now;
            if (hand >= 0)
                return (TEXT_PRODUCE, now.Cells[hand]);

            if (!m_paired || guided != m_guided)
            {
                m_paired = true;
                m_guided = guided;
                m_guidedMerges = guided is { } taught && m_attract.Merges(now, taught.From, taught.To);
                m_attract.Collect(now, m_query.Rules, m_data.OrderBadges);
            }
            // 引导指定了一对时合成吸引只播它，它暂时不能合成就没有轮到的一对。
            int cell = guided is { } only ? m_guidedMerges ? only.From : -1 : m_attract.Turn?.First ?? -1;
            if (cell >= 0)
                return (TEXT_MERGE, m_query.Rules.Pieces[now.Cells[cell]].MergeResultId);
            if (m_attract.HasPairs)
                return null;
            if (!m_hasSpace)
                return (TEXT_BOARD_FULL, 0);
            if (m_data.DepotCount > 0)
                return (TEXT_DEPOT_ONLY, 0);
            int producer = m_producer ??= FindProducer();
            return producer == 0 ? null : (TEXT_PRODUCE, producer);
        }

        /// <summary>按订单保留给出的缺件次序，第一件造得出来的由下标最小、不在充能的发射器造，手动和自动都算；没有为 0。</summary>
        private int FindProducer()
        {
            var cells = m_query.Now.Cells;
            foreach (var missing in MergeOrders.Reserve(m_query.Rules, m_query.Now).Missing)
            {
                for (int cell = 0; cell < cells.Count; cell++)
                {
                    if (m_query.IsCharged(cell) && m_query.Rules.Pieces[cells[cell]] is { Emitter: not null } emitter &&
                        m_query.Makes(emitter, missing.PieceId))
                        return emitter.Id;
                }
            }
            return 0;
        }
    }
}
