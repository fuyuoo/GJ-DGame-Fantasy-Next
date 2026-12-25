using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>道具表现里的一格和格上的棋子。</summary>
    internal readonly struct MergeToolPiece
    {
        public readonly int Cell;
        public readonly int Piece;

        public MergeToolPiece(int cell, int piece)
        {
            Cell = cell;
            Piece = piece;
        }
    }

    /// <summary>某一刻的风眼：位置（棋盘像素，左上角为原点，向下为正）、横向大小和高度比例。</summary>
    internal readonly struct MergeToolEye
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Size;
        public readonly float Height;

        public MergeToolEye(float x, float y, float size, float height)
        {
            X = x;
            Y = y;
            Size = size;
            Height = height;
        }
    }

    /// <summary>
    /// 单风、双风的排期与轨迹，照策划版 <c>v3/motion.js</c> 的 <c>windEye</c>、<c>windSchedule</c> 和 <c>base.js</c> 的 <c>windAnimation</c>。
    /// 只算时间和位置，不引用 Unity，GameClientTests 直接链接验证。时间都是风的内部时间，真实秒数乘 <see cref="Tempo"/> 得到。
    /// 坐标是棋盘像素：一格 <see cref="CELL"/>，左上角为原点，向下为正。
    /// </summary>
    internal sealed class MergeToolWindPlan
    {
        /// <summary>策划版一格的像素。</summary>
        public const float CELL = 148f;

        /// <summary>双风在落点两侧分开绕行、汇合前的时长。</summary>
        public const float TWIN_SECONDS = 2.4f;

        // 双风整体再加快的倍率，乘在配置的动画速度上。
        private const float TWIN_TEMPO = 1.44f;
        // 主风眼出现后到整段结束。
        private const float SETTLE_SECONDS = 6.16f;
        // 主风眼出现后到第一件飞出、到信息栏恢复。
        private const float RETURN_SECONDS = 3.07f;
        private const float NOTE_SECONDS = 5.24f;
        private const float TAU = (float)(Math.PI * 2);

        /// <summary>一格的卷入与飞回。</summary>
        internal sealed class Item
        {
            public int Cell;
            public float X;
            public float Y;

            /// <summary>卷起前的棋子，原来是空格为 0。</summary>
            public int From;

            /// <summary>飞回来的棋子，没有为 0。</summary>
            public int To;

            /// <summary>离格时刻、在风里消失的时刻。</summary>
            public float Take;
            public float Vanish;

            /// <summary>卷走它的风：-1 与 1 是双风的两股，0 是主风眼。</summary>
            public int Lane;

            /// <summary>离格时相对风眼的方向。</summary>
            public float Angle;

            /// <summary>飞回的起飞与落地时刻；没有飞回为正无穷。</summary>
            public float Send = float.PositiveInfinity;
            public float Land = float.PositiveInfinity;
        }

        private readonly List<Item> m_items = new();
        // 两股小风、主风眼沿途取样的位置和时刻。
        private readonly List<(float X, float Y, int Lane, float Time)> m_twinPath = new();
        private readonly List<(float X, float Y, int Lane, float Time)> m_mainPath = new();
        private float m_centerX;
        private float m_centerY;

        /// <summary>两台叠放。</summary>
        public bool Dual { get; private set; }

        /// <summary>落点的格子中心。</summary>
        public float X { get; private set; }
        public float Y { get; private set; }

        /// <summary>影响范围（裁掉出界部分）。</summary>
        public float Left { get; private set; }
        public float Top { get; private set; }
        public float Width { get; private set; }
        public float Height { get; private set; }

        /// <summary>主风眼出现的时刻：单风为 0。</summary>
        public float Shift { get; private set; }

        /// <summary>第一件从风口飞出的时刻。</summary>
        public float Return => Shift + RETURN_SECONDS;

        /// <summary>信息栏的卷入件数显示到这时。</summary>
        public float NoteEnd => Shift + NOTE_SECONDS;

        /// <summary>内部时间比真实时间快的倍率。</summary>
        public float Tempo { get; private set; }

        /// <summary>整段的内部时长。</summary>
        public float Duration => Shift + SETTLE_SECONDS;

        /// <summary>整段的真实秒数。</summary>
        public float Seconds => Duration / Tempo;

        public IReadOnlyList<Item> Items => m_items;

        /// <summary>产物从这里飞出。</summary>
        public float BloomX => X;
        public float BloomY => Math.Max(162f, Y - (Dual ? 228f : 102f));

        /// <param name="columns">棋盘列数。</param>
        /// <param name="rows">棋盘行数。</param>
        /// <param name="center">落点格。</param>
        /// <param name="rangeX">范围半宽（格）。</param>
        /// <param name="rangeY">范围半高（格）。</param>
        /// <param name="speed">配置的动画速度。</param>
        /// <param name="taken">卷入的棋子，按事件顺序。</param>
        /// <param name="arrivals">飞回棋盘的棋子：先产物，后原件；入仓的不在内。</param>
        public static MergeToolWindPlan Create(int columns, int rows, int center, bool dual, int rangeX, int rangeY, float speed,
            IReadOnlyList<MergeToolPiece> taken, IReadOnlyList<MergeToolPiece> arrivals)
        {
            int column = center % columns, row = center / columns;
            int left = Math.Max(0, column - rangeX), right = Math.Min(columns - 1, column + rangeX);
            int top = Math.Max(0, row - rangeY), bottom = Math.Min(rows - 1, row + rangeY);
            var plan = new MergeToolWindPlan
            {
                Dual = dual,
                X = (column + 0.5f) * CELL,
                Y = (row + 0.5f) * CELL,
                Left = left * CELL,
                Top = top * CELL,
                Width = (right - left + 1) * CELL,
                Height = (bottom - top + 1) * CELL,
                Shift = dual ? TWIN_SECONDS : 0f,
                Tempo = speed * (dual ? TWIN_TEMPO : 1f)
            };
            plan.m_centerX = plan.Left + plan.Width / 2;
            plan.m_centerY = plan.Top + plan.Height / 2;
            if (dual)
            {
                plan.Trace(plan.m_twinPath, -1, 0.22f, 1.94f);
                plan.Trace(plan.m_twinPath, 1, 0.22f, 1.94f);
            }
            plan.Trace(plan.m_mainPath, 0, plan.Shift + 0.24f, plan.Shift + 1.94f);
            foreach (var piece in taken)
                plan.Take(plan.Add(columns, piece.Cell, piece.Piece));
            for (int i = 0; i < arrivals.Count; i++)
            {
                var item = plan.m_items.Find(other => other.Cell == arrivals[i].Cell);
                if (item == null)
                {
                    item = plan.Add(columns, arrivals[i].Cell, 0);
                    item.Angle = (float)Math.Atan2(item.Y - plan.Y, item.X - plan.X);
                }
                float order = i / (float)Math.Max(1, arrivals.Count - 1);
                item.To = arrivals[i].Piece;
                item.Send = plan.Return + 1.15f * order;
                item.Land = plan.Shift + 3.69f + 1.15f * order + 0.14f * Math.Min(1f, Distance(item.X - plan.X, item.Y - plan.Y) / 800f);
            }
            return plan;
        }

        private Item Add(int columns, int cell, int from)
        {
            var item = new Item { Cell = cell, X = (cell % columns + 0.5f) * CELL, Y = (cell / columns + 0.5f) * CELL, From = from };
            m_items.Add(item);
            return item;
        }

        /// <summary>从角速度积分得到转数，拖动时间轴和逐帧播放走同一条曲线。</summary>
        public static float Turns(float time, float start, float finish, float duration) =>
            time * (start + (finish - start) * time / (2 * duration));

        /// <summary>第 <paramref name="lane"/> 股风在 <paramref name="time"/> 的风眼。</summary>
        public MergeToolEye Eye(int lane, float time)
        {
            float u = time - Shift;
            double angle;
            float move, size, radiusX, radiusY;
            if (lane != 0)
            {
                // 先张开，再加速绕行；最后半圈收紧时保留切向速度，避免沿直线退回。
                angle = (lane < 0 ? Math.PI : 0) - 0.52 - TAU * Turns(time, 0.22f, 1.03f, TWIN_SECONDS);
                float open = 1 - Step(0, 0.48f, time);
                move = (1 - open * open) * (1 - (float)Math.Pow(Smooth(1.62f, TWIN_SECONDS, time), 1.55));
                radiusX = Width * 0.305f;
                radiusY = Height * 0.30f;
                size = 0.61f * Spring(Step(0, 0.36f, time)) * (1 - Smooth(2.05f, 2.47f, time));
            }
            else
            {
                angle = Dual ? -0.85 - TAU * Turns(u, 0.40f, 1.02f, 2.8f) : -0.85 + TAU * (0.42 * u + 0.042 * u * u);
                move = Dual
                    ? Smooth(0, 0.47f, u) * (1 - (float)Math.Pow(Smooth(1.87f, 2.80f, u), 1.45))
                    : Smooth(0, 0.64f, u) * (1 - Smooth(1.88f, 2.76f, u));
                radiusX = Width * (Dual ? 0.215f : 0.23f);
                radiusY = Height * (Dual ? 0.215f : 0.22f);
                size = (Dual ? 1.18f : 0.56f) * Spring(Step(Dual ? -0.12f : 0, 0.45f, u)) * (1 - Smooth(2.70f, 3.23f, u));
            }
            float x = Mix(X, m_centerX + radiusX * (float)Math.Cos(angle), move);
            float y = Mix(Y, m_centerY + radiusY * (float)Math.Sin(angle), move);
            // 风柱底部与吸入中心保持一致，接近上沿时只收短高度。
            return new MergeToolEye(x, y, size, Math.Min(size, (y + 1) / 550));
        }

        // 在真实扫掠轨迹上取样：进入近风圈时离格，外沿没被小风扫到的由主风补吸。
        private void Take(Item item)
        {
            var pass = (Distance: float.MaxValue, Lane: 0, Time: 0f);
            if (Dual)
                Nearest(item, m_twinPath, ref pass);
            if (pass.Distance > 130)
            {
                pass = (float.MaxValue, 0, 0);
                Nearest(item, m_mainPath, ref pass);
            }
            float lead = Dual ? 0.16f - 0.065f * Step(0, 2, pass.Time - (pass.Lane != 0 ? 0 : Shift)) : 0.18f;
            item.Lane = pass.Lane;
            item.Take = Math.Max(pass.Lane != 0 ? 0.10f : Shift + 0.08f, pass.Time - lead);
            item.Vanish = Math.Min(pass.Lane != 0 ? 2.37f : Shift + 2.84f, item.Take + 0.92f + 0.13f * Random(item.Cell));
            var eye = Eye(pass.Lane, item.Take);
            item.Angle = (float)Math.Atan2(item.Y - eye.Y, item.X - eye.X);
        }

        // 风眼经过的位置每件棋子都要比一遍，只算一次：整盘卷入时逐件重算要上万次三角函数，起播那一帧会停顿。
        private void Trace(List<(float X, float Y, int Lane, float Time)> path, int lane, float from, float to)
        {
            int steps = Dual ? 96 : 60;
            for (int i = 0; i <= steps; i++)
            {
                float time = Mix(from, to, i / (float)steps);
                var eye = Eye(lane, time);
                path.Add((eye.X, eye.Y, lane, time));
            }
        }

        private static void Nearest(Item item, List<(float X, float Y, int Lane, float Time)> path, ref (float Distance, int Lane, float Time) best)
        {
            foreach (var point in path)
            {
                float distance = Distance(point.X - item.X, point.Y - item.Y);
                if (distance < best.Distance)
                    best = (distance, point.Lane, point.Time);
            }
        }

        /// <summary>策划版的固定伪随机，0～1。</summary>
        public static float Random(int seed)
        {
            double value = Math.Sin(seed * 345.618 + 15) * 4528.14 % 1;
            return (float)((value + 1) % 1);
        }

        public static float Clamp(float value) => Math.Min(1f, Math.Max(0f, value));

        /// <summary>从 <paramref name="from"/> 到 <paramref name="to"/> 的线性进度，0～1。</summary>
        public static float Step(float from, float to, float value) => Clamp((value - from) / (to - from));

        /// <summary>同 <see cref="Step"/>，两端放缓。</summary>
        public static float Smooth(float from, float to, float value)
        {
            float step = Step(from, to, value);
            return step * step * (3 - 2 * step);
        }

        /// <summary>先快后慢。</summary>
        public static float Out(float value)
        {
            float rest = 1 - value;
            return 1 - rest * rest * rest;
        }

        /// <summary>略微冲过终点再收回。</summary>
        public static float Spring(float value)
        {
            float rest = value - 1;
            return 1 + 2.55f * rest * rest * rest + 1.55f * rest * rest;
        }

        public static float Mix(float from, float to, float ratio) => from + (to - from) * ratio;

        public static float Distance(float x, float y) => (float)Math.Sqrt(x * x + y * y);
    }
}
