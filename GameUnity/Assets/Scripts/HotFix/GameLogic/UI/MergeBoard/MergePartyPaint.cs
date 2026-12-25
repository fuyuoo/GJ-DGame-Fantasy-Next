using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 升级派对的矢量层：每帧把柔光、线条、圆角块和小图画成一张网格，只用图集 <c>MergePartyFx</c>，各层共用一份材质。
    /// 坐标以节点的 pivot 为原点、向下为正，角度是顺时针弧度，与策划版画布一致；用 <see cref="Push"/>、<see cref="Pop"/> 嵌套变换。
    /// 画法：<see cref="Begin"/> → 各图形 → <see cref="End"/>。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergePartyPaint : MaskableGraphic
    {
        /// <summary>图集的宽高（像素）。</summary>
        private const float SHEET_WIDTH = 512f, SHEET_HEIGHT = 384f;
        /// <summary>声波截面在波峰内外两侧的宽度。</summary>
        private const float WAVE_INNER = 105f, WAVE_OUTER = 22f;
        // 边缘柔化的宽度（像素）：没有多重采样，靠一圈渐隐去锯齿。
        private const float FEATHER = 1.4f;
        private const int CORNER_STEPS = 6;

        private static readonly Rect s_glow = Region(0, 0, 128, 128);
        private static readonly Rect s_spark = Region(128, 0, 128, 128);
        private static readonly Rect s_capsule = Region(289, 1, 14, 62);
        private static readonly Rect s_chip = Region(256, 30, 26, 62);
        private static readonly Vector2 s_solid = Region(268, 12, 0, 0).position;

        [SerializeField] private Texture m_sheet;

        internal readonly struct Pose
        {
            public readonly float A, B, C, D, X, Y, Alpha;

            public Pose(float a, float b, float c, float d, float x, float y, float alpha)
            {
                A = a;
                B = b;
                C = c;
                D = d;
                X = x;
                Y = y;
                Alpha = alpha;
            }
        }

        private readonly List<Vector3> m_vertices = new();
        private readonly List<Vector2> m_uvs = new();
        private readonly List<Color32> m_colors = new();
        private readonly List<int> m_triangles = new();
        private readonly List<Vector2> m_outline = new();
        private Mesh m_shape;
        private Pose m_pose;

        public override Texture mainTexture => m_sheet;

        /// <summary>上一次画的顶点数，取证用。</summary>
        internal int VertexCount => m_vertices.Count;

        protected override void UpdateGeometry()
        {
            if (m_shape == null)
                m_shape = new Mesh { name = nameof(MergePartyPaint), hideFlags = HideFlags.HideAndDontSave };
            m_shape.Clear();
            m_shape.SetVertices(m_vertices);
            m_shape.SetUVs(0, m_uvs);
            m_shape.SetColors(m_colors);
            m_shape.SetTriangles(m_triangles, 0);
            canvasRenderer.SetMesh(m_shape);
        }

        protected override void OnDestroy()
        {
            if (m_shape != null)
                DestroyImmediate(m_shape);
            base.OnDestroy();
        }

        internal void Begin()
        {
            m_vertices.Clear();
            m_uvs.Clear();
            m_colors.Clear();
            m_triangles.Clear();
            m_pose = new Pose(1, 0, 0, 1, 0, 0, 1);
        }

        internal void End() => SetVerticesDirty();

        /// <summary>原点移到 (<paramref name="x"/>, <paramref name="y"/>) 再旋转、缩放，返回之前的变换。</summary>
        internal Pose Push(float x, float y, float scaleX = 1, float scaleY = 1, float alpha = 1, float angle = 0)
        {
            var old = m_pose;
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
            m_pose = new Pose(
                (old.A * cos + old.C * sin) * scaleX, (old.B * cos + old.D * sin) * scaleX,
                (old.C * cos - old.A * sin) * scaleY, (old.D * cos - old.B * sin) * scaleY,
                old.A * x + old.C * y + old.X, old.B * x + old.D * y + old.Y, old.Alpha * Mathf.Clamp01(alpha));
            return old;
        }

        internal void Pop(in Pose pose) => m_pose = pose;

        internal void Glow(float x, float y, float radius, Color color, float alpha = 1) =>
            Sprite(s_glow, x, y, radius * 2, radius * 2, color, alpha);

        /// <summary>椭圆柔影。</summary>
        internal void Shadow(float x, float y, float halfWidth, float halfHeight, Color color, float alpha) =>
            Sprite(s_glow, x, y, halfWidth * 2, halfHeight * 2, color, alpha);

        /// <summary>带柔光的四角星光。</summary>
        internal void Twinkle(float x, float y, float scale, float alpha, float angle = 0)
        {
            if (alpha <= 0 || scale <= 0)
                return;
            float half = 57 * scale, ax = Mathf.Cos(angle) * half, ay = Mathf.Sin(angle) * half;
            var tint = Tint(new Color(1, 1, 1, Mathf.Clamp01(alpha)));
            int first = m_vertices.Count;
            Add(x - ax + ay, y - ay - ax, s_spark.xMin, s_spark.yMax, tint);
            Add(x + ax + ay, y + ay - ax, s_spark.xMax, s_spark.yMax, tint);
            Add(x + ax - ay, y + ay + ax, s_spark.xMax, s_spark.yMin, tint);
            Add(x - ax - ay, y - ay + ax, s_spark.xMin, s_spark.yMin, tint);
            Quad(first, first + 1, first + 2, first + 3);
        }

        /// <summary>音符小图，<paramref name="hue"/> 0 到 4，<paramref name="paired"/> 为双音符。</summary>
        internal void Note(int hue, bool paired) =>
            Sprite(Region(hue * 102 + 1, 129 + (paired ? 102 : 0), 100, 100), 0, 0, 112, 112, Color.white, 1);

        /// <summary>圆头短线，从 (<paramref name="x"/>, <paramref name="y"/>) 沿 <paramref name="angle"/> 伸出 <paramref name="length"/>。</summary>
        internal void Dash(float x, float y, float angle, float length, float width, Color color)
        {
            float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle), half = width / 2;
            float nx = -sin * half, ny = cos * half, fx = cos * half, fy = sin * half;
            float ex = x + cos * length + fx, ey = y + sin * length + fy;
            x -= fx;
            y -= fy;
            var tint = Tint(color);
            int first = m_vertices.Count;
            Add(x - nx, y - ny, s_capsule.xMin, s_capsule.yMin, tint);
            Add(x + nx, y + ny, s_capsule.xMax, s_capsule.yMin, tint);
            Add(ex + nx, ey + ny, s_capsule.xMax, s_capsule.yMax, tint);
            Add(ex - nx, ey - ny, s_capsule.xMin, s_capsule.yMax, tint);
            Quad(first, first + 1, first + 2, first + 3);
        }

        /// <summary>上下渐变的矩形，边缘不柔化。</summary>
        internal void Block(float x, float y, float width, float height, Color top, Color bottom) =>
            Slope(x, x + width, y, x, x + width, y + height, top, bottom);

        /// <summary>上下边平行的梯形，颜色从上边渐变到下边。</summary>
        internal void Slope(float left, float right, float top, float bottomLeft, float bottomRight, float bottom, Color topColor,
            Color bottomColor)
        {
            Color32 a = Tint(topColor), b = Tint(bottomColor);
            int first = m_vertices.Count;
            Solid(left, top, a);
            Solid(right, top, a);
            Solid(bottomRight, bottom, b);
            Solid(bottomLeft, bottom, b);
            Quad(first, first + 1, first + 2, first + 3);
        }

        /// <summary>上下渐变的圆角矩形，可以带描边（线宽的一半在外）。</summary>
        internal void Panel(float x, float y, float width, float height, float radius, Color top, Color bottom, Color edge = default,
            float line = 0)
        {
            m_outline.Clear();
            radius = Mathf.Min(radius, Mathf.Min(width, height) / 2);
            int steps = radius < 8 ? 2 : CORNER_STEPS;
            for (int corner = 0; corner < 4; corner++)
            {
                // 圆角占满整条边时，相邻两个角共用端点，只留一个：重复点没有方向，算不出法线。
                bool joined = corner % 2 == 0 ? height <= radius * 2 : width <= radius * 2;
                float cx = corner is 0 or 3 ? x + radius : x + width - radius, cy = corner < 2 ? y + radius : y + height - radius;
                for (int i = joined ? 1 : 0; i <= steps; i++)
                {
                    float angle = Mathf.PI + (corner + i / (float)steps) * Mathf.PI / 2;
                    m_outline.Add(new Vector2(cx + Mathf.Cos(angle) * radius, cy + Mathf.Sin(angle) * radius));
                }
            }
            Fill(new Vector2(x + width / 2, y + height / 2), y, y + height, top, bottom);
            if (line > 0)
                Stroke(line, edge, true);
        }

        /// <summary>带奶白描边的五角星。</summary>
        internal void Star(float x, float y, float radius, float angle, Color fill, Color edge)
        {
            var old = Push(x, y, radius, radius, 1, angle);
            m_outline.Clear();
            for (int i = 0; i < 10; i++)
            {
                float turn = i * Mathf.PI / 5 - Mathf.PI / 2, length = i % 2 == 0 ? 1 : 0.5f;
                m_outline.Add(new Vector2(Mathf.Cos(turn) * length, Mathf.Sin(turn) * length));
            }
            Fill(Vector2.zero, -1, 1, fill, fill);
            Stroke(0.075f, edge, true);
            Pop(old);
        }

        /// <summary>由 <see cref="Point"/> 逐点给出轮廓后填色。</summary>
        internal void Shape(Color color) => Fill(Middle(), 0, 1, color, color);

        internal void Clear() => m_outline.Clear();

        internal void Point(float x, float y) => m_outline.Add(new Vector2(x, y));

        /// <summary>
        /// 一圈声波：光带、彩线和白线烘在图集的一条截面里，从波峰内侧 <see cref="WAVE_INNER"/> 到外侧 <see cref="WAVE_OUTER"/>。
        /// <paramref name="row"/> 0 是前锋，1、2 是余波。
        /// </summary>
        internal void Wave(float x, float y, float crest, int row)
        {
            var strip = Region(0, 340 + row * 14, 254, 6);
            float inner = Mathf.Max(0, crest - WAVE_INNER), outer = crest + WAVE_OUTER, v = strip.center.y;
            float from = strip.xMin + strip.width * (inner - crest + WAVE_INNER) / (WAVE_INNER + WAVE_OUTER);
            Color32 tint = Tint(Color.white);
            int steps = Mathf.Clamp(Mathf.CeilToInt(outer / 12), 24, 96);
            for (int i = 0; i <= steps; i++)
            {
                float angle = i * Mathf.PI * 2 / steps, cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                int now = m_vertices.Count;
                Add(x + cos * inner, y + sin * inner, from, v, tint);
                Add(x + cos * outer, y + sin * outer, strip.xMax, v, tint);
                if (i > 0)
                    Quad(now - 2, now - 1, now + 1, now);
            }
        }

        /// <summary>圆头朝上的竖条，颜色从上渐变到下。</summary>
        internal void Bar(float x, float y, float width, float height, Color top, Color bottom)
        {
            float cap = Mathf.Min(width / 2, height / 2), middle = s_capsule.yMax - s_capsule.height * 0.1f;
            Color32 a = Tint(top), b = Tint(Color.Lerp(top, bottom, cap / height)), c = Tint(bottom);
            int first = m_vertices.Count;
            Add(x, y, s_capsule.xMin, s_capsule.yMax, a);
            Add(x + width, y, s_capsule.xMax, s_capsule.yMax, a);
            Add(x + width, y + cap, s_capsule.xMax, middle, b);
            Add(x, y + cap, s_capsule.xMin, middle, b);
            Add(x + width, y + height, s_capsule.xMax, middle, c);
            Add(x, y + height, s_capsule.xMin, middle, c);
            Quad(first, first + 1, first + 2, first + 3);
            Quad(first + 3, first + 2, first + 4, first + 5);
        }

        /// <summary>原点上的一片彩带，12 × 30。</summary>
        internal void Chip(Color color) => Sprite(s_chip, 0, 0, 13, 31, color, 1);

        /// <summary>一段两端宽度不同的线。</summary>
        internal void Taper(float x, float y, float width, float toX, float toY, float toWidth, Color color)
        {
            float dx = toX - x, dy = toY - y, length = Mathf.Sqrt(dx * dx + dy * dy);
            if (length < 1e-3f)
                return;
            float nx = -dy / length, ny = dx / length;
            Color32 tint = Tint(color), clear = tint;
            clear.a = 0;
            float soft = FEATHER / Zoom;
            int first = m_vertices.Count;
            Edge(x, y, width);
            Edge(toX, toY, toWidth);
            for (int k = 0; k < 3; k++)
                Quad(first + k, first + k + 1, first + 5 + k, first + 4 + k);

            void Edge(float px, float py, float across)
            {
                float outer = (across + soft) / 2, inner = Mathf.Max(0, (across - soft) / 2);
                Solid(px - nx * outer, py - ny * outer, clear);
                Solid(px - nx * inner, py - ny * inner, tint);
                Solid(px + nx * inner, py + ny * inner, tint);
                Solid(px + nx * outer, py + ny * outer, clear);
            }
        }

        private float Zoom => Mathf.Max(1e-3f, Mathf.Sqrt(Mathf.Abs(m_pose.A * m_pose.D - m_pose.B * m_pose.C)));

        private Vector2 Middle()
        {
            var sum = Vector2.zero;
            foreach (var point in m_outline)
                sum += point;
            return sum / m_outline.Count;
        }

        // 从 center 铺成扇形，外圈再渐隐一圈。轮廓顺时针（向下为正）给出。
        private void Fill(Vector2 center, float top, float bottom, Color topColor, Color bottomColor)
        {
            int count = m_outline.Count, first = m_vertices.Count + 1;
            float soft = FEATHER / Zoom / 2;
            Color32 At(float y) => Tint(Color.Lerp(topColor, bottomColor, (y - top) / (bottom - top)));
            Solid(center.x, center.y, At(center.y));
            for (int i = 0; i < count; i++)
            {
                var point = m_outline[i];
                var normal = Normal(i, true) * soft;
                var tint = At(point.y);
                Solid(point.x - normal.x, point.y - normal.y, tint);
                tint.a = 0;
                Solid(point.x + normal.x, point.y + normal.y, tint);
                int next = first + (i + 1) % count * 2, now = first + i * 2;
                Triangle(first - 1, now, next);
                Quad(now, now + 1, next + 1, next);
            }
        }

        private void Stroke(float width, Color color, bool closed)
        {
            int count = m_outline.Count, first = m_vertices.Count;
            float soft = FEATHER / Zoom, outer = (width + soft) / 2, inner = Mathf.Max(0, (width - soft) / 2);
            Color32 tint = Tint(color), clear = tint;
            clear.a = 0;
            for (int i = 0; i < count; i++)
            {
                Vector2 point = m_outline[i], normal = Normal(i, closed);
                Solid(point.x + normal.x * outer, point.y + normal.y * outer, clear);
                Solid(point.x + normal.x * inner, point.y + normal.y * inner, tint);
                Solid(point.x - normal.x * inner, point.y - normal.y * inner, tint);
                Solid(point.x - normal.x * outer, point.y - normal.y * outer, clear);
                if (i == count - 1 && !closed)
                    return;
                int now = first + i * 4, next = first + (i + 1) % count * 4;
                for (int k = 0; k < 3; k++)
                    Quad(now + k, now + k + 1, next + k + 1, next + k);
            }
        }

        // 轮廓在这一点的外法线，拐角处按夹角加长，最多两倍。
        private Vector2 Normal(int index, bool closed)
        {
            int count = m_outline.Count;
            var point = m_outline[index];
            var before = point - m_outline[closed ? (index + count - 1) % count : Mathf.Max(0, index - 1)];
            var after = m_outline[closed ? (index + 1) % count : Mathf.Min(count - 1, index + 1)] - point;
            Vector2 a = new Vector2(before.y, -before.x).normalized, b = new Vector2(after.y, -after.x).normalized;
            var sum = a + b;
            float square = sum.sqrMagnitude;
            return square < 1e-4f ? a : sum * Mathf.Min(2 / square, 2 / Mathf.Sqrt(square));
        }

        private void Sprite(Rect uv, float x, float y, float width, float height, Color color, float alpha)
        {
            if (alpha <= 0 || width <= 0 || height <= 0)
                return;
            color.a *= Mathf.Clamp01(alpha);
            var tint = Tint(color);
            width /= 2;
            height /= 2;
            int first = m_vertices.Count;
            Add(x - width, y - height, uv.xMin, uv.yMax, tint);
            Add(x + width, y - height, uv.xMax, uv.yMax, tint);
            Add(x + width, y + height, uv.xMax, uv.yMin, tint);
            Add(x - width, y + height, uv.xMin, uv.yMin, tint);
            Quad(first, first + 1, first + 2, first + 3);
        }

        // 图集里的像素范围，左上角为原点。
        private static Rect Region(float x, float y, float width, float height) =>
            new(x / SHEET_WIDTH, 1 - (y + height) / SHEET_HEIGHT, width / SHEET_WIDTH, height / SHEET_HEIGHT);

        private Color32 Tint(Color color)
        {
            var tint = color * this.color;
            tint.a *= m_pose.Alpha;
            return tint;
        }

        private void Solid(float x, float y, Color32 color) => Add(x, y, s_solid.x, s_solid.y, color);

        private void Add(float x, float y, float u, float v, Color32 color)
        {
            m_vertices.Add(new Vector3(m_pose.A * x + m_pose.C * y + m_pose.X, -(m_pose.B * x + m_pose.D * y + m_pose.Y)));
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
