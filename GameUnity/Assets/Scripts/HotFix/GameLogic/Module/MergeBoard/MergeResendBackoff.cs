using System;

namespace GameLogic
{
    /// <summary>存档失败、回错误或确认不完整之后的自动重发间隔：逐次加长，到最长后不再增加；成功或玩家点重试后从头算。</summary>
    internal sealed class MergeResendBackoff
    {
        private static readonly int[] s_seconds = { 1, 2, 4, 8, 15 };
        private int m_failures;

        /// <summary>记一次失败，取这次失败到下一次重发的间隔。</summary>
        public TimeSpan Next() => TimeSpan.FromSeconds(s_seconds[Math.Min(m_failures++, s_seconds.Length - 1)]);

        public void Reset() => m_failures = 0;
    }
}
