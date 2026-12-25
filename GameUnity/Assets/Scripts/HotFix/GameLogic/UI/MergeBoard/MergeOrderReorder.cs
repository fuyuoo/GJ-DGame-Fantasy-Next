using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>
    /// 订单凑齐后换到最前的时长、缓动和让位（策划版 <c>board.js</c> 的 <c>prepareOrders</c>、<c>orderPosition</c>、<c>orderHeader</c>）。
    /// 距离都以卡位计。只算数值，不引用 Unity，由 GameClientTests 覆盖。
    /// </summary>
    internal static class MergeOrderReorder
    {
        private const float BASE_SECONDS = 0.32f, SLOT_SECONDS = 0.06f, MAX_SLOTS = 4f;
        // 移动不到这么远就不算换位。
        private const float STILL = 0.001f;
        // 离前移的卡这么近时完全透明，到这么远完全恢复。
        private const float HIDDEN_WITHIN = 0.2f, SHOWN_FROM = 0.96f;

        /// <summary>滑到位后绿勾淡入的时长。</summary>
        public const float BUTTON_SECONDS = 0.16f;

        /// <summary>换位要多久，<paramref name="slots"/> 是移动最远的一张卡（或订单栏滑回最前）的距离；没有移动时为 0。</summary>
        public static float Seconds(float slots) =>
            slots < STILL ? 0f : BASE_SECONDS + SLOT_SECONDS * Math.Min(MAX_SLOTS, slots);

        /// <summary>位置随进度 <paramref name="t"/>（0 到 1）的缓动。</summary>
        public static float Ease(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        /// <summary>位置在 <paramref name="slot"/> 的卡此刻的不透明度：<paramref name="passing"/> 是正在前移的各卡的位置，按最近的一张让位。</summary>
        public static float Opacity(float slot, IReadOnlyList<float> passing)
        {
            float opacity = 1f;
            for (int i = 0; i < passing.Count; i++)
                opacity = Math.Min(opacity, Ease((Math.Abs(slot - passing[i]) - HIDDEN_WITHIN) / (SHOWN_FROM - HIDDEN_WITHIN)));
            return opacity;
        }
    }
}
