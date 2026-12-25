using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 六天共用的跳过按钮底框和双箭头，尺寸和颜色取自策划版 theatre.js 的 paintFilmSkip，原点在按钮中心。
    public sealed partial class StarLights
    {
        internal void Skip()
        {
            m_look = Look.Skip;
            SetVerticesDirty();
        }

        static void SkipPlate(VertexHelper v)
        {
            Round(v, 540, 1200, 234, 104, 52, Rgb(0x211431, .745f), Rgb(0x211431, .745f));
            Border(v, 234, 104, 52, 3, .5f, Rgb(0xfff4dc, .78f));
            var gold = Rgb(0xffe7aa);
            for (int i = 0; i < 2; i++)
            {
                float x = 577 + 23 * i;
                var tip = new Vector2(x + 15, 1200);
                Line(v, new Vector2(x, 1185), tip, 3.5f, gold);
                Line(v, tip, new Vector2(x, 1215), 3.5f, gold);
            }
        }

        // 圆角矩形外沿往外 outer 到往外 inner 之间的一圈，两边颜色各自给定。
        static void Hoop(VertexHelper v, float y, float width, float height, float radius, float outer, float inner, Color outside, Color inside,
            float x = 540)
        {
            int first = v.currentVertCount;
            for (int i = 0; i <= 4 * (CORNER + 1); i++)
            {
                Vector2 a = Rim(i, width + 2 * outer, height + 2 * outer, Mathf.Max(radius + outer, 1));
                Vector2 b = Rim(i, width + 2 * inner, height + 2 * inner, Mathf.Max(radius + inner, 1));
                Vertex(v, x + a.x, y + a.y, outside);
                Vertex(v, x + b.x, y + b.y, inside);
                if (i == 0) continue;
                int n = first + 2 * i;
                v.AddTriangle(n - 2, n - 1, n);
                v.AddTriangle(n - 1, n, n + 1);
            }
        }

        // 圆头线段。
        static void Line(VertexHelper v, Vector2 a, Vector2 b, float radius, Color color)
        {
            Glow(v, a.x, a.y, radius, color, true, 16);
            Glow(v, b.x, b.y, radius, color, true, 16);
            var side = Vector2.Perpendicular(b - a).normalized * radius;
            int n = v.currentVertCount;
            foreach (var p in new[] { a - side, a + side, b + side, b - side }) Vertex(v, p.x, p.y, color);
            v.AddTriangle(n, n + 1, n + 2);
            v.AddTriangle(n, n + 2, n + 3);
        }
    }
}
