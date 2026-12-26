using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 1 天首演：后台、选色、点亮、登台到取景。坐标和颜色取自策划版 index.html 里的首演脚本，单位是 1080 × 2400 设计坐标；时刻和移动多少在 StarShowSettings。
    public sealed partial class StarLights
    {
        /// <summary>首演一帧画面里由日程窗口决定的部分。</summary>
        internal struct ConcertFrame
        {
            public Stage Stage;
            /// <summary>当前镜头的秒数，和从点亮算起的秒数。</summary>
            public float Age, Show;
            /// <summary>道具底框、色球、场次两侧的星星和取景框的不透明度。</summary>
            public float Panel;
            /// <summary>换色以后过了多少秒，看台灯从中间向两边铺开。</summary>
            public float Spread;
            /// <summary>按下快门以后过了多少秒，没按时为负。</summary>
            public float Shut;
            public int Pick;
            public Color[] Tones, Lights, Deeps;
            /// <summary>盖在虚化背景上的三段渐变，后台用。</summary>
            public Color Top, Middle, Bottom;
            /// <summary>后台的道具和选色的色球各自怎么排。</summary>
            public StarRow Looks, Swatches;
            /// <summary>已经飘了多少秒的彩带和片数。</summary>
            public float ConfettiTime;
            public int Confetti;
            public StarShowSettings.Concert Style;
        }

        internal const float LOOK_Y = 1843, LOOK_SCALE = .92f, LOOK_FRAME = 136, SWATCH_Y = 1722, SWATCH_GAP = 300;

        ConcertFrame m_concert;

        /// <summary><paramref name="front"/> 为假时画人物身后的一层，选色和点亮时它跟着后台原画一起缩放。</summary>
        internal void Concert(in ConcertFrame frame, float clock, bool front)
        {
            m_look = Look.Concert;
            m_concert = frame;
            m_time = clock;
            m_front = front;
            SetVerticesDirty();
        }

        void Concert(VertexHelper v)
        {
            if (m_concert.Tones == null) return;
            if (m_front) ConcertFront(v);
            else ConcertBack(v);
        }

        void ConcertBack(VertexHelper v)
        {
            float show = m_concert.Show;
            switch (m_concert.Stage)
            {
                case Stage.Backstage:
                    Backdrop(v, m_concert.Top, m_concert.Middle, m_concert.Bottom);
                    break;
                case Stage.Choose:
                case Stage.Ignite:
                    Wings(v);
                    break;
                case Stage.Intro:
                    Arena(v, show);
                    foreach (int i in s_entrance)
                    {
                        var (foot, size, shown) = Member(m_concert.Style, i, show);
                        if (shown <= 0) continue;
                        Aura(v, foot.x, foot.y - 20 * size, 280 * size, Rgb(0xc495fd, .45f * shown), 24);
                        Aura(v, foot.x, foot.y, 262 * size, Rgb(0x24144c, .9f * shown), 24, .16f);
                    }
                    break;
                case Stage.Solo:
                case Stage.Duet:
                case Stage.Live:
                    Arena(v, show);
                    break;
                case Stage.Camera:
                    Arena(v, 7.4f + .22f * m_time);
                    var wine = Rgb(0x492055, .32f);
                    Shade(v, 0, 2400, wine, wine);
                    break;
            }
        }

        void ConcertFront(VertexHelper v)
        {
            float show = m_concert.Show, age = m_concert.Age;
            var style = m_concert.Style;
            switch (m_concert.Stage)
            {
                case Stage.Backstage: Backstage(v); break;
                case Stage.Choose: Swatches(v); break;
                case Stage.Ignite:
                    Swatches(v);
                    float burst = style.BurstOut.Out(age);
                    if (s_burst.Length != style.Burst) s_burst = Scattered(style.Burst);
                    for (int i = 0; i < s_burst.Length; i++)
                    {
                        var star = s_burst[i];
                        Spark(v, 540 + burst * star.x, 558 + burst * star.y + 448 * burst, star.z, 1 - .7f * burst, m_time + i);
                    }
                    Aura(v, 540, 605, 1133 * burst, Alpha(Tone, .64f * burst), 32);
                    break;
                case Stage.Intro:
                    float headline = m_concert.Panel;
                    Spark(v, 264.5f, 215.4f, 1.18f, headline, m_time);
                    Spark(v, 815.5f, 239.7f, .84f, headline, -m_time);
                    Aura(v, 550, 420, 465, Rgb(0xe6feff, .9f * Mathf.Sin(Mathf.PI * style.Glare.Linear(show))), 32);
                    LightSticks(v, 1);
                    break;
                case Stage.Solo:
                    Shade(v, 1780, 2400, Rgb(0x241738, 0), Rgb(0x130b36, .686f));
                    Spark(v, 303 + style.SoloSparkMove * style.SoloSpark.Smooth(age), 1151, 1.14f, .95f, m_time);
                    Floating(v);
                    LightSticks(v, .66f);
                    break;
                case Stage.Duet:
                    Aura(v, 64, 1435, 495, Alpha(Tone, .3f), 32);
                    Floating(v);
                    LightSticks(v, .61f);
                    break;
                case Stage.Live:
                    Aura(v, 45, 1180, 391, Alpha(Tone, .36f), 32);
                    Aura(v, 1002, 1468, 370, Alpha(Light, .27f), 32);
                    Spark(v, 477, 1001, 1, .68f, m_time);
                    LightSticks(v, 1);
                    Confetti(v, m_concert.ConfettiTime, m_concert.Confetti);
                    break;
                case Stage.Camera: Viewfinding(v); break;
                default:
                    // 相册页面。
                    var night = new Color(.085f, .035f, .19f, 1);
                    Shade(v, 1410, 2400, Alpha(night, 0), night);
                    Floating(v);
                    break;
            }
        }

        // 虚化背景上的三段渐变和左上的暖光，后台和前四天的结算共用。
        void Backdrop(VertexHelper v, Color top, Color middle, Color bottom)
        {
            Shade(v, 0, 1200, top, middle);
            Shade(v, 1200, 2400, middle, bottom);
            Aura(v, 120, 574, 613, Rgb(0xffcd8b, .44f), 32);
        }

        void Backstage(VertexHelper v)
        {
            Shade(v, 477, 637, Rgb(0x211027, .933f), Rgb(0x2d1123, 0));
            Shade(v, 1635, 1864, Rgb(0x25132a, 0), Rgb(0x190e2a));
            Shade(v, 1863, 2400, Rgb(0x190e2a), Rgb(0x1a0e2a, .58f));
            Shade(v, 0, 478, Rgb(0x131026, .67f), Rgb(0x211027, .933f));
            var row = m_concert.Looks;
            float alpha = .95f * m_concert.Panel, side = LOOK_FRAME * LOOK_SCALE * row.Scale, corner = 33 * row.Scale;
            for (int i = 0; i < row.Count; i++)
            {
                float x = row.X(i);
                Round(v, x, LOOK_Y, side, side, corner, Rgb(0xfff7ed, alpha), Rgb(0xfff7ed, alpha));
                Ring(v, x, LOOK_Y, side, side, corner, 4 * LOOK_SCALE * row.Scale, Rgb(0xffe9ad, alpha));
            }
            Floating(v);
            Aura(v, 275, 628, 378, Rgb(0xffc789, .23f), 32);
        }

        // 星光散开到头时离中心多远（x 和 y），z 是大小。
        static Vector3[] s_burst = { };

        static Vector3[] Scattered(int count)
        {
            var stars = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float angle = Scatter(i) * 2 * Mathf.PI, reach = 200 + 800 * Scatter(i + 45);
                stars[i] = new Vector3(reach * Mathf.Cos(angle), reach * Mathf.Sin(angle), .22f + Scatter(i + 56));
            }
            return stars;
        }

        /// <summary>一盏看台灯每帧不变的部分。</summary>
        struct Lamp
        {
            public float X, Y;
            /// <summary>离画面中线多远，0～1。</summary>
            public float Far;
            /// <summary>辉光的半径和灯芯的高度，闪的时候再大一些。</summary>
            public float Radius, Tall;
            /// <summary>闪烁的先后。</summary>
            public int Phase;
        }

        // 看台灯的位置和大小先算好，每帧只算明暗。盏数在 StarShowSettings 里改了才重算。
        static Lamp[] s_lamps;
        static int s_lampCount = -1;

        static Lamp[] Lamps(int count)
        {
            if (s_lampCount == count) return s_lamps;
            var lamps = new List<Lamp>(count);
            for (int i = 0; i < count; i++)
            {
                float across = Scatter(19 + i), x = 40 + 1000 * across, bow = across - .5f;
                float y = 758 + 161 * (i % 3) - 291 * bow * bow + 69 * Scatter(i + 176);
                // 让开人物。
                if (y > 958 && x > 759 && x < 916 || y > 1007 && x > 210 && x < 689) continue;
                lamps.Add(new Lamp { X = x, Y = y, Far = Mathf.Abs(2 * across - 1), Radius = 8 + 6 * Scatter(i + 8), Tall = 4 + 5 * Scatter(i), Phase = i });
            }
            s_lampCount = count;
            return s_lamps = lamps.ToArray();
        }

        // 看台灯和星星周围的光。选色后灯光从中间向两边铺开，点亮时再从中间向两边闪一次。
        void Wings(VertexHelper v)
        {
            bool lit = m_concert.Stage == Stage.Ignite;
            var style = m_concert.Style;
            Color tone = Tone, light = Light, white = Color.white, knee = tone, rim = Alpha(tone, 0);
            var circle = Circle(6);
            foreach (var lamp in Lamps(style.Lamps))
            {
                float x = lamp.X, y = lamp.Y, spread = style.Recolor.Smooth(m_concert.Spread - style.RecolorDelay * lamp.Far);
                float hit = lit ? style.Blink.Smooth(m_concert.Age - style.BlinkDelay * lamp.Far) : 0;
                float shine = (.37f + .29f * Mathf.Sin(3 * m_time + lamp.Phase)) * (.22f + .78f * spread) + .48f * hit;
                // 和 Aura 一样的辉光，六边形。
                float r = lamp.Radius + 10 * hit;
                tone.a = Mathf.Clamp01(shine);
                knee.a = .48f * tone.a;
                int n = v.currentVertCount;
                Vertex(v, x, y, tone);
                for (int side = 0; side < 6; side++)
                {
                    float dx = r * circle[side].x, dy = r * circle[side].y;
                    Vertex(v, x + .28f * dx, y + .28f * dy, knee);
                    Vertex(v, x + dx, y + dy, rim);
                    int near = n + 1 + 2 * side, next = n + 1 + 2 * ((side + 1) % 6);
                    v.AddTriangle(n, near, next);
                    v.AddTriangle(near, near + 1, next);
                    v.AddTriangle(next, near + 1, next + 1);
                }
                float half = 1.35f + hit;
                var core = Alpha(lamp.Phase % 7 == 0 ? white : light, 1.31f * shine);
                Band(v, x + half, y, x + half, y + lamp.Tall + 6 * hit, half, half, core, core);
            }
            float beat = .5f + .5f * Mathf.Cos(4 * m_time), push = lit ? style.Push.Smooth(m_concert.Age) : 0;
            Gleam(v, 539.4f, 548.4f, 357, .5f + .22f * beat + .28f * push);
            Aura(v, 540, 609, 323, Alpha(Tone, .19f + .24f * beat), 32);
            Spark(v, 545, 412, 1.21f, .84f, m_time);
            Spark(v, 650, 647, .68f, beat + .21f, m_time);
        }

        // 从中心往外：白、浅色、应援色、透明。
        void Gleam(VertexHelper v, float x, float y, float radius, float alpha)
        {
            const int sides = 32;
            Color light = Alpha(Light, alpha), tone = Alpha(Tone, .667f * alpha), rim = Alpha(tone, 0);
            var circle = Circle(sides);
            int first = v.currentVertCount;
            Vertex(v, x, y, Rgb(0xfffffc, alpha));
            for (int i = 0; i <= sides; i++)
            {
                float dx = radius * circle[i].x, dy = radius * circle[i].y;
                Vertex(v, x + .22f * dx, y + .22f * dy, light);
                Vertex(v, x + .48f * dx, y + .48f * dy, tone);
                Vertex(v, x + dx, y + dy, rim);
                if (i == 0) continue;
                int now = first + 1 + 3 * i, last = now - 3;
                v.AddTriangle(first, last, now);
                for (int ring = 0; ring < 2; ring++)
                {
                    v.AddTriangle(last + ring, last + ring + 1, now + ring);
                    v.AddTriangle(now + ring, last + ring + 1, now + ring + 1);
                }
            }
        }

        void Swatches(VertexHelper v)
        {
            float alpha = m_concert.Panel;
            if (alpha <= 0) return;
            Shade(v, 0, 360, Rgb(0x0c0b2e, .745f * alpha), Rgb(0x0c0b2e, 0));
            Shade(v, 1520, 1960, Rgb(0x0c0622, 0), Rgb(0x130d32, .863f * alpha));
            Shade(v, 1960, 2400, Rgb(0x130d32, .863f * alpha), Rgb(0x0e0c22, .925f * alpha));
            var row = m_concert.Swatches;
            for (int i = 0; i < row.Count; i++)
            {
                float x = row.X(i);
                bool on = i == m_concert.Pick;
                float scale = (on ? 1.085f : 1) * row.Scale;
                if (on) Aura(v, x, SWATCH_Y, 176 * scale, Alpha(Tone, .88f * alpha), 32);
                Swatch(v, x, SWATCH_Y, 162 * scale, Alpha(m_concert.Lights[i], alpha), Alpha(m_concert.Tones[i], alpha), Alpha(m_concert.Deeps[i], alpha),
                    on ? Rgb(0xfffdeb, alpha) : Rgb(0xeee5ff, .74f * alpha), (on ? 8 : 4) * scale);
                Oval(v, x - 18 * scale, SWATCH_Y - 45 * scale, 38 * scale, 13 * scale, -.31f, Rgb(0xffffff, .384f * alpha));
                if (on) Check(v, x, SWATCH_Y, new Vector2(-26, 5) * scale, new Vector2(-5, 26) * scale, new Vector2(30, -17) * scale, 5 * scale, Rgb(0xffffff, alpha));
            }
        }

        /// <summary>选色的色球：由上到下亮、中、深三段渐变，加一圈描边。</summary>
        static void Swatch(VertexHelper v, float x, float y, float size, Color top, Color middle, Color bottom, Color rim, float thick)
        {
            Round(v, x, y, size, size, size * .5f, top, bottom, middle);
            Ring(v, x, y, size, size, size * .5f, thick, rim);
        }

        /// <summary>斜放的椭圆高光，<paramref name="angle"/> 是顺时针的弧度。</summary>
        static void Oval(VertexHelper v, float x, float y, float wide, float tall, float angle, Color color)
        {
            const int sides = 24;
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            var circle = Circle(sides);
            int first = v.currentVertCount;
            Vertex(v, x, y, color);
            for (int i = 0; i <= sides; i++)
            {
                float dx = wide * circle[i].x, dy = tall * circle[i].y;
                Vertex(v, x + dx * cos - dy * sin, y + dx * sin + dy * cos, color);
                if (i > 0) v.AddTriangle(first, first + i, first + i + 1);
            }
        }

        /// <summary>选中的勾，三个点相对 (<paramref name="x"/>, <paramref name="y"/>)，圆头。</summary>
        static void Check(VertexHelper v, float x, float y, Vector2 from, Vector2 corner, Vector2 to, float radius, Color color)
        {
            var center = new Vector2(x, y);
            Line(v, center + from, center + corner, radius, color);
            Line(v, center + corner, center + to, radius, color);
        }

        // 登台的次序：左、右、主唱。
        static readonly int[] s_entrance = { 0, 2, 1 };

        /// <summary>登台时第 <paramref name="i"/> 人（从左到右）脚底的位置、相对原大的倍数和淡入进度，<paramref name="show"/> 从点亮算起。</summary>
        internal static (Vector2 Foot, float Size, float Shown) Member(StarShowSettings.Concert style, int i, float show)
        {
            float shown = (i switch { 0 => style.LeftIn, 1 => style.LeadIn, _ => style.RightIn }).Smooth(show), away = 1 - shown;
            float size = .929f + style.EntranceSwell * style.EntranceGrow.Smooth(show);
            var foot = i switch
            {
                0 => new Vector2(-355 - style.LeftSlide * away, -32), 1 => new Vector2(0, 92), _ => new Vector2(328 + style.RightSlide * away, -34)
            };
            foot.y += style.EntranceRise * away;
            return (new Vector2(540, 1370) + size * foot, size, shown);
        }

        // 舞台：从暗场亮起来，光束、频谱条和星尘都跟着节拍。
        void Arena(VertexHelper v, float show)
        {
            float beat = Mathf.Pow(.5f + .5f * Mathf.Cos(4 * Mathf.PI * show), 5), lit = m_concert.Style.StageUp.Smooth(show);
            var dark = Rgb(0x0b072a, .76f - .6f * lit + .07f * (1 - beat));
            Shade(v, 0, 2400, dark, dark);
            Aura(v, 543, 980, 860, Alpha(Tone, .64f * lit), 32);
            Beams(v, 6, .21f + .42f * lit + .24f * beat);
            Color top = Rgb(0xffffff, .42f * lit), bottom = Alpha(Tone, .42f * lit);
            int bars = m_concert.Style.Bars;
            for (int i = 0; i < bars; i++)
            {
                float height = 50 + (90 + 100 * beat) * (.5f + .5f * Mathf.Sin(.54f * i + 7 * show)), x = Across(30.5f + 24 * i);
                Band(v, x, 1048 - height, x, 1048, 5.5f, 5.5f, top, bottom);
            }
            Dust(v, m_concert.Style.Dust, 300, 1560);
        }

        void Viewfinding(VertexHelper v)
        {
            // 合影下沿渐隐到纯深紫，灯海画在深紫上。
            Shade(v, 1450, 1772, Rgb(0x251344, 0), Rgb(0x1b0e39));
            Shade(v, 1772, 2400, Rgb(0x1b0e39), Rgb(0x1b0e39));
            LightSticks(v, .58f);
            Floating(v);
            var style = m_concert.Style;
            float alpha = m_concert.Panel, scale = m_concert.Shut < 0 ? 1 : 1 - style.ViewfinderShrink * style.Viewfinder.Smooth(m_concert.Shut);
            var white = Rgb(0xffffff, alpha);
            var center = new Vector2(540, 1058);
            for (int side = -1; side <= 1; side += 2)
                for (int end = -1; end <= 1; end += 2)
                {
                    Vector2 corner = new(476 * side, 610 * end), tall = new(476 * side, 514 * end), wide = new(380 * side, 610 * end);
                    Line(v, center + scale * tall, center + scale * corner, 3.5f, white);
                    Line(v, center + scale * corner, center + scale * wide, 3.5f, white);
                }
            Round(v, 540, 1791, 138, 138, 69, Rgb(0x181739, .533f * alpha), Rgb(0x181739, .533f * alpha));
            Ring(v, 540, 1791, 138, 138, 69, 6, white);
            Round(v, 540, 1791, 104, 104, 52, white, white);
        }
    }
}
