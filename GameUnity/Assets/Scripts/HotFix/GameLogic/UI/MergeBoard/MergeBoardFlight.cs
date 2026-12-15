using System;

namespace GameLogic
{
    /// <summary>产物飞行某一时刻的姿态：相对落点格中心的偏移（落点格的局部 UI 单位）和图标缩放。</summary>
    internal readonly struct MergeFlightPose
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Scale;

        public MergeFlightPose(float x, float y, float scale)
        {
            X = x;
            Y = y;
            Scale = scale;
        }
    }

    /// <summary>
    /// 有来源格的产物飞入落点格（来源 ItemViewMono.FlyFromWorldPosCoroutine，参数取 Merge2Config 的 itemFly 与 BoardEmitterFlight）。
    /// 发射（点击发射器、自动补位）：移动段 0.41 + max(0, d − 1) × 0.04 秒（d 为按落点格宽高换算的格距），沿顶高半格的抛物线；
    /// 合成额外掉落：移动段 0.5 秒直线飞入，余程 25% 时起播一次光晕。两者都按进度曲线（与 OutQuad 相同）移动，
    /// 落在来向偏离中心的偏移点：发射最多 30 个落点格局部单位，掉落最多 30 个飞行层单位，都不超过起点距离。
    /// 图标以 30 帧每秒为基准：10 帧从 0 放到 1.2，移动结束前 6 帧起收到 0.8（与放大重叠时接着当时的大小收），
    /// 再 2 帧压到 0.42、5 帧恢复到 1，恢复的同时 1/6 秒回中。回中与恢复一起结束，飞行到此结束。
    /// 只用数值，不依赖 Unity；坐标都是落点格的局部 UI 单位，换短屏不改变格距和落点。
    /// </summary>
    internal sealed class MergeBoardFlight
    {
        /// <summary>来源动画的一帧（30 帧每秒）：飞行、合成回弹与合成提示的帧数都按它换算成秒。</summary>
        internal const float SOURCE_FRAME = 1f / 30f;
        private const float EMITTER_BASE_SECONDS = 0.41f;
        private const float EMITTER_SECONDS_PER_CELL = 0.04f;
        private const float EMITTER_ARC_CELLS = 0.5f;
        private const float DROP_SECONDS = 0.5f;
        private const float LAND_OFFSET = 30f;
        private const float HALO_REMAIN = 0.25f;
        private const float UP_SECONDS = 10 * SOURCE_FRAME;
        private const float DOWN_SECONDS = 6 * SOURCE_FRAME;
        private const float PRESS_SECONDS = 2 * SOURCE_FRAME;
        private const float GROW_SECONDS = 5 * SOURCE_FRAME;
        // 来源 BoardEmitterFlight._centerDuration（0.1666667）；掉落用恢复时长 5 帧，两者相同。
        private const float CENTER_SECONDS = 5 * SOURCE_FRAME;
        private const float PEAK_SCALE = 1.2f;
        private const float LAND_SCALE = 0.8f;
        private const float PRESS_SCALE = 0.42f;

        /// <summary>Unity 曲线的一个关键帧：时间、值、入切线、出切线。</summary>
        private readonly struct Key
        {
            public readonly float Time;
            public readonly float Value;
            public readonly float In;
            public readonly float Out;

            public Key(float time, float value, float @in, float @out)
            {
                Time = time;
                Value = value;
                In = @in;
                Out = @out;
            }
        }

        // 来源 itemFly.scaleUpRateCurve 与 landBounceGrowRateCurve（前后都夹住）。
        private static readonly Key[] s_upCurve = { new(0.010044098f, 0.93896484f, 0f, 0f), new(1f, 1f, 0f, 0f) };
        private static readonly Key[] s_growCurve = { new(0f, 0f, 0f, 1.8f), new(0.7f, 1.06f, 0f, 0f), new(1f, 1f, -0.5f, 0f) };

        private readonly float m_startX;
        private readonly float m_startY;
        private readonly float m_arc;
        // 缩小开始时（可能还在放大）图标的大小：缩小从这里接着收。
        private readonly float m_downFrom;

        private MergeBoardFlight(float startX, float startY, float moveSeconds, float arc, float offset, bool halo)
        {
            m_startX = startX;
            m_startY = startY;
            m_arc = arc;
            MoveSeconds = moveSeconds;
            float distance = (float)Math.Sqrt(startX * startX + startY * startY);
            if (distance > 0f)
            {
                offset = Math.Min(offset, distance);
                LandX = startX / distance * offset;
                LandY = startY / distance * offset;
            }
            m_downFrom = Up(DownStart);
            // 直线移动时余程占比 = (1 − 进度时间比)²：余程到 25% 的时间比为 1 − √0.25。
            HaloSeconds = halo ? MoveSeconds * (1f - (float)Math.Sqrt(HALO_REMAIN)) : -1f;
        }

        /// <summary>发射：<paramref name="dx"/>、<paramref name="dy"/> 是起点相对落点格中心的偏移，<paramref name="width"/>、<paramref name="height"/> 是落点格宽高。</summary>
        public static MergeBoardFlight Emitter(float dx, float dy, float width, float height)
        {
            float nx = dx / width, ny = dy / height;
            float cells = (float)Math.Sqrt(nx * nx + ny * ny);
            return new MergeBoardFlight(dx, dy, EMITTER_BASE_SECONDS + Math.Max(0f, cells - 1f) * EMITTER_SECONDS_PER_CELL,
                height * EMITTER_ARC_CELLS, LAND_OFFSET, halo: false);
        }

        /// <summary>合成额外掉落：<paramref name="flyUnit"/> 是飞行层一个单位等于落点格的多少局部单位（落点偏移按飞行层单位算）。</summary>
        public static MergeBoardFlight Drop(float dx, float dy, float flyUnit) =>
            new(dx, dy, DROP_SECONDS, 0f, LAND_OFFSET * flyUnit, halo: true);

        /// <summary>移动段秒数：到达偏移点。</summary>
        public float MoveSeconds { get; }

        /// <summary>整个飞行的秒数：回中与图标恢复同时结束。</summary>
        public float Seconds => MoveSeconds + PRESS_SECONDS + GROW_SECONDS;

        /// <summary>起播光晕的时刻（秒），没有光晕为 −1。</summary>
        public float HaloSeconds { get; }

        /// <summary>偏移点（移动段的终点）相对落点格中心的偏移。</summary>
        public float LandX { get; }
        public float LandY { get; }

        private float DownStart => MoveSeconds - DOWN_SECONDS;

        /// <summary>飞行开始 <paramref name="seconds"/> 秒时的姿态，超出两端按端点。</summary>
        public MergeFlightPose Sample(float seconds)
        {
            float t = Math.Max(0f, seconds), x, y;
            if (t < MoveSeconds)
            {
                float progress = OutQuad(t / MoveSeconds);
                float rise = m_arc * 4f * progress * (1f - progress);
                x = m_startX + (LandX - m_startX) * progress;
                y = m_startY + (LandY - m_startY) * progress + rise;
            }
            else
            {
                float remain = 1f - OutQuad(Math.Min(1f, Math.Max(0f, t - MoveSeconds - PRESS_SECONDS) / CENTER_SECONDS));
                x = LandX * remain;
                y = LandY * remain;
            }
            return new MergeFlightPose(x, y, Scale(t));
        }

        private float Scale(float t)
        {
            if (t < DownStart)
                return Up(t);
            if (t < MoveSeconds)
                return m_downFrom + (LAND_SCALE - m_downFrom) * SmoothStep((t - DownStart) / DOWN_SECONDS);
            float pressed = t - MoveSeconds;
            if (pressed < PRESS_SECONDS)
            {
                float u = pressed / PRESS_SECONDS;
                return LAND_SCALE + (PRESS_SCALE - LAND_SCALE) * u * u;
            }
            float grown = pressed - PRESS_SECONDS;
            return grown < GROW_SECONDS ? PRESS_SCALE + (1f - PRESS_SCALE) * Evaluate(s_growCurve, grown / GROW_SECONDS) : 1f;
        }

        private static float Up(float t) => PEAK_SCALE * Evaluate(s_upCurve, Math.Min(1f, t / UP_SECONDS));

        // 来源进度曲线 (0,0 出切线 2)–(1,1 入切线 0) 的 Hermite 展开即 OutQuad。
        private static float OutQuad(float u) => u * (2f - u);

        // 来源 scaleDownRateCurve：(0,0)–(1,1) 两端切线为 0。
        private static float SmoothStep(float u) => u * u * (3f - 2f * u);

        /// <summary>按 Unity AnimationCurve 的 Hermite 插值求值，前后夹住。</summary>
        private static float Evaluate(Key[] keys, float time)
        {
            if (time <= keys[0].Time)
                return keys[0].Value;
            for (int i = 1; i < keys.Length; i++)
            {
                var a = keys[i - 1];
                var b = keys[i];
                if (time > b.Time)
                    continue;
                float span = b.Time - a.Time, s = (time - a.Time) / span, s2 = s * s, s3 = s2 * s;
                return (2f * s3 - 3f * s2 + 1f) * a.Value + (s3 - 2f * s2 + s) * span * a.Out +
                       (-2f * s3 + 3f * s2) * b.Value + (s3 - s2) * span * b.In;
            }
            return keys[keys.Length - 1].Value;
        }
    }
}
