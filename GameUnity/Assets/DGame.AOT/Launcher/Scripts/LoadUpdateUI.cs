using System;
using UnityEngine;
using UnityEngine.UI;

namespace Launcher
{
    public class LoadUpdateUI : UIBase
    {
        #region 脚本工具生成的代码

        private Image m_imgBg;
        private Scrollbar m_scrollBarProgress;
        private Text m_textUpdateDesc;
        private Button m_btnPlayNow;
        private Text m_textPlayNow;

        protected override void ScriptGenerator()
        {
            m_imgBg = FindChildComponent<Image>("m_imgBg");
            m_scrollBarProgress = FindChildComponent<Scrollbar>("m_scrollBarProgress");
            m_textUpdateDesc = FindChildComponent<Text>("m_scrollBarProgress/m_textUpdateDesc");
            m_btnPlayNow = FindChildComponent<Button>("m_btnPlayNow");
            m_textPlayNow = FindChildComponent<Text>("m_btnPlayNow/m_textPlayNow");
            m_btnPlayNow.onClick.AddListener(OnClickPlayNowBtn);
        }

        #endregion

        // 登录页的背景和立绘区尺寸（MainLoginUI.FitLogin），背景按同样的办法铺满，切到登录页时不跳
        private static readonly Vector2 BACKGROUND_SIZE = new Vector2(1440, 3000);
        private static readonly Vector2 LOGIN_ART_SIZE = new Vector2(1080, 2160);

        private Action m_onPlayNow;

        protected override bool FullScreen => true;
        protected override bool NeedTween => false;

        public override void OnInit(object param)
        {
            base.OnInit(param);
            FitBackground();
            m_textUpdateDesc.text = param?.ToString();
            RefreshProgress(0f);
            SetPlayNow(null);
        }

        internal void RefreshText(string text) => m_textUpdateDesc.text = text;

        internal void SetPlayNow(Action onClick)
        {
            m_onPlayNow = onClick;
            m_textPlayNow.text = UpdateUIDefine.Instance.Dialog_Play_Now_Text.Text;
            m_btnPlayNow.gameObject.SetActive(onClick != null);
        }

        private void OnClickPlayNowBtn() => m_onPlayNow?.Invoke();

        internal void RefreshProgress(float progress)
        {
            m_scrollBarProgress.size = progress;
        }

        /// <summary>弹对话框时把进度条和它下面的文字藏起来，关掉后恢复。</summary>
        internal void SetProgressVisible(bool visible) => m_scrollBarProgress.gameObject.SetActive(visible);

        private void FitBackground()
        {
            var window = rectTransform.rect.size;
            float cover = Mathf.Max(window.x / BACKGROUND_SIZE.x, window.y / BACKGROUND_SIZE.y);
            float art = Mathf.Min(window.x / LOGIN_ART_SIZE.x, window.y / LOGIN_ART_SIZE.y);
            m_imgBg.rectTransform.sizeDelta = BACKGROUND_SIZE * Mathf.Max(cover, art);
        }
    }
}