using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 单蝶、双蝶、蝶加磁铁和蝶加造型机的排期，照策划版 <c>butterfly-motion.js</c> 的 <c>start</c>；内容取自道具指令的事件。
    /// 只算时间，不引用 Unity，GameClientTests 直接链接验证。时间都是起播后的真实秒数，动画速度已经算在里面。
    /// </summary>
    internal sealed class MergeToolButterflyPlan
    {
        /// <summary>叠放的两件撞到一起后，放大到飞走的时长。</summary>
        public const float JOIN_SECONDS = 0.39f;

        /// <summary>
        /// 命中后多久，回订单的星光从补上的棋子飞出、到达订单卡；没算动画速度，
        /// 蝶加造型机用 <see cref="Fill.ReceiptBegin"/>、<see cref="Fill.ReceiptEnd"/>。
        /// </summary>
        public const float RECEIPT_BEGIN = 0.08f;
        public const float RECEIPT_END = 0.52f;

        /// <summary>吸合前多久，几件材料亮起标记、从棋盘格换到表现层上画。</summary>
        public const float GATHER_LEAD = 0.42f;

        /// <summary>开始吸合后多久蝴蝶俯冲、命中。</summary>
        public const float DIVE_BEGIN = 1.41f;
        public const float DIVE_END = 1.92f;

        // 蓄力的时长；蝴蝶合体后多久起飞，单蝶没有合体。
        private const float CHARGE_SECONDS = 0.04f;
        private const float JOINED_LAUNCH = 0.68f;
        private const float SINGLE_LAUNCH = 0.44f;
        private const float PULL_SECONDS = 0.49f;
        // 有几条补件声和瞄准声，超出时用最后一条。
        private const int FILL_SOUNDS = 3;

        /// <summary>补上的一件。</summary>
        internal readonly struct Fill
        {
            /// <summary>落在哪一格，进临时奖励仓时为 -1。</summary>
            public readonly int Cell;
            /// <summary>命中前格子上的棋子和补上的棋子；蝶加造型机落在空格上，前者为 0。</summary>
            public readonly int From;
            public readonly int Piece;
            public readonly int OrderId;
            /// <summary>命中的时刻。</summary>
            public readonly float When;
            /// <summary>回订单的星光飞出、到达订单卡的时刻。</summary>
            public readonly float ReceiptBegin;
            public readonly float ReceiptEnd;
            /// <summary>飘字的位置（格），进临时奖励仓、和别的飘字挤在一起放不下时不飘。</summary>
            public readonly bool Captioned;
            public readonly float CaptionX;
            public readonly float CaptionY;

            public Fill(int cell, int from, int piece, int orderId, float when, float speed, (float X, float Y)? caption)
            {
                Cell = cell;
                From = from;
                Piece = piece;
                OrderId = orderId;
                When = when;
                ReceiptBegin = when + RECEIPT_BEGIN / speed;
                ReceiptEnd = when + RECEIPT_END / speed;
                Captioned = caption != null;
                (CaptionX, CaptionY) = caption ?? default;
            }
        }

        /// <summary>一只蝴蝶：起飞、停在订单前、落到 <see cref="Cell"/>。</summary>
        internal readonly struct Flight
        {
            public readonly int Cell;
            public readonly float Begin;
            public readonly float Scan;
            public readonly float End;

            public Flight(int cell, float begin, float scan, float end)
            {
                Cell = cell;
                Begin = begin;
                Scan = scan;
                End = end;
            }
        }

        /// <summary>磁铁吸合的一对。</summary>
        internal readonly struct Pull
        {
            public readonly MergeToolPair Pair;
            public readonly float Begin;
            public readonly float End;

            public Pull(MergeToolPair pair, float begin)
            {
                Pair = pair;
                Begin = begin;
                End = begin + PULL_SECONDS;
            }
        }

        /// <summary>蝶加造型机的旋风，照策划版 <c>drawWind</c>。</summary>
        internal sealed class Whirlwind
        {
            /// <summary>卷入的一件。</summary>
            internal readonly struct Item
            {
                public readonly int Cell;
                public readonly int Piece;
                /// <summary>被扣掉；没被扣的在 <see cref="BackBegin"/> 飞回原格。</summary>
                public readonly bool Spent;
                /// <summary>离格、到达风心的时刻。</summary>
                public readonly float TakeBegin;
                public readonly float TakeEnd;

                public Item(int cell, int piece, bool spent, float takeBegin, float takeEnd)
                {
                    Cell = cell;
                    Piece = piece;
                    Spent = spent;
                    TakeBegin = takeBegin;
                    TakeEnd = takeEnd;
                }
            }

            /// <summary>一件产物从风心起飞、落地的时刻；落地就是命中。</summary>
            internal readonly struct Product
            {
                public readonly float Send;
                public readonly float Land;

                public Product(float send, float land)
                {
                    Send = send;
                    Land = land;
                }
            }

            private readonly List<Item> m_items = new();
            private readonly List<Product> m_products = new();
            private readonly float m_speed;

            /// <summary>选中区域的中心格，也是风心。</summary>
            public int Center { get; }

            /// <summary>旋风出现，造型机和蝴蝶开始绕行。</summary>
            public float Begin { get; }

            /// <summary>旋风长到最大。</summary>
            public float Grown => At(0.35f);

            /// <summary>范围框开始出现、完全显出、开始淡出、消失。开始出现早于旋风，这一段不加速。</summary>
            public float FrameBegin => Begin - 0.41f;
            public float FrameShown => At(0.02f);
            public float FrameFade => At(0.85f);
            public float FrameEnd => At(1.2f);

            /// <summary>旋风开始收、收完；绕行的造型机和蝴蝶跟着一起缩小、消失。</summary>
            public float FoldBegin => At(1.01f);
            public float FoldEnd => At(1.19f);

            /// <summary>收风的撞击。</summary>
            public float Blast => At(1.09f);

            /// <summary>没被扣的各件一起从风心飞回、到达原格。</summary>
            public float BackBegin => At(1.18f);
            public float BackEnd => At(1.63f);

            /// <summary>卷入的各件，按事件顺序。</summary>
            public IReadOnlyList<Item> Items => m_items;

            /// <summary>各件产物，与 <see cref="Fills"/> 一一对应。</summary>
            public IReadOnlyList<Product> Products => m_products;

            public Whirlwind(int center, float begin, float speed, IReadOnlyList<MergeEvent> events)
            {
                Center = center;
                Begin = begin;
                m_speed = speed;
                foreach (var item in events)
                {
                    if (item.Kind == MergeEventKind.PieceSwept)
                    {
                        float take = m_items.Count * 0.027f;
                        m_items.Add(new Item(item.Source, item.Piece, item.SweptAway, At(take), At(take + 0.78f)));
                    }
                    else if (item.Kind == MergeEventKind.ButterflyFilled)
                    {
                        float land = 1.57f + m_products.Count * 0.17f;
                        m_products.Add(new Product(At(land - 0.46f), At(land)));
                    }
                }
            }

            // 旋风出现后 seconds 秒（策划版的内部时间）对应的真实时刻。
            private float At(float seconds) => Begin + seconds / m_speed;
        }

        /// <summary>一次撞击：合体、吸合命中、收风或补件。</summary>
        internal readonly struct Impact
        {
            public readonly float Time;
            /// <summary>撞在哪一格，补的件进临时奖励仓时为 -1。</summary>
            public readonly int Cell;
            public readonly float Power;
            /// <summary>补的是第几件，合体、吸合和收风为 -1。</summary>
            public readonly int Fill;

            public Impact(float time, int cell, float power, int fill = -1)
            {
                Time = time;
                Cell = cell;
                Power = power;
                Fill = fill;
            }
        }

        /// <summary>信息栏的分步说明，到下一句前一直显示。</summary>
        internal enum Step
        {
            /// <summary>起手，四种用法各一句。</summary>
            Start,
            /// <summary>锁定要补的件。</summary>
            Locked,
            /// <summary>蝶加造型机：旋风出现。</summary>
            Swept,
            /// <summary>蝶加磁铁：开始吸合。</summary>
            Pulled,
            /// <summary>蝶加磁铁：蝴蝶俯冲。</summary>
            Dive,
            /// <summary>补齐。</summary>
            Filled
        }

        private readonly List<Fill> m_fills = new();
        private readonly List<(float Time, Step Step)> m_notes = new();
        private readonly List<Flight> m_flights = new();
        private readonly List<Pull> m_pulls = new();
        private readonly List<Impact> m_impacts = new();
        private readonly List<MergeToolCue> m_cues = new();

        /// <summary>被用掉的道具所在的格，单蝶时 <see cref="Target"/> 可以是同一格或材料格。</summary>
        public int Source { get; private set; }
        public int Target { get; private set; }

        /// <summary>源格的道具，和叠放在落点上的另一件；单蝶没有另一件，为 0。</summary>
        public int Dragged { get; private set; }
        public int Dropped { get; private set; }

        /// <summary>两件道具叠放。</summary>
        public bool Joined => Dropped != 0;

        /// <summary>被拖的那件挪到落点的时长，单蝶为 0。</summary>
        public float Charge => Joined ? CHARGE_SECONDS : 0;

        /// <summary>蝴蝶飞走，起手结束。</summary>
        public float Launch => Joined ? CHARGE_SECONDS + JOINED_LAUNCH : SINGLE_LAUNCH;

        /// <summary>磁铁开始吸合，没有磁铁时是正无穷。</summary>
        public float PullStart { get; private set; } = float.PositiveInfinity;

        /// <summary>蝶加造型机的旋风，其他用法为空。</summary>
        public Whirlwind Wind { get; private set; }

        /// <summary>
        /// 旋风出现之后的动画速度，其他用法为 1。画面里命中之后的弹跳、飘字、粒子和收尾的淡出，距各自起点的秒数要乘上它。
        /// </summary>
        public float Speed { get; private set; } = 1;

        public IReadOnlyList<Fill> Fills => m_fills;

        /// <summary>每只蝴蝶一条；叠放磁铁或造型机时只有一只，飞到第一件材料或风心。</summary>
        public IReadOnlyList<Flight> Flights => m_flights;
        public IReadOnlyList<Pull> Pulls => m_pulls;
        public IReadOnlyList<Impact> Impacts => m_impacts;

        /// <summary>要播的声音，按时间先后。</summary>
        public IReadOnlyList<MergeToolCue> Cues => m_cues;

        /// <summary>信息栏的分步说明，按时间先后。</summary>
        public IReadOnlyList<(float Time, Step Step)> Notes => m_notes;

        /// <summary>最后一声和弦，开始收尾。</summary>
        public float Finish => m_fills[^1].When + 0.56f / Speed;

        /// <summary>整段的秒数。</summary>
        public float Seconds => Finish + 0.67f / Speed;

        /// <summary>第 <paramref name="index"/> 件进了临时奖励仓，到 <paramref name="t"/> 时后一件也落在仓的入口：两件同一位置，只留后一件。</summary>
        public bool Replaced(int index, float t)
        {
            if (m_fills[index].Cell >= 0)
                return false;
            for (int i = index + 1; i < m_fills.Count; i++)
            {
                if (m_fills[i].Cell < 0 && t >= m_fills[i].When)
                    return true;
            }
            return false;
        }

        /// <param name="columns">棋盘列数。</param>
        /// <param name="rows">棋盘行数。</param>
        /// <param name="events">这条道具指令的全部事件。</param>
        /// <param name="shownPiece">一格上现在显示的棋子，单蝶、双蝶由它知道材料是什么。</param>
        /// <param name="lowerLevel">由合成结果查合成它的棋子。</param>
        /// <param name="speed">配置的动画速度，只用于蝶加造型机。</param>
        public static MergeToolButterflyPlan Of(int columns, int rows, IReadOnlyList<MergeEvent> events, Func<int, int> shownPiece,
            Func<int, int> lowerLevel, float speed)
        {
            var used = events[0];
            if (used.ToolEffect is not (MergeToolEffect.Butterfly or MergeToolEffect.TwinButterfly or MergeToolEffect.ButterflyMagnet
                or MergeToolEffect.ButterflyWind))
                throw new ArgumentOutOfRangeException(nameof(events), used.ToolEffect, "不是这里排期的蝴蝶效果");
            var plan = new MergeToolButterflyPlan { Source = used.Source, Target = used.Target, Dragged = used.Piece };
            var fills = new List<MergeEvent>();
            foreach (var item in events)
            {
                if (item.Kind == MergeEventKind.SecondToolUsed)
                    plan.Dropped = item.Piece;
                else if (item.Kind == MergeEventKind.ButterflyFilled)
                    fills.Add(item);
            }
            var cues = plan.m_cues;
            cues.Add(new MergeToolCue(0, MergeToolSound.ButterflyStart));
            if (plan.Joined)
            {
                plan.m_impacts.Add(new Impact(plan.Charge + JOIN_SECONDS, plan.Target, 0.91f));
                cues.Add(new MergeToolCue(plan.Charge + JOIN_SECONDS, MergeToolSound.Hit, 0, 0.91f));
            }
            cues.Add(new MergeToolCue(plan.Launch - 0.1f, MergeToolSound.ButterflyTakeOff));
            bool pulls = used.ToolEffect == MergeToolEffect.ButterflyMagnet;
            if (pulls)
                plan.AddPulls(MergeToolMagnetPlan.RoundsOf(events, lowerLevel));
            bool wind = used.ToolEffect == MergeToolEffect.ButterflyWind;
            if (wind)
                plan.AddWind(fills[0].Source, events, speed);

            for (int i = 0; i < fills.Count; i++)
            {
                var item = fills[i];
                var flight = new Flight(pulls ? plan.m_pulls[0].Pair.Target : wind ? plan.Wind.Center : item.Target,
                    plan.Launch + i * 0.056f, plan.Launch + 0.64f + i * 0.085f, plan.Launch + 1.4f + i * 0.225f);
                float when = pulls ? plan.PullStart + DIVE_END : wind ? plan.Wind.Products[i].Land : flight.End;
                int from = pulls ? plan.m_pulls[^1].Pair.Result : wind ? 0 : shownPiece(item.Source);
                plan.m_fills.Add(new Fill(item.Target, from, item.Piece, item.FilledOrderId, when, plan.Speed,
                    plan.Caption(columns, rows, item.Target, when)));
                plan.m_impacts.Add(new Impact(when, item.Target, 1.04f + i * 0.12f, i));
                int sound = Math.Min(i, FILL_SOUNDS - 1);
                cues.Add(new MergeToolCue(when, wind ? MergeToolSound.ButterflyWindFill : MergeToolSound.ButterflyFill, sound));
                // 一只蝴蝶带着造型机去卷风，不管补几件。
                if (wind && i > 0)
                    continue;
                plan.m_flights.Add(flight);
                cues.Add(new MergeToolCue(flight.Scan - 0.12f, MergeToolSound.ButterflyAim, sound));
                cues.Add(new MergeToolCue(flight.Scan + 0.15f, MergeToolSound.Swish));
                if (!pulls && !wind)
                    cues.Add(new MergeToolCue(flight.End - 0.12f, MergeToolSound.ButterflyDive));
            }
            cues.Add(new MergeToolCue(plan.Finish, MergeToolSound.Chime));
            cues.Sort((a, b) => a.Time.CompareTo(b.Time));
            var notes = plan.m_notes;
            notes.Add((0, Step.Start));
            notes.Add((plan.m_flights[0].Scan - 0.14f, Step.Locked));
            if (wind)
                notes.Add((plan.Wind.Begin, Step.Swept));
            if (pulls)
            {
                notes.Add((plan.PullStart, Step.Pulled));
                notes.Add((plan.PullStart + 1.47f, Step.Dive));
            }
            notes.Add((plan.Finish, Step.Filled));
            return plan;
        }

        // 第一轮两对错开起飞，第二轮等它们合完；每一对命中高一个音。
        private void AddPulls(IReadOnlyList<IReadOnlyList<MergeToolPair>> rounds)
        {
            PullStart = Launch + 1.4f;
            for (int round = 0; round < rounds.Count; round++)
            {
                for (int i = 0; i < rounds[round].Count; i++)
                {
                    var pull = new Pull(rounds[round][i], PullStart + 0.08f + round * 0.78f + i * 0.14f);
                    m_cues.Add(new MergeToolCue(pull.Begin + 0.11f, MergeToolSound.Swish, 2));
                    m_cues.Add(new MergeToolCue(pull.End, MergeToolSound.Hit, m_pulls.Count, 0.88f));
                    m_impacts.Add(new Impact(pull.End, pull.Pair.Target, 0.88f));
                    m_pulls.Add(pull);
                }
            }
            m_cues.Add(new MergeToolCue(PullStart + 1.47f, MergeToolSound.Swish, 2));
        }

        private void AddWind(int center, IReadOnlyList<MergeEvent> events, float speed)
        {
            Speed = speed;
            Wind = new Whirlwind(center, Launch + 1.4f, speed, events);
            m_cues.Add(new MergeToolCue(Wind.Begin, MergeToolSound.ButterflyWind));
            m_cues.Add(new MergeToolCue(Wind.Blast, MergeToolSound.ButterflyWindBlast));
            m_impacts.Add(new Impact(Wind.Blast, center, 1.47f));
        }

        // 先试棋子上方，再试下方；和前面的飘字同时出现又挤在一起就不飘。进临时奖励仓的不飘。
        private (float X, float Y)? Caption(int columns, int rows, int cell, float when)
        {
            if (cell < 0)
                return null;
            float x = Math.Clamp(cell % columns + 0.5f, 1.09f, columns - 1.09f), top = cell / columns + 0.5f;
            foreach (float y in new[] { top, top + 1.82f })
            {
                if (y < 1.3f || y > rows + 0.12f)
                    continue;
                if (!m_fills.Exists(other => other.Captioned && Math.Abs(other.When - when) * Speed < 0.66f &&
                                             Math.Abs(other.CaptionX - x) < 1.75f && Math.Abs(other.CaptionY - y) < 0.88f))
                    return (x, y);
            }
            return null;
        }
    }
}
