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

        /// <summary>空白的签名区循环示范第一笔，<paramref name="seconds"/> 从开始示范算起。</summary>
        internal void Demo(float seconds)
        {
            m_demo = seconds;
            SetVerticesDirty();
        }

        void DrawDemo(VertexHelper mesh)
        {
            if (m_demo < 0) return;
            float t = Mathf.Repeat(m_demo, DEMO_PERIOD);
            float alpha = StarLights.Ease(0, .14f, t) * (1 - StarLights.Ease(2.13f, DEMO_PERIOD, t));
            var area = Areas[0];
            var inner = new Rect(area.x + area.width * .1f, area.y + area.height * .1f, area.width * .8f, area.height * .8f);
            var points = StarSigningPrint.Flower[0].Points;
            int end = Mathf.FloorToInt((points.Count - 1) * StarLights.Ease(.12f, 1.95f, t));
            m_line.Clear();
            for (int i = 0; i <= end; i++) m_line.Add(StarSigningPrint.Map(inner, points[i]));
            Ribbon(mesh, m_line, 4, new Color(.71f, .376f, .098f, .45f * alpha));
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
            Outline(3.2f, new Color(.533f, .25f, .067f, .55f * alpha));
            Outline(1.6f, new Color(.95f, .72f, .35f, .55f * alpha));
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
