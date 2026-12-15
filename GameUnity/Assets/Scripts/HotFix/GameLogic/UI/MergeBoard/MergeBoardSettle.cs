using System;

namespace GameLogic
{
    /// <summary>
    /// 松手后的收拢（来源 ItemViewMono.StartSlotSettle）：棋子到格子中心的剩余距离按 exp(−速度 × 秒) 衰减，
    /// 剩余不超过终止距离时对齐并结束。距离为格子局部 UI 单位。只用数值，不依赖 Unity。
    /// </summary>
    internal static class MergeBoardSettle
    {
        /// <summary>从 <paramref name="distance"/> 收拢到终止距离要的秒数；起点已在终止距离内为 0（直接对齐）。</summary>
        public static float Seconds(float distance, float speed, float endDistance) =>
            distance <= endDistance ? 0f : (float)(Math.Log(distance / endDistance) / speed);

        /// <summary>收拢开始 <paramref name="seconds"/> 秒后剩余距离占起点距离的比例。</summary>
        public static float Remaining(float speed, float seconds) => (float)Math.Exp(-speed * seconds);
    }
}
