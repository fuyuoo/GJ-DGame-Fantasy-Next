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
        enum Look { Concert, Daylight, FanMeeting, Encore, Polaroid, Skip, Paper, EmptySlot, Stamp }

        private Look m_look;
        private Color m_tone, m_light;
        private Color[] m_palette;
        private bool m_front;
        // 相册网格与相册照片也按结算镜头绘制。
        private Stage m_stage;
        private float m_time;
        private int m_index;

        public void Draw(Stage stage, float seconds, Color[] tones, Color light, int index, bool front)
        {
            m_look = Look.Concert;
            m_front = front;
            m_stage = stage;
            m_time = seconds;
            m_palette = tones;
            m_index = index;
            m_tone = tones[index];
            m_light = light;
            SetVerticesDirty();
        }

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

        void Wings(VertexHelper v)
        {
            bool lit = m_stage == Stage.Ignite;
            float beat = .5f + .5f * Mathf.Sin(4 * m_time);
            Glow(v, 540, 555, 490, Alpha(m_tone, .4f + beat * .17f));
            int n = v.currentVertCount;
            Vertex(v, 540, 553, Color.white);
            for (int i = 0; i <= 10; i++)
            {
                float a = i * Mathf.PI / 5;
                float radius = i % 2 == 0 ? 155 : 72;
                Vertex(v, 540 + radius * Mathf.Sin(a), 553 - radius * Mathf.Cos(a), Alpha(m_tone, .92f));
                if (i > 0) v.AddTriangle(n, n + i, n + i + 1);
            }
            for (int i = 0; i < 502; i++)
            {
                float f = Seed(i + 3), x = 40 + 1000 * f;
                float y = 758 + 161 * (i % 3) - 291 * (f - .5f) * (f - .5f) + Seed(i + 176) * 69;
                if (y > 958 && x > 759 && x < 916 || y > 1007 && x > 210 && x < 689) continue;
                float a = .54f + .3f * Mathf.Sin(3 * m_time + i);
                Glow(v, x, y, lit ? 26 : 13, Alpha(m_tone, a));
                Band(v, x, y, x, y + 8, 2, 2, Alpha(m_light, a), Color.white);
            }
            if (lit)
            {
                Glow(v, 540, 555, 1000 * m_time, Alpha(m_light, .62f * m_time), false, 32);
                return;
            }
            Shade(v, 1480, 2400, Color.clear, new Color(.06f, .025f, .18f, .94f));
            for (int i = 0; i < 3; i++)
            {
                int x = 240 + i * 300;
                if (i == m_index) Glow(v, x, 1722, 168, m_tone, false, 32);
                Glow(v, x, 1722, i == m_index ? 96 : 83, Color.white, true, 48);
                Glow(v, x, 1722, i == m_index ? 88 : 79, m_palette[i], true, 48);
                Glow(v, x - 20, 1678, 48, Alpha(Color.white, .67f));
                if (i != m_index) continue;
                Band(v, x - 26, 1723, x - 5, 1746, 6, 6, Color.white, Color.white);
                Band(v, x - 5, 1746, x + 36, 1698, 6, 6, Color.white, Color.white);
            }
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
            for (int i = 1; i <= 34; i++)
            {
                float x = Seed(i) * 1050 + 32 * Mathf.Sin(m_time + i);
                float y = Mathf.Repeat(Seed(i + 37) * 2400 + m_time * (50 + i * 3), 2460) - 30;
                Glow(v, x, y, 18 + 29 * Seed(i + 41), Alpha(sun, .22f));
                Glow(v, x, y, 6 + 4 * Mathf.Sin(m_time + i), new Color(1, .92f, .79f, .8f), true);
            }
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
                    else Bubble(540, 395, 154, 1, 1);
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
            switch (m_look)
            {
                case Look.Daylight: Cafe(v); return;
                case Look.FanMeeting: Terrace(v); return;
                case Look.Encore: Encore(v); return;
                case Look.Polaroid: Sheet(v); return;
                case Look.Skip: SkipPlate(v); return;
                case Look.Paper: PaperSheet(v); return;
                case Look.EmptySlot: EmptyFrame(v); return;
                case Look.Stamp: StampPlate(v); return;
            }
            if (m_palette == null) return;
            if (m_stage is Stage.Choose or Stage.Ignite)
            {
                if (m_front) Wings(v);
                return;
            }
            if (m_stage is Stage.Backstage or Stage.Result)
            {
                if (!m_front) return;
                Color night = new Color(.085f, .035f, .19f, 1);
                if (m_stage == Stage.Backstage)
                {
                    Shade(v, 0, 480, night, night);
                    Shade(v, 480, 770, night, Alpha(night, 0));
                    Shade(v, 1380, 1820, Alpha(night, 0), night);
                    Shade(v, 1820, 2400, night, night);
                }
                else Shade(v, 1410, 2400, Alpha(night, 0), night);
                for (int i = 1; i <= 52; i++)
                {
                    float x = 1080 * Seed(i), y = Mathf.Repeat(Seed(i + 17) * 2400 + m_time * 83, 2400);
                    Glow(v, x, y, 11, Alpha(i % 2 == 0 ? m_light : Color.white, .66f + .3f * Mathf.Sin(m_time + i)));
                }
                return;
            }
            if (!m_front)
            {
                Glow(v, 540, 1000, 990, Alpha(m_tone, .58f), false, 32);
                for (int i = 0; i < 6; i++)
                {
                    float x = 85 + 182 * i;
                    Band(v, x, 155, 540 + 700 * Mathf.Sin(m_time * 1.62f + i), 1780, 10, 265,
                        Alpha(i % 2 == 0 ? m_light : Color.white, .5f), Alpha(m_tone, 0));
                    Glow(v, x, 155, 86, m_light);
                }
                return;
            }
            bool camera = m_stage == Stage.Camera;
            Shade(v, camera ? 1400 : 1740, 2070, Color.clear, new Color(.08f, .035f, .17f, .93f));
            Shade(v, 2070, 2400, new Color(.08f, .035f, .17f, .93f), new Color(.08f, .035f, .17f, .97f));
            for (int i = 1; i <= 97; i++)
            {
                float k = i / 97f, x = Seed(i + 100) * 1170 - 40, y = 1880 + k * 580 + 90 * Mathf.Sin(i * 4);
                float a = .45f * Mathf.Sin(4 * m_time + i * .11f), r = 33 + k * 94;
                Color c = Alpha(i % 3 == 0 ? m_light : m_tone, camera ? .45f : .91f);
                Glow(v, x, y - r * .5f, r * .72f, Alpha(c, camera ? .24f : .61f));
                Band(v, x, y, x + r * a, y - r, 7 * k, 7 * k, c, c);
                Band(v, x, y, x + r * a, y - r, 3 * k, 3 * k, Color.white, c);
            }
            if (!camera) return;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    int x = 540 + sx * 476, y = 1058 + 610 * sy;
                    Band(v, x, y, x, y - 96 * sy, 3, 3, Color.white, Color.white);
                    Band(v, x - sx * 48, y - 3, x - sx * 48, y + 3, 48, 48, Color.white, Color.white);
                }
            Glow(v, 540, 1791, 72, Color.white, true, 48);
            Glow(v, 540, 1791, 66, new Color(.14f, .08f, .22f), true, 48);
            Glow(v, 540, 1791, 52, Color.white, true, 48);
        }
    }
}
