using UnityEngine;

namespace GameLogic
{
    /// <summary>结算里的一项奖励：图标、数量，第 5、6 天下面还有名称。</summary>
    public partial class StarPrizeSlot
    {
        internal RectTransform Icon => m_imgPrize.rectTransform;

        internal void Init(int index)
        {
            m_imgPrize.name = "StarPrize" + index;
            m_textPrizeCount.name = "StarPrizeCount" + index;
            m_textPrizeName.name = "StarPrizeName" + index;
        }

        /// <param name="place">图标的中心，相对这一项。</param>
        internal void ShowIcon(Sprite sprite, Vector2 place, float size)
        {
            m_imgPrize.sprite = sprite;
            Icon.anchoredPosition = place;
            Icon.sizeDelta = Vector2.one * size;
        }

        /// <param name="size">策划版字号。</param>
        internal void ShowCount(int count, Vector2 place, int size)
        {
            m_textPrizeCount.text = "×" + count;
            StarScheduleUI.Caption(m_textPrizeCount, place, size, Color.white);
            StarFont.Count(m_textPrizeCount, size);
        }

        /// <param name="name">为空时不显示名称。</param>
        internal void ShowName(string name)
        {
            m_textPrizeName.gameObject.SetActive(name != null);
            if (name == null) return;
            m_textPrizeName.text = name;
            StarScheduleUI.Caption(m_textPrizeName, m_textPrizeName.rectTransform.anchoredPosition, 35, Color.white);
        }

        internal void Fade(float alpha)
        {
            m_imgPrize.canvasRenderer.SetAlpha(alpha);
            m_textPrizeCount.canvasRenderer.SetAlpha(alpha);
            m_textPrizeName.canvasRenderer.SetAlpha(alpha);
        }
    }
}
