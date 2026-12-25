using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 等宽的文字描边，照画布 <c>strokeText</c>：线宽的一半露在字外，转角是圆的。字的颜色不动，富文本的分段颜色照旧。
    /// UGUI 的 <see cref="Outline"/> 只印四个斜角，线宽和拐角都对不上策划版。
    /// </summary>
    [RequireComponent(typeof(Text))]
    public sealed class MergeTextStroke : BaseMeshEffect
    {
        private const int SIDES = 16;
        // 描边上的一点平均被几份字盖住。
        private const float LAYERS = SIDES / 2f;

        [SerializeField] private Color m_color = Color.black;
        [SerializeField] private float m_lineWidth = 6f;

        private readonly List<UIVertex> m_glyphs = new();
        private readonly List<UIVertex> m_mesh = new();

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || mesh.currentVertCount == 0)
                return;

            m_glyphs.Clear();
            m_mesh.Clear();
            mesh.GetUIVertexStream(m_glyphs);
            for (int side = 0; side < SIDES; side++)
            {
                float angle = side * (2f * Mathf.PI / SIDES);
                var offset = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * (m_lineWidth * 0.5f);
                foreach (var glyph in m_glyphs)
                {
                    var vertex = glyph;
                    vertex.position += offset;
                    var color = m_color;
                    // 描边由多份字叠成，字半透明时每一份按层数折算，叠起来才和字一样淡。
                    color.a = 1f - Mathf.Pow(1f - m_color.a * glyph.color.a / 255f, 1f / LAYERS);
                    vertex.color = color;
                    m_mesh.Add(vertex);
                }
            }
            m_mesh.AddRange(m_glyphs);
            mesh.Clear();
            mesh.AddUIVertexTriangleStream(m_mesh);
        }
    }
}
