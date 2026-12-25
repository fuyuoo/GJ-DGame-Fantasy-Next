using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>相册虚化图上面的三段渐变、左上暖光、淡色罩和闪星，网格和大图共用。画法在 <see cref="StarLights"/>。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class StarAlbumSky : MaskableGraphic
    {
        private Color m_top, m_middle, m_bottom, m_tint;
        private float m_clock;

        protected override void Awake()
        {
            useLegacyMeshGeneration = false;
            base.Awake();
        }

        internal void Paint(Color top, Color middle, Color bottom, Color tint)
        {
            (m_top, m_middle, m_bottom, m_tint) = (top, middle, bottom, tint);
            SetVerticesDirty();
        }

        internal void Tick(float clock)
        {
            m_clock = clock;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper v)
        {
            v.Clear();
            StarLights.AlbumSky(v, rectTransform.rect, m_top, m_middle, m_bottom, m_tint);
            StarLights.AlbumStars(v, rectTransform.rect.width / 1080, m_clock);
        }
    }
}
