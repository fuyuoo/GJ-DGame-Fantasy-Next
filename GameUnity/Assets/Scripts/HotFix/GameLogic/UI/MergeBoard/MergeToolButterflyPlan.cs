using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 单蝶、双蝶和蝶加磁铁的排期，照策划版 <c>butterfly-motion.js</c> 的 <c>start</c>；内容取自道具指令的事件。
    /// 只算时间，不引用 Unity，GameClientTests 直接链接验证。时间都是起播后的真实秒数。
    /// </summary>
    internal sealed class MergeToolButterflyPlan
    {
        /// <summary>叠放的两件撞到一起后，放大到飞走的时长。</summary>
        public const float JOIN_SECONDS = 0.39f;

        /// <summary>命中后多久，回订单的星光从补上的棋子飞出、到达订单卡。</summary>
        public const float RECEIPT_BEGIN = 0.08f;
        public const float RECEIPT_END = 0.52f;

        /// <summary>吸合前多久，几件材料亮起标记、从棋盘格换到表现层上画。</summary>
        public const float GATHER_LEAD = 0.42f;

        /// <summary>开始吸合后多久磁铁消失、蝴蝶俯冲、命中。</summary>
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
            public readonly int Cell;
            /// <summary>命中前格子上的棋子和补上的棋子。</summary>
            public readonly int From;
            public readonly int Piece;
            public readonly int OrderId;
            /// <summary>命中的时刻。</summary>
            public readonly float When;
            /// <summary>飘字的位置（格），和别的飘字挤在一起、放不下时不飘。</summary>
            public readonly bool Captioned;
            public readonly float CaptionX;
            public readonly float CaptionY;

            public Fill(int cell, int from, int piece, int orderId, float when, (float X, float Y)? caption)
            {
                Cell = cell;
                From = from;
                Piece = piece;
                OrderId = orderId;
                When = when;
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

        /// <summary>一次撞击：合体、吸合命中或补件。</summary>
        internal readonly struct Impact
        {
            public readonly float Time;
            public readonly int Cell;
            public readonly float Power;
            /// <summary>补的是第几件，合体和吸合为 -1。</summary>
            public readonly int Fill;

            public Impact(float time, int cell, float power, int fill = -1)
            {
                Time = time;
                Cell = cell;
                Power = power;
                Fill = fill;
            }
        }

        private readonly List<Fill> m_fills = new();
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

        public IReadOnlyList<Fill> Fills => m_fills;
        public IReadOnlyList<Flight> Flights => m_flights;
        public IReadOnlyList<Pull> Pulls => m_pulls;
        public IReadOnlyList<Impact> Impacts => m_impacts;

        /// <summary>要播的声音，按时间先后。</summary>
        public IReadOnlyList<MergeToolCue> Cues => m_cues;

        /// <summary>最后一声和弦，开始收尾。</summary>
        public float Finish => m_fills[^1].When + 0.56f;

        /// <summary>整段的秒数。</summary>
        public float Seconds => Finish + 0.67f;

        /// <param name="columns">棋盘列数。</param>
        /// <param name="events">这条道具指令的全部事件。</param>
        /// <param name="shownPiece">一格上现在显示的棋子，单蝶、双蝶由它知道材料是什么。</param>
        /// <param name="lowerLevel">由合成结果查合成它的棋子。</param>
        public static MergeToolButterflyPlan Of(int columns, IReadOnlyList<MergeEvent> events, Func<int, int> shownPiece,
            Func<int, int> lowerLevel)
        {
            var used = events[0];
            if (used.ToolEffect is not (MergeToolEffect.Butterfly or MergeToolEffect.TwinButterfly or MergeToolEffect.ButterflyMagnet))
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

            for (int i = 0; i < fills.Count; i++)
            {
                var item = fills[i];
                var flight = new Flight(pulls ? plan.m_pulls[0].Pair.Target : item.Target, plan.Launch + i * 0.056f,
                    plan.Launch + 0.64f + i * 0.085f, plan.Launch + 1.4f + i * 0.225f);
                float when = pulls ? plan.PullStart + DIVE_END : flight.End;
                int from = pulls ? plan.m_pulls[^1].Pair.Result : shownPiece(item.Source);
                plan.m_fills.Add(new Fill(item.Target, from, item.Piece, item.FilledOrderId, when, plan.Caption(columns, item.Target, when)));
                plan.m_impacts.Add(new Impact(when, item.Target, 1.04f + i * 0.12f, i));
                int sound = Math.Min(i, FILL_SOUNDS - 1);
                cues.Add(new MergeToolCue(when, MergeToolSound.ButterflyFill, sound));
                plan.m_flights.Add(flight);
                cues.Add(new MergeToolCue(flight.Scan - 0.12f, MergeToolSound.ButterflyAim, sound));
                cues.Add(new MergeToolCue(flight.Scan + 0.15f, MergeToolSound.Swish));
                if (!pulls)
                    cues.Add(new MergeToolCue(flight.End - 0.12f, MergeToolSound.ButterflyDive));
            }
            cues.Add(new MergeToolCue(plan.Finish, MergeToolSound.Chime));
            cues.Sort((a, b) => a.Time.CompareTo(b.Time));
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

        // 先试棋子上方，再试下方；和前面的飘字同时出现又挤在一起就不飘。
        private (float X, float Y)? Caption(int columns, int cell, float when)
        {
            float x = Math.Clamp(cell % columns + 0.5f, 1.09f, columns - 1.09f), top = cell / columns + 0.5f;
            foreach (float y in new[] { top, top + 1.82f })
            {
                if (y is < 1.3f or > 9.12f)
                    continue;
                if (!m_fills.Exists(other => other.Captioned && Math.Abs(other.When - when) < 0.66f &&
                                             Math.Abs(other.CaptionX - x) < 1.75f && Math.Abs(other.CaptionY - y) < 0.88f))
                    return (x, y);
            }
            return null;
        }
    }
}
