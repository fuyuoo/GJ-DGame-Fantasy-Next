using System;
using System.Linq;
using UnityEngine;

namespace GameLogic
{
    /// <summary>策划版 <c>base.js</c>、<c>board-motion.js</c>、<c>v3/motion.js</c> 里的动画函数，应援礼盒的入口和发奖画面共用。</summary>
    internal static class PlannerMotion
    {
        // rand 的前 128 个值。
        private static readonly float[] s_noise = Enumerable.Range(0, 128)
            .Select(i => (float)((Math.Sin(i * 345.618 + 15) * 4528.14 % 1 + 1) % 1)).ToArray();

        /// <summary>固定的伪随机数，0 到 1；<paramref name="seed"/> 小于 128。</summary>
        public static float Noise(int seed) => s_noise[seed];

        /// <summary><paramref name="at"/> 在两个时刻之间走了多少，0 到 1。</summary>
        public static float Step(float from, float to, float at) => Mathf.Clamp01((at - from) / (to - from));

        public static float Smooth(float from, float to, float at)
        {
            float t = Step(from, to, at);
            return t * t * (3 - 2 * t);
        }

        public static float OutCubic(float t) => 1 - (1 - t) * (1 - t) * (1 - t);

        public static float OutQuad(float t) => t * (2 - t);

        public static float Spring(float t) => 1 + 2.55f * (t - 1) * (t - 1) * (t - 1) + 1.55f * (t - 1) * (t - 1);

        /// <summary>画布的角度以顺时针为正。</summary>
        public static Quaternion Clockwise(float radians) => Quaternion.Euler(0, 0, -radians * Mathf.Rad2Deg);

        /// <summary>flare 里的一颗星点。</summary>
        public readonly struct Spark
        {
            /// <summary>相对中心的位置，画布坐标，向下为正。</summary>
            public readonly Vector2 Position;
            public readonly float Scale, Alpha, Angle;

            public Spark(Vector2 position, float scale, float alpha, float angle)
            {
                Position = position;
                Scale = scale;
                Alpha = alpha;
                Angle = angle;
            }
        }

        /// <summary>flare：星点按黄金角散开，边飞边落、转动，先大后小。</summary>
        /// <param name="t">整体进度，0 到 1，两端之间才画。</param>
        /// <param name="distance">散开的距离。</param>
        public static Spark SparkAt(int index, float t, float distance)
        {
            float angle = index * 2.4f + 0.43f, r = OutCubic(t) * distance * (0.48f + 0.7f * Noise(index + 14));
            return new Spark(new Vector2(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r * 0.77f + 37 * t * t),
                (0.26f + Noise(index + 90) * 0.54f) * Mathf.Pow(Mathf.Sin(Mathf.PI * t), 0.55f), 1 - t * t, t * 1.6f + index);
        }
    }
}
