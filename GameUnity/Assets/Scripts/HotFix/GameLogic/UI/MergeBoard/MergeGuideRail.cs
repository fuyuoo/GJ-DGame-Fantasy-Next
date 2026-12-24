namespace GameLogic
{
    /// <summary>
    /// 什么时候把订单栏滑到引导目标（策划版 basicLesson 对 makeup.rail 的处理）：换了一句立即滑；
    /// 之后玩家自己滑走了，停手一阵再滑回来。玩家按着、订单栏正在滑动时都不抢。不引用 Unity。
    /// </summary>
    internal sealed class MergeGuideRail
    {
        // 已经为它滑过的那句的 Key；没有引导、或目标不在订单栏里时为空，同一句再来按新的一句滑。
        private string m_key;
        private float m_rest;

        /// <summary>每帧调用。返回现在要滑到的目标，不用滑时为空；已经在位时也会返回，由订单栏忽略。</summary>
        /// <param name="line">现在显示的一句。</param>
        /// <param name="pressed">画面任意处按着。</param>
        /// <param name="sliding">订单栏正在滑动。</param>
        /// <param name="returnSeconds">玩家滑走后停手多少秒滑回来。</param>
        public MergeGuideTarget? Advance(MergeGuideLine line, bool pressed, bool sliding, float deltaSeconds, float returnSeconds)
        {
            m_rest = pressed ? 0f : m_rest + deltaSeconds;
            if (TargetOf(line) is not { } target)
            {
                m_key = null;
                return null;
            }
            if (pressed || sliding || line.Key == m_key && m_rest <= returnSeconds)
                return null;
            m_key = line.Key;
            return target;
        }

        private static MergeGuideTarget? TargetOf(MergeGuideLine line)
        {
            if (line == null)
                return null;
            foreach (var target in line.Focus)
            {
                if (target.Kind is MergeGuideTargetKind.Order or MergeGuideTargetKind.OrderDeliver or MergeGuideTargetKind.OrderNeed
                    or MergeGuideTargetKind.Depot or MergeGuideTargetKind.ProgressCard)
                    return target;
            }
            return null;
        }
    }
}
