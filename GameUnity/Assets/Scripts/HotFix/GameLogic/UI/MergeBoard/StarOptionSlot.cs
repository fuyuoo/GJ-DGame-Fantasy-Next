using System;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>日程窗口的一个选项或拍点：透明的点击范围和名称。色球和拍点由 <see cref="StarLights"/> 画。</summary>
    public partial class StarOptionSlot
    {
        private Action m_pick;

        internal Button Button => m_btnOption;
        internal Text Label => m_textOption;

        internal void Init(int index, Action pick)
        {
            m_btnOption.name = "StarOption" + index;
            m_textOption.name = "StarOptionName" + index;
            m_pick = pick;
        }

        /// <param name="hit">点击范围的宽高。</param>
        /// <param name="hitDrop">点击范围的中心比色球低多少。</param>
        /// <param name="labelDrop">名称的中心比色球低多少。</param>
        internal void Lay(Vector2 hit, float hitDrop, float labelDrop)
        {
            var rect = (RectTransform)m_btnOption.transform;
            rect.sizeDelta = hit;
            rect.anchoredPosition = Vector2.down * hitDrop;
            m_textOption.rectTransform.anchoredPosition = Vector2.down * labelDrop;
        }

        private partial void OnClickOptionBtn() => m_pick();
    }
}
