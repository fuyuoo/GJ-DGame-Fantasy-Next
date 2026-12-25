using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>道具特效图集 <c>MergeToolFx</c> 的小图，4×4 一格一张，下标从左上角起。</summary>
    internal enum MergeToolSprite
    {
        /// <summary>较实的柔光。</summary>
        Glow = 0,

        /// <summary>中心更收的柔光。</summary>
        SoftGlow = 1,

        /// <summary>四角星，画布是星长的 1.28 倍。</summary>
        Star = 2,

        /// <summary>带柔光的金色闪光。</summary>
        Twinkle = 4,

        /// <summary>纯白。</summary>
        Solid = 8,

        /// <summary>线条截面，上下边缘柔化。</summary>
        Line = 9,

        /// <summary>电弧截面：外圈淡、中间实。</summary>
        Arc = 10
    }

    /// <summary>
    /// 道具表现的矢量层：每帧把柔光、弧线、电弧、拖尾画成一张网格，只用一张图集、一个批次。
    /// 坐标是棋盘像素，左上角为原点、向下为正，节点的 pivot 在左上角。画法：<see cref="Begin"/> → 各图形 → <see cref="End"/>。
    /// 顶点多的风柱不在这里画，见 <see cref="MergeToolCyclone"/>。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeToolPaint : MaskableGraphic
    {
        private const int COLUMNS = 4;
        private const float TAU = Mathf.PI * 2;
        // 弧线每段的最大长度（像素）。
        private const float ARC_STEP = 26f;
        // 压扁的弧线带弧度小的地方更平，每段可以长些。
        private const float BAND_STEP = 40f;

        private static readonly Vector2 s_solid = CellCenter(MergeToolSprite.Solid);
        private static readonly Color32 s_areaLine = new(93, 255, 244, 255);
        private static readonly Color32 s_areaFill = new(145, 255, 239, 18);
        private static readonly Color32 s_areaDash = new(255, 252, 239, 255);
        private static readonly Color32 s_petalLine = new(255, 255, 255, 255);
        private static readonly Vector2[] s_petal = PetalShape();

        [SerializeField] private Texture m_sheet;

        private readonly List<Vector3> m_vertices = new();
        private readonly List<Vector2> m_uvs = new();
        private readonly List<Color32> m_colors = new();
        private readonly List<int> m_triangles = new();
        private Mesh m_shape;
        // 每次重画都留着的顶点和三角形下标的个数，见 Keep。
        private int m_keptVertices;
        private int m_keptTriangles;
        // 上一个折线点，没有时宽度小于 0。
        private Vector2 m_from;
        private float m_fromWidth = -1;
        private Color32 m_fromColor;
        private bool m_joined;

        public override Texture mainTexture => m_sheet;

        /// <summary>上一次画的顶点数，取证用。</summary>
        internal int VertexCount => m_vertices.Count;

        protected override void UpdateGeometry()
        {
            if (m_shape == null)
                m_shape = new Mesh { name = nameof(MergeToolPaint), hideFlags = HideFlags.HideAndDontSave };
            Write(m_shape);
            canvasRenderer.SetMesh(m_shape);
        }

        /// <summary>把画好的图形写进 <paramref name="mesh"/>：几个节点共用一张网格时，本节点只负责画、自己不显示，不调 <see cref="End"/>。</summary>
        internal void Write(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(m_vertices);
            mesh.SetUVs(0, m_uvs);
            mesh.SetColors(m_colors);
            mesh.SetTriangles(m_triangles, 0);
        }

        protected override void OnDestroy()
        {
            if (m_shape != null)
                DestroyImmediate(m_shape);
            base.OnDestroy();
        }

        internal void Begin()
        {
            int count = m_vertices.Count - m_keptVertices;
            m_vertices.RemoveRange(m_keptVertices, count);
            m_uvs.RemoveRange(m_keptVertices, count);
            m_colors.RemoveRange(m_keptVertices, count);
            m_triangles.RemoveRange(m_keptTriangles, m_triangles.Count - m_keptTriangles);
        }

        /// <summary>已经画好的部分不再变：之后每次 <see cref="Begin"/> 都留着它，只重画后面的。</summary>
        internal void Keep()
        {
            m_keptVertices = m_vertices.Count;
            m_keptTriangles = m_triangles.Count;
        }

        internal void End() => SetVerticesDirty();

        /// <summary>中心在 (<paramref name="x"/>, <paramref name="y"/>) 的一张小图，<paramref name="angle"/> 是顺时针弧度。</summary>
        internal void Sprite(MergeToolSprite sprite, float x, float y, float width, float height, float angle, Color32 color, float alpha)
        {
            if (alpha <= 0 || width <= 0 || height <= 0)
                return;
            float cos = Mathf.Cos(angle) / 2, sin = Mathf.Sin(angle) / 2;
            float ax = width * cos, ay = width * sin, bx = -height * sin, by = height * cos;
            var tint = Fade(color, alpha);
            int cell = (int)sprite;
            float left = cell % COLUMNS / (float)COLUMNS, top = 1 - cell / COLUMNS / (float)COLUMNS;
            const float size = 1f / COLUMNS;
            int first = m_vertices.Count;
            Add(x - ax - bx, y - ay - by, left, top, tint);
            Add(x + ax - bx, y + ay - by, left + size, top, tint);
            Add(x + ax + bx, y + ay + by, left + size, top - size, tint);
            Add(x - ax + bx, y - ay + by, left, top - size, tint);
            Quad(first, first + 1, first + 2, first + 3);
        }

        internal void Glow(float x, float y, float radius, Color32 color, float alpha) =>
            Sprite(MergeToolSprite.Glow, x, y, radius * 2, radius * 2, 0, color, alpha);

        internal void SoftGlow(float x, float y, float radius, Color32 color, float alpha) =>
            Sprite(MergeToolSprite.SoftGlow, x, y, radius * 2, radius * 2, 0, color, alpha);

        internal void Star(float x, float y, float radius, Color32 color, float alpha, float angle = 0) =>
            Sprite(MergeToolSprite.Star, x, y, radius * 2.56f, radius * 2.56f, angle, color, alpha);

        /// <summary>闪光自带颜色；<paramref name="scale"/> 为 1 时画布 114 像素。</summary>
        internal void Twinkle(float x, float y, float scale, float alpha, float angle) =>
            Sprite(MergeToolSprite.Twinkle, x, y, 114 * scale, 114 * scale, angle, new Color32(255, 255, 255, 255), alpha);

        /// <summary>折线的下一个点；第一个点前先 <see cref="Lift"/>。</summary>
        internal void LineTo(float x, float y, float width, Color32 color, float alpha, MergeToolSprite profile = MergeToolSprite.Line)
        {
            var to = new Vector2(x, y);
            var tint = Fade(color, alpha);
            if (m_fromWidth >= 0)
            {
                var along = to - m_from;
                float length = along.magnitude;
                if (length < 1e-3f)
                    return;
                float nx = -along.y / length, ny = along.x / length;
                var uv = CellCenter(profile);
                const float half = 0.5f / COLUMNS;
                int first = m_vertices.Count;
                if (!m_joined)
                {
                    Add(m_from.x - nx * m_fromWidth, m_from.y - ny * m_fromWidth, uv.x, uv.y + half, m_fromColor);
                    Add(m_from.x + nx * m_fromWidth, m_from.y + ny * m_fromWidth, uv.x, uv.y - half, m_fromColor);
                }
                else
                {
                    first -= 2;
                }
                Add(x - nx * width / 2, y - ny * width / 2, uv.x, uv.y + half, tint);
                Add(x + nx * width / 2, y + ny * width / 2, uv.x, uv.y - half, tint);
                Quad(first, first + 2, first + 3, first + 1);
                m_joined = true;
            }
            m_from = to;
            m_fromWidth = width / 2;
            m_fromColor = tint;
        }

        /// <summary>折线断开，下一个 <see cref="LineTo"/> 是新的起点。</summary>
        internal void Lift()
        {
            m_fromWidth = -1;
            m_joined = false;
        }

        internal void Line(float x, float y, float toX, float toY, float width, Color32 color, float alpha)
        {
            Lift();
            LineTo(x, y, width, color, alpha);
            LineTo(toX, toY, width, color, alpha);
        }

        /// <summary>从 <paramref name="from"/> 顺时针画 <paramref name="sweep"/> 弧度，默认整圈。</summary>
        internal void Ring(float x, float y, float radius, float width, Color32 color, float alpha, float from = 0, float sweep = TAU)
        {
            if (radius <= 0 || alpha <= 0 || width <= 0)
                return;
            int steps = Mathf.Clamp(Mathf.CeilToInt(radius * sweep / ARC_STEP), 6, 64);
            Lift();
            for (int i = 0; i <= steps; i++)
            {
                float angle = from + sweep * i / steps;
                LineTo(x + Mathf.Cos(angle) * radius, y + Mathf.Sin(angle) * radius, width, color, alpha);
            }
        }

        /// <summary>
        /// 压扁的弧线带，磁力龙卷的一圈：先按 <paramref name="squash"/> 压扁（线宽一起压），再顺时针转 <paramref name="tilt"/>。
        /// </summary>
        internal void Band(float x, float y, float radius, float width, float squash, float tilt, Color32 color, float alpha,
            float from = 0, float sweep = TAU)
        {
            if (radius <= 0 || alpha <= 0)
                return;
            int steps = Mathf.Clamp(Mathf.CeilToInt(radius * sweep / BAND_STEP), 6, 40);
            float cos = Mathf.Cos(tilt), sin = Mathf.Sin(tilt), inner = radius - width / 2, outer = radius + width / 2;
            var tint = Fade(color, alpha);
            var uv = CellCenter(MergeToolSprite.Line);
            const float half = 0.5f / COLUMNS;
            int first = m_vertices.Count;
            for (int i = 0; i <= steps; i++)
            {
                float angle = from + sweep * i / steps, along = Mathf.Cos(angle), down = Mathf.Sin(angle) * squash;
                float px = along * cos - down * sin, py = along * sin + down * cos;
                Add(x + px * inner, y + py * inner, uv.x, uv.y + half, tint);
                Add(x + px * outer, y + py * outer, uv.x, uv.y - half, tint);
                if (i > 0)
                    Quad(first + i * 2 - 2, first + i * 2, first + i * 2 + 1, first + i * 2 - 1);
            }
        }

        /// <summary>从中心散开的 <paramref name="count"/> 道光。</summary>
        internal void Rays(float x, float y, float radius, int count, float angle, Color32 color, float alpha)
        {
            if (radius <= 0 || alpha <= 0)
                return;
            var tint = Fade(color, alpha);
            for (int i = 1; i <= count; i++)
            {
                float turn = angle + TAU * i / count, cos = Mathf.Cos(turn) * radius, sin = Mathf.Sin(turn) * radius;
                int first = m_vertices.Count;
                Add(x, y, s_solid.x, s_solid.y, tint);
                Add(x + 0.96f * cos + 0.078f * sin, y + 0.96f * sin - 0.078f * cos, s_solid.x, s_solid.y, tint);
                Add(x + cos - 0.078f * sin, y + sin + 0.078f * cos, s_solid.x, s_solid.y, tint);
                Triangle(first, first + 1, first + 2);
            }
        }

        /// <summary>描白边的花瓣，<paramref name="size"/> 是半长，<paramref name="angle"/> 是顺时针弧度。</summary>
        internal void Petal(float x, float y, float size, float angle, Color32 color, float alpha)
        {
            if (size <= 0 || alpha <= 0)
                return;
            var tint = Fade(color, alpha);
            float cos = Mathf.Cos(angle) * size, sin = Mathf.Sin(angle) * size;
            Vector2 Point(Vector2 at) => new(x + at.x * cos - at.y * sin, y + at.x * sin + at.y * cos);
            int first = m_vertices.Count;
            foreach (var at in s_petal)
            {
                var point = Point(at);
                Add(point.x, point.y, s_solid.x, s_solid.y, tint);
            }
            for (int i = 2; i < s_petal.Length; i++)
                Triangle(first, first + i - 1, first + i);
            Lift();
            for (int i = 0; i <= s_petal.Length; i++)
            {
                var point = Point(s_petal[i % s_petal.Length]);
                LineTo(point.x, point.y, 0.08f * size, s_petalLine, alpha);
            }
        }

        // 两条三次曲线围成的一瓣，从左端的尖起。
        private static Vector2[] PetalShape()
        {
            const int steps = 5;
            var points = new Vector2[steps * 2];
            for (int i = 0; i < steps; i++)
            {
                float k = i / (float)steps;
                points[i] = Curve(new Vector2(-0.9f, 0), new Vector2(0.2f, -0.1f), new Vector2(0.45f, -1.04f), new Vector2(1.05f, -0.45f), k);
                points[steps + i] = Curve(new Vector2(1.05f, -0.45f), new Vector2(1.18f, 0.52f), new Vector2(-0.18f, 0.7f), new Vector2(-0.9f, 0), k);
            }
            return points;
        }

        /// <summary>三次贝塞尔曲线上的一点。</summary>
        internal static Vector2 Curve(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float k)
        {
            float h = 1 - k;
            return h * h * h * a + 3 * k * h * h * b + 3 * k * k * h * c + k * k * k * d;
        }

        /// <summary>椭圆描边，线宽处处相同，分段比 <see cref="Ring"/> 细，画不变的图形用；<paramref name="tilt"/> 是长轴的顺时针弧度。</summary>
        internal void Ellipse(float x, float y, float radiusX, float radiusY, float tilt, float width, Color32 color, float alpha)
        {
            const int steps = 60;
            float cos = Mathf.Cos(tilt), sin = Mathf.Sin(tilt);
            Lift();
            for (int i = 0; i <= steps; i++)
            {
                float angle = TAU * i / steps, along = Mathf.Cos(angle) * radiusX, down = Mathf.Sin(angle) * radiusY;
                LineTo(x + along * cos - down * sin, y + along * sin + down * cos, width, color, alpha);
            }
        }

        /// <summary>圆角矩形填色。</summary>
        internal void Panel(float x, float y, float width, float height, float radius, Color32 color, float alpha) =>
            Panel(x, y, width, height, radius, color, color, alpha);

        /// <summary>圆角矩形填色，从 <paramref name="top"/> 到 <paramref name="bottom"/> 上下渐变。</summary>
        internal void Panel(float x, float y, float width, float height, float radius, Color32 top, Color32 bottom, float alpha)
        {
            if (alpha <= 0)
                return;
            const int steps = 5;
            Color32 from = Fade(top, alpha), to = Fade(bottom, alpha);
            int center = m_vertices.Count;
            Add(x + width / 2, y + height / 2, s_solid.x, s_solid.y, Color32.Lerp(from, to, 0.5f));
            for (int i = 0; i < 4 * (steps + 1); i++)
            {
                var (px, py) = Corner(x, y, width, height, radius, i, steps);
                Add(px, py, s_solid.x, s_solid.y, Color32.Lerp(from, to, (py - y) / height));
                Triangle(center, center + 1 + i, center + 1 + (i + 1) % (4 * (steps + 1)));
            }
        }

        /// <summary>圆角矩形描边。</summary>
        internal void Frame(float x, float y, float width, float height, float radius, float line, Color32 color, float alpha)
        {
            const int steps = 5;
            Lift();
            for (int i = 0; i <= 4 * (steps + 1); i++)
            {
                var (px, py) = Corner(x, y, width, height, radius, i % (4 * (steps + 1)), steps);
                LineTo(px, py, line, color, alpha);
            }
        }

        /// <summary>沿矩形四边顺时针滚动的虚线。</summary>
        internal void Dashes(float x, float y, float width, float height, float dash, float gap, float offset, float line, Color32 color)
        {
            float period = dash + gap;
            for (int side = 0; side < 4; side++)
            {
                float length = side % 2 == 0 ? width : height;
                for (float at = Mathf.Repeat(offset, period) - period; at < length; at += period)
                {
                    float from = Mathf.Max(0, at), to = Mathf.Min(length, at + dash);
                    if (from >= to)
                        continue;
                    switch (side)
                    {
                        case 0: Line(x + from, y, x + to, y, line, color, 1); break;
                        case 1: Line(x + width, y + from, x + width, y + to, line, color, 1); break;
                        case 2: Line(x + width - from, y + height, x + width - to, y + height, line, color, 1); break;
                        default: Line(x, y + height - from, x, y + height - to, line, color, 1); break;
                    }
                }
                offset -= length;
            }
        }

        /// <summary>造型机的作用范围：淡底、亮边和滚动的虚线（策划版 <c>drawBoard</c> 的 outline），瞄准和起风时相同。</summary>
        internal void WindArea(float x, float y, float width, float height, float seconds)
        {
            Panel(x, y, width, height, 18, s_areaFill, 1);
            Frame(x, y, width, height, 18, 8, s_areaLine, 1);
            Dashes(x, y, width, height, 22, 24, seconds * 55, 4, s_areaDash);
        }

        private static (float X, float Y) Corner(float x, float y, float width, float height, float radius, int index, int steps)
        {
            int corner = index / (steps + 1);
            float angle = Mathf.PI + (corner + index % (steps + 1) / (float)steps) * Mathf.PI / 2;
            float cx = corner is 0 or 3 ? x + radius : x + width - radius, cy = corner < 2 ? y + radius : y + height - radius;
            return (cx + Mathf.Cos(angle) * radius, cy + Mathf.Sin(angle) * radius);
        }

        private static Vector2 CellCenter(MergeToolSprite sprite) =>
            new(((int)sprite % COLUMNS + 0.5f) / COLUMNS, 1 - ((int)sprite / COLUMNS + 0.5f) / COLUMNS);

        private static Color32 Fade(Color32 color, float alpha)
        {
            color.a = (byte)(color.a * Mathf.Clamp01(alpha));
            return color;
        }

        private void Add(float x, float y, float u, float v, Color32 color)
        {
            m_vertices.Add(new Vector3(x, -y));
            m_uvs.Add(new Vector2(u, v));
            m_colors.Add(color);
        }

        private void Quad(int a, int b, int c, int d)
        {
            Triangle(a, b, c);
            Triangle(a, c, d);
        }

        private void Triangle(int a, int b, int c)
        {
            m_triangles.Add(a);
            m_triangles.Add(b);
            m_triangles.Add(c);
        }
    }
}
