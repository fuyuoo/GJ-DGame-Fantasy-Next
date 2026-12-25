using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>日程标题的填色、描边和投影，照策划版画布上的写法。文字自己的颜色只取不透明度。</summary>
    [RequireComponent(typeof(Text))]
    public sealed class StarTitle : BaseMeshEffect
    {
        internal readonly struct Style
        {
            public readonly Color Top, Middle, Bottom, Edge;
            /// <summary>描边线宽与字号的比，线宽的一半露在字外。</summary>
            public readonly float Stroke;
            public readonly bool Shadow;

            public Style(int top, int middle, int bottom, int edge, float stroke, bool shadow = false)
            {
                Top = StarLights.Rgb(top);
                Middle = StarLights.Rgb(middle);
                Bottom = StarLights.Rgb(bottom);
                Edge = StarLights.Rgb(edge);
                Stroke = stroke;
                Shadow = shadow;
            }

            /// <summary>单色填充。</summary>
            public Style(int fill, int edge, float stroke) : this(fill, fill, fill, edge, stroke) { }
        }

        // 渐变上下两端离文字中线的距离与字号的比。
        const float SPAN = .6f;
        const int SIDES = 16;
        // 投影向下 5.4、模糊 13，用三圈淡色叠出来。
        const float SHADOW_DROP = 5.4f;
        static readonly float[] s_blur = { 2, 6, 10 };
        static readonly Color s_shadow = StarLights.Rgb(0x1d0a33, .035f);

        // 描边是同一行字印一圈，边上的一点大约被半圈盖住，平均叠这么多层。
        const float OVERLAP = SIDES / 2f;

        Style m_style;
        float m_fade = 1, m_groupFade = 1;
        readonly List<UIVertex> m_glyphs = new();

        /// <summary>
        /// 前四天镜头里标题的淡入进度，换样式时回到 1。描边是一圈圈叠出来的，直接调文字的不透明度会让描边先变实，所以描边按叠加次数折算。
        /// </summary>
        internal float Fade
        {
            set
            {
                if (Mathf.Approximately(m_fade, value)) return;
                m_fade = value;
                graphic.SetVerticesDirty();
            }
        }

        internal void Show(in Style style)
        {
            m_style = style;
            m_fade = 1;
            enabled = true;
            graphic.SetVerticesDirty();
        }

        /// <summary>
        /// 上级 <c>CanvasGroup</c> 渐隐到的不透明度。描边叠了很多层，每层都按它变淡时整体会比别的内容消失得慢，这里按层数把每层再调淡。
        /// </summary>
        internal float GroupFade
        {
            set
            {
                if (Mathf.Approximately(value, m_groupFade)) return;
                m_groupFade = value;
                graphic.SetVerticesDirty();
            }
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount == 0) return;
            m_glyphs.Clear();
            for (int i = 0; i < mesh.currentVertCount; i++)
            {
                UIVertex vertex = default;
                mesh.PopulateUIVertex(ref vertex, i);
                m_glyphs.Add(vertex);
            }
            mesh.Clear();
            var text = (Text)graphic;
            float size = StarFont.Planned(text), stroke = m_style.Stroke * size * .5f;
            if (m_style.Shadow)
                foreach (float blur in s_blur) Around(mesh, stroke + blur, SHADOW_DROP, s_shadow);
            var edge = m_style.Edge;
            if (m_groupFade is > 0 and < 1) edge.a *= (1 - Mathf.Pow(1 - m_groupFade, 1 / OVERLAP)) / m_groupFade;
            Around(mesh, stroke, 0, edge);
            float center = text.rectTransform.rect.center.y;
            for (int i = 0; i + 3 < m_glyphs.Count; i += 4) Fill(mesh, i, center, SPAN * size);
        }

        // 整行文字沿半径 radius 的圆周印一圈。
        void Around(VertexHelper mesh, float radius, float drop, Color color)
        {
            if (m_fade < 1) color.a *= 1 - Mathf.Pow(1 - m_fade, 1 / OVERLAP);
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
                        Add(mesh, vertex, color);
                    }
                    Close(mesh);
                }
            }
        }

        // 渐变有三个色标，字跨过中线时在中线处分成上下两块。顶点顺序是左上、右上、右下、左下。
        void Fill(VertexHelper mesh, int glyph, float center, float span)
        {
            UIVertex a = m_glyphs[glyph], b = m_glyphs[glyph + 1], c = m_glyphs[glyph + 2], d = m_glyphs[glyph + 3];
            float top = a.position.y, bottom = d.position.y;
            void Block(UIVertex left, UIVertex right, UIVertex lowRight, UIVertex lowLeft)
            {
                Shade(left);
                Shade(right);
                Shade(lowRight);
                Shade(lowLeft);
                Close(mesh);
            }
            void Shade(UIVertex vertex)
            {
                float up = (vertex.position.y - center) / span;
                var color = Color.Lerp(m_style.Middle, up > 0 ? m_style.Top : m_style.Bottom, Mathf.Abs(up));
                color.a *= m_fade;
                Add(mesh, vertex, color);
            }
            if (top <= center || bottom >= center)
            {
                Block(a, b, c, d);
                return;
            }
            float t = (top - center) / (top - bottom);
            UIVertex left = Between(a, d, t), right = Between(b, c, t);
            Block(a, b, right, left);
            Block(left, right, c, d);
        }

        static UIVertex Between(UIVertex from, UIVertex to, float t)
        {
            from.position = Vector3.Lerp(from.position, to.position, t);
            from.uv0 = Vector4.Lerp(from.uv0, to.uv0, t);
            return from;
        }

        static void Add(VertexHelper mesh, UIVertex vertex, Color color)
        {
            color.a *= vertex.color.a / 255f;
            vertex.color = color;
            mesh.AddVert(vertex);
        }

        static void Close(VertexHelper mesh)
        {
            int n = mesh.currentVertCount;
            mesh.AddTriangle(n - 4, n - 3, n - 2);
            mesh.AddTriangle(n - 2, n - 1, n - 4);
        }
    }
}
