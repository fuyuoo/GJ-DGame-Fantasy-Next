namespace GameLogic
{
    /// <summary>
    /// 什么时候把订单栏滑到引导目标：换了一句立即滑，玩家按着、订单栏正在滑动时不抢，停稳后补上。
    /// <see cref="MergeGuideLine.KeepsInView"/> 的句子在玩家自己滑走后停手一阵再滑回来（策划版 basicLesson 对 makeup.rail 的处理）；
    /// 其余只滑这一次，被表现、弹窗打断后再出现也不再滑（策划版在备齐、交付、换天时把订单栏归零一次）。不引用 Unity。
    /// </summary>
    internal sealed class MergeGuideRail
    {
        // 已经为它滑过的那句的 Key；没有引导、或目标不在订单栏里时为空，会滑回来的句子再来时重新滑。
        private string m_key;
        // 同上，但只在换成别的对白时才清空，给只滑一次的句子用。
        private string m_said;
        private float m_rest;

        /// <summary>每帧调用。返回现在要滑到的目标，不用滑时为空；已经在位时也会返回，由订单栏忽略。</summary>
        /// <param name="line">现在显示的一句。</param>
        /// <param name="pressed">画面任意处按着。</param>
        /// <param name="sliding">订单栏正在滑动。</param>
        /// <param name="returnSeconds">玩家滑走后停手多少秒滑回来。</param>
        public MergeGuideTarget? Advance(MergeGuideLine line, bool pressed, bool sliding, float deltaSeconds, float returnSeconds)
        {
            m_rest = pressed ? 0f : m_rest + deltaSeconds;
            if (line?.Text != null && line.Key != m_said)
                m_said = null;
            if (TargetOf(line) is not { } target)
            {
                m_key = null;
                return null;
            }
            if (pressed || sliding || (line.KeepsInView ? line.Key == m_key && m_rest <= returnSeconds : line.Key == m_said))
                return null;
            m_key = m_said = line.Key;
            return target;
        }

        private static MergeGuideTarget? TargetOf(MergeGuideLine line)
        {
            if (line == null)
                return null;
            // 每帧都来，按下标遍历：对接口 foreach 会分配枚举器。
            for (int i = 0; i < line.Focus.Count; i++)
            {
                var target = line.Focus[i];
                if (target.Kind is MergeGuideTargetKind.Order or MergeGuideTargetKind.OrderDeliver or MergeGuideTargetKind.OrderNeed
                    or MergeGuideTargetKind.Depot or MergeGuideTargetKind.ProgressCard)
                    return target;
            }
            return null;
        }
    }
}
