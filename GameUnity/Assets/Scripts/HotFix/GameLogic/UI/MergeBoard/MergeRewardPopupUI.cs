using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>奖励弹窗，按来源工程 UI_PopTodayReward 还原的静态界面；奖励内容与弹出时机由 Spec #5 接入。</summary>
    public sealed class MergeRewardPopupUI : UIWindow
    {
        private Button m_btnClaim;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void ScriptGenerator()
        {
            m_btnClaim = FindChildComponent<Button>("Design/Root/levelup_Group/Btn_green1");
            m_btnClaim.onClick.AddListener(Close);
        }

        protected override void OnCreate() => MergeDesign.Fit(rectTransform);
    }
}
