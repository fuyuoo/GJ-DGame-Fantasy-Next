using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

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
        enum Look { Concert, FanMeeting, Encore, Polaroid, Skip, Paper, EmptySlot, Stamp, Sweep, Comets, Flare, Picnic, Signing, Campaign, ButtonSparks }

        private Look m_look;
        private bool m_front;
        private float m_time;

        /// <summary>次按钮的圆角底框，中心在画面中线。</summary>
        internal struct Pill
        {
            public float Y, Width, Height, Thick, Alpha;
            public Color Fill, Edge;
        }

        /// <summary>前四天次按钮的底框，没有为空。随当前画法一起重画。</summary>
        internal Pill? Alt;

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
            var circle = Circle(sides);
            var rim = solid ? c : Alpha(c, 0);
            Vertex(v, x, y, c);
            for (int i = 0; i <= sides; i++)
            {
                Vertex(v, x + r * circle[i].x, y + r * circle[i].y, rim);
                if (i > 0) v.AddTriangle(n, n + i, n + i + 1);
            }
        }

        static readonly Dictionary<int, Vector2[]> s_circles = new();

        /// <summary>单位圆的 <paramref name="sides"/> 等分点，首尾重合。算过的留着，画面每帧重画时不重复求三角函数。</summary>
        static Vector2[] Circle(int sides)
        {
            if (!s_circles.TryGetValue(sides, out var circle)) s_circles[sides] = circle = Divide(sides);
            return circle;
        }

        static Vector2[] Divide(int sides)
        {
            var points = new Vector2[sides + 1];
            for (int i = 0; i <= sides; i++)
            {
                float a = i * (2 * Mathf.PI / sides);
                points[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            return points;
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

        /// <summary>第 2～4 天的结算每帧重画，画面在 <see cref="Settling"/> 里。演出镜头各有自己的画法。</summary>
        public void Tick(float clock)
        {
            m_time = clock;
            SetVerticesDirty();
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
                case Look.FanMeeting: Terrace(v); break;
                case Look.Encore: Encore(v); break;
                case Look.Polaroid: Sheet(v); break;
                case Look.Skip: SkipPlate(v); break;
                case Look.Paper: PaperSheet(v); break;
                case Look.EmptySlot: EmptyFrame(v); break;
                case Look.Stamp: StampPlate(v); break;
                case Look.Picnic: Picnic(v); break;
                case Look.Signing: Signing(v); break;
                case Look.Campaign: Campaign(v); break;
                case Look.ButtonSparks: ButtonSparks(v); break;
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
