using System;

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

    /// <summary>格子的规则排列（行优先，棋盘的局部 UI 单位），只用来挑出指针附近的格子；行距可以为负（局部 y 向上）。</summary>
    internal readonly struct MergeSnapGrid
    {
        public readonly int Columns;
        public readonly int Count;
        // 第 0 格的中心。
        public readonly float FirstX;
        public readonly float FirstY;
        // 相邻两格中心的距离（含间距）。
        public readonly float StepX;
        public readonly float StepY;
        public readonly float Width;
        public readonly float Height;

        public MergeSnapGrid(int columns, int count, float firstX, float firstY, float stepX, float stepY, float width, float height)
        {
            Columns = columns;
            Count = count;
            FirstX = firstX;
            FirstY = firstY;
            StepX = stepX;
            StepY = stepY;
            Width = width;
            Height = height;
        }
    }

    /// <summary>
    /// 拖动中的落点（来源 BoardPresentation.FindDragTarget，spec #266 输入与显示）：悬停预览和松手用同一个判定。
    /// 每格的普通范围是半宽、半高各加边缘扩展再乘响应比，合法合成范围每侧再加合成额外范围，都含边界。
    /// 距离按各轴中心偏差除以格子宽高的平方和比较，同距保留棋盘显示顺序（下标小的）。
    /// 先选合成范围内最近的合法合成格；没有时只看最近的一格，它在普通范围内就是落点（能不能落由提交决定，不跳过它选别格），否则没有落点。
    /// 只量合成范围可能盖住指针的几格：格子排列规则，最近的一格不在其中时全盘也没有格子在范围内，结果与逐格扫描相同。
    /// 只用局部 UI 单位，不依赖 Unity。
    /// </summary>
    internal static class MergeBoardSnap
    {
        // 挑格子时每侧多留的格距比例，抵消两种坐标换算之间的误差；是否在范围内仍按量出的几何判断。
        private const float SLACK = 0.01f;

        /// <param name="grid">格子的排列。</param>
        /// <param name="x">指针在棋盘局部坐标里的位置，与 <paramref name="grid"/> 同一坐标系。</param>
        /// <param name="y">见 <paramref name="x"/>。</param>
        /// <param name="padding">边缘扩展（非负）。</param>
        /// <param name="ratio">响应比（正数）。</param>
        /// <param name="mergeExtra">合成额外范围（非负）。</param>
        /// <param name="measure">量这一格的几何；为空表示没有几何（不显示），不参与。</param>
        /// <param name="canMerge">拖到这一格会合成；只对合成范围内的格子询问。</param>
        /// <param name="merge">落点是合法合成格。</param>
        /// <returns>落点格下标，没有落点为 -1。</returns>
        public static int Resolve(in MergeSnapGrid grid, float x, float y, float padding, float ratio, float mergeExtra,
            Func<int, MergeSnapCell?> measure, Func<int, bool> canMerge, out bool merge)
        {
            int nearest = -1, bestMerge = -1;
            float nearestDistance = float.PositiveInfinity, mergeDistance = float.PositiveInfinity;
            bool nearestInRange = false;
            int rows = (grid.Count + grid.Columns - 1) / grid.Columns;
            Near(x - grid.FirstX, grid.StepX, (grid.Width * 0.5f + padding) * ratio + mergeExtra, grid.Columns,
                out int firstColumn, out int lastColumn);
            Near(y - grid.FirstY, grid.StepY, (grid.Height * 0.5f + padding) * ratio + mergeExtra, rows,
                out int firstRow, out int lastRow);
            for (int row = firstRow; row <= lastRow; row++)
            for (int column = firstColumn; column <= lastColumn; column++)
            {
                int i = row * grid.Columns + column;
                if (i >= grid.Count || measure(i) is not { } cell || cell.Width <= 0f || cell.Height <= 0f)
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

        /// <summary>指针正下方的格子，格子之间的缝归最近的一格；在棋盘外为 -1。道具按它瞄准，不吸附、不外扩（策划版 <c>input.js</c> 的 <c>position</c>）。</summary>
        public static int CellAt(in MergeSnapGrid grid, float x, float y)
        {
            int column = (int)Math.Floor((x - grid.FirstX) / grid.StepX + 0.5f), row = (int)Math.Floor((y - grid.FirstY) / grid.StepY + 0.5f);
            int cell = row * grid.Columns + column;
            return column < 0 || column >= grid.Columns || row < 0 || cell >= grid.Count ? -1 : cell;
        }

        // 一条轴上中心离指针不超过 reach 的行或列；没有时 last 小于 first。
        private static void Near(float offset, float step, float reach, int count, out int first, out int last)
        {
            float center = offset / step, span = reach / Math.Abs(step) + SLACK;
            first = Math.Max(0, (int)Math.Ceiling(center - span));
            last = Math.Min(count - 1, (int)Math.Floor(center + span));
        }
    }
}
