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
            // 描边两侧各留一像素渐隐，弧线不起台阶。
            var cream = Rgb(0xfff4dc, .78f);
            Hoop(v, 2, 1, Alpha(cream, 0), cream);
            Hoop(v, 1, -1, cream, cream);
            Hoop(v, -1, -2, cream, Alpha(cream, 0));
            var gold = Rgb(0xffe7aa);
            for (int i = 0; i < 2; i++)
            {
                float x = 577 + 23 * i;
                var tip = new Vector2(x + 15, 1200);
                Line(v, new Vector2(x, 1185), tip, 3.5f, gold);
                Line(v, tip, new Vector2(x, 1215), 3.5f, gold);
            }
        }

        // 底框外沿往外 outer 到往外 inner 之间的一圈，两边颜色各自给定。
        static void Hoop(VertexHelper v, float outer, float inner, Color outside, Color inside)
        {
            int first = v.currentVertCount;
            for (int i = 0; i <= 4 * (CORNER + 1); i++)
            {
                Vector2 a = Rim(i, 234 + 2 * outer, 104 + 2 * outer, 52 + outer), b = Rim(i, 234 + 2 * inner, 104 + 2 * inner, 52 + inner);
                Vertex(v, 540 + a.x, 1200 + a.y, outside);
                Vertex(v, 540 + b.x, 1200 + b.y, inside);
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
