using System;
using System.Collections.Generic;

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

    /// <summary>磁铁表现里的声音，按 <see cref="MergeToolCue.Index"/> 取具体一条。</summary>
    internal enum MergeToolSound
    {
        /// <summary>两件道具吸到一起时的蓄力。</summary>
        Charge,

        /// <summary>合成命中，下标是音高。</summary>
        Hit,

        /// <summary>一轮吸合的破空声，下标是轮次对应的时长档。</summary>
        Swish,

        /// <summary>收尾和弦。</summary>
        Chime
    }

    /// <summary>某一刻要播的声音。</summary>
    internal readonly struct MergeToolCue
    {
        public readonly float Time;
        public readonly MergeToolSound Sound;
        public readonly int Index;
        public readonly float Volume;

        public MergeToolCue(float time, MergeToolSound sound, int index = 0, float volume = 1f)
        {
            Time = time;
            Sound = sound;
            Index = index;
            Volume = volume;
        }
    }

    /// <summary>
    /// 单磁铁、双磁铁的排期，照策划版 <c>magnet-motion.js</c> 的 <c>start</c>。磁力龙卷的后半段（#586）接在最后一轮之后。
    /// 只算时间，不引用 Unity，GameClientTests 直接链接验证。时间是真实秒数。
    /// </summary>
    internal sealed class MergeToolMagnetPlan
    {
        /// <summary>收尾从最后一声到解锁。</summary>
        public const float FINISH_SECONDS = 0.72f;

        /// <summary>命中音有几个音高。</summary>
        public const int HIT_PITCHES = 7;

        /// <summary>两件道具撞到一起的时刻；单磁铁没有撞击，蓄力到 <see cref="Intro"/>。</summary>
        public const float CLASH_SECONDS = 0.39f;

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

        /// <summary>两枚叠放。</summary>
        public bool Dual { get; private set; }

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

        /// <summary>整段的秒数。</summary>
        public float Seconds => Finish + FINISH_SECONDS;

        /// <param name="target">落点格。</param>
        /// <param name="rounds">每轮的各对，按事件顺序。</param>
        public static MergeToolMagnetPlan Create(int target, bool dual, IReadOnlyList<IReadOnlyList<MergeToolPair>> rounds)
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
                cues.Add(new MergeToolCue(time, MergeToolSound.Swish, dual ? 1 + Math.Min(level, 3) : 0));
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
            plan.Finish = time;
            cues.Add(new MergeToolCue(time, MergeToolSound.Chime));
            return plan;
        }

        // 双磁铁一轮比一轮快。
        private static float MoveSeconds(bool dual, int level) => dual ? Math.Max(0.275f, 0.365f - level * 0.032f) : 0.408f;
    }
}
