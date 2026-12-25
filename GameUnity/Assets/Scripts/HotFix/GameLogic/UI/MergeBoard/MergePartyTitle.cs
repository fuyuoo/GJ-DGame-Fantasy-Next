using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>升级派对横幅的大标题：文字略向右倾，底下叠五层立体描边，字面是白到橙的渐变（策划版 <c>partySignature</c>）。</summary>
    [RequireComponent(typeof(Text))]
    public sealed class MergePartyTitle : BaseMeshEffect
    {
        // 每往上一个像素向右偏的像素。
        private const float SHEAR = 0.10f;
        private const int SIDES = 20;
        // 字面加粗的像素和印的份数。
        private const float BOLD = 3.5f;
        private const int BOLD_SIDES = 8;

        // 由下往上的描边层：下移、线宽、颜色。
        private static readonly (float Drop, float Width, Color Color)[] s_layers =
        {
            (14, 33, StarLights.Rgb(0x401054)), (9, 28, StarLights.Rgb(0xfff8ce)), (9, 19, StarLights.Rgb(0xffe2ae)),
            (8, 13, StarLights.Rgb(0xa81e75)), (0, 15, StarLights.Rgb(0xab195e))
        };

        // 字面渐变的色标，位置是离文字中线的像素，向下为正。
        private static readonly (float At, Color Color)[] s_face =
        {
            (-62, StarLights.Rgb(0xffffff)), (-5.24f, StarLights.Rgb(0xfffada)), (0.04f, StarLights.Rgb(0xffec8e)),
            (55.48f, StarLights.Rgb(0xffbd3c)), (70, StarLights.Rgb(0xff8b32))
        };

        // 描边是同一行字印一圈，一个像素上平均叠这么多层。
        private const float OVERLAP = 8f;

        private readonly List<UIVertex> m_glyphs = new();
        private float m_opacity = 1;

        /// <summary>
        /// 整体不透明度。描边叠了很多层，直接用 <c>CanvasGroup</c> 渐隐会比别的内容消失得慢，所以按层数折算；节点自己的 CanvasGroup 不受上级影响。
        /// </summary>
        internal float Opacity
        {
            set
            {
                if (Mathf.Approximately(value, m_opacity))
                    return;
                m_opacity = value;
                graphic.SetVerticesDirty();
            }
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount == 0)
                return;
            m_glyphs.Clear();
            float center = graphic.rectTransform.rect.center.y;
            for (int i = 0; i < mesh.currentVertCount; i++)
            {
                UIVertex vertex = default;
                mesh.PopulateUIVertex(ref vertex, i);
                m_glyphs.Add(vertex);
            }
            mesh.Clear();
            float layer = 1 - Mathf.Pow(1 - m_opacity, 1 / OVERLAP);
            foreach (var (drop, width, color) in s_layers)
                Around(mesh, width / 2, drop, new Color(color.r, color.g, color.b, layer), center);
            // 工程字体比策划版的特粗体细，字面多印一圈加粗。
            float face = 1 - Mathf.Pow(1 - m_opacity, 2f / BOLD_SIDES);
            for (int side = 0; side < BOLD_SIDES; side++)
            {
                float angle = side * (2 * Mathf.PI / BOLD_SIDES);
                var offset = new Vector3(BOLD * Mathf.Cos(angle), BOLD * Mathf.Sin(angle));
                for (int i = 0; i + 3 < m_glyphs.Count; i += 4)
                    Face(mesh, i, center, offset, face);
            }
        }

        // 整行文字沿圆周印一圈，拼出圆角描边。
        private void Around(VertexHelper mesh, float radius, float drop, Color color, float center)
        {
            for (int side = 0; side < SIDES; side++)
            {
                float angle = side * (2 * Mathf.PI / SIDES);
                var offset = new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle) - drop);
                for (int i = 0; i + 3 < m_glyphs.Count; i += 4)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        var vertex = m_glyphs[i + k];
                        vertex.position += offset;
                        Add(mesh, vertex, color, center);
                    }
                    Close(mesh);
                }
            }
        }

        // 每个字按色标切成几条，颜色才不会被整块线性拉平。顶点顺序是左上、右上、右下、左下。
        private void Face(VertexHelper mesh, int glyph, float center, Vector3 offset, float opacity)
        {
            UIVertex a = m_glyphs[glyph], b = m_glyphs[glyph + 1], c = m_glyphs[glyph + 2], d = m_glyphs[glyph + 3];
            a.position += offset;
            b.position += offset;
            c.position += offset;
            d.position += offset;
            float top = center - a.position.y, bottom = center - d.position.y, from = top;
            while (from < bottom)
            {
                float to = bottom;
                foreach (var (at, _) in s_face)
                    if (at > from + 0.01f)
                    {
                        to = Mathf.Min(bottom, at);
                        break;
                    }
                float u = (from - top) / (bottom - top), v = (to - top) / (bottom - top);
                Color upper = Shade(from), lower = Shade(to);
                upper.a = lower.a = opacity;
                Add(mesh, Between(a, d, u), upper, center);
                Add(mesh, Between(b, c, u), upper, center);
                Add(mesh, Between(b, c, v), lower, center);
                Add(mesh, Between(a, d, v), lower, center);
                Close(mesh);
                from = to;
            }
        }

        private static Color Shade(float at)
        {
            for (int i = 1; i < s_face.Length; i++)
                if (at < s_face[i].At)
                    return Color.Lerp(s_face[i - 1].Color, s_face[i].Color,
                        Mathf.InverseLerp(s_face[i - 1].At, s_face[i].At, at));
            return s_face[^1].Color;
        }

        private static UIVertex Between(UIVertex from, UIVertex to, float t)
        {
            from.position = Vector3.Lerp(from.position, to.position, t);
            from.uv0 = Vector4.Lerp(from.uv0, to.uv0, t);
            return from;
        }

        private static void Add(VertexHelper mesh, UIVertex vertex, Color color, float center)
        {
            vertex.position.x += (vertex.position.y - center) * SHEAR;
            color.a *= vertex.color.a / 255f;
            vertex.color = color;
            mesh.AddVert(vertex);
        }

        private static void Close(VertexHelper mesh)
        {
            int n = mesh.currentVertCount;
            mesh.AddTriangle(n - 4, n - 3, n - 2);
            mesh.AddTriangle(n - 2, n - 1, n - 4);
        }
    }
}
