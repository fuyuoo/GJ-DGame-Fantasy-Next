using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 相纸上照片的四边以原边线为中线渐隐约 1 个屏幕像素，斜放时不起台阶。结算、相册大图、相册格子和昨日照片共用；
    /// 只改显示用的网格，成片和导出图不变。
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public sealed class StarPhotoEdge : BaseMeshEffect
    {
        // 边线两侧各渐隐多少设计像素。
        internal const float FADE = .5f;

        float m_fade = FADE;

        /// <summary>照片连同相纸的缩放，渐隐不跟着缩放。</summary>
        internal void Fit(float scale)
        {
            m_fade = FADE / scale;
            graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive()) return;
            // RawImage 的四个顶点从左下起，第 2 个是右上。
            UIVertex low = default, high = default;
            mesh.PopulateUIVertex(ref low, 0);
            mesh.PopulateUIVertex(ref high, 2);
            Vector2 from = low.position, size = (Vector2)high.position - from;
            Vector2 uv = low.uv0, span = (Vector2)high.uv0 - uv;
            var inset = new Vector2(m_fade / size.x, m_fade / size.y);
            Color32 solid = low.color, clear = solid;
            clear.a = 0;
            mesh.Clear();
            void Corner(float x, float y, float side, Color32 color)
            {
                var at = new Vector2(x + (x > 0 ? side : -side) * inset.x, y + (y > 0 ? side : -side) * inset.y);
                mesh.AddVert(from + Vector2.Scale(size, at), color, uv + Vector2.Scale(span, at));
            }
            // 每个角先内后外，逆时针一圈。
            for (int i = 0; i < 4; i++)
            {
                float x = i is 1 or 2 ? 1 : 0, y = i >= 2 ? 1 : 0;
                Corner(x, y, -1, solid);
                Corner(x, y, 1, clear);
                int a = 2 * i, b = 2 * ((i + 1) % 4);
                mesh.AddTriangle(a, a + 1, b + 1);
                mesh.AddTriangle(a, b + 1, b);
            }
            mesh.AddTriangle(0, 2, 4);
            mesh.AddTriangle(0, 4, 6);
        }
    }
}
