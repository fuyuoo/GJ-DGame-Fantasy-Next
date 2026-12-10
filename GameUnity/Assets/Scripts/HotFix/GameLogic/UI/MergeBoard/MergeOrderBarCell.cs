using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 订单栏单元：临时奖励仓入口、领取日奖励入口和订单卡共用一个模板，每个实例只打开其中一种子块（见 <see cref="MergeOrderBar"/>）。
    /// 三种子块的按钮都转给同一个点击回调。
    /// </summary>
    public partial class MergeOrderBarCell
    {
        private Action m_onClick;
        private MergeOrderRequirement[] m_requirements;
        private MergeOrderReward[] m_rewards;

        /// <summary>订单卡：交付的棋子飞向它，完成时弹一下再缩小。</summary>
        public RectTransform Card => m_rectCard;

        /// <summary>订单卡上的交付按钮，订单凑齐时显示。</summary>
        public GameObject Deliver => m_btnDeliver.gameObject;

        /// <summary>订单卡的需求项，按模板顺序。</summary>
        public IReadOnlyList<MergeOrderRequirement> Requirements => m_requirements;

        /// <summary>订单卡的奖励项，按模板顺序。</summary>
        public IReadOnlyList<MergeOrderReward> Rewards => m_rewards;

        /// <summary>临时奖励仓入口显示的栈顶棋子图标。</summary>
        public Image DepotTop => m_imgDepotTop;

        /// <summary>临时奖励仓入口角标上的数量。</summary>
        public Text DepotCount => m_textDepotCount;

        /// <summary>领取日奖励入口的礼包按钮，循环呼吸提示可以领取。</summary>
        public Transform ClaimButton => m_btnClaim.transform;

        /// <summary>领取日奖励入口的提示气泡。</summary>
        public Transform ClaimBubble => m_tfClaimBubble;

        protected override void OnCreate()
        {
            m_requirements = new[]
            {
                CreateWidget<MergeOrderRequirement>(m_itemRequirement0),
                CreateWidget<MergeOrderRequirement>(m_itemRequirement1)
            };
            m_rewards = new[] { CreateWidget<MergeOrderReward>(m_itemReward0), CreateWidget<MergeOrderReward>(m_itemReward1) };
        }

        /// <summary>打开临时奖励仓入口；来源的倒计时文字不用。</summary>
        public void OpenDepot(Action onClick)
        {
            m_onClick = onClick;
            m_goDepot.SetActive(true);
            m_goDepotCountdown.SetActive(false);
        }

        /// <summary>打开领取日奖励入口。</summary>
        public void OpenClaim(Action onClick)
        {
            m_onClick = onClick;
            m_goClaim.SetActive(true);
        }

        /// <summary>打开订单卡，点交付按钮时回调。</summary>
        public void OpenCard(Action onDeliver)
        {
            m_onClick = onDeliver;
            m_rectCard.gameObject.SetActive(true);
        }

        private partial void OnClickDeliverBtn() => m_onClick?.Invoke();

        private partial void OnClickDepotBtn() => m_onClick?.Invoke();

        private partial void OnClickClaimBtn() => m_onClick?.Invoke();
    }
}
