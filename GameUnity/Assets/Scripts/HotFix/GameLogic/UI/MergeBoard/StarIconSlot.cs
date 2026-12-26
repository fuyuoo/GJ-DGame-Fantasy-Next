using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>日程窗口里只有一张图标的子块：后台的造型道具、领取时飞的棋子。</summary>
    public partial class StarIconSlot
    {
        internal Image Icon => m_imgStarIcon;

        /// <param name="name">图标节点的名字。飞的棋子按第几项奖励起名，每次领取可能不同。</param>
        internal void Show(string name, Sprite sprite)
        {
            m_imgStarIcon.name = name;
            m_imgStarIcon.sprite = sprite;
        }
    }
}
