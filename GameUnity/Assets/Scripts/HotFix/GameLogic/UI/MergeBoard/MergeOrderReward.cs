using System.Threading;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>订单卡上的一项奖励：奖励图标和「+数量」。</summary>
    public partial class MergeOrderReward
    {
        /// <summary>奖励图标：订单完成时这条奖励从它飞出（来源从订单卡上的奖励图标弹出）。</summary>
        public Transform Icon => m_imgIcon.transform;

        /// <param name="icon">奖励的图标。</param>
        /// <param name="count">奖励数量。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Set(string icon, int count, CancellationToken token)
        {
            m_imgIcon.SetSprite(icon, cancellationToken: token);
            m_textCount.text = $"+{count}";
        }
    }
}
