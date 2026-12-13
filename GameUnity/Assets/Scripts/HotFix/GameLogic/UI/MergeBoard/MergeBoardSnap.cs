using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>一格的落点几何：指针相对格子中心的偏移和格子宽高，都是这一格的局部 UI 单位（由原始指针、当前相机和格子矩形求出）。</summary>
    internal readonly struct MergeSnapCell
    {
        public readonly float Dx;
        public readonly float Dy;
        public readonly float Width;
        public readonly float Height;

        public MergeSnapCell(float dx, float dy, float width, float height)
        {
            Dx = dx;
            Dy = dy;
            Width = width;
            Height = height;
        }
    }

    /// <summary>
    /// 拖动中的落点（来源 BoardPresentation.FindDragTarget，spec #266 输入与显示）：悬停预览和松手用同一个判定。
    /// 每格的普通范围是半宽、半高各加边缘扩展再乘响应比，合法合成范围每侧再加合成额外范围，都含边界。
    /// 距离按各轴中心偏差除以格子宽高的平方和比较，同距保留棋盘显示顺序（下标小的）。
    /// 先选合成范围内最近的合法合成格；没有时只看最近的一格，它在普通范围内就是落点（能不能落由提交决定，不跳过它选别格），否则没有落点。
    /// 只用局部 UI 单位，不依赖 Unity。
    /// </summary>
    internal static class MergeBoardSnap
    {
        /// <param name="cells">按棋盘显示顺序的每格几何；为空的格子没有几何（不显示），不参与。</param>
        /// <param name="padding">边缘扩展（非负）。</param>
        /// <param name="ratio">响应比（正数）。</param>
        /// <param name="mergeExtra">合成额外范围（非负）。</param>
        /// <param name="canMerge">拖到这一格会合成；只对合成范围内的格子询问。</param>
        /// <param name="merge">落点是合法合成格。</param>
        /// <returns>落点格下标，没有落点为 -1。</returns>
        public static int Resolve(IReadOnlyList<MergeSnapCell?> cells, float padding, float ratio, float mergeExtra,
            Func<int, bool> canMerge, out bool merge)
        {
            int nearest = -1, bestMerge = -1;
            float nearestDistance = float.PositiveInfinity, mergeDistance = float.PositiveInfinity;
            bool nearestInRange = false;
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i] is not { } cell || cell.Width <= 0f || cell.Height <= 0f)
                    continue;

                float nx = cell.Dx / cell.Width, ny = cell.Dy / cell.Height;
                float distance = nx * nx + ny * ny;
                float halfX = (cell.Width * 0.5f + padding) * ratio, halfY = (cell.Height * 0.5f + padding) * ratio;
                float dx = Math.Abs(cell.Dx), dy = Math.Abs(cell.Dy);
                if (distance < mergeDistance && dx <= halfX + mergeExtra && dy <= halfY + mergeExtra && canMerge(i))
                {
                    bestMerge = i;
                    mergeDistance = distance;
                }
                if (distance >= nearestDistance)
                    continue;

                nearest = i;
                nearestDistance = distance;
                nearestInRange = dx <= halfX && dy <= halfY;
            }

            merge = bestMerge >= 0;
            if (merge)
                return bestMerge;
            return nearestInRange ? nearest : -1;
        }
    }
}
