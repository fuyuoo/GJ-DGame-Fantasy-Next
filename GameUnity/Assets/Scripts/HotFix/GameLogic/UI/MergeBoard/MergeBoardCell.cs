using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>棋盘格：来源工程的 Slot 与放在 ItemRoot 下的 Item，按格子状态切换遮罩、半遮罩和气泡外观。</summary>
    public sealed class MergeBoardCell : UIWidget
    {
        // 来源 ItemViewMono.SetStatus：半遮罩棋子压暗。
        private static readonly Color s_halfMaskTint = new(0.666f, 0.666f, 0.666f, 1f);
        // 订单底板没有默认图：第一次加载完成前不画，免得空图显示成白块。
        private static readonly Action<Image> s_drawLoaded = image => image.enabled = true;
        private Transform m_tfItemRoot;
        private Image m_imgIcon;
        private GameObject m_goBubble;
        private GameObject m_goHalfMask;
        private GameObject m_goDayMask;
        private Text m_textUnlockDay;
        private GameObject m_goRewardMask;
        private Image m_imgReward;
        private Text m_textRewardCount;
        private GameObject m_goMaxLevel;
        private GameObject m_goEmitterBadge;
        private GameObject m_goEmitterStamina;
        private GameObject m_goLandingRing;
        private ParticleSystem[] m_landingRingParticles;
        private float m_landingRingSeconds;
        private Tween m_landingRingTimer;
        private GameObject m_goCharge;
        private Image m_imgChargeMask;
        private CanvasGroup m_canvasGroup;
        private Image m_imgOrderBadge;
        private bool m_dragging;
        private CancellationToken m_destroyToken;

        /// <summary>棋子节点，合成时飞向目标格。</summary>
        public RectTransform Item { get; private set; }
        /// <summary>盖住整格的遮罩，解开时收起。</summary>
        public RectTransform Mask { get; private set; }
        /// <summary>罩在棋子上的气泡，释放或戳破时收起。</summary>
        public RectTransform Bubble { get; private set; }

        protected override void ScriptGenerator()
        {
            m_tfItemRoot = FindChild("ItemRoot");
            Item = (RectTransform)FindChild("ItemRoot/Item");
            m_imgIcon = FindChildComponent<Image>("ItemRoot/Item/GameImage");
            Bubble = (RectTransform)FindChild("ItemRoot/Item/GameImage/BubbleMask");
            m_goBubble = Bubble.gameObject;
            m_goMaxLevel = FindChild("ItemRoot/Item/Superscript/IsMax").gameObject;
            // 来源运行时把角标粒子和落地光环从池里挂到格子上，这里直接嵌在 Prefab 里（默认隐藏）。
            // 角标粒子的 lizi 是星星、dianli 是体力闪电；光环在棋子后层。
            m_goEmitterBadge = FindChild("ItemRoot/Item/Superscript/Transmitter/BoardItemTransmitterHintEffect").gameObject;
            m_goEmitterStamina = FindChild("ItemRoot/Item/Superscript/Transmitter/BoardItemTransmitterHintEffect/dianli")
                .gameObject;
            m_goLandingRing = FindChild("ItemRoot/Item/RearFX/BoardItemEmitterLandingRingEffect").gameObject;
            m_landingRingParticles = m_goLandingRing.GetComponentsInChildren<ParticleSystem>(true);
            // 来源 BoardItemEffectPresentation：一次性粒子播放 延迟 + 时长 + 寿命 后收起。
            foreach (var particle in m_landingRingParticles)
            {
                var main = particle.main;
                m_landingRingSeconds = Mathf.Max(m_landingRingSeconds,
                    main.startDelay.constantMax + main.duration + main.startLifetime.constantMax);
            }
            m_goCharge = FindChild("ItemRoot/Item/Superscript/CDImg").gameObject;
            m_imgChargeMask = FindChildComponent<Image>("ItemRoot/Item/Superscript/CDImg/CDMask");
            m_canvasGroup = Item.GetComponent<CanvasGroup>();
            m_goHalfMask = FindChild("ItemRoot/Item/LockImage").gameObject;
            Mask = (RectTransform)FindChild("Mask");
            m_goDayMask = FindChild("Mask/LevelMask").gameObject;
            m_textUnlockDay = FindChildComponent<Text>("Mask/LevelMask/Level");
            m_goRewardMask = FindChild("Mask/BonusMask").gameObject;
            m_imgReward = FindChildComponent<Image>("Mask/BonusMask/BonusImg");
            m_textRewardCount = FindChildComponent<Text>("Mask/BonusMask/BonusTxt");
            m_imgOrderBadge = FindChildComponent<Image>("Background/bgImage");
            m_imgOrderBadge.enabled = false;
            m_destroyToken = gameObject.GetCancellationTokenOnDestroy();
        }

        // 棋子图标由棋盘格从图标缓存同步取图（落地当帧就有图），加载失败时不显示。
        // 订单底板和奖励图标按地址异步设置：有没有图按地址判断显隐；不显示时只隐藏节点、不清图片，下次显示的请求替换旧图。

        /// <summary>来源 SlotViewMono.ApplyOrderBadge：订单需要的棋子所在的格子垫一块底板，空为不显示。</summary>
        /// <param name="badge">底板图片地址。</param>
        public void ShowOrderBadge(string badge)
        {
            m_imgOrderBadge.gameObject.SetActive(badge != null);
            m_imgOrderBadge.SetSprite(badge, callback: s_drawLoaded, cancellationToken: m_destroyToken);
        }

        /// <param name="view">这一格的显示内容。</param>
        /// <param name="icon">棋子图标；没有棋子或加载失败为空。</param>
        /// <param name="rewardIcon">奖励遮罩的奖励图标地址，空为不显示奖励。</param>
        /// <param name="charge">发射器剩余充能时间占一个充能周期的比例，0 为没有在充能。</param>
        internal void Show(MergeCellView view, Sprite icon, string rewardIcon, float charge)
        {
            var state = view.State;
            // 发射器右下角的角标粒子只按界面逻辑给的三态显隐（充能中为无）：星星常在，手动发射器再加体力闪电。
            m_goEmitterBadge.SetActive(view.EmitterBadge != MergeEmitterBadge.None);
            m_goEmitterStamina.SetActive(view.EmitterBadge == MergeEmitterBadge.StarAndStamina);
            m_goMaxLevel.SetActive(view.MaxLevel);
            ShowCharge(charge);
            Item.gameObject.SetActive(view.Piece != 0);
            m_imgIcon.sprite = icon;
            m_imgIcon.enabled = icon != null;
            m_goBubble.SetActive(state == CellState.Bubble);
            m_goHalfMask.SetActive(state == CellState.HalfMask);
            m_imgIcon.color = state == CellState.HalfMask ? s_halfMaskTint : Color.white;
            Mask.gameObject.SetActive(state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask);
            m_goDayMask.SetActive(state == CellState.DayMask && view.UnlockDay > 0);
            m_textUnlockDay.text = view.UnlockDay.ToString();
            m_goRewardMask.SetActive(state == CellState.RewardMask && rewardIcon != null);
            m_imgReward.SetSprite(rewardIcon, cancellationToken: m_destroyToken);
            int rewardCount = rewardIcon == null ? 0 : view.RewardCount;
            m_textRewardCount.gameObject.SetActive(rewardCount > 1);
            m_textRewardCount.text = rewardCount.ToString();
        }

        /// <summary>只更新充能遮罩：充能中显示时钟遮罩并按剩余比例填充。</summary>
        public void ShowCharge(float charge)
        {
            m_goCharge.SetActive(charge > 0f);
            m_imgChargeMask.fillAmount = charge;
        }

        /// <summary>来源 ShowLandingRingFx：发射器产物落到这一格时在棋子后层播一圈光环，播完收起；正在播时从头重播。</summary>
        public void PlayLandingRing()
        {
            StopLandingRing();
            // 光环粒子启用时自己起播。
            m_goLandingRing.SetActive(true);
            m_landingRingTimer = DOVirtual.DelayedCall(m_landingRingSeconds, StopLandingRing, false)
                .SetTarget(m_goLandingRing).SetLink(gameObject);
        }

        /// <summary>停掉并收起落地光环；没在播时不变。</summary>
        public void StopLandingRing()
        {
            m_landingRingTimer?.Kill();
            m_landingRingTimer = null;
            foreach (var particle in m_landingRingParticles)
                particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            m_goLandingRing.SetActive(false);
        }

        /// <summary>
        /// 拖起棋子：棋子挂到飞行层，画在其他格子上面；拖动中不挡住指针，松手时才能命中下面的格子。
        /// </summary>
        public void BeginDrag(Transform flyLayer)
        {
            m_dragging = true;
            m_canvasGroup.blocksRaycasts = false;
            Item.SetParent(flyLayer, true);
        }

        /// <summary>拖动中的棋子跟着指针走；没有拖起时不动。</summary>
        public void DragTo(Vector3 position)
        {
            if (m_dragging)
                Item.position = position;
        }

        /// <summary>棋子回到自己的格子；没有拖起时不动。</summary>
        public void EndDrag()
        {
            if (!m_dragging)
                return;

            m_dragging = false;
            Item.SetParent(m_tfItemRoot, false);
            Item.SetSiblingIndex(0);
            Item.localPosition = Vector3.zero;
            Item.localScale = Vector3.one;
            m_canvasGroup.blocksRaycasts = true;
        }
    }
}
