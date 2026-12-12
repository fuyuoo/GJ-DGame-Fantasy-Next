using System;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 订单栏单元：临时奖励仓入口、领取日奖励入口和订单卡共用一个模板，每个实例只打开其中一种子块（见 <see cref="MergeOrderBar"/>）。
    /// 三种子块的按钮都转给同一个点击回调；订单卡的需求图标另有回调（打开详情页）。
    /// </summary>
    public partial class MergeOrderBarCell
    {
        // 来源 OrdeItem_Logic 的动效按 30fps 的帧数写。
        private const float FRAME_SECONDS = 1f / 30f;
        private static readonly Vector3 s_shakeScale = new(1.15f, 1.3f, 1f);
        private static readonly float[] s_deliverJumps = { 1.2f, 0.8f, 1.1f, 0.9f, 1.05f, 1f };
        private const float DELIVER_JUMP_PAUSE_SECONDS = 2f;

        private Action m_onClick;
        private MergeOrderRequirement[] m_requirements;
        private MergeOrderReward[] m_rewards;
        private ParticleSystem[] m_readyParticles;

        /// <summary>订单卡：交付的棋子飞向它，完成时弹一下再缩小。</summary>
        public RectTransform Card => m_rectCard;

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
            m_readyParticles = m_goOrderReadyGlow.GetComponentsInChildren<ParticleSystem>(true)
                .Concat(m_goOrderReadyBurst.GetComponentsInChildren<ParticleSystem>(true)).ToArray();
        }

        /// <summary>
        /// 来源 SetFinishBtnActive：可交付时显示交付按钮并循环纵向跳动；不可交付时停跳复位，两个可交付特效一起隐藏。
        /// 特效只由 <see cref="PlayBecameDeliverable"/> 打开，打开页面、恢复后已可交付的卡不补播（同来源门禁）。
        /// </summary>
        public void ShowDeliverable(bool deliverable)
        {
            var button = m_btnDeliver.transform;
            if (deliverable == button.gameObject.activeSelf)
                return;

            DOTween.Kill(button);
            button.localScale = Vector3.one;
            button.gameObject.SetActive(deliverable);
            if (!deliverable)
            {
                StopDeliverableEffects();
                return;
            }

            // 来源 StartFinishBtnLoop：6 段各 4 帧，停 2 秒再循环。
            var jump = DOTween.Sequence().SetTarget(button);
            foreach (float scale in s_deliverJumps)
                jump.Append(button.DOScaleY(scale, 4 * FRAME_SECONDS));
            jump.AppendInterval(DELIVER_JUMP_PAUSE_SECONDS).SetLoops(-1).SetLink(button.gameObject);
        }

        /// <summary>
        /// 来源 PresentFinishableAppearance：订单刚变为可交付时从头播一次光晕彩带与爆光（来源实例两者都不循环），
        /// 再照来源 DoShake 抖一下卡片；卡片还在入场弹出时不抖，不打断弹出。
        /// </summary>
        public void PlayBecameDeliverable()
        {
            StopDeliverableEffects();
            // 粒子启用时自己起播。
            m_goOrderReadyGlow.SetActive(true);
            m_goOrderReadyBurst.SetActive(true);
            if (DOTween.IsTweening(m_rectCard))
                return;

            m_rectCard.localScale = Vector3.one;
            DOTween.Sequence().SetTarget(m_rectCard)
                .Append(m_rectCard.DOScale(s_shakeScale, 6 * FRAME_SECONDS))
                .Append(m_rectCard.DOScale(Vector3.one, 10 * FRAME_SECONDS))
                .SetLink(m_rectCard.gameObject);
        }

        /// <summary>停下并隐藏两个可交付特效：不可交付时，以及跳到终态（恢复、切后台、服务器纠正）时。</summary>
        public void StopDeliverableEffects()
        {
            foreach (var particle in m_readyParticles)
                particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            m_goOrderReadyGlow.SetActive(false);
            m_goOrderReadyBurst.SetActive(false);
        }

        /// <summary>打开临时奖励仓入口；来源的倒计时文字不用。</summary>
        public void OpenDepot(Action onClick)
        {
            m_onClick = onClick;
            m_goDepot.SetActive(true);
            m_goDepotCountdown.SetActive(false);
        }

        /// <summary>打开领取日奖励入口；礼包发光（来源 fx_card_glow_001）随入口一起显隐。</summary>
        public void OpenClaim(Action onClick)
        {
            m_onClick = onClick;
            m_goClaim.SetActive(true);
            m_goClaimGlow.SetActive(true);
        }

        /// <summary>打开订单卡，点交付按钮时回调 <paramref name="onDeliver"/>，点需求图标时用需求棋子 ID 回调 <paramref name="onRequirement"/>。</summary>
        public void OpenCard(Action onDeliver, Action<int> onRequirement)
        {
            m_onClick = onDeliver;
            foreach (var requirement in m_requirements)
                requirement.Init(onRequirement);
            m_rectCard.gameObject.SetActive(true);
        }

        private partial void OnClickDeliverBtn() => m_onClick();

        private partial void OnClickDepotBtn() => m_onClick();

        private partial void OnClickClaimBtn() => m_onClick();
    }
}
