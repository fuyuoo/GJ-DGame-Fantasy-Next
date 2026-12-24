using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 演唱会的遮罩、拍点、应援棒和色球。坐标、颜色取自策划版 performance.js，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>演唱会一帧画面里由日程窗口决定的部分。</summary>
        internal struct EncoreFrame
        {
            /// <summary>训练内容的淡入进度。</summary>
            public float Reveal;
            /// <summary>三个拍点已经出现；已点了几拍；当前拍的提示圈走到 1 秒循环的哪里；点中后的闪光，由 1 降到 0。</summary>
            public bool Open;
            public int Beat;
            public float Phase, Kick;
            /// <summary>选中的颜色，没选为 -1。</summary>
            public int Pick;
            public Color[] Tones, Lights, Deeps;
            /// <summary>侧台人物图的上边和相对 1080 宽的倍数，应援棒跟着它走。</summary>
            public float FanTop, FanScale;
        }

        EncoreFrame m_encore;

        internal void EncoreConcert(in ShowFrame frame, in EncoreFrame encore, float clock, bool front)
        {
            m_look = Look.Encore;
            m_frame = frame;
            m_encore = encore;
            m_time = clock;
            m_front = front;
            SetVerticesDirty();
        }

        void Encore(VertexHelper v)
        {
            if (!m_front)
            {
                EncoreBack(v);
                return;
            }
            switch (m_frame.Stage)
            {
                case Stage.Training:
                    var flash = Rgb(0xfff7d6, .21f * m_encore.Kick * m_encore.Reveal);
                    if (m_encore.Kick > 0) Edge(v, m_frame.Top, m_frame.Height, flash, flash);
                    Borders(v, m_encore.Reveal);
                    if (m_encore.Open) Beats(v);
                    break;
                case Stage.SideStage:
                    if (m_encore.Pick >= 0) LightStick(v);
                    Shade(v, 1400, 1720, Rgb(0x100925, 0), Rgb(0x110a2b));
                    Shade(v, 1720, 2400, Rgb(0x110a2b), Rgb(0x110a2b));
                    ColorBalls(v);
                    break;
                case Stage.Chorus:
                    Borders(v, 1);
                    break;
                case Stage.Selfie:
                    Dust(v, 22, 470, 330);
                    break;
            }
            Header(v);
            Controls(v);
        }

        void EncoreBack(VertexHelper v)
        {
            void Veil(Color top, Color middle, Color bottom)
            {
                Shade(v, 0, 1200, top, middle);
                Shade(v, 1200, 2400, middle, bottom);
            }
            switch (m_frame.Stage)
            {
                case Stage.Training:
                    float show = m_encore.Reveal;
                    Veil(Rgb(0x491b49, .68f * show), Rgb(0x602648, .13f * show), Rgb(0x250e36, .93f * show));
                    break;
                case Stage.SideStage: Veil(Rgb(0x190f33, .67f), Rgb(0x190f33, .67f), Rgb(0x190f33, .67f)); break;
                case Stage.LightUp: Veil(Rgb(0x080521, .37f), Rgb(0x080521, .37f), Rgb(0x080521, .37f)); break;
                case Stage.Chorus: Veil(Rgb(0x160a3b, .36f), Rgb(0x160a3b, .36f), Rgb(0x160a3b, .36f)); break;
                default:
                    Veil(Rgb(0x0f103e, .62f), Rgb(0x281553, .62f), Rgb(0x140f38, .96f));
                    Dust(v, 23, 0, 2400);
                    break;
            }
        }

        void Beats(VertexHelper v)
        {
            for (int i = 0; i < 3; i++)
            {
                float x = 235 + i * 305;
                bool done = i < m_encore.Beat, on = i == m_encore.Beat;
                if (on)
                {
                    float r = 151 - 49 * m_encore.Phase;
                    Glow(v, x, 1875, 185, Rgb(0xffe269, .84f), false, 32);
                    Ring(v, x, 1875, 2 * r, 2 * r, r, 6, Rgb(0xfff4ac));
                }
                var top = on ? Rgb(0xfff4a3) : done ? Rgb(0x8354b8) : Rgb(0x291634, .67f);
                Round(v, x, 1875, 198, 198, 99, top, on ? Rgb(0xf69263) : top);
                Ring(v, x, 1875, 198, 198, 99, 6, on || done ? Rgb(0xfff3d5) : Rgb(0xd3bbde));
                if (done) Tick(v, x, 1845, .62f, Color.white);
            }
        }

        static void Tick(VertexHelper v, float x, float y, float size, Color color)
        {
            Band(v, x - 32 * size, y + 2 * size, x - 9 * size, y + 30 * size, 7 * size, 7 * size, color, color);
            Band(v, x - 9 * size, y + 30 * size, x + 34 * size, y - 32 * size, 7 * size, 7 * size, color, color);
        }

        // 沿 941 × 1672 前排原画的透光罩描边，避开手、脸和银色握柄。
        static readonly Vector2[] s_diffuser = StarOutline.Flatten("M 703 486 Q 726 486 739 510 L 792 611 L 894 631 C 930 637 944 677 916 706 " +
            "L 843 780 L 855 877 C 859 910 832 933 798 921 L 758 906 Q 753 895 703 898 Q 656 898 649 906 L 607 922 C 574 932 549 910 553 874 " +
            "L 564 780 L 490 705 C 463 679 480 637 513 632 L 616 611 L 668 510 Q 681 486 703 486 Z", 6);

        static readonly float[] s_lampStops = { .25f, .68f, 1 };

        void LightStick(VertexHelper v)
        {
            Color tone = m_encore.Tones[m_encore.Pick], light = m_encore.Lights[m_encore.Pick], deep = m_encore.Deeps[m_encore.Pick];
            float k = m_encore.FanScale;
            void Lamp(Vector2 p, Color c) => Vertex(v, 540 + (p.x * 1080 / 941 - 540) * k, m_encore.FanTop + p.y * 1920 / 1672 * k, c);
            void Halo(float x, float y, float r, Color c) =>
                Glow(v, 540 + (x * 1080 / 941 - 540) * k, m_encore.FanTop + y * 1920 / 1672 * k, r * 1.148f * k, c, false, 32);
            // 罩内由中心向外：暖白、高光、主色、深色。
            Color Shine(float t) => t < .25f ? Color.Lerp(Rgb(0xfffef7), light, t * 4) :
                t < .68f ? Color.Lerp(light, tone, (t - .25f) / .43f) : Color.Lerp(tone, deep, (t - .68f) / .32f);

            float pulse = .5f + .5f * Mathf.Sin(4 * m_time);
            int count = s_diffuser.Length;
            // 辉光垫在灯罩下面，不盖住中心的暖白。
            Halo(704, 710, 341, Alpha(tone, .28f + .12f * pulse));
            Halo(702, 910, 101, Alpha(light, .35f));
            Halo(486, 710, 101, Alpha(tone, .26f));
            Strip(0, 52, Alpha(tone, .55f), Alpha(tone, 0));
            var center = new Vector2(700, 710);
            int first = v.currentVertCount, rings = s_lampStops.Length;
            Lamp(center, Alpha(Shine(0), .94f));
            for (int i = 0; i <= count; i++)
            {
                var rim = s_diffuser[i % count] - center;
                float reach = rim.magnitude / 246;
                foreach (float stop in s_lampStops)
                {
                    float t = stop < 1 ? Mathf.Min(stop, reach) : reach;
                    Lamp(center + rim * (t / reach), Alpha(Shine(t), .94f));
                }
                if (i == 0) continue;
                int now = first + 1 + i * rings, last = now - rings;
                v.AddTriangle(first, last, now);
                for (int ring = 0; ring < rings - 1; ring++)
                {
                    v.AddTriangle(last + ring, last + ring + 1, now + ring);
                    v.AddTriangle(now + ring, last + ring + 1, now + ring + 1);
                }
            }
            Strip(-2.5f, 2.5f, light, light);

            // 沿轮廓的一圈，from 到 to 是离轮廓的距离，朝外为正。
            void Strip(float from, float to, Color inner, Color outer)
            {
                int start = v.currentVertCount;
                for (int i = 0; i <= count; i++)
                {
                    var p = s_diffuser[i % count];
                    var along = (s_diffuser[(i + 1) % count] - s_diffuser[(i + count - 1) % count]).normalized;
                    var normal = new Vector2(along.y, -along.x);
                    Lamp(p + normal * from, inner);
                    Lamp(p + normal * to, outer);
                    if (i == 0) continue;
                    int n = start + 2 * i;
                    v.AddTriangle(n - 2, n - 1, n);
                    v.AddTriangle(n - 1, n, n + 1);
                }
            }
        }

        void ColorBalls(VertexHelper v)
        {
            for (int i = 0; i < m_encore.Tones.Length; i++)
            {
                float x = 221 + i * 319;
                bool on = i == m_encore.Pick;
                Color tone = m_encore.Tones[i], light = m_encore.Lights[i];
                Glow(v, x, 1756, 161, Alpha(tone, on ? 1 : .58f), false, 32);
                Round(v, x, 1756, 160, 160, 80, light, m_encore.Deeps[i], tone);
                Ring(v, x, 1756, 160, 160, 80, on ? 10 : 3, Rgb(0xfffafa));
                if (!on)
                {
                    Spark(v, x - 14, 1735, .7f, .9f);
                    continue;
                }
                Ring(v, x, 1756, 192, 192, 96, 5, light);
                Tick(v, x, 1758, 1.2f, m_encore.Deeps[i]);
                Tick(v, x, 1758, 1, Color.white);
            }
        }
    }
}
