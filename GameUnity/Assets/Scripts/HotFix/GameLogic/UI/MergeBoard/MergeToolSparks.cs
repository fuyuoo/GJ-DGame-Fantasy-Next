using UnityEngine;
using static GameLogic.MergeToolShow;

namespace GameLogic
{
    /// <summary>
    /// 道具表现的粒子：合成迸发和闪光四散。粒子系统都在 Prefab 里（速度衰减、渐隐和缩放曲线在各系统的模块上），这里只按参数发射。
    /// 坐标是棋盘像素，向下为正。
    /// </summary>
    public sealed class MergeToolSparks : MonoBehaviour
    {
        /// <summary>一次迸发的秒数，照策划版 <c>burst</c>。</summary>
        private const float BURST_SECONDS = 0.61f;

        // 环形小图里线的半径占画布一半的比例。
        private const float RING_FILL = 0.88f;
        private const float CELL = MergeToolWindPlan.CELL;

        // 白色和奶油色的粒子不转金。粒子的颜色读不回来（见 Emit），发射时给它们这一点纵深作记号，画面上看不出。
        private const float KEEP_COLOR_Z = 0.01f;

        private static readonly Color32 s_cream = new(255, 251, 226, 255);

        [SerializeField] private ParticleSystem m_glow;
        [SerializeField] private ParticleSystem m_flash;
        [SerializeField] private ParticleSystem m_ring;
        [SerializeField] private ParticleSystem m_innerRing;
        [SerializeField] private ParticleSystem m_star;
        [SerializeField] private ParticleSystem m_streak;
        [SerializeField] private ParticleSystem m_confetti;
        [SerializeField] private ParticleSystem m_twinkle;

        private ParticleSystem[] m_all;
        // 各系统的粒子上限相同，共用一份。
        private ParticleSystem.Particle[] m_particles;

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

        /// <summary>在一点迸发：柔光、两圈光环和向外飞的星、短线、纸片。<paramref name="big"/> 是撞击用的大号，<paramref name="speed"/> 是动画速度；
        /// 粒子的光环线宽不会变细，要变细的由调用方自己画，<paramref name="rings"/> 给 false。</summary>
        internal void Burst(float x, float y, Color32 color, bool big, int seed, float speed = 1, bool rings = true)
        {
            float scale = big ? 1.95f : 1f, unit = scale * CELL, seconds = BURST_SECONDS / speed;
            var center = new Vector2(x, y);
            Emit(m_glow, center, default, 2 * 1.34f * unit, 0, color, seconds);
            Emit(m_flash, center, default, 2 * 0.8f * unit, 0, s_white, seconds / 3.5f);
            if (rings)
            {
                Emit(m_ring, center, default, 2 * 0.92f * unit / RING_FILL, 0, color, seconds * 0.6f);
                Emit(m_innerRing, center, default, 2 * 0.89f * unit / RING_FILL, 0, s_white, seconds * 0.6f);
            }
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
                        Emit(m_star, from, travel, 0.19f * unit * 2.56f, angle, tint, seconds);
                        break;
                    case 1:
                        Emit(m_streak, from, travel, unit * 0.25f, angle, tint, seconds);
                        break;
                    default:
                        Emit(m_confetti, from, travel, unit * 0.13f, angle, tint, seconds);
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

        /// <summary>把还没散完的迸发都转成金色：磁铁换到下一轮时，上一轮留下的光照策划版变金。</summary>
        internal void Gild()
        {
            foreach (var system in All)
            {
                if (system.particleCount == 0)
                    continue;
                m_particles ??= new ParticleSystem.Particle[system.main.maxParticles];
                int count = system.GetParticles(m_particles);
                for (int i = 0; i < count; i++)
                {
                    if (m_particles[i].position.z == 0)
                        m_particles[i].startColor = s_gold;
                }
                system.SetParticles(m_particles, count);
            }
        }

        /// <summary>停下并清掉全部粒子。</summary>
        internal void Clear()
        {
            foreach (var system in All)
                system.Clear(false);
        }

        // 位移按 1 − (1 − t)³ 走完：初速是平均速度，速度倍率曲线在各系统的 Velocity over Lifetime 上。
        // 安装包 b3-a1 裁掉了 EmitParams 的全部赋值、Particle.rotation 和读 startColor，所以自己填好整颗粒子，用旧的 Emit(Particle) 发。
        private static void Emit(ParticleSystem system, Vector2 position, Vector2 travel, float size, float angle, Color32 color, float seconds)
        {
            bool keepColor = Same(color, s_white) || Same(color, s_cream);
            var particle = new ParticleSystem.Particle
            {
                position = new Vector3(position.x, -position.y, keepColor ? KEEP_COLOR_Z : 0),
                velocity = new Vector3(travel.x, -travel.y) / seconds,
                startLifetime = seconds,
                remainingLifetime = seconds,
                startSize = size,
                rotation3D = new Vector3(0, 0, angle * Mathf.Rad2Deg),
                startColor = color
            };
#pragma warning disable CS0618
            system.Emit(particle);
#pragma warning restore CS0618
            // 粒子由 UIParticle 每帧推进；发射会让系统自己也播起来，不停下就多走一帧，连着迸发时越走越快。
            system.Pause(false);

            static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b;
        }
    }
}
