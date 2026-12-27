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
            /// <summary>拍点或色球怎么排。</summary>
            public StarRow Row;
            /// <summary>拍点已经出现；已点了几拍；当前拍的提示圈走到 1 秒循环的哪里；点中后的闪光，由 1 降到 0。</summary>
            public bool Open;
            public int Beat;
            public float Phase, Kick;
            /// <summary>选中的颜色，没选为 -1。</summary>
            public int Pick;
            public Color[] Tones, Lights, Deeps;
            /// <summary>侧台人物图的上边和相对 1080 宽的倍数，应援棒跟着它走。</summary>
            public float FanTop, FanScale;
            /// <summary>点亮和副歌阶段内的秒数。</summary>
            public float Age;
        }

        /// <summary>灯海由近到远分几段，点亮镜头的分步文字按它填。</summary>
        internal const int ZONES = 3;
        /// <summary>灯海相邻两段亮起的间隔秒数。</summary>
        internal const float ZONE_DELAY = .78f;
        /// <summary>副歌落彩带的时刻。</summary>
        internal const float CONFETTI_START = 1.73f;
        internal const float BEAT_Y = 1875, BEAT_GAP = 305, BALL_Y = 1756, BALL_GAP = 319;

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
                case Stage.LightUp:
                    Shade(v, 1230, 1912, Rgb(0x100c30, 0), Rgb(0x0b0625, .8f));
                    Shade(v, 1912, 2400, Rgb(0x0b0625, .8f), Rgb(0x0b0625, .8f));
                    LightSea(v);
                    LightSticks(v, Ease(0, .84f, m_encore.Age));
                    Aura(v, 540, 940, 848, Alpha(Tone, .13f * Ease(1.3f, 2.54f, m_encore.Age)), 32);
                    break;
                case Stage.Chorus:
                    float half = rectTransform.rect.width * .5f, foot = m_frame.Top + m_frame.Height;
                    Aura(v, 540 - half, 643, 414, Alpha(Tone, .45f), 32);
                    Aura(v, 540 + half, 643, 414, Alpha(Tone, .45f), 32);
                    Borders(v, 1);
                    Shade(v, foot, foot + 230, Rgb(0x251154, 0), Rgb(0x241343));
                    Shade(v, foot + 230, foot + 460, Rgb(0x241343), Rgb(0x110820));
                    Shade(v, foot + 460, 2400, Rgb(0x110820), Rgb(0x110820));
                    LightSticks(v, 1);
                    Confetti(v, m_encore.Age - CONFETTI_START, 173);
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
                case Stage.LightUp:
                    float age = m_encore.Age, lit = Ease(1.43f, 2.29f, age);
                    var dark = Rgb(0x080521, .76f - .39f * Ease(1.7f, 2.8f, age));
                    Veil(dark, dark, dark);
                    Beams(v, 7, .26f + .41f * Ease(1.32f, 2.16f, age));
                    // 三人背后的追光。
                    Aura(v, 540, 1188 - 224 * (1 + .08f * lit), 688 * (1 + .08f * lit), Alpha(Tone, .63f * lit), 32);
                    break;
                case Stage.Chorus:
                    Veil(Rgb(0x160a3b, .36f), Rgb(0x160a3b, .36f), Rgb(0x160a3b, .36f));
                    Beams(v, 7, .63f);
                    break;
                default:
                    Veil(Rgb(0x0f103e, .62f), Rgb(0x281553, .62f), Rgb(0x140f38, .96f));
                    Dust(v, 23, 0, 2400);
                    break;
            }
        }

        // 第 1、6 天选中的应援色。
        Color Tone => m_look == Look.Concert ? m_concert.Tones[m_concert.Pick] : m_encore.Tones[m_encore.Pick];
        Color Light => m_look == Look.Concert ? m_concert.Lights[m_concert.Pick] : m_encore.Lights[m_encore.Pick];

        // 设计宽度里的横坐标，屏幕更宽时向两侧散开。
        float Across(float x) => 540 + (x - 540) * (rectTransform.rect.width / 1080);

        // 中心亮、外圈很淡的辉光：到半径 0.28 处已减半，大片叠在人物上也不发灰。
        // flat 是上下压扁的比例，画脚下的影子用。
        static void Aura(VertexHelper v, float x, float y, float r, Color c, int sides, float flat = 1)
        {
            int n = v.currentVertCount;
            Color knee = Alpha(c, .48f * c.a), rim = Alpha(c, 0);
            var circle = Circle(sides);
            Vertex(v, x, y, c);
            for (int i = 0; i <= sides; i++)
            {
                float dx = r * circle[i].x, dy = flat * r * circle[i].y;
                Vertex(v, x + .28f * dx, y + .28f * dy, knee);
                Vertex(v, x + dx, y + dy, rim);
                if (i == 0) continue;
                int last = n + 2 * i - 1;
                v.AddTriangle(n, last, last + 2);
                v.AddTriangle(last, last + 1, last + 2);
                v.AddTriangle(last + 2, last + 1, last + 3);
            }
        }

        void Beams(VertexHelper v, int count, float alpha)
        {
            for (int i = 0; i < count; i++)
            {
                float x = Across(30 + 1020f * i / (count - 1)), y = 105 + 100 * Mathf.Cos(i);
                float end = Across(540 + 770 * Mathf.Sin(m_time * 2.1f + i * 2.8f));
                var color = i % 3 == 0 ? Light : Tone;
                // 沿光束先快后慢地淡出，转折在 0.65 处。
                float bendX = Mathf.Lerp(x, end, .65f), bendY = Mathf.Lerp(y, 1800, .65f), bend = Mathf.Lerp(12, 279, .65f);
                Band(v, x, y, bendX, bendY, 12, bend, Alpha(color, .85f * alpha), Alpha(color, .19f * alpha));
                Band(v, bendX, bendY, end, 1800, bend, 279, Alpha(color, .19f * alpha), Alpha(color, 0));
                Glow(v, x, y, 86, Alpha(color, alpha));
            }
        }

        const int ZONE_LAMPS = 190;

        // 三段灯海的位置和辉光的六边形每帧不变，先算好，点亮时不重复求三角函数。
        static readonly Vector2[] s_sea = Sea();
        static readonly Vector2[] s_hexagon = { new(1, 0), new(.5f, .866f), new(-.5f, .866f), new(-1, 0), new(-.5f, -.866f), new(.5f, -.866f) };

        static Vector2[] Sea()
        {
            var lamps = new Vector2[ZONES * ZONE_LAMPS];
            for (int n = 0; n < lamps.Length; n++)
            {
                int zone = n / ZONE_LAMPS, i = n % ZONE_LAMPS + 1;
                float x = Scatter(i + zone * 45) * 1150 - 35, bow = (x - 540) / 550;
                lamps[n] = new Vector2(x, 2000 - 246 * zone + Scatter(i * 5) * 233 - 116 * bow * bow);
            }
            return lamps;
        }

        // 三段灯海越远越高越小；没亮的是小白点。
        void LightSea(VertexHelper v)
        {
            Color off = Rgb(0xffffff, .29f), tone = Tone, light = Light, rim = Alpha(tone, 0);
            float spread = rectTransform.rect.width / 1080;
            for (int zone = 0; zone < ZONES; zone++)
            {
                float lit = Ease(zone * ZONE_DELAY, zone * ZONE_DELAY + .65f, m_encore.Age), r = 11 - 3 * zone, glow = 2.1f * r;
                for (int i = 0; i < ZONE_LAMPS; i++)
                {
                    var p = s_sea[zone * ZONE_LAMPS + i];
                    float x = 540 + (p.x - 540) * spread, y = p.y;
                    if (lit <= 0)
                    {
                        Band(v, x, y, x, y + 5, 2, 2, off, off);
                        continue;
                    }
                    int n = v.currentVertCount;
                    tone.a = (.73f + .24f * Mathf.Sin(4 * m_time + i)) * lit;
                    Vertex(v, x, y, tone);
                    for (int side = 0; side < 6; side++)
                    {
                        Vertex(v, x + glow * s_hexagon[side].x, y + glow * s_hexagon[side].y, rim);
                        v.AddTriangle(n, n + 1 + side, n + 1 + (side + 1) % 6);
                    }
                    Band(v, x, y - r, x, y + .75f * r, r / 4, r / 4, light, light);
                }
            }
        }

        // 前排观众挥动的荧光棒，后面垫一层散开的光点。第 1 天每七根有一根淡紫的。
        void LightSticks(VertexHelper v, float amount)
        {
            for (int i = 0; i < 57; i++)
            {
                float k = Scatter(i + 19), y = 1710 + k * 360 + 23 * Mathf.Sin(3 * m_time + i);
                Glow(v, Across(Scatter(i + 838) * 1100), y, 12 + 24 * k,
                    Alpha(i % 3 == 0 ? Light : Tone, amount * (.45f + .25f * Mathf.Sin(i + 4 * m_time))));
            }
            Shade(v, 1760, 2080, Rgb(0x1c1446, 0), Rgb(0x1d1142, .6f * amount));
            Shade(v, 2080, 2400, Rgb(0x1d1142, .6f * amount), Rgb(0x100931, amount));
            for (int i = 1; i <= 97; i++)
            {
                float k = i / 97f, x = Across(Scatter(i + 100) * 1170 - 40), y = 1880 + k * 580 + 90 * Mathf.Sin(4 * i), r = 33 + 94 * k;
                float lean = .44f * Mathf.Sin(4 * m_time + i * .11f) + .15f * Mathf.Cos(i), sin = Mathf.Sin(lean), cos = Mathf.Cos(lean);
                float alpha = amount * (.65f + .34f * k);
                var color = Alpha(m_look == Look.Concert && i % 7 == 0 ? Rgb(0xf5cfff) : i % 3 == 0 ? Light : Tone, alpha);
                Aura(v, x + r * .5f * sin, y - r * .5f * cos, .75f * r, Alpha(color, .88f * alpha), 8);
                Stick(0, 1, .092f, color);
                Stick(.11f, .91f, .047f, Rgb(0xfffbff, .68f * alpha));

                // 荧光棒上从 from 到 to 的一段，half 是半宽，都按棒长算。
                void Stick(float from, float to, float half, Color c)
                {
                    int n = v.currentVertCount;
                    Vector2 low = new(x + from * r * sin, y - from * r * cos), high = new(x + to * r * sin, y - to * r * cos);
                    Vector2 side = new(half * r * cos, half * r * sin);
                    Vertex(v, low.x - side.x, low.y - side.y, c);
                    Vertex(v, low.x + side.x, low.y + side.y, c);
                    Vertex(v, high.x + side.x, high.y + side.y, c);
                    Vertex(v, high.x - side.x, high.y - side.y, c);
                    v.AddTriangle(n, n + 1, n + 2);
                    v.AddTriangle(n, n + 2, n + 3);
                }
            }
        }

        static readonly Color[] s_confetti = { Rgb(0xffdf85), Rgb(0xffa1db), Rgb(0xffeab7), Rgb(0xc5a4ff), Rgb(0xadf3ff) };

        void Confetti(VertexHelper v, float t, int count)
        {
            if (t <= 0) return;
            for (int i = 1; i <= count; i++)
            {
                float fall = t * (.25f + .22f * Scatter(i + 365)) + Scatter(i) * .7f - .68f;
                if (fall < 0 || fall > 1) continue;
                float x = Across(Scatter(i + 3) * 1170 - 50 + 85 * Mathf.Sin(7 * fall + i)), y = 2400 * fall;
                float size = .5f + Scatter(i + 9), turn = 3 * t + i, cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
                // 纸片翻转时变窄。
                Vector2 wide = new Vector2(cos, sin) * (5 * size * Mathf.Cos(i + 6 * t)), tall = new Vector2(-sin, cos) * (13 * size);
                var color = Alpha(s_confetti[i % s_confetti.Length], (1 - fall) * 6);
                int n = v.currentVertCount;
                Vertex(v, x - wide.x - tall.x, y - wide.y - tall.y, color);
                Vertex(v, x + wide.x - tall.x, y + wide.y - tall.y, color);
                Vertex(v, x + wide.x + tall.x, y + wide.y + tall.y, color);
                Vertex(v, x - wide.x + tall.x, y - wide.y + tall.y, color);
                v.AddTriangle(n, n + 1, n + 2);
                v.AddTriangle(n, n + 2, n + 3);
            }
        }

        void Beats(VertexHelper v)
        {
            var row = m_encore.Row;
            float k = row.Scale;
            for (int i = 0; i < row.Count; i++)
            {
                float x = row.X(i);
                bool done = i < m_encore.Beat, on = i == m_encore.Beat;
                if (on)
                {
                    float r = (151 - 49 * m_encore.Phase) * k;
                    Glow(v, x, BEAT_Y, 185 * k, Rgb(0xffe269, .84f), false, 32);
                    Ring(v, x, BEAT_Y, 2 * r, 2 * r, r, 6 * k, Rgb(0xfff4ac));
                }
                var top = on ? Rgb(0xfff4a3) : done ? Rgb(0x8354b8) : Rgb(0x291634, .67f);
                Round(v, x, BEAT_Y, 198 * k, 198 * k, 99 * k, top, on ? Rgb(0xf69263) : top);
                Ring(v, x, BEAT_Y, 198 * k, 198 * k, 99 * k, 6 * k, on || done ? Rgb(0xfff3d5) : Rgb(0xd3bbde));
                if (done) Tick(v, x, BEAT_Y - 30 * k, .62f * k, Color.white);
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
            var row = m_encore.Row;
            float k = row.Scale;
            for (int i = 0; i < row.Count; i++)
            {
                float x = row.X(i);
                bool on = i == m_encore.Pick;
                Color tone = m_encore.Tones[i], light = m_encore.Lights[i];
                Glow(v, x, BALL_Y, 161 * k, Alpha(tone, on ? 1 : .58f), false, 32);
                Round(v, x, BALL_Y, 160 * k, 160 * k, 80 * k, light, m_encore.Deeps[i], tone);
                Ring(v, x, BALL_Y, 160 * k, 160 * k, 80 * k, (on ? 10 : 3) * k, Rgb(0xfffafa));
                if (!on)
                {
                    Spark(v, x - 14 * k, BALL_Y - 21 * k, .7f * k, .9f);
                    continue;
                }
                Ring(v, x, BALL_Y, 192 * k, 192 * k, 96 * k, 5 * k, light);
                Tick(v, x, BALL_Y + 2 * k, 1.2f * k, m_encore.Deeps[i]);
                Tick(v, x, BALL_Y + 2 * k, k, Color.white);
            }
        }
    }
}
