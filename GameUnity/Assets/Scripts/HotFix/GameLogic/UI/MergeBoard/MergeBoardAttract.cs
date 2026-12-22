using DG.Tweening;
using GameProto;

namespace GameLogic
{
    /// <summary>
    /// 合成吸引一轮脉冲的进度曲线（只有曲线形状和“每轮两次脉冲”在代码里，时长全部来自配置）：
    /// 一轮 = 拉出、收回、脉冲间隔、拉出、收回、尾停；进度 0 是原位原大小，1 是峰值。拉出 OutQuad，收回 InQuad。
    /// </summary>
    internal static class MergeBoardAttract
    {
        private const int PULSES = 2;

        /// <summary>一轮的秒数。</summary>
        public static float RoundSeconds(BoardAttractConfig config) =>
            PULSES * (config.PullSeconds + config.ReturnSeconds) + config.PulseGapSeconds + config.TailSeconds;

        /// <summary>
        /// 一轮里第 <paramref name="time"/> 秒的进度。<paramref name="from"/> 是第一次拉出的起点（从上一对复位到一半的当前姿态起播时不为 0），
        /// 之后的脉冲都从 0 起。
        /// </summary>
        public static float Progress(BoardAttractConfig config, float time, float from)
        {
            for (int pulse = 0; pulse < PULSES; pulse++)
            {
                if (time < config.PullSeconds)
                {
                    float start = pulse == 0 ? from : 0f;
                    return DOVirtual.EasedValue(start, 1f, time / config.PullSeconds, Ease.OutQuad);
                }
                time -= config.PullSeconds;
                if (time < config.ReturnSeconds)
                    return DOVirtual.EasedValue(1f, 0f, time / config.ReturnSeconds, Ease.InQuad);
                time -= config.ReturnSeconds;
                if (pulse == 0)
                {
                    if (time < config.PulseGapSeconds)
                        return 0f;
                    time -= config.PulseGapSeconds;
                }
            }
            return 0f;
        }
    }
}
