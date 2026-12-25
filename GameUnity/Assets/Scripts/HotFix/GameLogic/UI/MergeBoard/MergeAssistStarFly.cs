using UnityEngine;

namespace GameLogic
{
    /// <summary>从订单卡飞向礼盒的一颗应援星，每次飞行从入口的模板 <c>m_itemAssistStarFly</c> 克隆一份。</summary>
    public partial class MergeAssistStarFly
    {
        /// <param name="glow">带光：这颗星攒满了可领的一盒。</param>
        internal void ShowGlow(bool glow) => m_imgAssistStarGlow.gameObject.SetActive(glow);

        /// <param name="position">在父节点里的位置。</param>
        /// <param name="scale">星星的缩放，光不跟着变。</param>
        internal void Place(Vector2 position, float scale)
        {
            rectTransform.localPosition = position;
            m_imgAssistStar.rectTransform.localScale = Vector3.one * scale;
        }
    }
}
