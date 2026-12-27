using System;
using UnityEngine.UI;

namespace Launcher
{
    public class LoadUpdateUI : UIBase
    {
        #region 脚本工具生成的代码

        private Image m_imgBg;
        private Scrollbar m_scrollBarProgress;
        private Text m_textUpdateDesc;
        private Text m_textVersion;
        private Text m_textLabelAppid;
        private Button m_btnPlayNow;
        private Text m_textPlayNow;

        protected override void ScriptGenerator()
        {
            m_imgBg = FindChildComponent<Image>("m_imgBg");
            m_scrollBarProgress = FindChildComponent<Scrollbar>("m_scrollBarProgress");
            m_textUpdateDesc = FindChildComponent<Text>("m_scrollBarProgress/m_textUpdateDesc");
            m_textVersion = FindChildComponent<Text>("m_textVersion");
            m_textLabelAppid = FindChildComponent<Text>("m_textLabelAppid");
            m_btnPlayNow = FindChildComponent<Button>("m_btnPlayNow");
            m_textPlayNow = FindChildComponent<Text>("m_btnPlayNow/m_textPlayNow");
            m_btnPlayNow.onClick.AddListener(OnClickPlayNowBtn);
        }

        #endregion

        private Action m_onPlayNow;

        protected override bool FullScreen => true;
        protected override bool NeedTween => false;

        public override void OnInit(object param)
        {
            base.OnInit(param);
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
            m_scrollBarProgress.gameObject.SetActive(true);
            m_scrollBarProgress.size = progress;
        }

        internal void RefreshVersion(string version)
        {
            m_textVersion.text = version;
        }

        internal void RefreshAppid(string appid)
        {
            m_textLabelAppid.text = appid;
        }
    }
}