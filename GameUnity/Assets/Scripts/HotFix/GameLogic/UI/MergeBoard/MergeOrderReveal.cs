using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>
    /// 道具表现聚焦订单时，订单栏要不要滑、滑到哪里（策划版 <c>butterfly-motion.js</c> 的 <c>focusButterflyOrders</c>）。
    /// 只算位置，不引用 Unity，由 GameClientTests 覆盖。
    /// </summary>
    internal static class MergeOrderReveal
    {
        // 滑动不到这么远（像素）就算已经露出。
        private const float TOLERANCE = 1f;

        /// <summary>
        /// 几张目标卡没有一张完整露出时，给出内容节点滑到哪里，让最近的一张完整露出；一样近时取次序在前的。
        /// 已有一张完整露出、目标都不在栏里，或已经滑到头时为空。
        /// </summary>
        /// <param name="cards">各目标卡左边在内容坐标里的位置，按订单栏次序。</param>
        /// <param name="content">内容节点现在的位置：在最前时为 0，往后滑为负。</param>
        /// <param name="contentWidth">内容总宽。</param>
        /// <param name="viewport">视口宽。</param>
        /// <param name="cardWidth">卡宽。</param>
        /// <param name="margin">完整露出时离视口边至少这么远。</param>
        public static float? Target(IEnumerable<float> cards, float content, float contentWidth, float viewport, float cardWidth, float margin)
        {
            float shift = float.PositiveInfinity;
            foreach (float card in cards)
            {
                float left = card + content;
                float need = Math.Max(margin, Math.Min(viewport - cardWidth - margin, left)) - left;
                if (Math.Abs(need) < Math.Abs(shift))
                    shift = need;
            }
            if (float.IsInfinity(shift) || Math.Abs(shift) <= TOLERANCE)
                return null;
            float to = Math.Max(Math.Min(0f, viewport - contentWidth), Math.Min(0f, content + shift));
            return Math.Abs(to - content) <= TOLERANCE ? null : to;
        }
    }
}
