using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 第 1 天后台那颗大星星的着色：只换颜色，保留原画水晶切面的明暗。
    /// 每种颜色画一次，得到一小块盖在原画上的贴片，归 <see cref="StarPhotoComposer"/> 释放。
    /// </summary>
    internal sealed class StarJewel
    {
        internal static readonly int ANCHOR = Shader.PropertyToID("_JewelAnchor");
        /// <summary>贴片范围，策划版原画的像素坐标，左上原点。</summary>
        internal static RectInt Area => new(300, 312, 242, 215);
        // 素材四边各补过 1～2 像素。
        private const int PAD = 1;

        private readonly StarPhotoComposer m_composer;
        private readonly Texture m_wings;
        private readonly RenderTexture[] m_faces;

        /// <summary>贴片在整张原画里的位置，用作锚点。</summary>
        public readonly Rect Anchor;

        public StarJewel(StarPhotoComposer composer, Sprite wings, int tones)
        {
            m_composer = composer;
            m_wings = wings.texture;
            m_faces = new RenderTexture[tones];
            float width = m_wings.width, height = m_wings.height;
            Anchor = new Rect((Area.x + PAD) / width, 1 - (Area.yMax + PAD) / height, Area.width / width, Area.height / height);
        }

        public RenderTexture Face(int index, Color tone, Color light, Color deep) =>
            m_faces[index] ??= m_composer.Jewel(m_wings, Area, Anchor, tone, light, deep);
    }
}
