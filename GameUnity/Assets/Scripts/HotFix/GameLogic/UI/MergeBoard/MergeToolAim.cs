using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 拿着一件道具棋子时的瞄准（策划版 <c>input.js</c> 的 <c>aim</c>）：落点、造型机叠放计时，以及松手会发生什么。
    /// 范围、件数和有没有效果都取 <see cref="MergeTools"/> 的结果，只在落点、叠放或逻辑状态变化时重算。不依赖 Unity。
    /// </summary>
    internal sealed class MergeToolAim
    {
        private const int TEXT_WIND = 51000801;
        private const int TEXT_NO_PRODUCT = 51000802;
        private const int TEXT_MAGNET = 51000803;
        private const int TEXT_NO_MATCH = 51000804;
        private const int TEXT_TWIN_MAGNET = 51000805;
        private const int TEXT_STORM = 51000806;

        private readonly MergeRules m_rules;
        private readonly IMergeBoardTexts m_texts;
        private readonly bool m_styler;
        // 停在另一台造型机上的起始时刻，没有停着为空。
        private double? m_heldSince;
        private (IMergeQuery State, int Target, int Other) m_judged;

        /// <param name="piece">拿起的道具棋子 ID。</param>
        public MergeToolAim(MergeRules rules, IMergeBoardTexts texts, int source, int piece)
        {
            m_rules = rules;
            m_texts = texts;
            Source = source;
            m_styler = piece == rules.Tools.StylerPieceId;
        }

        /// <summary>拿起的道具所在的格。</summary>
        public int Source { get; }

        /// <summary>落点格，不在棋盘上为 -1。</summary>
        public int Target { get; private set; } = -1;

        /// <summary>叠放的另一台造型机所在格：正停在它上面，或已经合为一体；没有为 -1。</summary>
        public int Other { get; private set; } = -1;

        /// <summary>两台造型机已经合为一体，跟着手指走。</summary>
        public bool Joined { get; private set; }

        /// <summary>在这里松手的结果；落点不在棋盘上，或磁铁还在原格时为空。</summary>
        public MergeToolPlan Plan { get; private set; }

        /// <summary>信息栏的提示，<see cref="Plan"/> 为空时为空。</summary>
        public string Message { get; private set; }

        /// <summary>要高亮的格子：造型机是卷入的棋子，磁铁是第一轮吸合的棋子，双磁铁和龙卷再加落点；没有效果时为空。</summary>
        public IReadOnlyList<int> Cells { get; private set; } = Array.Empty<int>();

        /// <summary>在这里松手要提交的指令，<see cref="Plan"/> 不为空时有效。</summary>
        public MergeCommand Command => Magnetic(Plan.Effect)
            ? MergeCommand.UseMagnet(Source, Target)
            : MergeCommand.UseStyler(Source, Target, Other);

        /// <summary>效果由磁铁触发。</summary>
        public static bool Magnetic(MergeToolEffect effect) => effect is MergeToolEffect.Magnet or
            MergeToolEffect.TwinMagnet or MergeToolEffect.MagnetStorm;

        /// <summary>落点移到 <paramref name="target"/>。</summary>
        /// <param name="state">会话当前的逻辑状态，换了就重算。</param>
        /// <param name="project">取结算到现在的状态，只在要重算时调用。</param>
        /// <param name="time">当前时刻（秒），叠放按它计时。</param>
        public void MoveTo(int target, IMergeQuery state, Func<IMergeQuery> project, double time)
        {
            Target = target;
            int under = target < 0 || target == Source ? 0 : state.Cells[target];
            if (!Joined)
            {
                int other = m_styler && under != 0 && under == m_rules.Tools.StylerPieceId ? target : -1;
                if (other != Other)
                    m_heldSince = other < 0 ? null : time;
                Other = other;
            }
            bool magnetic = !m_styler || !Joined && under != 0 && under == m_rules.Tools.MagnetPieceId;
            if (target < 0 || magnetic && target == Source)
            {
                m_judged = default;
                Plan = null;
                Message = null;
                Cells = Array.Empty<int>();
                return;
            }

            var key = (state, target, Other);
            if (key == m_judged)
                return;
            m_judged = key;
            var now = project();
            Plan = magnetic
                ? MergeTools.PlanMagnet(m_rules, now, Source, target)
                : MergeTools.PlanStyler(m_rules, now, Source, target, Other);
            Cells = Highlight(Plan, target);
            Message = Describe(now);
        }

        /// <summary>每帧推进叠放计时：在另一台造型机上停够 <paramref name="holdSeconds"/> 秒就合为一体。</summary>
        public void Hold(double time, float holdSeconds) => Joined |= m_heldSince is { } since && time - since >= holdSeconds;

        private static IReadOnlyList<int> Highlight(MergeToolPlan plan, int target)
        {
            if (!plan.Effective)
                return Array.Empty<int>();
            if (!Magnetic(plan.Effect))
                return plan.Wind.SweptCells;
            var cells = new List<int>();
            if (plan.Rounds.Count > 0)
            {
                foreach (var pair in plan.Rounds[0])
                {
                    cells.Add(pair.Source);
                    cells.Add(pair.Target);
                }
            }
            if (plan.Effect != MergeToolEffect.Magnet)
                cells.Add(target);
            return cells;
        }

        private string Describe(IMergeQuery now) => Plan.Effect switch
        {
            MergeToolEffect.Magnet or MergeToolEffect.TwinMagnet when !Plan.Effective => m_texts.Text(TEXT_NO_MATCH),
            _ when !Plan.Effective => m_texts.Text(TEXT_NO_PRODUCT),
            MergeToolEffect.Magnet => m_texts.Text(TEXT_MAGNET, m_texts.PieceName(now.Cells[Target]), Cells.Count),
            MergeToolEffect.TwinMagnet => m_texts.Text(TEXT_TWIN_MAGNET),
            MergeToolEffect.MagnetStorm => m_texts.Text(TEXT_STORM, Plan.Wind.Products.Count),
            _ => m_texts.Text(TEXT_WIND, Plan.Wind.Products.Count)
        };
    }
}
