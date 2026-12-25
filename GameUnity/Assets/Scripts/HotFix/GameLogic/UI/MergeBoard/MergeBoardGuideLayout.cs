using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>引导画面里的一个矩形：<see cref="X"/>、<see cref="Y"/> 是中心，设计像素（宽 1080），左上原点、y 向下。</summary>
    internal readonly struct MergeGuideBox
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;
        /// <summary>目标所在栏的缩放：短屏的棋盘和订单栏会等比缩小，箭头、圆角和手指跟着缩。</summary>
        public readonly float Scale;

        public MergeGuideBox(float x, float y, float width, float height, float scale = 1f)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
            Scale = scale;
        }

        public float Left => X - Width / 2;
        public float Right => X + Width / 2;
        public float Top => Y - Height / 2;
        public float Bottom => Y + Height / 2;
    }

    /// <summary>手指的摆放：指尖位置和图宽，设计像素。</summary>
    internal readonly struct MergeGuideHandPose
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;

        public MergeGuideHandPose(float x, float y, float width)
        {
            X = x;
            Y = y;
            Width = width;
        }
    }

    /// <summary>
    /// 棋盘引导的摆放计算：高亮框外扩与合并、对话框位置、手指大小与偏移、对话本体的点击范围。
    /// 数值照策划版 <c>src/onboarding.js</c>（1080 宽设计像素），不引用 Unity。
    /// </summary>
    internal static class MergeBoardGuideLayout
    {
        public const float WIDTH = 1080f;
        /// <summary>对话框整组的高度，含投影。</summary>
        public const float DIALOGUE_HEIGHT = 350f;
        /// <summary>只有下行、没有上行时，下行往上挪这么多，落在气泡中间。</summary>
        public const float SINGLE_LINE_RAISE = 34f;
        /// <summary>手指图的高宽比，和指尖在图里的位置（从左上算）。</summary>
        public const float HAND_ASPECT = 172f / 156f;
        public const float HAND_TIP_X = 0.09f;
        public const float HAND_TIP_Y = 0.08f;

        // 对话在上方时，整组上沿到目标上沿的距离；在下方时，目标下沿到整组上沿的距离。
        private const float ABOVE = 405f;
        private const float BELOW = 45f;
        // 对话在左边时。策划版从高亮中心抬高 160，这里的高亮中心比它低 9。
        private const float LEFT_RAISE = 169f;
        private const float LEFT_GAP = 20f;
        private const float MARGIN = 8f;
        // 轻点动画会把手指向右下推，靠边时要给它留出来。
        private const float HAND_MARGIN = 12f;

        /// <summary>高亮框比目标节点每边多出的宽、高。</summary>
        public static (float X, float Y) Padding(MergeGuideTargetKind kind) => kind switch
        {
            MergeGuideTargetKind.Cell => (2.5f, 2.5f),
            MergeGuideTargetKind.Order => (3.5f, 10f),
            MergeGuideTargetKind.OrderDeliver => (13.5f, 15f),
            MergeGuideTargetKind.OrderNeed => (24f, 24f),
            MergeGuideTargetKind.Depot => (8f, 10.5f),
            MergeGuideTargetKind.ProgressCard => (0f, 2f),
            MergeGuideTargetKind.Schedule => (12f, 12f),
            // 从入口的触区（168 × 146）外扩：宽和下沿照策划版的 184 × 203，上沿跟着触区让开商城按钮。
            MergeGuideTargetKind.AssistEntry => (8f, 19.5f),
            _ => (0f, 0f)
        };

        /// <summary>
        /// 对话缩小摆在目标左边：整组从画面左缘排到离高亮 <see cref="LEFT_GAP"/> 处，上沿比目标中心高 <see cref="LEFT_RAISE"/>（策划版 guideLayout 的 left）。
        /// </summary>
        /// <param name="top">可用区域的上沿（避开刘海）。</param>
        /// <returns>整组的上沿和缩放。</returns>
        public static (float Y, float Scale) DialogueLeftOf(MergeGuideBox box, float top) =>
            (Math.Max(top + MARGIN, box.Y - LEFT_RAISE), (box.Left - LEFT_GAP) / WIDTH);

        /// <summary>两格同行或同列紧挨着，合成一个框。</summary>
        public static bool Joined(MergeGuideBox a, MergeGuideBox b)
        {
            float dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
            return Math.Min(dx, dy) < 1f && Math.Max(dx, dy) <= a.Width;
        }

        /// <summary>包住两个框的框。</summary>
        public static MergeGuideBox Union(MergeGuideBox a, MergeGuideBox b)
        {
            float left = Math.Min(a.Left, b.Left), right = Math.Max(a.Right, b.Right);
            float top = Math.Min(a.Top, b.Top), bottom = Math.Max(a.Bottom, b.Bottom);
            return new MergeGuideBox((left + right) / 2, (top + bottom) / 2, right - left, bottom - top, a.Scale);
        }

        /// <summary>对话先放下方的目标：订单、临时奖励仓、进度卡、日程入口，以及新包袋（带订单需求格）。</summary>
        public static bool PrefersBelow(IReadOnlyList<MergeGuideTarget> focus)
        {
            // 本页的计算每帧都来，按下标遍历：对接口 foreach 会分配枚举器。
            for (int i = 0; i < focus.Count; i++)
            {
                if (focus[i].Kind is not (MergeGuideTargetKind.Cell or MergeGuideTargetKind.Area or MergeGuideTargetKind.Bag))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 对话框整组的上沿。先试 <paramref name="below"/> 指定的一侧，放不下换另一侧；两侧都放不下时放在空间大的一侧并夹在画面内。
        /// </summary>
        /// <param name="top">可用区域的上沿（避开刘海）。</param>
        /// <param name="bottom">可用区域的下沿。</param>
        public static float DialogueTop(IReadOnlyList<MergeGuideBox> boxes, bool below, float top, float bottom)
        {
            float high = float.MaxValue, low = float.MinValue;
            for (int i = 0; i < boxes.Count; i++)
            {
                high = Math.Min(high, boxes[i].Top);
                low = Math.Max(low, boxes[i].Bottom);
            }
            float above = high - ABOVE, under = low + BELOW;
            float first = top + MARGIN, last = bottom - MARGIN - DIALOGUE_HEIGHT;
            bool fitsAbove = above >= first, fitsUnder = under <= last;
            if (below ? fitsUnder : !fitsAbove && fitsUnder)
                return under;
            if (fitsAbove)
                return above;
            return high - top > bottom - low ? first : last;
        }

        /// <summary>
        /// 对话摆在高亮上方时逐行往上移，直到不盖住有能操作的棋子的行；让不开时停在棋盘上沿。在高亮下方时不动（策划版 guideLayout）。
        /// </summary>
        /// <param name="y"><see cref="DialogueTop"/> 给出的上沿。</param>
        /// <param name="highlight">高亮框之一，用来分清对话在哪一侧。</param>
        /// <param name="corner">棋盘左上角那一格的高亮框。</param>
        /// <param name="rows">有能操作的棋子的行。</param>
        public static float KeepClear(float y, MergeGuideBox highlight, MergeGuideBox corner, IReadOnlyList<int> rows)
        {
            if (y >= highlight.Top)
                return y;
            // 高亮框比格子每边多出一点，格子紧挨着排。
            float row = corner.Height - 2 * Padding(MergeGuideTargetKind.Cell).Y * corner.Scale, board = corner.Y - row / 2;
            while (y > board && Covers(y, board, row, rows))
                y = Math.Max(board, y - row);
            return y;
        }

        private static bool Covers(float y, float board, float row, IReadOnlyList<int> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                float top = board + rows[i] * row;
                if (y < top + row && y + DIALOGUE_HEIGHT > top)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 手指从一格滑到另一格的进度，0～1，每 <paramref name="period"/> 秒一轮：先停在起点，<paramref name="begin"/> 到 <paramref name="end"/>
        /// 秒之间两头慢中间快地滑过去，再停在终点到这一轮结束。
        /// </summary>
        /// <param name="age">手指出现了多少秒。</param>
        public static float Slide(float age, float period, float begin, float end)
        {
            float t = Math.Clamp((age % period - begin) / (end - begin), 0f, 1f);
            return t * t * (3 - 2 * t);
        }

        /// <summary>从 <paramref name="from"/> 移到 <paramref name="to"/> 途中的框，大小同终点。</summary>
        public static MergeGuideBox Between(MergeGuideBox from, MergeGuideBox to, float progress) =>
            new(from.X + (to.X - from.X) * progress, from.Y + (to.Y - from.Y) * progress, to.Width, to.Height, to.Scale);

        /// <summary>
        /// 手指的指尖与大小：指尖落在目标中心右下，图向右下伸出，不盖目标中心。靠右时缩小，整只手连同轻点动画都留在画面里。
        /// </summary>
        /// <param name="box">手指目标的高亮框。</param>
        /// <param name="alone">没有对话，只有手指提示。</param>
        /// <param name="hints">等久了才出现的手指提示（<see cref="MergeGuideLine.HandHints"/>）。</param>
        /// <param name="bottom">画面下沿。</param>
        public static MergeGuideHandPose Hand(MergeGuideTargetKind kind, MergeGuideBox box, bool alone, bool hints, float bottom)
        {
            var (dx, dy, width) = kind switch
            {
                // 策划版只有发射器提示用小手指（emitterHint），其余是默认大小。
                MergeGuideTargetKind.Cell => (14f, 12f, hints ? 96f : 129.6f),
                MergeGuideTargetKind.Order => (27f, 132f, 129.6f),
                MergeGuideTargetKind.AssistEntry => (16f, 58f, 96f),
                MergeGuideTargetKind.Depot when alone => (12f, 16f, 112f),
                // 比策划版小一圈（原为 129.6）：对话紧挨在仓下面，再大会碰到阿律的头顶。
                MergeGuideTargetKind.Depot => (27f, 14f, 106f),
                _ => (27f, 14f, 129.6f)
            };
            float x = box.X + dx * box.Scale, y = box.Y + dy * box.Scale;
            float right = (WIDTH - HAND_MARGIN - x) / (1 - HAND_TIP_X);
            float down = (bottom - HAND_MARGIN - y) / ((1 - HAND_TIP_Y) * HAND_ASPECT);
            return new MergeGuideHandPose(x, y, Math.Min(width * box.Scale, Math.Min(right, down)));
        }

        /// <summary>对话框里的一点（左上原点、y 向下）是否落在头像、名字条或气泡上；其余透明处的点击交给棋盘。</summary>
        public static bool DialogueContains(float x, float y) =>
            Inside(x, y, 165f, 202f, 270f, 270f, 135f) || Inside(x, y, 565f, 77f, 400f, 84f, 42f) ||
            Inside(x, y, 682.5f, 197.5f, 727f, 223f, 61f);

        private static bool Inside(float x, float y, float centerX, float centerY, float width, float height, float radius)
        {
            float dx = Math.Max(0, Math.Abs(x - centerX) - width / 2 + radius);
            float dy = Math.Max(0, Math.Abs(y - centerY) - height / 2 + radius);
            return dx * dx + dy * dy <= radius * radius;
        }
    }
}
