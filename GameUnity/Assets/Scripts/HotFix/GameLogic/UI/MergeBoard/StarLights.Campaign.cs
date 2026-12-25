using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 4 天品牌快闪：片名、对白、试色、试香、喷雾和取景。坐标和颜色取自策划版 index.html 里第 4 天的演出脚本，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>第 4 天一帧画面里由日程窗口决定的部分。</summary>
        internal struct CampaignFrame
        {
            public Stage Stage;
            /// <summary>当前镜头的秒数。</summary>
            public float Age;
            /// <summary>色球、喷头光圈的不透明度。</summary>
            public float Panel;
            /// <summary>选中的色号，和换色时色球一胀的程度。</summary>
            public int Pick;
            public float Pulse;
            /// <summary>三个色球各自的上、中、下三段渐变。</summary>
            public Color[] Tops, Middles, Bottoms;
            /// <summary>抹唇色的闪星：位置、大小和不透明度，跟着镜面缩放。</summary>
            public Vector2 Brush;
            public float BrushSize, BrushAlpha;
            /// <summary>取景框的缩放。</summary>
            public float Viewfinder;
            /// <summary>取景背景的三段渐变。</summary>
            public Color Top, Middle, Bottom;
            public StarShowSettings.Launch Style;
        }

        internal const float SHADE_GAP = 288, SHADE_Y = 1742, SHUTTER_Y = 1761, PHOTO_Y = 1010;
        // 喷口和喷头光圈的中心。
        static readonly Vector2 s_nozzle = new(443, 993), s_pump = new(498, 987);

        CampaignFrame m_campaign;

        /// <summary><paramref name="front"/> 为假时画照片后面的一层，只有取景用。</summary>
        internal void Campaign(in CampaignFrame frame, float clock, bool front)
        {
            m_look = Look.Campaign;
            m_campaign = frame;
            m_time = clock;
            m_front = front;
            SetVerticesDirty();
        }

        void Campaign(VertexHelper v)
        {
            switch (m_campaign.Stage)
            {
                case Stage.Reveal: PopUpShop(v); break;
                case Stage.Fitting: Fitting(v); break;
                case Stage.Bottle:
                case Stage.Mist: Perfume(v); break;
                case Stage.Campaign:
                    if (m_front) CampaignFront(v);
                    else
                    {
                        Backdrop(v, m_campaign.Top, m_campaign.Middle, m_campaign.Bottom);
                        WindowLight(v);
                        Floating(v);
                    }
                    break;
            }
        }

        // 左上角缓缓移动的暖光。
        void WindowLight(VertexHelper v) =>
            Aura(v, 64 + 58 * Mathf.Sin(m_time), 59, 657, Rgb(0xffc777, .42f + .12f * Mathf.Sin(2.2f * m_time)), 32);

        // 快闪店从青绿的暗场亮起来，顶上五盏灯依次一闪。
        void PopUpShop(VertexHelper v)
        {
            var style = m_campaign.Style;
            float age = m_campaign.Age;
            var dark = Rgb(0x123c43, .52f * (1 - style.Dark.Smooth(age)));
            if (dark.a > 0) Shade(v, 0, 2400, dark, dark);
            for (int i = 0; i < 5; i++)
            {
                float lit = Mathf.Sin(Mathf.PI * style.Lamp.Linear(age - style.LampStep * i));
                if (lit > 0) Aura(v, 110 + 214 * i, 91 + 70 * Mathf.Sin(i), 268, Rgb(0xfff0b6, lit), 32);
            }
            WindowLight(v);
            Floating(v);
            DrawBubbles(v);
            Spark(v, 602, 1613, 1, .6f + .3f * Mathf.Sin(4 * m_time), m_time, WIDE_WAIST);
        }

        void Fitting(VertexHelper v)
        {
            Shade(v, 0, 343, Rgb(0x3f2c39, .533f), Rgb(0x381a22, 0));
            Shade(v, 1440, 1920, Rgb(0x2e1625, 0), Rgb(0x291426, .573f));
            Shade(v, 1920, 2400, Rgb(0x291426, .573f), Rgb(0x211527, .929f));
            if (m_campaign.BrushAlpha > 0)
                WhiteSpark(v, m_campaign.Brush.x, m_campaign.Brush.y, m_campaign.BrushSize, m_campaign.BrushAlpha, m_time);
            float alpha = m_campaign.Panel;
            for (int i = 0; i < m_campaign.Tops.Length && alpha > 0; i++)
            {
                float x = 540 + (i - 1) * SHADE_GAP;
                bool on = i == m_campaign.Pick;
                float k = on ? 1.09f + .04f * m_campaign.Pulse : 1;
                if (on) Aura(v, x, SHADE_Y, 136 * k, Rgb(0xffe49e, .6f * alpha), 32);
                var plate = on ? Rgb(0xfff1bc, alpha) : Rgb(0xffffff, .325f * alpha);
                Round(v, x, SHADE_Y, 166 * k, 166 * k, 83 * k, plate, plate);
                Ring(v, x, SHADE_Y, 166 * k, 166 * k, 83 * k, 4 * k, on ? Rgb(0xfffbe2, alpha) : Rgb(0xffffff, .6f * alpha));
                Swatch(v, x, SHADE_Y, 142 * k, Alpha(m_campaign.Tops[i], alpha), Alpha(m_campaign.Middles[i], alpha), Alpha(m_campaign.Bottoms[i], alpha),
                    Rgb(0xfff8db, .678f * alpha), 3 * k);
                Oval(v, x - 22 * k, SHADE_Y - 33 * k, 29 * k, 10 * k, -.48f, Rgb(0xffffff, .376f * alpha));
                if (on)
                    Check(v, x, SHADE_Y, new Vector2(-26, 7) * k, new Vector2(-4, 27) * k, new Vector2(30, -15) * k, 4.5f * k, Rgb(0xfffbe6, alpha));
            }
            Spark(v, 943, 958, 1.18f, Mathf.Max(0, .47f + .5f * Mathf.Sin(3 * m_time)), m_time, WIDE_WAIST);
        }

        void Perfume(VertexHelper v)
        {
            WindowLight(v);
            Floating(v);
            if (m_campaign.Panel > 0) PumpHalo(v);
            Spark(v, 712, 1281, .95f, .57f + .39f * Mathf.Cos(4 * m_time), m_time, WIDE_WAIST);
            if (m_campaign.Stage == Stage.Mist) Spray(v, m_campaign.Age);
        }

        // 喷头两圈往外散的光。
        void PumpHalo(VertexHelper v)
        {
            for (int n = 0; n < 2; n++)
            {
                float u = Mathf.Repeat(.86f * m_time + .5f * n, 1), size = 2 * (103 + 106 * u), alpha = (1 - u) * m_campaign.Panel;
                Ring(v, s_pump.x, s_pump.y, size, size, .5f * size, 6, Rgb(0xfffacd, alpha));
                Color soft = Rgb(0xffecb5, .4f * alpha), rim = Alpha(soft, 0);
                Hoop(v, s_pump.y, size, size, .5f * size, 14, 3, rim, soft, s_pump.x);
                Hoop(v, s_pump.y, size, size, .5f * size, -3, -14, soft, rim, s_pump.x);
            }
        }

        // 香雾从喷口往左上散开，最后铺满全屏。位置和大小由序号定，每次喷都一样。策划版是滤色叠加，这里颜色都调浅一些，叠在青绿的墙上才一样白。
        void Spray(VertexHelper v, float t)
        {
            Color cool = Rgb(0xdcfcff), warm = Rgb(0xffebe2);
            float flash = .85f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / .43f));
            if (flash > 0) Aura(v, s_nozzle.x, s_nozzle.y, 190, Rgb(0xe6fffd, flash), 32);
            for (int i = 0; i < 94; i++)
            {
                float u = Mathf.Clamp01((t - .4f * Strew(i + 3)) / 1.42f);
                if (u <= 0) continue;
                float z = 1 - (1 - u) * (1 - u), slant = -.99f + (Strew(i + 62) - .5f) * 1.64f;
                float x = s_nozzle.x + z * (790 * slant + (Strew(i + 811) - .5f) * 1680 * u + 920 * u * u);
                float y = s_nozzle.y - 640 * z + u * u * 1850 * (Strew(i + 101) - .36f);
                Aura(v, x, y, 58 + 558 * u, Alpha(i % 4 == 0 ? warm : cool, Mathf.Min(.22f, .7f * u) * (.68f + .32f * Strew(i))), 24);
            }
            for (int i = 0; i < 475; i++)
            {
                float u = (t - .41f * Strew(i + 105)) / 1.25f;
                if (u is < 0 or > 1) continue;
                float z = 1 - Mathf.Pow(1 - u, 3), angle = 1.05f * Strew(i + 80) - .08f, reach = 140 + 1020 * Strew(i + 200);
                float x = s_nozzle.x - z * Mathf.Cos(angle) * reach + u * u * 820 * (.52f + Strew(i + 441));
                float y = s_nozzle.y - z * Mathf.Sin(angle) * reach + u * u * (Strew(i + 330) - .48f) * 730;
                Aura(v, x, y, 2.3f * (5 * Strew(i + 140) + 1.6f), Rgb(i % 3 == 0 ? 0xfff1db : 0xe4ffff, .96f * Mathf.Min(1, 2 - 2 * u)), 6);
            }
            var style = m_campaign.Style;
            for (int i = 1; i <= style.StarCount; i++)
            {
                float z = style.Stars.Linear(t + .19f * Strew(i));
                if (z is <= 0 or >= 1) continue;
                WhiteSpark(v, Mathf.Lerp(s_nozzle.x, 1080 * Strew(i + 37), z), Mathf.Lerp(s_nozzle.y, 2060 * Strew(i + 110), z),
                    .58f + .92f * Strew(i), Mathf.Sin(Mathf.PI * z), m_time + i);
            }
            // 最后盖上的奶白是镜头的淡出，在 StarShowSettings。
            var fog = Rgb(0xedffff, .72f * style.Fog.Smooth(t));
            Shade(v, 0, 2400, fog, fog);
        }

        // 与 Scatter 同一条式子，用双精度算才和策划版落在同样的位置：序号大时单精度的正弦差得很远。
        static float Strew(int i)
        {
            double wave = System.Math.Sin(i * 345.618 + 15) * 4528.14;
            return (float)(wave - System.Math.Floor(wave));
        }

        // 香雾里的星光和抹唇色的闪星比别处的白，角短一些。
        static void WhiteSpark(VertexHelper v, float x, float y, float size, float alpha, float angle)
        {
            Aura(v, x, y, 28 * size, Rgb(0xfffae0, .6f * alpha), 16);
            var core = Rgb(0xffffff, alpha);
            Vector2 arm = 18 * size * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), waist = WIDE_WAIST * size * new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));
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

        void CampaignFront(VertexHelper v)
        {
            float zoom = m_campaign.Viewfinder;
            var cream = Rgb(0xfff9e2);
            Vector2 At(float x, float y) => new(540 + x * zoom, PHOTO_Y + y * zoom);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int end = -1; end <= 1; end += 2)
                {
                    var corner = At(470 * side, 470 * end);
                    Line(v, At(470 * side, 380 * end), corner, 3.5f * zoom, cream);
                    Line(v, corner, At(380 * side, 470 * end), 3.5f * zoom, cream);
                }
            }
            Spark(v, 938, 858, 1.3f, .57f + .42f * Mathf.Sin(4 * m_time), m_time, WIDE_WAIST);
            Round(v, 540, SHUTTER_Y, 146, 146, 73, Rgb(0x204547, .467f), Rgb(0x204547, .467f));
            Ring(v, 540, SHUTTER_Y, 146, 146, 73, 6, Color.white);
            Round(v, 540, SHUTTER_Y, 110, 110, 55, Color.white, Color.white);
        }
    }
}
