namespace GameLogic
{
    /// <summary>合成吸引一轮里各段的秒数，由格子起播时从配置取出。</summary>
    internal readonly struct MergeAttractSeconds
    {
        /// <summary>拉出。</summary>
        public readonly float Pull;

        /// <summary>收回。</summary>
        public readonly float Back;

        /// <summary>两次脉冲之间的间隔。</summary>
        public readonly float Gap;

        /// <summary>尾停。</summary>
        public readonly float Tail;

        public MergeAttractSeconds(float pull, float back, float gap, float tail)
        {
            Pull = pull;
            Back = back;
            Gap = gap;
            Tail = tail;
        }
    }

    /// <summary>
    /// 合成吸引一轮脉冲的进度曲线（只有曲线形状和“每轮两次脉冲”在代码里，时长全部来自配置）：
    /// 一轮 = 拉出、收回、脉冲间隔、拉出、收回、尾停；进度 0 是原位原大小，1 是峰值。拉出 OutQuad，收回 InQuad。
    /// 只用数值，不依赖 Unity、DOTween 和配置类型。
    /// </summary>
    internal static class MergeBoardAttract
    {
        private const int PULSES = 2;

        /// <summary>一轮的秒数。</summary>
        public static float RoundSeconds(MergeAttractSeconds seconds) =>
            PULSES * (seconds.Pull + seconds.Back) + seconds.Gap + seconds.Tail;

        /// <summary>
        /// 一轮里第 <paramref name="time"/> 秒的进度。<paramref name="from"/> 是第一次拉出的起点（从上一对复位到一半的当前姿态起播时不为 0），
        /// 之后的脉冲都从 0 起。
        /// </summary>
        public static float Progress(MergeAttractSeconds seconds, float time, float from)
        {
            for (int pulse = 0; pulse < PULSES; pulse++)
            {
                if (time < seconds.Pull)
                {
                    float start = pulse == 0 ? from : 0f;
                    return start + (1f - start) * OutQuad(time / seconds.Pull);
                }
                time -= seconds.Pull;
                if (time < seconds.Back)
                    return 1f - InQuad(time / seconds.Back);
                time -= seconds.Back;
                if (pulse == 0)
                {
                    if (time < seconds.Gap)
                        return 0f;
                    time -= seconds.Gap;
                }
            }
            return 0f;
        }

        // 与 DOTween 的同名缓动相同。
        private static float OutQuad(float u) => u * (2f - u);

        private static float InQuad(float u) => u * u;
    }
}
