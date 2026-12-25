using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 六天共用的漂浮物：花瓣、闪星和柔光点。画法取自策划版各天的 petals、dust、sunlight，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>第 1～4 天当前镜头的漂浮物数量，没有为空。第 5、6 天的写在各自的画法里。</summary>
        internal StarShowSettings.Shot Floats;

        /// <summary>只画漂浮物，用在人物或杯子后面那一层。</summary>
        internal void Drift(float clock)
        {
            m_look = Look.Drift;
            m_time = clock;
            SetVerticesDirty();
        }

        void Floating(VertexHelper v)
        {
            if (Floats == null) return;
            for (int i = 0; i < Floats.Motes; i++)
            {
                float a = Scatter(i + 29);
                Glow(v, 985 * a + 33 * Mathf.Sin(m_time + i), 2036 * Scatter(i + 15), 10 + 52 * a,
                    Rgb(0xfff2a4, .12f + .08f * Mathf.Sin(2 * m_time + i)), false, 16);
            }
            Petals(v, Floats.Petals);
            Dust(v, Floats.Dust, Floats.DustTop, Floats.DustHeight);
        }

        static float Scatter(int i) => Mathf.Repeat(Mathf.Sin(i * 345.618f + 15) * 4528.14f, 1);

        void Petals(VertexHelper v, int count)
        {
            float spread = rectTransform.rect.width / 1080;
            for (int i = 1; i <= count; i++)
            {
                float k = Scatter(61 + i), fall = Mathf.Repeat(12 + Scatter(i) * .99f + m_time * (.048f + .063f * k), 1);
                float turn = m_time * (1.2f + k) + i * 4;
                float x = Scatter(i + 49) * 1270 - 180 + 80 * Mathf.Sin(turn * .71f) + 124 * fall, y = 2570 * fall - 90;
                float size = .36f + k * .86f, flip = .35f + .65f * Mathf.Abs(Mathf.Cos(turn * .64f)), alpha = .5f + .46f * k;
                float cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
                int first = v.currentVertCount;
                for (int n = 0; n < s_petal.Length; n++)
                {
                    var p = s_petal[n];
                    float px = p.x * flip * size, py = p.y * size;
                    var color = p.y < 1 ? Color.Lerp(Rgb(0xfff1de), Rgb(0xffb9a7), (p.y + 15) / 16) : Color.Lerp(Rgb(0xffb9a7), Rgb(0xd5666a), p.y / 17);
                    Vertex(v, 540 + (x - 540) * spread + px * cos - py * sin, y + px * sin + py * cos, Alpha(color, alpha));
                    if (n > 1) v.AddTriangle(first, first + n - 1, first + n);
                }
            }
        }

        static readonly Vector2[] s_petal =
            { new(-12, -4), new(-10, -12), new(-4, -17), new(6, -16), new(16, -8), new(15, 2), new(6, 11), new(-9, 18), new(-13, 7) };

        void Dust(VertexHelper v, int count, float from, float height)
        {
            for (int i = 1; i <= count; i++)
                Spark(v, Scatter(i) * 1080 + 22 * Mathf.Sin(m_time + i), from + height * Mathf.Repeat(Scatter(i + 4) - m_time * .043f, 1),
                    .18f + .5f * Scatter(i + 14), .5f + .45f * Mathf.Sin(2.8f * m_time + i));
        }

        static void Spark(VertexHelper v, float x, float y, float size, float alpha, float angle = 0)
        {
            Glow(v, x, y, 28 * size, Rgb(0xfff1ae, .6f * alpha));
            var core = Rgb(0xfffbe6, alpha);
            Vector2 arm = 24 * size * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), waist = 6 * size * new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));
            for (int i = 0; i < 4; i++)
            {
                int n = v.currentVertCount;
                Vertex(v, x - waist.x, y - waist.y, core);
                Vertex(v, x + waist.x, y + waist.y, core);
                Vertex(v, x + arm.x, y + arm.y, core);
                v.AddTriangle(n, n + 1, n + 2);
                arm = new Vector2(-arm.y, arm.x);
                waist = new Vector2(-waist.y, waist.x);
            }
        }
    }
}
