using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 应援发奖的矢量层：每帧把光效、光带和彩纸画成一张网格，只用应援图集里的四张图，各层共用一份材质，不产生垃圾。
    /// 坐标以节点的轴心为原点、向下为正，角度是顺时针弧度，与策划版画布一致。画法：<see cref="Begin"/> → 各图形 → <see cref="End"/>。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeAssistPaint : MaskableGraphic
    {
        // 星光图按缩放 1 导出，边长 64；星星图边长是星星宽度的 128/120。
        private const float TWINKLE_SIZE = 64f;
        private const float STAR_MARGIN = 128f / 120f;
        // 边缘渐隐的宽度，代替抗锯齿。
        private const float FEATHER = 1.5f;
        private const int CIRCLE_STEPS = 48;
        private const int CHIP_CORNER_STEPS = 2;

        [SerializeField] private Sprite m_glow;
        [SerializeField] private Sprite m_ring;
        [SerializeField] private Sprite m_twinkle;
        [SerializeField] private Sprite m_star;

        private readonly List<Vector3> m_vertices = new();
        private readonly List<Vector2> m_uvs = new();
        private readonly List<Color32> m_colors = new();
        private readonly List<int> m_triangles = new();
        private Mesh m_shape;
        // 四张图在图集里的范围（左、下、右、上）；实心图形取柔光正中的一点。
        private Vector4 m_glowUv, m_ringUv, m_twinkleUv, m_starUv;
        private Vector2 m_solid;
        // 当前变换：原点、两轴和不透明度。
        private Vector2 m_origin, m_right, m_down;
        private float m_alpha;

        public override Texture mainTexture => m_glow != null ? m_glow.texture : base.mainTexture;

        protected override void Awake()
        {
            base.Awake();
            if (m_glow == null)
                return;
            m_glowUv = DataUtility.GetOuterUV(m_glow);
            m_ringUv = DataUtility.GetOuterUV(m_ring);
            m_twinkleUv = DataUtility.GetOuterUV(m_twinkle);
            m_starUv = DataUtility.GetOuterUV(m_star);
            m_solid = new Vector2(m_glowUv.x + m_glowUv.z, m_glowUv.y + m_glowUv.w) / 2;
        }

        protected override void OnDestroy()
        {
            if (m_shape != null)
                DestroyImmediate(m_shape);
            base.OnDestroy();
        }

        protected override void UpdateGeometry()
        {
            if (m_shape == null)
                m_shape = new Mesh { name = nameof(MergeAssistPaint), hideFlags = HideFlags.HideAndDontSave };
            m_shape.Clear();
            m_shape.SetVertices(m_vertices);
            m_shape.SetUVs(0, m_uvs);
            m_shape.SetColors(m_colors);
            m_shape.SetTriangles(m_triangles, 0);
            canvasRenderer.SetMesh(m_shape);
        }

        internal void Begin()
        {
            m_vertices.Clear();
            m_uvs.Clear();
            m_colors.Clear();
            m_triangles.Clear();
            Home();
        }

        internal void End() => SetVerticesDirty();

        /// <summary>之后的图形以 (<paramref name="x"/>, <paramref name="y"/>) 为原点，先旋转再缩放；不嵌套。</summary>
        internal void Place(float x, float y, float scale = 1, float alpha = 1, float angle = 0)
        {
            float cos = Mathf.Cos(angle) * scale, sin = Mathf.Sin(angle) * scale;
            m_origin = new Vector2(x, y);
            m_right = new Vector2(cos, sin);
            m_down = new Vector2(-sin, cos);
            m_alpha = Mathf.Clamp01(alpha);
        }

        /// <summary>原点回到节点的轴心。</summary>
        internal void Home() => Place(0, 0);

        internal void Glow(float x, float y, float radius, Color color, float alpha = 1) =>
            Picture(m_glowUv, x, y, radius * 2, 0, color, alpha);

        /// <summary>落地光圈。</summary>
        internal void Ring(float x, float y, float width, float alpha) => Picture(m_ringUv, x, y, width, 0, Color.white, alpha);

        internal void Star(float x, float y, float width) => Picture(m_starUv, x, y, width * STAR_MARGIN, 0, Color.white, 1);

        /// <summary>带柔光的四角星光。</summary>
        internal void Twinkle(float x, float y, float scale, float alpha, float angle = 0) =>
            Picture(m_twinkleUv, x, y, TWINKLE_SIZE * scale, angle, Color.white, alpha);

        /// <summary>左右渐变的矩形。</summary>
        internal void Slope(float left, float right, float top, float bottom, Color from, Color to)
        {
            Color32 a = Tint(from, 1), b = Tint(to, 1);
            int first = m_vertices.Count;
            Solid(left, top, a);
            Solid(right, top, b);
            Solid(right, bottom, b);
            Solid(left, bottom, a);
            Quad(first, first + 1, first + 2, first + 3);
        }

        /// <summary>三个角各有颜色的三角形，边缘不渐隐。</summary>
        internal void Triangle(Vector2 a, Vector2 b, Vector2 c, Color colorA, Color colorB, Color colorC)
        {
            int first = m_vertices.Count;
            Solid(a.x, a.y, Tint(colorA, 1));
            Solid(b.x, b.y, Tint(colorB, 1));
            Solid(c.x, c.y, Tint(colorC, 1));
            Corner(first, first + 1, first + 2);
        }

        /// <summary>拖尾光带：尾端透明，走到 0.7 处变亮，头端是圆头。</summary>
        internal void Streak(float x, float y, float toX, float toY, float width, Color middle, Color head, float alpha)
        {
            float dx = toX - x, dy = toY - y, length = Mathf.Sqrt(dx * dx + dy * dy);
            if (length < 1e-3f || alpha <= 0)
                return;
            dx /= length;
            dy /= length;
            Color tail = head;
            tail.a = 0;
            int first = m_vertices.Count;
            Across(x, y, tail);
            Across(x + dx * length * 0.7f, y + dy * length * 0.7f, middle);
            Across(toX, toY, head);
            for (int row = 0; row < 2; row++)
                for (int k = 0; k < 3; k++)
                    Quad(first + row * 4 + k, first + row * 4 + k + 1, first + row * 4 + k + 5, first + row * 4 + k + 4);

            // 圆头：半个圆，外圈渐隐。
            const int steps = 8;
            float inner = (width - FEATHER) / 2, outer = (width + FEATHER) / 2;
            Color32 solid = Tint(head, alpha), clear = solid;
            clear.a = 0;
            int center = m_vertices.Count;
            Solid(toX, toY, solid);
            for (int i = 0; i <= steps; i++)
            {
                float angle = Mathf.PI * (i / (float)steps - 0.5f), along = Mathf.Cos(angle), side = Mathf.Sin(angle);
                float px = dx * along - dy * side, py = dy * along + dx * side;
                int now = m_vertices.Count;
                Solid(toX + px * inner, toY + py * inner, solid);
                Solid(toX + px * outer, toY + py * outer, clear);
                if (i == 0)
                    continue;
                Corner(center, now - 2, now);
                Quad(now - 2, now - 1, now + 1, now);
            }

            void Across(float px, float py, Color color)
            {
                Color32 tint = Tint(color, alpha), edge = tint;
                edge.a = 0;
                float near = (width - FEATHER) / 2, far = (width + FEATHER) / 2;
                Solid(px + dy * far, py - dx * far, edge);
                Solid(px + dy * near, py - dx * near, tint);
                Solid(px - dy * near, py + dx * near, tint);
                Solid(px - dy * far, py + dx * far, edge);
            }
        }

        /// <summary>圆环线。</summary>
        internal void Circle(float radius, float width, Color color)
        {
            Color32 tint = Tint(color, 1), clear = tint;
            clear.a = 0;
            float inner = Mathf.Max(0, (width - FEATHER) / 2), outer = (width + FEATHER) / 2;
            for (int i = 0; i <= CIRCLE_STEPS; i++)
            {
                float angle = i * 2 * Mathf.PI / CIRCLE_STEPS, cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                int now = m_vertices.Count;
                Solid(cos * (radius - outer), sin * (radius - outer), clear);
                Solid(cos * (radius - inner), sin * (radius - inner), tint);
                Solid(cos * (radius + inner), sin * (radius + inner), tint);
                Solid(cos * (radius + outer), sin * (radius + outer), clear);
                for (int k = 0; i > 0 && k < 3; k++)
                    Quad(now - 4 + k, now - 3 + k, now + k + 1, now + k);
            }
        }

        /// <summary>以原点为中心的圆角彩纸，边缘渐隐。</summary>
        internal void Chip(float width, float height, float radius, Color color)
        {
            Color32 tint = Tint(color, 1), clear = tint;
            clear.a = 0;
            int center = m_vertices.Count, count = 4 * (CHIP_CORNER_STEPS + 1);
            Solid(0, 0, tint);
            for (int i = 0; i < count; i++)
            {
                int corner = i / (CHIP_CORNER_STEPS + 1);
                float angle = Mathf.PI / 2 * (corner + i % (CHIP_CORNER_STEPS + 1) / (float)CHIP_CORNER_STEPS);
                float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                float cx = (corner is 0 or 3 ? 1 : -1) * (width / 2 - radius), cy = (corner < 2 ? 1 : -1) * (height / 2 - radius);
                Solid(cx + cos * (radius - FEATHER / 2), cy + sin * (radius - FEATHER / 2), tint);
                Solid(cx + cos * (radius + FEATHER / 2), cy + sin * (radius + FEATHER / 2), clear);
                int now = center + 1 + i * 2, next = center + 1 + (i + 1) % count * 2;
                Corner(center, now, next);
                Quad(now, now + 1, next + 1, next);
            }
        }

        private void Picture(Vector4 uv, float x, float y, float size, float angle, Color color, float alpha)
        {
            if (alpha <= 0 || size <= 0 || m_alpha <= 0)
                return;
            var tint = Tint(color, alpha);
            float ax = Mathf.Cos(angle) * size / 2, ay = Mathf.Sin(angle) * size / 2;
            int first = m_vertices.Count;
            Add(x - ax + ay, y - ay - ax, uv.x, uv.w, tint);
            Add(x + ax + ay, y + ay - ax, uv.z, uv.w, tint);
            Add(x + ax - ay, y + ay + ax, uv.z, uv.y, tint);
            Add(x - ax - ay, y - ay + ax, uv.x, uv.y, tint);
            Quad(first, first + 1, first + 2, first + 3);
        }

        private Color32 Tint(Color color, float alpha)
        {
            color.a *= Mathf.Clamp01(alpha) * m_alpha;
            return color;
        }

        private void Solid(float x, float y, Color32 color) => Add(x, y, m_solid.x, m_solid.y, color);

        private void Add(float x, float y, float u, float v, Color32 color)
        {
            m_vertices.Add(new Vector3(m_origin.x + m_right.x * x + m_down.x * y, -(m_origin.y + m_right.y * x + m_down.y * y)));
            m_uvs.Add(new Vector2(u, v));
            m_colors.Add(color);
        }

        private void Quad(int a, int b, int c, int d)
        {
            Corner(a, b, c);
            Corner(a, c, d);
        }

        private void Corner(int a, int b, int c)
        {
            m_triangles.Add(a);
            m_triangles.Add(b);
            m_triangles.Add(c);
        }
    }
}
