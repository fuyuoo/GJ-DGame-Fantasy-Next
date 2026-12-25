using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 第 4 天的香雾：从喷口往左上散开，最后铺满全屏。挂在柔光圆贴图的 <see cref="RawImage"/> 上，每个光斑只画四个顶点。
    /// 位置和大小由序号定，每次喷都一样；系数第一次喷时算好，之后每帧只做加减乘。
    /// 策划版是滤色叠加，这里颜色都调浅一些，叠在青绿的墙上才一样白。单位是 1080 × 2400 设计坐标。
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public sealed class StarMist : BaseMeshEffect
    {
        // 换成贴图后，按原来画的辉光对出来的半径和浓度；贴图正中的不透明度。
        private const float SPREAD = 1 / .82f, DENSITY = .92f, CORE = 244f / 255;
        // 刚喷出、还看不清的雾团和快要消失的雾点不画。雾点快喷完时顶点最多，这时离喷口这么近、挤在一起的也不画。
        private const float PUFF_FROM = .04f, DROP_FADED = .08f, CROWD = 40, CROWD_FROM = .2f, CROWD_TO = .45f;
        private const float PUFF_SECONDS = 1.42f, DROP_SECONDS = 1.25f;
        static readonly Vector2 s_nozzle = new(443, 993);
        static readonly Vector4 s_middle = new(.5f, .5f);

        // 雾团：横向的速度、散开和下沉。
        struct Puff
        {
            public float Delay, Drift, Fan, Sink, Alpha;
            public Color32 Color;
        }

        // 雾点：喷出的方向和远近，之后的漂移。
        struct Drop
        {
            public float Delay, Reach, OutX, OutY, DriftX, DriftY, Radius;
            public Color32 Color;
        }

        // 星光：终点、大小和各自错开的转角。
        struct Star
        {
            public float Delay, X, Y, Size, Cos, Sin;
        }

        StarShowSettings.Launch m_style;
        float m_age, m_clock;
        Puff[] m_puffs;
        Drop[] m_drops;
        Star[] m_stars;
        // 屏边离画面中心的距离。
        float m_halfWidth, m_halfHeight;

        /// <summary>画喷洒后第 <paramref name="age"/> 秒的样子。<paramref name="clock"/> 是窗口的时钟，星光照它转。</summary>
        internal void Show(StarShowSettings.Launch style, float age, float clock)
        {
            m_style = style;
            m_age = age;
            m_clock = clock;
            if (m_puffs?.Length != style.PuffCount) m_puffs = Puffs(style.PuffCount);
            if (m_drops?.Length != style.DropCount) m_drops = Drops(style.DropCount);
            if (m_stars?.Length != style.StarCount) m_stars = Stars(style.StarCount);
            graphic.SetVerticesDirty();
        }

        static Puff[] Puffs(int count)
        {
            var puffs = new Puff[count];
            Color32 cool = StarLights.Rgb(0xdcfcff), warm = StarLights.Rgb(0xffebe2);
            for (int i = 0; i < count; i++)
                puffs[i] = new Puff
                {
                    Delay = .4f * Strew(i + 3),
                    Drift = 790 * (-.99f + (Strew(i + 62) - .5f) * 1.64f),
                    Fan = (Strew(i + 811) - .5f) * 1680,
                    Sink = 1850 * (Strew(i + 101) - .36f),
                    Alpha = DENSITY * (.68f + .32f * Strew(i)),
                    Color = i % 4 == 0 ? warm : cool
                };
            return puffs;
        }

        static Drop[] Drops(int count)
        {
            var drops = new Drop[count];
            Color32 cool = StarLights.Rgb(0xe4ffff), warm = StarLights.Rgb(0xfff1db);
            for (int i = 0; i < count; i++)
            {
                float angle = 1.05f * Strew(i + 80) - .08f, reach = 140 + 1020 * Strew(i + 200);
                drops[i] = new Drop
                {
                    Delay = .41f * Strew(i + 105),
                    Reach = reach,
                    OutX = reach * Mathf.Cos(angle),
                    OutY = reach * Mathf.Sin(angle),
                    DriftX = 820 * (.52f + Strew(i + 441)),
                    DriftY = 730 * (Strew(i + 330) - .48f),
                    Radius = 2.3f * (5 * Strew(i + 140) + 1.6f) * SPREAD,
                    Color = i % 3 == 0 ? warm : cool
                };
            }
            return drops;
        }

        static Star[] Stars(int count)
        {
            var stars = new Star[count];
            for (int i = 0; i < count; i++)
            {
                int n = i + 1;
                stars[i] = new Star
                {
                    Delay = .19f * Strew(n),
                    X = 1080 * Strew(n + 37),
                    Y = 2060 * Strew(n + 110),
                    Size = .58f + .92f * Strew(n),
                    Cos = Mathf.Cos(n),
                    Sin = Mathf.Sin(n)
                };
            }
            return stars;
        }

        // 和策划版同一条式子，用双精度算才落在同样的位置：序号大时单精度的正弦差得很远。
        static float Strew(int i)
        {
            double wave = System.Math.Sin(i * 345.618 + 15) * 4528.14;
            return (float)(wave - System.Math.Floor(wave));
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            mesh.Clear();
            if (m_style == null) return;
            var area = graphic.rectTransform.rect;
            m_halfWidth = area.width * .5f;
            m_halfHeight = area.height * .5f;
            if (m_age < .43f)
                Glow(mesh, s_nozzle.x, s_nozzle.y, 190 * SPREAD, StarLights.Rgb(0xe6fffd), DENSITY * .85f * Mathf.Sin(Mathf.PI * m_age / .43f));
            DrawPuffs(mesh);
            DrawDrops(mesh);
            DrawStars(mesh);
            // 最后漫上来的青白。之后盖上的奶白是镜头的淡出，在 StarShowSettings。
            var fog = Shade(StarLights.Rgb(0xedffff), .72f / CORE * m_style.Fog.Smooth(m_age));
            Quad(mesh, new Vector3(-m_halfWidth, -m_halfHeight), new Vector3(m_halfWidth, m_halfHeight), fog, s_middle, s_middle);
        }

        void DrawPuffs(VertexHelper mesh)
        {
            for (int i = 0; i < m_puffs.Length; i++)
            {
                ref readonly var puff = ref m_puffs[i];
                float u = Mathf.Min(1, (m_age - puff.Delay) / PUFF_SECONDS);
                if (u <= PUFF_FROM) continue;
                float z = u * (2 - u), uu = u * u;
                Glow(mesh, s_nozzle.x + z * (puff.Drift + puff.Fan * u + 920 * uu), s_nozzle.y - 640 * z + uu * puff.Sink,
                    (58 + 558 * u) * SPREAD, puff.Color, Mathf.Min(.22f, .7f * u) * puff.Alpha);
            }
        }

        void DrawDrops(VertexHelper mesh)
        {
            float near = CROWD * Mathf.InverseLerp(CROWD_FROM, CROWD_TO, m_age);
            for (int i = 0; i < m_drops.Length; i++)
            {
                ref readonly var drop = ref m_drops[i];
                float u = (m_age - drop.Delay) / DROP_SECONDS;
                if (u is <= 0 or >= 1) continue;
                float left = 1 - u, z = 1 - left * left * left, uu = u * u, alpha = .96f * Mathf.Min(1, 2 * left);
                if (z * drop.Reach < near || alpha < DROP_FADED) continue;
                Glow(mesh, s_nozzle.x - z * drop.OutX + uu * drop.DriftX, s_nozzle.y - z * drop.OutY + uu * drop.DriftY,
                    drop.Radius, drop.Color, DENSITY * alpha);
            }
        }

        void DrawStars(VertexHelper mesh)
        {
            float cos = Mathf.Cos(m_clock), sin = Mathf.Sin(m_clock);
            for (int s = 0; s < m_stars.Length; s++)
            {
                ref readonly var star = ref m_stars[s];
                float z = m_style.Stars.Linear(m_age + star.Delay);
                if (z is <= 0 or >= 1) continue;
                float alpha = Mathf.Sin(Mathf.PI * z), size = star.Size;
                float x = Mathf.Lerp(s_nozzle.x, star.X, z), y = Mathf.Lerp(s_nozzle.y, star.Y, z);
                Glow(mesh, x, y, 28 * size * SPREAD, StarLights.Rgb(0xfffae0), DENSITY * .6f * alpha);
                // 四个角，根部共用绕中心的四点。
                var core = Shade(Color.white, alpha / CORE);
                var way = new Vector3(cos * star.Cos - sin * star.Sin, -(sin * star.Cos + cos * star.Sin)) * size;
                var side = new Vector3(-way.y, way.x);
                var at = new Vector3(x - 540, 1200 - y);
                int n = mesh.currentVertCount;
                for (int i = 0; i < 4; i++)
                {
                    mesh.AddVert(at + 18 * way, core, s_middle);
                    mesh.AddVert(at + StarLights.WIDE_WAIST * way, core, s_middle);
                    mesh.AddTriangle(n + 2 * i, n + (2 * i + 3) % 8, n + (2 * i + 7) % 8);
                    (way, side) = (side, -way);
                }
            }
        }

        // 一个柔光斑，出了屏幕或已经透明就不画。
        void Glow(VertexHelper mesh, float x, float y, float radius, Color32 color, float alpha)
        {
            var at = new Vector3(x - 540, 1200 - y);
            color = Shade(color, alpha);
            if (color.a == 0 || Mathf.Abs(at.x) - radius >= m_halfWidth || Mathf.Abs(at.y) - radius >= m_halfHeight) return;
            var corner = new Vector3(radius, radius);
            Quad(mesh, at - corner, at + corner, color, Vector4.zero, new Vector4(1, 1));
        }

        static void Quad(VertexHelper mesh, Vector3 low, Vector3 high, Color32 color, Vector4 from, Vector4 to)
        {
            int n = mesh.currentVertCount;
            mesh.AddVert(low, color, from);
            mesh.AddVert(new Vector3(low.x, high.y), color, new Vector4(from.x, to.y));
            mesh.AddVert(high, color, to);
            mesh.AddVert(new Vector3(high.x, low.y), color, new Vector4(to.x, from.y));
            mesh.AddTriangle(n, n + 1, n + 2);
            mesh.AddTriangle(n + 2, n + 3, n);
        }

        static Color32 Shade(Color32 color, float alpha)
        {
            color.a = (byte)(Mathf.Clamp01(alpha) * 255 + .5f);
            return color;
        }
    }
}
