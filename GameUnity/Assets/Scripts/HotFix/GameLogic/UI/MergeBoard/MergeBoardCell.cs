using System;
using System.Threading;
using Cysharp.Threading.Tasks;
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
        // 订单底板和发射器角标没有默认图：第一次加载完成前不画，免得空图显示成白块。
        private static readonly Action<Image> s_drawLoaded = image => image.enabled = true;
        private Image m_imgIcon;
        private GameObject m_goBubble;
        private GameObject m_goHalfMask;
        private GameObject m_goDayMask;
        private Text m_textUnlockDay;
        private GameObject m_goRewardMask;
        private Image m_imgReward;
        private Text m_textRewardCount;
        private Image m_imgEmitterBadge;
        private GameObject m_goCharge;
        private Image m_imgChargeMask;
        private CanvasGroup m_canvasGroup;
        private Image m_imgOrderBadge;
        private bool m_hasEmitterBadge;
        private CancellationToken m_destroyToken;

        /// <summary>棋子节点，合成时飞向目标格。</summary>
        public RectTransform Item { get; private set; }
        /// <summary>盖住整格的遮罩，解开时收起。</summary>
        public RectTransform Mask { get; private set; }
        /// <summary>罩在棋子上的气泡，释放或戳破时收起。</summary>
        public RectTransform Bubble { get; private set; }

        protected override void ScriptGenerator()
        {
            Item = (RectTransform)FindChild("ItemRoot/Item");
            m_imgIcon = FindChildComponent<Image>("ItemRoot/Item/GameImage");
            Bubble = (RectTransform)FindChild("ItemRoot/Item/GameImage/BubbleMask");
            m_goBubble = Bubble.gameObject;
            // 来源的发射器角标是运行时挂到 Transmitter 下的体力图标，这里直接放一张图。
            m_imgEmitterBadge = FindChild("ItemRoot/Item/Superscript/Transmitter").gameObject.AddComponent<Image>();
            m_imgEmitterBadge.raycastTarget = false;
            m_imgEmitterBadge.enabled = false;
            m_goCharge = FindChild("ItemRoot/Item/Superscript/CDImg").gameObject;
            m_imgChargeMask = FindChildComponent<Image>("ItemRoot/Item/Superscript/CDImg/CDMask");
            m_canvasGroup = Item.gameObject.AddComponent<CanvasGroup>();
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

        // 图片都按地址异步设置：有没有图按地址判断显隐；不显示时只隐藏节点、不清图片，下次显示的请求替换旧图。

        /// <summary>来源 SlotViewMono.ApplyOrderBadge：订单需要的棋子所在的格子垫一块底板，空为不显示。</summary>
        /// <param name="badge">底板图片地址。</param>
        public void ShowOrderBadge(string badge)
        {
            m_imgOrderBadge.gameObject.SetActive(badge != null);
            m_imgOrderBadge.SetSprite(badge, callback: s_drawLoaded, cancellationToken: m_destroyToken);
        }

        /// <param name="icon">棋子图标地址，空为没有棋子。</param>
        /// <param name="unlockDay">经营日遮罩还没到的解锁日；0 为不显示解锁日。</param>
        /// <param name="rewardIcon">奖励遮罩的奖励图标地址，空为不显示奖励。</param>
        /// <param name="emitterBadge">可点击的发射器右下角的体力角标地址，空为不显示；充能中由时钟图标取代。</param>
        /// <param name="charge">发射器剩余充能时间占一个充能周期的比例，0 为没有在充能。</param>
        public void Show(string icon, CellState state, int unlockDay, string rewardIcon, int rewardCount,
            string emitterBadge, float charge)
        {
            m_hasEmitterBadge = emitterBadge != null;
            m_imgEmitterBadge.SetSprite(emitterBadge, callback: s_drawLoaded, cancellationToken: m_destroyToken);
            ShowCharge(charge);
            Item.gameObject.SetActive(icon != null);
            m_imgIcon.SetSprite(icon, cancellationToken: m_destroyToken);
            m_goBubble.SetActive(state == CellState.Bubble);
            m_goHalfMask.SetActive(state == CellState.HalfMask);
            m_imgIcon.color = state == CellState.HalfMask ? s_halfMaskTint : Color.white;
            Mask.gameObject.SetActive(state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask);
            m_goDayMask.SetActive(state == CellState.DayMask && unlockDay > 0);
            m_textUnlockDay.text = unlockDay.ToString();
            m_goRewardMask.SetActive(state == CellState.RewardMask && rewardIcon != null);
            m_imgReward.SetSprite(rewardIcon, cancellationToken: m_destroyToken);
            m_textRewardCount.gameObject.SetActive(rewardCount > 1);
            m_textRewardCount.text = rewardCount.ToString();
        }

        /// <summary>只更新充能遮罩：充能中显示时钟遮罩并按剩余比例填充，体力角标让位。</summary>
        public void ShowCharge(float charge)
        {
            bool charging = charge > 0f;
            m_imgEmitterBadge.gameObject.SetActive(m_hasEmitterBadge && !charging);
            m_goCharge.SetActive(charging);
            m_imgChargeMask.fillAmount = charge;
        }

        /// <summary>拖动中的棋子不挡住指针，松手时才能命中下面的格子。</summary>
        public void SetDragging(bool dragging) => m_canvasGroup.blocksRaycasts = !dragging;
    }
}
