using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 没落笔时的签名示范与一键签名的描笔。只画临时轨迹，不进玩家笔画和照片。参数取自策划版 signature-guide.js。
    public sealed partial class StarSigningPad
    {
        const float DEMO_PERIOD = 2.6f;
        float m_demo = -1;
        // 正在画的折线，每条重新填。
        readonly List<Vector2> m_line = new();

        // 线描钢笔，笔尖在原点、笔身向上。每行是一条折线：起点，之后每四个数是二次曲线的控制点和终点。
        static readonly List<Vector2>[] PenOutline =
        {
            Curve(0,0, -4,-17,-18,-39, -14,-49,-10,-59, -8,-71,-13,-104, -15,-180,-12,-253, -12,-267,0,-272,
                12,-267,12,-253, 15,-180,13,-104, 8,-71,10,-59, 14,-49,18,-39, 4,-17,0,0),
            Curve(0,0, 0,-13,0,-26, -2,-29,-4,-32, -2,-35,0,-38, 2,-35,4,-32, 2,-29,0,-26),
            Curve(-10,-59, 0,-59,10,-59), Curve(-13,-104, 0,-104,13,-104), Curve(-13,-113, 0,-113,13,-113),
            Curve(-12,-254, 0,-254,12,-254), Curve(-12,-246, 0,-246,12,-246),
            Curve(12,-245, 25,-245,24,-230, 22,-201,21,-172, 21,-167,18,-169),
            Curve(0,-230, 1,-215,8,-213, 1,-211,0,-196, -1,-211,-8,-213, -1,-215,0,-230), Curve(0,-188, 0,-177,0,-166)
        };

        static List<Vector2> Curve(float x, float y, params float[] path)
        {
            var points = new List<Vector2> { new(x, y) };
            for (int i = 0; i < path.Length; i += 4)
            {
                Vector2 a = points[^1], b = new(path[i], path[i + 1]), c = new(path[i + 2], path[i + 3]);
                for (int k = 1; k <= 6; k++)
                {
                    float t = k / 6f, u = 1 - t;
                    points.Add(a * (u * u) + b * (2 * u * t) + c * (t * t));
                }
            }
            return points;
        }

        /// <summary>签在浅色纪念卡上（第 5 天）：示范和钢笔用深金色，虚线框不动；签在深色口袋上用浅金色，虚线框圆角、缓慢流动。</summary>
        internal bool OnPaper;
        float m_flow;

        /// <summary>空白的签名区逐个循环示范第一笔，<paramref name="seconds"/> 从开始示范算起，为负时还没开始。</summary>
        /// <param name="clock">窗口打开后的秒数，虚线框按它流动。</param>
        internal void Demo(float seconds, float clock = 0)
        {
            m_demo = seconds;
            m_flow = clock;
            SetVerticesDirty();
        }

        // 口袋里的圆角虚线框：先铺很淡的底色，再沿一圈画 18 长、间隔 16 的短线，每秒往前走 22。
        void DrawStitches(VertexHelper mesh, Rect pocket)
        {
            const float RADIUS = 32, DASH = 18, PERIOD = 34, FLOW = 22;
            const int CORNER = 8;
            var box = Rect.MinMaxRect(pocket.xMin + 4, pocket.yMin + 9, pocket.xMax - 4, pocket.yMax - 9);
            var rim = new List<Vector2>();
            for (int corner = 0; corner < 4; corner++)
            {
                // 右上、右下、左下、左上，顺时针。
                var center = new Vector2(corner is 0 or 1 ? box.xMax - RADIUS : box.xMin + RADIUS, corner is 1 or 2 ? box.yMax - RADIUS : box.yMin + RADIUS);
                for (int i = 0; i <= CORNER; i++)
                {
                    float angle = (corner - 1 + i / (float)CORNER) * Mathf.PI / 2;
                    rim.Add(center + RADIUS * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)));
                }
            }
            rim.Add(rim[0]);
            Color32 fill = StarLights.Rgb(0xffefac, .043f);
            int first = mesh.currentVertCount;
            for (int i = 0; i < rim.Count - 1; i++)
            {
                mesh.AddVert(Local(rim[i]), fill, Vector2.zero);
                if (i > 1) mesh.AddTriangle(first, first + i - 1, first + i);
            }
            float at = 0, from = Mathf.Repeat(FLOW * m_flow, PERIOD) - PERIOD;
            m_line.Clear();
            for (int i = 1; i < rim.Count; i++)
            {
                Vector2 a = rim[i - 1], b = rim[i];
                float end = at + Vector2.Distance(a, b);
                // 这一段里可能有好几条短线，也可能一条短线跨过几段。
                while (from < end)
                {
                    m_line.Add(Vector2.Lerp(a, b, Mathf.InverseLerp(at, end, from)));
                    if (from + DASH >= end) break;
                    m_line.Add(Vector2.Lerp(a, b, Mathf.InverseLerp(at, end, from + DASH)));
                    Ribbon(mesh, m_line, 2.5f, Guide);
                    m_line.Clear();
                    from += PERIOD;
                }
                at = end;
            }
            m_line.Add(rim[^1]);
            if (from < at) Ribbon(mesh, m_line, 2.5f, Guide);
        }

        void DrawDemo(VertexHelper mesh)
        {
            if (m_demo < 0) return;
            float t = Mathf.Repeat(m_demo, DEMO_PERIOD);
            float alpha = StarLights.Ease(0, .14f, t) * (1 - StarLights.Ease(2.13f, DEMO_PERIOD, t));
            int side = Mathf.FloorToInt(m_demo / DEMO_PERIOD) % Areas.Length;
            var area = Areas[side];
            var inner = new Rect(area.x + area.width * .1f, area.y + area.height * .1f, area.width * .8f, area.height * .8f);
            var points = StarSigningPrint.Flower.Find(stroke => stroke.Side == side).Points;
            int end = Mathf.FloorToInt((points.Count - 1) * StarLights.Ease(.12f, 1.95f, t));
            m_line.Clear();
            for (int i = 0; i <= end; i++) m_line.Add(StarSigningPrint.Map(inner, points[i]));
            Ribbon(mesh, m_line, 4, OnPaper ? new Color(.71f, .376f, .098f, .45f * alpha) : StarLights.Rgb(0xfff8c2, .45f * alpha));
            DrawPen(mesh, m_line[^1], t, alpha);
        }

        void DrawPen(VertexHelper mesh, Vector2 tip, float seconds, float alpha)
        {
            // 靠近右边缘时立起笔杆，笔尖始终贴着书写点。
            float angle = Mathf.Asin(Mathf.Min(Mathf.Sin(.76f + .035f * Mathf.Sin(8 * seconds)), (1050 - tip.x) / 272));
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            void Outline(float radius, Color color)
            {
                foreach (var path in PenOutline)
                {
                    m_line.Clear();
                    foreach (var p in path) m_line.Add(tip + new Vector2(p.x * cos - p.y * sin, p.x * sin + p.y * cos));
                    Ribbon(mesh, m_line, radius, color);
                }
            }
            Outline(3.2f, OnPaper ? new Color(.533f, .25f, .067f, .55f * alpha) : StarLights.Rgb(0x99550d, .55f * alpha));
            Outline(OnPaper ? 1.6f : 2, OnPaper ? new Color(.95f, .72f, .35f, .55f * alpha) : StarLights.Rgb(0xffd28c, .55f * alpha));
        }

        // 连续的带子，拐点共用顶点，半透明时不会叠出深色的接缝。
        static void Ribbon(VertexHelper mesh, List<Vector2> line, float radius, Color color)
        {
            int first = mesh.currentVertCount;
            for (int i = 0; i < line.Count; i++)
            {
                var along = line[Mathf.Min(i + 1, line.Count - 1)] - line[Mathf.Max(i - 1, 0)];
                var normal = Vector2.Perpendicular(along).normalized * radius;
                mesh.AddVert(Local(line[i] - normal), color, Vector2.zero);
                mesh.AddVert(Local(line[i] + normal), color, Vector2.zero);
                if (i == 0) continue;
                int n = first + 2 * i;
                mesh.AddTriangle(n - 2, n - 1, n);
                mesh.AddTriangle(n - 1, n, n + 1);
            }
        }
    }
}
