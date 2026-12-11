using System.Threading;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>奖励弹窗里的一项奖励：图标和数量。</summary>
    public partial class MergePopupReward
    {
        /// <param name="icon">奖励的图标。</param>
        /// <param name="count">奖励数量。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Set(string icon, int count, CancellationToken token)
        {
            m_imgIcon.SetSprite(icon, cancellationToken: token);
            m_textCount.text = count.ToString();
        }

        /// <summary>奖励图标当前的世界坐标：领取时这项奖励从这里飞出。</summary>
        public Vector3 IconPosition => m_imgIcon.rectTransform.position;
    }
}
