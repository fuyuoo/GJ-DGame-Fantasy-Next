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
        private Image m_imgIcon;
        private GameObject m_goBubble;
        private GameObject m_goHalfMask;
        private GameObject m_goDayMask;
        private Text m_textUnlockDay;
        private GameObject m_goRewardMask;
        private Image m_imgReward;
        private Text m_textRewardCount;

        /// <summary>棋子节点，合成时飞向目标格。</summary>
        public RectTransform Item { get; private set; }
        /// <summary>盖住整格的遮罩，解开时收起。</summary>
        public RectTransform Mask { get; private set; }

        protected override void ScriptGenerator()
        {
            Item = (RectTransform)FindChild("ItemRoot/Item");
            m_imgIcon = FindChildComponent<Image>("ItemRoot/Item/GameImage");
            m_goBubble = FindChild("ItemRoot/Item/GameImage/BubbleMask").gameObject;
            m_goHalfMask = FindChild("ItemRoot/Item/LockImage").gameObject;
            Mask = (RectTransform)FindChild("Mask");
            m_goDayMask = FindChild("Mask/LevelMask").gameObject;
            m_textUnlockDay = FindChildComponent<Text>("Mask/LevelMask/Level");
            m_goRewardMask = FindChild("Mask/BonusMask").gameObject;
            m_imgReward = FindChildComponent<Image>("Mask/BonusMask/BonusImg");
            m_textRewardCount = FindChildComponent<Text>("Mask/BonusMask/BonusTxt");
        }

        /// <param name="icon">棋子图标，空为没有棋子。</param>
        /// <param name="unlockDay">经营日遮罩还没到的解锁日；0 为不显示解锁日。</param>
        /// <param name="rewardIcon">奖励遮罩的奖励图标，空为不显示奖励。</param>
        public void Show(Sprite icon, CellState state, int unlockDay, Sprite rewardIcon, int rewardCount)
        {
            Item.gameObject.SetActive(icon != null);
            m_imgIcon.sprite = icon;
            m_goBubble.SetActive(state == CellState.Bubble);
            m_goHalfMask.SetActive(state == CellState.HalfMask);
            m_imgIcon.color = state == CellState.HalfMask ? s_halfMaskTint : Color.white;
            Mask.gameObject.SetActive(state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask);
            m_goDayMask.SetActive(state == CellState.DayMask && unlockDay > 0);
            m_textUnlockDay.text = unlockDay.ToString();
            m_goRewardMask.SetActive(state == CellState.RewardMask && rewardIcon != null);
            m_imgReward.sprite = rewardIcon;
            m_textRewardCount.gameObject.SetActive(rewardCount > 1);
            m_textRewardCount.text = rewardCount.ToString();
        }
    }
}
