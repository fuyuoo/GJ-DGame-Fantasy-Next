using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>道具棋子待机动效的一层：显示 <see cref="MergeToolIdleMotion"/> 画好的共用网格，自己不生成也不销毁它。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MergeToolIdleLayer : MaskableGraphic
    {
        private Texture m_texture;
        private Mesh m_shape;

        public override Texture mainTexture => m_texture != null ? m_texture : s_WhiteTexture;

        internal void Use(Mesh shape, Texture texture)
        {
            m_shape = shape;
            m_texture = texture;
            SetAllDirty();
        }

        /// <summary>共用网格重画过：只换渲染器里的网格，不走布局和重建。</summary>
        internal void Refresh() => canvasRenderer.SetMesh(m_shape);

        protected override void UpdateGeometry()
        {
            if (m_shape == null)
                canvasRenderer.Clear();
            else
                canvasRenderer.SetMesh(m_shape);
        }
    }
}
