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
        private GameObject m_goItem;
        private Image m_imgIcon;
        private GameObject m_goBubble;
        private GameObject m_goHalfMask;
        private GameObject m_goMask;
        private GameObject m_goDayMask;
        private Text m_textUnlockDay;
        private GameObject m_goRewardMask;
        private Image m_imgReward;
        private Text m_textRewardCount;

        protected override void ScriptGenerator()
        {
            m_goItem = FindChild("ItemRoot/Item").gameObject;
            m_imgIcon = FindChildComponent<Image>("ItemRoot/Item/GameImage");
            m_goBubble = FindChild("ItemRoot/Item/GameImage/BubbleMask").gameObject;
            m_goHalfMask = FindChild("ItemRoot/Item/LockImage").gameObject;
            m_goMask = FindChild("Mask").gameObject;
            m_goDayMask = FindChild("Mask/LevelMask").gameObject;
            m_textUnlockDay = FindChildComponent<Text>("Mask/LevelMask/Level");
            m_goRewardMask = FindChild("Mask/BonusMask").gameObject;
            m_imgReward = FindChildComponent<Image>("Mask/BonusMask/BonusImg");
            m_textRewardCount = FindChildComponent<Text>("Mask/BonusMask/BonusTxt");
        }

        /// <param name="icon">棋子图标，空为没有棋子。</param>
        public void Show(Sprite icon, CellState state, int unlockDay, Sprite rewardIcon, int rewardCount)
        {
            m_goItem.SetActive(icon != null);
            m_imgIcon.sprite = icon;
            m_goBubble.SetActive(state == CellState.Bubble);
            m_goHalfMask.SetActive(state == CellState.HalfMask);
            m_imgIcon.color = state == CellState.HalfMask ? s_halfMaskTint : Color.white;
            m_goMask.SetActive(state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask);
            m_goDayMask.SetActive(state == CellState.DayMask);
            m_textUnlockDay.text = unlockDay.ToString();
            m_goRewardMask.SetActive(state == CellState.RewardMask);
            m_imgReward.sprite = rewardIcon;
            m_textRewardCount.gameObject.SetActive(rewardCount > 1);
            m_textRewardCount.text = rewardCount.ToString();
        }
    }
}
