using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 灯海与舞台追光分别在演员前后绘制。统一使用 1080 × 2400 设计坐标。
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed partial class StarLights : MaskableGraphic
    {
        protected override void Awake()
        {
            useLegacyMeshGeneration = false;
            base.Awake();
        }
        // 各模板一套画法，由最近一次调用的入口决定。
        enum Look { Concert, Daylight, FanMeeting, Encore, Polaroid, Skip, Paper, EmptySlot, Stamp, Drift, Sweep, Comets, Flare }

        private Look m_look;
        private Color[] m_palette;
        private bool m_front;
        // 相册网格与相册照片也按结算镜头绘制。
        private Stage m_stage;
        private float m_time;
        private int m_index;

        /// <summary>次按钮的圆角底框，中心在画面中线。</summary>
        internal struct Pill
        {
            public float Y, Width, Height, Thick, Alpha;
            public Color Fill, Edge;
        }

        /// <summary>前四天次按钮的底框，没有为空。随当前画法一起重画。</summary>
        internal Pill? Alt;

        static float Seed(int i) => Mathf.Repeat(Mathf.Sin(i * 17.31f) * 9297, 1);
        static Color Alpha(Color c, float a) { c.a = Mathf.Clamp01(a); return c; }

        static void Vertex(VertexHelper v, float x, float y, Color c) =>
            v.AddVert(new Vector3(x - 540, 1200 - y), c, Vector2.zero);

        static void Band(VertexHelper v, float x, float y, float x2, float y2, float a, float b, Color top, Color bottom)
        {
            int n = v.currentVertCount;
            Vertex(v, x - a, y, top);
            Vertex(v, x + a, y, top);
            Vertex(v, x2 + b, y2, bottom);
            Vertex(v, x2 - b, y2, bottom);
            v.AddTriangle(n, n + 1, n + 2);
            v.AddTriangle(n, n + 2, n + 3);
        }

        static void Glow(VertexHelper v, float x, float y, float r, Color c, bool solid = false, int sides = 10)
        {
            int n = v.currentVertCount;
            Vertex(v, x, y, c);
            for (int i = 0; i <= sides; i++)
            {
                float a = i * (2 * Mathf.PI / sides);
                Vertex(v, x + r * Mathf.Cos(a), y + r * Mathf.Sin(a), solid ? c : Alpha(c, 0));
                if (i > 0) v.AddTriangle(n, n + i, n + i + 1);
            }
        }

        // 只延展整屏遮光层，气泡、取景框、色板等仍使用原设计坐标。
        void Shade(VertexHelper v, float from, float to, Color top, Color bottom)
        {
            var area = rectTransform.rect;
            float half = area.width * .5f;
            float start = from == 0 ? 1200 - area.yMax : from;
            float end = to == 2400 ? 1200 - area.yMin : to;
            Band(v, 540, start, 540, end, half, half, top, bottom);
        }

        float m_progress;

        float m_first, m_second;
        public void Sunlight(Stage stage, float clock, float progress, float first, float second)
        {
            m_first = first;
            m_second = second;
            m_look = Look.Daylight;
            m_stage = stage;
            m_progress = progress;
            m_time = clock;
            SetVerticesDirty();
        }

        /// <summary>快闪店镜头里从片名换成对白的时刻。</summary>
        internal const float REVEAL_TALK = 1.26f;

        void Cafe(VertexHelper v)
        {
            var sun = new Color(1, .82f, .53f, .4f);
            var shade = new Color(.17f, .09f, .11f, .76f);
            Glow(v, 60 + 58 * Mathf.Sin(m_time), 59, 657, sun, false, 32);
            if (m_stage is Stage.Toast or Stage.Chat or Stage.Cafe or Stage.Selfie or Stage.Sign or Stage.Flower or Stage.Fan
                or Stage.Terrace or Stage.Campaign or Stage.Fitting or Stage.Bottle or Stage.Shop)
                Shade(v, 0, 880, shade, Alpha(shade, 0));
            if (m_stage is Stage.Result or Stage.Toast or Stage.Selfie or Stage.Sign or Stage.Flower or Stage.Campaign
                or Stage.Fitting or Stage.Bottle)
                Shade(v, 1350, 2400, Alpha(shade, 0), shade);
            Floating(v);
            if (m_stage is Stage.Chat or Stage.Fan or Stage.Reveal)
            {
                void Bubble(float x, float y, float half, int side, float opacity)
                {
                    var cream = new Color(1, .98f, .91f, opacity);
                    Band(v, x, y - 60, x, y + 60, half, half, cream, cream);
                    Glow(v, x - half, y, 60, cream, true, 32);
                    Glow(v, x + half, y, 60, cream, true, 32);
                    Band(v, x + side * 196, y + 59, x + side * 196, y + 88, 22, 0, cream, cream);
                }
                if (m_stage == Stage.Reveal)
                {
                    if (m_elapsed >= REVEAL_TALK)
                    {
                        Bubble(430, 218, 290, -1, 1);
                        if (m_elapsed >= 2.3f) Bubble(655, 415, 295, 1, 1);
                    }
                    else Bubble(540, 395, 154, 1, m_first);
                }
                else if (m_stage == Stage.Fan)
                {
                    Bubble(640, 251, 304, 1, m_first);
                    Bubble(425, 436, 286, -1, m_second);
                }
                else
                {
                    Bubble(439, 451, 330, -1, m_first);
                    Bubble(688, 661, 261, 1, m_second);
                }
            }
            if (m_stage is Stage.Selfie or Stage.Campaign)
            {
                Glow(v, 540, 1791, 72, Color.white, true, 48);
                Glow(v, 540, 1791, 66, shade, true, 48);
                Glow(v, 540, 1791, 55, Color.white, true, 48);
            }
            if (m_stage is Stage.Toast or Stage.Selfie or Stage.Campaign)
            {
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    float y = m_stage == Stage.Toast ? 1190 + 524 * dir : 1011 + 473 * dir;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float x = 540 + side * 469;
                        Band(v, x - side * 38, y, x - side * 38, y - 8 * dir, 42, 42, Color.white, Color.white);
                        Band(v, x, y, x, y - 83 * dir, 4, 4, Color.white, Color.white);
                    }
                }
            }
            if (m_stage == Stage.Cheers)
                Glow(v, 540, 835, 310 + m_progress * 110, Color.white, false, 32);
            if (m_stage == Stage.Fitting) ShadeSwatches(v);
            if (m_stage == Stage.Bottle) PumpHalo(v);
            if (m_stage == Stage.Mist) Perfume(v);
        }

        protected override void OnPopulateMesh(VertexHelper v)
        {
            v.Clear();
            if (Settling.HasValue)
            {
                PrintBackdrop(v, Settling.Value);
                return;
            }
            switch (m_look)
            {
                case Look.Concert: Concert(v); break;
                case Look.Daylight: Cafe(v); break;
                case Look.FanMeeting: Terrace(v); break;
                case Look.Encore: Encore(v); break;
                case Look.Polaroid: Sheet(v); break;
                case Look.Skip: SkipPlate(v); break;
                case Look.Paper: PaperSheet(v); break;
                case Look.EmptySlot: EmptyFrame(v); break;
                case Look.Stamp: StampPlate(v); break;
                case Look.Drift: Floating(v); break;
                case Look.Sweep: Shine(v); break;
                case Look.Comets: CometTrail(v); break;
                case Look.Flare: Sparkles(v); break;
            }
            if (Alt is not { } pill) return;
            Color fill = Alpha(pill.Fill, pill.Fill.a * pill.Alpha), edge = Alpha(pill.Edge, pill.Edge.a * pill.Alpha);
            Round(v, 540, pill.Y, pill.Width, pill.Height, pill.Height * .5f, fill, fill);
            Ring(v, 540, pill.Y, pill.Width, pill.Height, pill.Height * .5f, pill.Thick, edge);
        }
    }
}
