using System;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;

namespace GameLogic
{
    /// <summary>预览本次请求的棋子和戳破得到的金币。棋盘持有图标，确认和取消回调绑定到同一个目标。</summary>
    public partial class MergeBubblePopupUI
    {
        private Action<bool> m_confirm;
        private Action m_cancel;

        /// <param name="icon">气泡里的棋子。</param>
        /// <param name="goldIcon">金币图标。</param>
        /// <param name="gold">戳破得到的金币。</param>
        public static void Open(Sprite icon, Sprite goldIcon, int gold, Action<bool> confirm, Action cancel)
        {
            // GM 和在线棋盘可能同时在栈中。先取消旧请求，避免复用同类型窗口时沿用旧预览和回调。
            GameModule.UIModule.CloseWindow<MergeBubblePopupUI>();
            GameModule.UIModule.ShowWindow<MergeBubblePopupUI>(icon, goldIcon, gold, confirm, cancel);
        }

        protected override ModelType GetModelType() => ModelType.NormalType75;

        // 仅缩放面板，确保从打开的第一帧起遮罩就盖满棋盘。
        protected override bool NeedTweenPop => false;

        protected override void OnCreate()
        {
            // 遮罩只挡射线，方向键和提交键仍会派发给戳破按钮及其导航邻居。
            EventSystem.current.SetSelectedGameObject(null);
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_imgBubbleTarget.sprite = (Sprite)UserData;
            m_imgBubbleGold.sprite = (Sprite)UserDatas[1];
            m_textBubbleGold.text = $"+{(int)UserDatas[2]}";
            m_confirm = (Action<bool>)UserDatas[3];
            m_cancel = (Action)UserDatas[4];
            foreach (var label in m_rectBubblePage.GetComponentsInChildren<UITextIDBinder>())
                label.SetText(Array.Empty<object>());

            m_rectBubblePage.localScale = Vector3.one * 0.8f;
            m_rectBubblePage.DOScale(1f, 0.3f).SetEase(Ease.OutBack).SetLink(gameObject);
            MergeSounds.PlayUI(MergeSounds.PopupOpen);
        }

        private partial void OnToggleBubbleSkipChange(bool isOn) => m_goBubbleCheck.SetActive(isOn);

        private partial void OnClickCloseBubbleBtn() => Close();

        private partial void OnClickCancelBubbleBtn() => Close();

        private partial void OnClickConfirmBubbleBtn()
        {
            if (IsDestroyed)
                return;

            // 先从窗口栈移除，再交给棋盘提交。即使当帧再收到一次点击，也不能重复确认。
            var confirm = m_confirm;
            bool skip = m_toggleBubbleSkip.isOn;
            m_cancel = null;
            Close();
            confirm(skip);
        }

        protected override void OnDestroy()
        {
            if (m_rectBubblePage == null)
                return;

            m_rectBubblePage.DOKill();
            MergeSounds.PlayUI(MergeSounds.PopupClose);
            m_cancel?.Invoke();
        }
    }
}
