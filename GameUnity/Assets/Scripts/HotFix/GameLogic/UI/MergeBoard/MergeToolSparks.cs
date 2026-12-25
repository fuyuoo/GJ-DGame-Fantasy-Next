using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 道具表现的粒子：合成迸发和闪光四散。粒子系统都在 Prefab 里（速度衰减、渐隐和缩放曲线在各系统的模块上），这里只按参数发射。
    /// 坐标是棋盘像素，向下为正。
    /// </summary>
    public sealed class MergeToolSparks : MonoBehaviour
    {
        /// <summary>一次迸发的秒数，照策划版 <c>burst</c>。</summary>
        internal const float BURST_SECONDS = 0.61f;

        // 环形小图里线的半径占画布一半的比例。
        private const float RING_FILL = 0.88f;
        private const float CELL = MergeToolWindPlan.CELL;

        private static readonly Color32 s_white = new(255, 255, 255, 255);
        private static readonly Color32 s_cream = new(255, 251, 226, 255);
        private static readonly Color32 s_gold = new(255, 208, 40, 255);

        [SerializeField] private ParticleSystem m_glow;
        [SerializeField] private ParticleSystem m_flash;
        [SerializeField] private ParticleSystem m_ring;
        [SerializeField] private ParticleSystem m_innerRing;
        [SerializeField] private ParticleSystem m_star;
        [SerializeField] private ParticleSystem m_streak;
        [SerializeField] private ParticleSystem m_confetti;
        [SerializeField] private ParticleSystem m_twinkle;

        private ParticleSystem[] m_all;

        private ParticleSystem[] All => m_all ??= new[] { m_glow, m_flash, m_ring, m_innerRing, m_star, m_streak, m_confetti, m_twinkle };

        /// <summary>还活着的粒子数。</summary>
        internal int Count
        {
            get
            {
                int count = 0;
                foreach (var system in All)
                    count += system.particleCount;
                return count;
            }
        }

        /// <summary>在一点迸发：柔光、两圈光环和向外飞的星、短线、纸片。<paramref name="big"/> 是撞击用的大号。</summary>
        internal void Burst(float x, float y, Color32 color, bool big, int seed)
        {
            float scale = big ? 1.95f : 1f, unit = scale * CELL;
            var center = new Vector2(x, y);
            Emit(m_glow, center, default, 2 * 1.34f * unit, 0, color, BURST_SECONDS);
            Emit(m_flash, center, default, 2 * 0.8f * unit, 0, s_white, BURST_SECONDS / 3.5f);
            Emit(m_ring, center, default, 2 * 0.92f * unit / RING_FILL, 0, color, BURST_SECONDS * 0.6f);
            Emit(m_innerRing, center, default, 2 * 0.89f * unit / RING_FILL, 0, s_white, BURST_SECONDS * 0.6f);
            int count = big ? 26 : 10;
            for (int i = 0; i < count; i++)
            {
                float angle = seed + i * 2.39996f;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                var from = center + direction * (0.14f * unit);
                var travel = direction * ((0.42f + 0.8f * (i * 53 % 17) / 17) * unit);
                var tint = (i % 4) switch { 0 => s_gold, 1 => s_cream, 2 => color, _ => s_white };
                switch (i % 3)
                {
                    case 0:
                        Emit(m_star, from, travel, 0.19f * unit * 2.56f, angle, tint, BURST_SECONDS);
                        break;
                    case 1:
                        Emit(m_streak, from, travel, unit * 0.25f, angle, tint, BURST_SECONDS);
                        break;
                    default:
                        Emit(m_confetti, from, travel, unit * 0.13f, angle, tint, BURST_SECONDS);
                        break;
                }
            }
        }

        /// <summary>闪光从一点四散，照策划版 <c>flare</c>：<paramref name="reach"/> 是散开的距离，<paramref name="seconds"/> 是真实秒数。</summary>
        internal void Flare(float x, float y, int count, float reach, float seconds)
        {
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.4f + 0.43f, distance = reach * (0.48f + 0.7f * MergeToolWindPlan.Random(i + 14));
                Emit(m_twinkle, new Vector2(x, y), new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.77f) * distance,
                    114 * (0.26f + 0.54f * MergeToolWindPlan.Random(i + 90)), i, s_white, seconds);
            }
        }

        /// <summary>停下并清掉全部粒子。</summary>
        internal void Clear()
        {
            foreach (var system in All)
                system.Clear(false);
        }

        // 位移按 1 − (1 − t)³ 走完：初速是平均速度，速度倍率曲线在各系统的 Velocity over Lifetime 上。
        private static void Emit(ParticleSystem system, Vector2 position, Vector2 travel, float size, float angle, Color32 color, float seconds)
        {
            var parameters = new ParticleSystem.EmitParams
            {
                position = new Vector3(position.x, -position.y),
                velocity = new Vector3(travel.x, -travel.y) / seconds,
                startLifetime = seconds,
                startSize = size,
                rotation = angle * Mathf.Rad2Deg,
                startColor = color
            };
            system.Emit(parameters, 1);
            // 粒子由 UIParticle 每帧推进；发射会让系统自己也播起来，不停下就多走一帧，连着迸发时越走越快。
            system.Pause(false);
        }
    }
}
