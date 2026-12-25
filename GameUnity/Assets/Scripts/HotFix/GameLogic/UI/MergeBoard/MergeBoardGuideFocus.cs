using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘引导的压暗、高亮描边和两格箭头，用顶点画，不接射线。节点铺满设计区域，坐标为设计像素、左上原点、y 向下。
    /// 颜色和尺寸照策划版 <c>drawFocus</c>、<c>focusArrow</c>。通用引导的遮罩着色器只能挖一个框，没有渐变和柔光，这里不用。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeBoardGuideFocus : MaskableGraphic
    {
        private const float RADIUS = 29f;
        private const int CORNER_STEPS = 7;
        private const int GLOW_LAYERS = 8;
        private const float GLOW_STEP = 2.5f;
        private const float GLOW_ALPHA = 0.188f;
        // 描边两侧各一像素的渐隐，代替抗锯齿。
        private const float FEATHER = 1f;

        private static readonly Color s_veilTop = Rgb(0x1b0a40), s_veilMiddle = Rgb(0x331052), s_veilBottom = Rgb(0x190732);
        private static readonly Color s_glow = Rgb(0xffcc76);
        private static readonly Color s_edgeTop = Rgb(0xfffce1), s_edgeMiddle = Rgb(0xffdf77), s_edgeBottom = Rgb(0xff93b8);
        private static readonly Color s_inner = Rgb(0xfffdf2);
        private static readonly Color s_dash = Rgb(0xfff3b9), s_arrowEdge = Rgb(0x923757), s_arrowFace = Rgb(0xfff8c6);

        private readonly List<MergeGuideBox> m_boxes = new();
        private readonly List<float> m_columns = new();
        private readonly List<float> m_rows = new();
        private readonly Vector2[] m_pathA = new Vector2[4 * CORNER_STEPS];
        private readonly Vector2[] m_pathB = new Vector2[4 * CORNER_STEPS];
        private float m_veil;
        private float m_edge;
        private bool m_arrow;
        private MergeGuideBox m_from;
        private MergeGuideBox m_to;
        private float m_sway;
        private float m_flow;

        protected override void Awake()
        {
            useLegacyMeshGeneration = false;
            base.Awake();
        }

        /// <summary>更新画面：<paramref name="veil"/> 是压暗浓度，<paramref name="pulse"/> 是描边加宽的像素。箭头先去掉，要画再调 <see cref="Arrow"/>。</summary>
        internal void Draw(IReadOnlyList<MergeGuideBox> boxes, float veil, float pulse)
        {
            m_boxes.Clear();
            m_boxes.AddRange(boxes);
            m_veil = veil;
            m_edge = 9f + pulse;
            m_arrow = false;
            SetVerticesDirty();
        }

        /// <summary>从 <paramref name="from"/> 指向 <paramref name="to"/> 的箭头：近的画双尖角，远的加一条流动的虚线。</summary>
        internal void Arrow(MergeGuideBox from, MergeGuideBox to, float sway, float flow)
        {
            m_arrow = true;
            m_from = from;
            m_to = to;
            m_sway = sway;
            m_flow = flow;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (m_boxes.Count == 0)
                return;
            var area = rectTransform.rect;
            DrawVeil(vh, area);
            foreach (var box in m_boxes)
                DrawEdge(vh, area, box);
            if (m_arrow)
                DrawArrow(vh, area);
        }

        // 按各框的边线把画面切成方块，框内的不画，再补上圆角与框角之间的缺口。
        private void DrawVeil(VertexHelper vh, Rect area)
        {
            m_columns.Clear();
            m_rows.Clear();
            m_columns.Add(0);
            m_columns.Add(area.width);
            m_rows.Add(0);
            m_rows.Add(area.height / 2);
            m_rows.Add(area.height);
            foreach (var box in m_boxes)
            {
                m_columns.Add(Mathf.Clamp(box.Left, 0, area.width));
                m_columns.Add(Mathf.Clamp(box.Right, 0, area.width));
                m_rows.Add(Mathf.Clamp(box.Top, 0, area.height));
                m_rows.Add(Mathf.Clamp(box.Bottom, 0, area.height));
            }
            m_columns.Sort();
            m_rows.Sort();
            for (int row = 0; row + 1 < m_rows.Count; row++)
            {
                for (int column = 0; column + 1 < m_columns.Count; column++)
                {
                    float left = m_columns[column], right = m_columns[column + 1], top = m_rows[row], bottom = m_rows[row + 1];
                    if (right - left < 0.01f || bottom - top < 0.01f || InBox((left + right) / 2, (top + bottom) / 2))
                        continue;
                    Color high = Veil(top, area.height), low = Veil(bottom, area.height);
                    Quad(vh, area, new Vector2(left, top), new Vector2(right, top), new Vector2(right, bottom),
                        new Vector2(left, bottom), high, high, low, low);
                }
            }
            foreach (var box in m_boxes)
            {
                Outline(m_pathA, box, 0f);
                for (int corner = 0; corner < 4; corner++)
                {
                    var tip = new Vector2(corner is 0 or 3 ? box.Right : box.Left, corner < 2 ? box.Bottom : box.Top);
                    int center = Vertex(vh, area, tip, Veil(tip.y, area.height));
                    for (int i = 0; i < CORNER_STEPS; i++)
                    {
                        var point = m_pathA[corner * CORNER_STEPS + i];
                        int index = Vertex(vh, area, point, Veil(point.y, area.height));
                        if (i > 0)
                            vh.AddTriangle(center, index - 1, index);
                    }
                }
            }
        }

        private bool InBox(float x, float y)
        {
            foreach (var box in m_boxes)
            {
                if (x > box.Left && x < box.Right && y > box.Top && y < box.Bottom)
                    return true;
            }
            return false;
        }

        // 框外八层柔光由密到疏，框线上渐变粗描边，内侧再压一条浅色细线。
        private void DrawEdge(VertexHelper vh, Rect area, MergeGuideBox box)
        {
            for (int i = 0; i < GLOW_LAYERS; i++)
            {
                Color near = Fade(s_glow, 1f - Mathf.Pow(1f - GLOW_ALPHA, GLOW_LAYERS - i));
                Color far = Fade(s_glow, 1f - Mathf.Pow(1f - GLOW_ALPHA, GLOW_LAYERS - i - 1));
                Ring(vh, area, box, i * GLOW_STEP, (i + 1) * GLOW_STEP, near, near, near, far, far, far);
            }
            float half = m_edge / 2;
            Color top = s_edgeTop, middle = s_edgeMiddle, bottom = s_edgeBottom;
            Color clearTop = Fade(top, 0), clearMiddle = Fade(middle, 0), clearBottom = Fade(bottom, 0);
            Ring(vh, area, box, -half - FEATHER, -half, clearTop, clearMiddle, clearBottom, top, middle, bottom);
            Ring(vh, area, box, -half, half, top, middle, bottom, top, middle, bottom);
            Ring(vh, area, box, half, half + FEATHER, top, middle, bottom, clearTop, clearMiddle, clearBottom);
            Color inner = s_inner, clear = Fade(s_inner, 0);
            Ring(vh, area, box, -6f - FEATHER, -6f, clear, clear, clear, inner, inner, inner);
            Ring(vh, area, box, -6f, -2f, inner, inner, inner, inner, inner, inner);
            Ring(vh, area, box, -2f, -2f + FEATHER, inner, inner, inner, clear, clear, clear);
        }

        // 圆角框外扩 from 到 to 之间的一圈，两侧各按上、中、下三色渐变。
        private void Ring(VertexHelper vh, Rect area, MergeGuideBox box, float from, float to, Color topA, Color middleA, Color bottomA,
            Color topB, Color middleB, Color bottomB)
        {
            Outline(m_pathA, box, from);
            Outline(m_pathB, box, to);
            int first = vh.currentVertCount, count = m_pathA.Length;
            for (int i = 0; i < count; i++)
            {
                Vertex(vh, area, m_pathA[i], Blend(topA, middleA, bottomA, (m_pathA[i].y - box.Top) / box.Height));
                Vertex(vh, area, m_pathB[i], Blend(topB, middleB, bottomB, (m_pathB[i].y - box.Top) / box.Height));
            }
            for (int i = 0; i < count; i++)
            {
                int a = first + i * 2, b = first + (i + 1) % count * 2;
                vh.AddTriangle(a, a + 1, b + 1);
                vh.AddTriangle(a, b + 1, b);
            }
        }

        // 圆角框外扩 offset 后的轮廓：右下、左下、左上、右上四个角，每角一段弧。
        private static void Outline(Vector2[] path, MergeGuideBox box, float offset)
        {
            float radius = RADIUS * box.Scale;
            float x = box.Width / 2 - radius, y = box.Height / 2 - radius;
            for (int corner = 0; corner < 4; corner++)
            {
                float centerX = box.X + (corner is 0 or 3 ? x : -x), centerY = box.Y + (corner < 2 ? y : -y);
                for (int i = 0; i < CORNER_STEPS; i++)
                {
                    float angle = (corner + i / (CORNER_STEPS - 1f)) * Mathf.PI / 2;
                    path[corner * CORNER_STEPS + i] = new Vector2(centerX + (radius + offset) * Mathf.Cos(angle),
                        centerY + (radius + offset) * Mathf.Sin(angle));
                }
            }
        }

        private void DrawArrow(VertexHelper vh, Rect area)
        {
            Vector2 from = new Vector2(m_from.X, m_from.Y), to = new Vector2(m_to.X, m_to.Y);
            float scale = m_from.Scale, length = Vector2.Distance(from, to) / scale;
            Vector2 along = (to - from).normalized * scale, across = new Vector2(-along.y, along.x);
            Vector2 At(float x, float y) => from + along * x + across * y;

            bool near = length < 230f;
            if (!near)
            {
                const float dash = 9f, period = 28f, start = 64f;
                float end = length - 80f;
                for (float x = start - period + Mathf.Repeat(m_flow, period); x < end; x += period)
                {
                    float a = Mathf.Max(x, start), b = Mathf.Min(x + dash, end);
                    if (b > a)
                        Capsule(vh, area, At(a, 0), At(b, 0), 5f * scale, s_dash);
                }
            }
            float head = (near ? length / 2 : length - 94f) + m_sway;
            for (int side = -1; side <= 1; side += 2)
            {
                float offset = side * 13f;
                Vector2 tail = At(head + offset - 8, -19), tip = At(head + offset + 9, 0), other = At(head + offset - 8, 19);
                Capsule(vh, area, tail, tip, 8.5f * scale, s_arrowEdge);
                Capsule(vh, area, tip, other, 8.5f * scale, s_arrowEdge);
                Capsule(vh, area, tail, tip, 4.5f * scale, s_arrowFace);
                Capsule(vh, area, tip, other, 4.5f * scale, s_arrowFace);
            }
        }

        // 圆头粗线，外缘一像素渐隐。
        private void Capsule(VertexHelper vh, Rect area, Vector2 from, Vector2 to, float radius, Color line)
        {
            const int steps = 8;
            float angle = Mathf.Atan2(to.y - from.y, to.x - from.x) - Mathf.PI / 2;
            int center = Vertex(vh, area, (from + to) / 2, line), first = vh.currentVertCount;
            for (int i = 0; i < 2 * (steps + 1); i++)
            {
                var end = i <= steps ? to : from;
                float a = angle + (i <= steps ? i : i - 1) * Mathf.PI / steps;
                var direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Vertex(vh, area, end + direction * radius, line);
                Vertex(vh, area, end + direction * (radius + FEATHER), Fade(line, 0));
            }
            int count = 2 * (steps + 1);
            for (int i = 0; i < count; i++)
            {
                int a = first + i * 2, b = first + (i + 1) % count * 2;
                vh.AddTriangle(center, a, b);
                vh.AddTriangle(a, a + 1, b + 1);
                vh.AddTriangle(a, b + 1, b);
            }
        }

        private Color Veil(float y, float height) => Fade(Blend(s_veilTop, s_veilMiddle, s_veilBottom, y / height), m_veil);

        private static Color Blend(Color top, Color middle, Color bottom, float t) =>
            t < 0.5f ? Color.Lerp(top, middle, t * 2f) : Color.Lerp(middle, bottom, t * 2f - 1f);

        private static Color Fade(Color value, float alpha)
        {
            value.a = alpha;
            return value;
        }

        private static Color Rgb(int value) => new Color32((byte)(value >> 16), (byte)(value >> 8), (byte)value, 255);

        private static void Quad(VertexHelper vh, Rect area, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color colorA, Color colorB,
            Color colorC, Color colorD)
        {
            int first = Vertex(vh, area, a, colorA);
            Vertex(vh, area, b, colorB);
            Vertex(vh, area, c, colorC);
            Vertex(vh, area, d, colorD);
            vh.AddTriangle(first, first + 1, first + 2);
            vh.AddTriangle(first, first + 2, first + 3);
        }

        private static int Vertex(VertexHelper vh, Rect area, Vector2 point, Color value)
        {
            vh.AddVert(new Vector3(area.xMin + point.x, area.yMax - point.y), value, Vector2.zero);
            return vh.currentVertCount - 1;
        }
    }
}
