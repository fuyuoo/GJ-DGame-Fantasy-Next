using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 见面会的遮罩、花瓣、纪念卡和对白框。坐标、颜色取自策划版 performance.js，单位是 1080 × 2400 设计坐标。
    public sealed partial class StarLights
    {
        /// <summary>一帧画面里由日程窗口决定的部分。</summary>
        internal struct ShowFrame
        {
            public Stage Stage;
            /// <summary>顶部标题区的不透明度，演出和结算才有，相册页面为 0。</summary>
            public float Header;
            /// <summary>次按钮是文字链接时下划线的宽度，没有为 0。</summary>
            public float LinkWidth;
            /// <summary>横贯屏幕的主画面的上边和高度，递卡、训练和副歌用。</summary>
            public float Top, Height;
            /// <summary>对白框的中心高度、宽度和不透明度，宽度为 0 时没有对白。</summary>
            public float LineY, LineWidth, LineAlpha;
            /// <summary>下排按钮的底框：中心横坐标和宽度，没有为空。</summary>
            public (float X, float Width)[] Pills;
        }

        ShowFrame m_frame;

        internal void FanMeeting(in ShowFrame frame, float clock, bool front)
        {
            m_look = Look.FanMeeting;
            m_frame = frame;
            m_time = clock;
            m_front = front;
            SetVerticesDirty();
        }

        /// <summary>从 <paramref name="from"/> 到 <paramref name="to"/> 平滑地由 0 变到 1。</summary>
        internal static float Ease(float from, float to, float t) => Mathf.SmoothStep(0, 1, (t - from) / (to - from));

        static float Scatter(int i) => Mathf.Repeat(Mathf.Sin(i * 345.618f + 15) * 4528.14f, 1);
        internal static Color Rgb(int rgb, float alpha = 1) => new((rgb >> 16) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, alpha);

        void Terrace(VertexHelper v)
        {
            if (m_front) TerraceFront(v);
            else TerraceBack(v);
        }

        void TerraceBack(VertexHelper v)
        {
            switch (m_frame.Stage)
            {
                case Stage.Welcome:
                    Shade(v, 0, 2400, Rgb(0x571739, .55f), Rgb(0x571739, .55f));
                    break;
                case Stage.Sign:
                    Shade(v, 0, 2400, Rgb(0x45132e, .59f), Rgb(0x45132e, .59f));
                    Petals(v, 21);
                    Card(v);
                    break;
                default:
                    Shade(v, 0, 1200, Rgb(0x582949, .75f), Rgb(0x973952, .67f));
                    Shade(v, 1200, 2400, Rgb(0x973952, .67f), Rgb(0x431934, .96f));
                    Petals(v, 20);
                    Dust(v, 23, 0, 2400);
                    break;
            }
        }

        void TerraceFront(VertexHelper v)
        {
            if (m_frame.Stage == Stage.Welcome)
            {
                float bottom = m_frame.Top + m_frame.Height;
                Edge(v, m_frame.Top, 144, Rgb(0x611b3d, .68f), Rgb(0x611b3d, 0));
                Edge(v, bottom - 298, 298, Rgb(0x541834, 0), Rgb(0x541834, .72f));
                Borders(v, 1);
                Glow(v, 64 + 58 * Mathf.Sin(m_time), 59, 657, Rgb(0xffc777, .3f + .08f * Mathf.Sin(m_time * 2.2f)), false, 32);
                Petals(v, 17);
            }
            Header(v);
            if (m_frame.Stage == Stage.Sign) Dust(v, 18, 0, 719);
            Controls(v);
        }

        // 主画面上下各一条亮边。
        void Borders(VertexHelper v, float alpha)
        {
            var color = Rgb(0xffefcd, alpha);
            Edge(v, m_frame.Top, 5, color, color);
            Edge(v, m_frame.Top + m_frame.Height - 5, 5, color, color);
        }

        // 顶部渐隐罩和“第 N 天”两侧的装饰。
        void Header(VertexHelper v)
        {
            float alpha = m_frame.Header;
            if (alpha <= 0) return;
            Shade(v, 0, 217, Rgb(0x210d37, .73f * alpha), Rgb(0x210d37, .39f * alpha));
            Shade(v, 217, 435, Rgb(0x210d37, .39f * alpha), Rgb(0x210d37, 0));
            for (int side = -1; side <= 1; side += 2)
            {
                Band(v, 540 + side * 149, 114.5f, 540 + side * 149, 117.5f, 35, 35, Rgb(0xffdcac, .72f * alpha), Rgb(0xffdcac, .72f * alpha));
                Spark(v, 540 + side * 207, 116, .53f, alpha);
            }
        }

        // 对白框、取景框和下排按钮的底框。
        void Controls(VertexHelper v)
        {
            if (m_frame.LineWidth > 0) Speech(v, m_frame.LineY, m_frame.LineWidth, m_frame.LineAlpha);
            if (m_frame.Stage == Stage.Selfie) Viewfinder(v);
            if (m_frame.LinkWidth > 0)
                Band(v, 540, 2234, 540, 2237, m_frame.LinkWidth * .5f, m_frame.LinkWidth * .5f, Rgb(0xfff4ef), Rgb(0xfff4ef));
            if (m_frame.Pills == null) return;
            foreach (var pill in m_frame.Pills)
            {
                Round(v, pill.X, 2204, pill.Width, 112, 56, Rgb(0x28163b, .8f), Rgb(0x28163b, .8f));
                Ring(v, pill.X, 2204, pill.Width, 112, 56, 3, Rgb(0xfff1df, .79f));
            }
        }

        // 只盖主画面宽度内的一条，左右延到屏边。
        void Edge(VertexHelper v, float y, float height, Color top, Color bottom)
        {
            float half = rectTransform.rect.width * .5f;
            Band(v, 540, y, 540, y + height, half, half, top, bottom);
        }

        void Card(VertexHelper v)
        {
            static Color Paper(float y) => Color.Lerp(Rgb(0xfff9e8), Rgb(0xffead5), (y + 320) / 640);
            Round(v, 540, 1100, 1026, 702, 54, Rgb(0x310e28, .16f), Rgb(0x310e28, .16f));
            Round(v, 540, 1094, 1002, 678, 42, Rgb(0x310e28, .2f), Rgb(0x310e28, .2f));
            Round(v, 540, 1070, 982, 658, 32, Paper(-329), Paper(329));
            Ring(v, 540, 1070, 982, 658, 32, 13, Rgb(0xffaaa6));
            Ring(v, 540, 1070, 944, 616, 23, 4, Rgb(0xd59650));
            for (int row = -1; row <= 1; row += 2)
                for (int column = -1; column <= 1; column++)
                    for (int layer = 0; layer < 2; layer++)
                        for (int i = 0; i < 5; i++)
                        {
                            float a = i * Mathf.PI * .4f - Mathf.PI * .5f;
                            Glow(v, 540 + column * 445 + 13 * Mathf.Cos(a), 1070 + row * 287 + 13 * Mathf.Sin(a),
                                layer == 0 ? 14 : 10.5f, layer == 0 ? Rgb(0xfff1c0) : Rgb(0xea8394), true, 12);
                        }
        }

        void Viewfinder(VertexHelper v)
        {
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    float x = 540 + 484 * sx, y = 1006 + 484 * sy;
                    Band(v, x, y - 87 * sy, x, y + 4 * sy, 4, 4, Color.white, Color.white);
                    Band(v, x - 43.5f * sx, y - 4, x - 43.5f * sx, y + 4, 43.5f, 43.5f, Color.white, Color.white);
                }
            Glow(v, 540, 1804, 70, Rgb(0x251142, .4f), true, 48);
            Ring(v, 540, 1804, 140, 140, 70, 7, Color.white);
            Glow(v, 540, 1804, 53, Color.white, true, 48);
        }

        /// <summary>奶油色对白框，文字由窗口放在框里。</summary>
        static void Speech(VertexHelper v, float y, float width, float alpha)
        {
            Round(v, 540, y + 10, width + 16, 141, 70, Rgb(0x331c22, .1f * alpha), Rgb(0x331c22, .1f * alpha));
            Round(v, 540, y, width, 127, 62, Rgb(0xfff9ea, .96f * alpha), Rgb(0xfff9ea, .96f * alpha));
            Ring(v, 540, y, width, 127, 62, 4, Rgb(0xffefe4, alpha));
            for (int side = -1; side <= 1; side += 2)
                Glow(v, 540 + side * (width * .5f - 50), y, 14, Rgb(0xe19b75, alpha), true, 4);
        }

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

        const int CORNER = 8;

        // 圆角矩形外沿上第 i 个点相对中心的位置，四个角各 CORNER 段。
        static Vector2 Rim(int i, float width, float height, float radius)
        {
            int corner = i / (CORNER + 1) % 4;
            float a = (corner + i % (CORNER + 1) / (float)CORNER) * Mathf.PI * .5f;
            float x = corner is 0 or 3 ? width * .5f - radius : radius - width * .5f;
            float y = corner is 0 or 1 ? height * .5f - radius : radius - height * .5f;
            return new Vector2(x + radius * Mathf.Cos(a), y + radius * Mathf.Sin(a));
        }

        static void Round(VertexHelper v, float x, float y, float width, float height, float radius, Color top, Color bottom) =>
            Round(v, x, y, width, height, radius, top, bottom, Color.Lerp(top, bottom, .5f));

        /// <summary>从上到下 <paramref name="top"/>、<paramref name="middle"/>、<paramref name="bottom"/> 三色渐变的圆角矩形。</summary>
        static void Round(VertexHelper v, float x, float y, float width, float height, float radius, Color top, Color bottom, Color middle)
        {
            int first = v.currentVertCount;
            Vertex(v, x, y, middle);
            for (int i = 0; i <= 4 * (CORNER + 1); i++)
            {
                var p = Rim(i, width, height, radius);
                float down = 2 * p.y / height;
                Vertex(v, x + p.x, y + p.y, Color.Lerp(middle, down < 0 ? top : bottom, Mathf.Abs(down)));
                if (i > 0) v.AddTriangle(first, first + i, first + i + 1);
            }
        }

        /// <summary>圆角描边，<paramref name="thick"/> 以外沿为中线。</summary>
        static void Ring(VertexHelper v, float x, float y, float width, float height, float radius, float thick, Color color)
        {
            int first = v.currentVertCount;
            for (int i = 0; i <= 4 * (CORNER + 1); i++)
            {
                Vector2 outer = Rim(i, width + thick, height + thick, radius + thick * .5f), inner = Rim(i, width - thick, height - thick, radius - thick * .5f);
                Vertex(v, x + outer.x, y + outer.y, color);
                Vertex(v, x + inner.x, y + inner.y, color);
                if (i == 0) continue;
                int n = first + 2 * i;
                v.AddTriangle(n - 2, n - 1, n);
                v.AddTriangle(n - 1, n, n + 1);
            }
        }
    }
}
