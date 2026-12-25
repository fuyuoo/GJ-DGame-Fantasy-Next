using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>磁铁一对合成：源格的棋子飞到目标格，变成下一级。</summary>
    internal readonly struct MergeToolPair
    {
        public readonly int Source;
        public readonly int Target;
        public readonly int Piece;
        public readonly int Result;

        public MergeToolPair(int source, int target, int piece, int result)
        {
            Source = source;
            Target = target;
            Piece = piece;
            Result = result;
        }
    }

    /// <summary>磁铁和蝴蝶表现里的声音，按 <see cref="MergeToolCue.Index"/> 取具体一条。</summary>
    internal enum MergeToolSound
    {
        /// <summary>两件道具吸到一起时的蓄力。</summary>
        Charge,

        /// <summary>合成命中，下标是音高。</summary>
        Hit,

        /// <summary>一轮吸合的破空声，下标是轮次对应的时长档。</summary>
        Swish,

        /// <summary>收尾和弦。</summary>
        Chime,

        /// <summary>龙卷卷起。</summary>
        StormSpin,

        /// <summary>龙卷散开。</summary>
        StormBlast,

        /// <summary>棋子卷入时的轻响，按 <see cref="MergeToolCue.Pitch"/> 变调。</summary>
        StormTick,

        /// <summary>蝴蝶起手。</summary>
        ButterflyStart,

        /// <summary>蝴蝶飞走。</summary>
        ButterflyTakeOff,

        /// <summary>蝴蝶停在订单前，下标是第几只。</summary>
        ButterflyAim,

        /// <summary>蝴蝶俯冲。</summary>
        ButterflyDive,

        /// <summary>补上一件：命中、闪光和星光到达订单合成一条，下标是第几件。</summary>
        ButterflyFill,

        /// <summary>蝶加造型机的旋风卷入。</summary>
        ButterflyWind,

        /// <summary>蝶加造型机的旋风收掉。</summary>
        ButterflyWindBlast,

        /// <summary>同 <see cref="ButterflyFill"/>，闪光和到达订单的间隔按动画速度缩短，蝶加造型机用。</summary>
        ButterflyWindFill
    }

    /// <summary>某一刻要播的声音。</summary>
    internal readonly struct MergeToolCue
    {
        public readonly float Time;
        public readonly MergeToolSound Sound;
        public readonly int Index;
        public readonly float Volume;
        public readonly float Pitch;

        public MergeToolCue(float time, MergeToolSound sound, int index = 0, float volume = 1f, float pitch = 1f)
        {
            Time = time;
            Sound = sound;
            Index = index;
            Volume = volume;
            Pitch = pitch;
        }
    }

    /// <summary>
    /// 单磁铁、双磁铁和磁力龙卷的排期，照策划版 <c>magnet-motion.js</c> 的 <c>start</c>；龙卷接在最后一轮吸合之后。
    /// 只算时间，不引用 Unity，GameClientTests 直接链接验证。
    /// 时间是真实秒数；龙卷起风之后按动画速度加快，真实秒数经 <see cref="At"/> 换算。
    /// </summary>
    internal sealed class MergeToolMagnetPlan
    {
        /// <summary>收尾从最后一声到解锁。</summary>
        public const float FINISH_SECONDS = 0.72f;

        /// <summary>命中音有几个音高。</summary>
        public const int HIT_PITCHES = 7;

        /// <summary>破空声有几个时长档：单磁铁一档，叠放时按轮次四档。</summary>
        public const int SWISH_LENGTHS = 5;

        /// <summary>两件道具撞到一起的时刻；单磁铁没有撞击，蓄力到 <see cref="Intro"/>。</summary>
        public const float CLASH_SECONDS = 0.39f;

        /// <summary>龙卷从起风到散开。</summary>
        public const float STORM_SECONDS = 1.24f;

        /// <summary>一件棋子从离格到卷没。</summary>
        public const float TAKE_SECONDS = 0.755f;

        /// <summary>一件棋子从散开处飞回格子。</summary>
        public const float RETURN_SECONDS = 0.43f;

        private const float ROUND_GAP = 0.15f;
        // 同时落地的命中声至少隔这么久。
        private const float HIT_GAP = 0.064f;

        /// <summary>一对的起飞与命中。</summary>
        internal readonly struct Move
        {
            public readonly MergeToolPair Pair;
            public readonly int Round;
            public readonly float Begin;
            public readonly float End;

            public Move(MergeToolPair pair, int round, float begin, float end)
            {
                Pair = pair;
                Round = round;
                Begin = begin;
                End = end;
            }
        }

        /// <summary>一轮：<see cref="Moves"/> 里从 <see cref="First"/> 起的 <see cref="Count"/> 对。</summary>
        internal readonly struct Round
        {
            public readonly int First;
            public readonly int Count;
            public readonly float Begin;
            public readonly float End;

            public Round(int first, int count, float begin, float end)
            {
                First = first;
                Count = count;
                Begin = begin;
                End = end;
            }
        }

        private readonly List<Move> m_moves = new();
        private readonly List<Round> m_rounds = new();
        private readonly List<MergeToolCue> m_cues = new();
        // 相邻两件飞回的间隔。
        private float m_stagger;

        /// <summary>龙卷起风后的动画速度。</summary>
        public float StormSpeed { get; private set; } = 1;

        /// <summary>两件道具叠放：双磁铁或磁力龙卷。</summary>
        public bool Dual { get; private set; }

        /// <summary>磁力龙卷卷入和飞回的棋子，其他为空。</summary>
        public MergeToolSweep Storm { get; private set; }

        /// <summary>龙卷起风，没有龙卷时是正无穷。</summary>
        public float StormBegin { get; private set; } = float.PositiveInfinity;

        /// <summary>龙卷散开，棋子开始飞回。</summary>
        public float StormBlast => StormBegin + STORM_SECONDS;

        /// <summary>第 <paramref name="index"/> 件卷入的棋子离格。</summary>
        public float TakeAt(int index) => StormBegin + 0.025f + index * 0.4f / Storm.Taken.Count;

        /// <summary>第 <paramref name="index"/> 件飞回的棋子落地。</summary>
        public float LandAt(int index) => StormBlast + RETURN_SECONDS + index * m_stagger;

        /// <summary>起手结束：第一轮吸合开始，没有可吸合的就直接起风。</summary>
        public float IntroEnd => m_rounds.Count > 0 ? m_rounds[0].Begin : StormBegin;

        /// <summary>落点格。</summary>
        public int Target { get; private set; }

        public IReadOnlyList<Move> Moves => m_moves;
        public IReadOnlyList<Round> Rounds => m_rounds;

        /// <summary>要播的声音，按时间先后。</summary>
        public IReadOnlyList<MergeToolCue> Cues => m_cues;

        /// <summary>第一轮开始前的起手时长。</summary>
        public float Intro => Dual ? 0.79f : 0.49f;

        /// <summary>最后一声和弦，开始收尾。</summary>
        public float Finish { get; private set; }

        /// <summary>整段的真实秒数。</summary>
        public float Seconds
        {
            get
            {
                float end = Finish + FINISH_SECONDS;
                return Storm == null ? end : StormBegin + (end - StormBegin) / StormSpeed;
            }
        }

        /// <summary>起播后 <paramref name="seconds"/> 真实秒对应的排期时刻。</summary>
        public float At(float seconds) => seconds <= StormBegin ? seconds : StormBegin + (seconds - StormBegin) * StormSpeed;

        /// <summary>把道具合成的事件按轮次分组，轮次内保持事件顺序。</summary>
        /// <param name="lowerLevel">由合成结果查合成它的棋子。</param>
        public static IReadOnlyList<IReadOnlyList<MergeToolPair>> RoundsOf(IReadOnlyList<MergeEvent> events, Func<int, int> lowerLevel)
        {
            var rounds = new List<List<MergeToolPair>>();
            foreach (var item in events)
            {
                if (item.Kind != MergeEventKind.ToolMerged)
                    continue;
                if (item.MergeRound > rounds.Count)
                    rounds.Add(new List<MergeToolPair>());
                rounds[^1].Add(new MergeToolPair(item.Source, item.Target, lowerLevel(item.Piece), item.Piece));
            }
            return rounds;
        }

        /// <param name="target">落点格。</param>
        /// <param name="rounds">每轮的各对，按事件顺序。</param>
        /// <param name="storm">磁力龙卷卷入和飞回的棋子，给了就是龙卷。</param>
        /// <param name="speed">龙卷起风后的动画速度。</param>
        public static MergeToolMagnetPlan Create(int target, bool dual, IReadOnlyList<IReadOnlyList<MergeToolPair>> rounds,
            MergeToolSweep storm = null, float speed = 1)
        {
            var plan = new MergeToolMagnetPlan { Dual = dual, Target = target };
            var cues = plan.m_cues;
            cues.Add(new MergeToolCue(0, MergeToolSound.Charge));
            if (dual)
                cues.Add(new MergeToolCue(CLASH_SECONDS, MergeToolSound.Hit, 1));
            float time = plan.Intro;
            for (int level = 0; level < rounds.Count; level++)
            {
                var pairs = rounds[level];
                float span = Math.Min(dual ? 0.32f : 0.14f, (pairs.Count - 1) * 0.06f);
                float seconds = MoveSeconds(dual, level);
                float previous = -1;
                int first = plan.m_moves.Count;
                cues.Add(new MergeToolCue(time, MergeToolSound.Swish, dual ? Math.Min(1 + level, SWISH_LENGTHS - 1) : 0));
                for (int i = 0; i < pairs.Count; i++)
                {
                    float delay = i * span / Math.Max(1, pairs.Count - 1);
                    plan.m_moves.Add(new Move(pairs[i], level, time + delay, time + delay + seconds));
                    if (delay - previous <= HIT_GAP)
                        continue;
                    previous = delay;
                    cues.Add(new MergeToolCue(time + delay + seconds, MergeToolSound.Hit, (level + (dual ? i / 5 : 0)) % HIT_PITCHES,
                        i > 0 ? 0.5f : 1f));
                }
                plan.m_rounds.Add(new Round(first, pairs.Count, time, time + span + seconds));
                time += span + seconds + ROUND_GAP;
            }
            if (storm != null)
                time = plan.AddStorm(storm, speed, rounds.Count > 0 ? time + 0.12f : time);
            plan.Finish = time;
            cues.Add(new MergeToolCue(time, MergeToolSound.Chime));
            return plan;
        }

        // 返回收尾的时刻。
        private float AddStorm(MergeToolSweep storm, float speed, float begin)
        {
            Storm = storm;
            StormBegin = begin;
            StormSpeed = speed;
            m_stagger = Math.Min(0.083f, 0.68f / Math.Max(1, storm.Arrivals.Count - 1));
            m_cues.Add(new MergeToolCue(begin, MergeToolSound.StormSpin));
            // 每三件响一声，越来越高。
            for (int i = 0; i < storm.Taken.Count; i += 3)
                m_cues.Add(new MergeToolCue(begin + 0.28f + i * 0.4f / storm.Taken.Count, MergeToolSound.StormTick, pitch: 1 + i * 27 / 390f));
            m_cues.Add(new MergeToolCue(StormBlast, MergeToolSound.StormBlast));
            // 落地声至少隔 0.06 秒；减去一点免得整除时因浮点误差多隔一件。
            int every = (int)Math.Ceiling(0.06f / m_stagger - 1e-4f);
            for (int i = 0; i < storm.Arrivals.Count; i += every)
                m_cues.Add(new MergeToolCue(LandAt(i), MergeToolSound.Hit, i % HIT_PITCHES, 0.67f));
            return begin + 1.83f + storm.Arrivals.Count * m_stagger;
        }

        // 叠放时一轮比一轮快。
        private static float MoveSeconds(bool dual, int level) => dual ? Math.Max(0.275f, 0.365f - level * 0.032f) : 0.408f;
    }
}
