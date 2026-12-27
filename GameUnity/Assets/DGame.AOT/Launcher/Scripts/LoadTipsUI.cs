using System;
using UnityEngine.UI;

namespace Launcher
{
    public class LoadTipsUI : UIBase
    {
        #region 脚本工具生成的代码

        private Text m_textDesc;
        private Button m_btnConfirm;
        private Text m_textConfirm;
        private Button m_btnCancel;
        private Text m_textCancel;

        protected override void ScriptGenerator()
        {
            m_textDesc = FindChildComponent<Text>("BgImage/m_textDesc");
            m_btnConfirm = FindChildComponent<Button>("BgImage/ButtonGroup/m_btnConfirm");
            m_textConfirm = FindChildComponent<Text>("BgImage/ButtonGroup/m_btnConfirm/m_textConfirm");
            m_btnCancel = FindChildComponent<Button>("BgImage/ButtonGroup/m_btnCancel");
            m_textCancel = FindChildComponent<Text>("BgImage/ButtonGroup/m_btnCancel/m_textCancel");
            m_btnConfirm.onClick.AddListener(OnClickConfirmBtn);
            m_btnCancel.onClick.AddListener(OnClickCancelBtn);
        }

        #endregion

        private Action m_onConfirm;
        private Action m_onCancel;

        public override void OnInit(object data)
        {
            base.OnInit(data);
            m_textDesc.text = data?.ToString();
        }

        /// <param name="cancelText">为空时只显示确定按钮。</param>
        internal void SetButtons(string confirmText, Action onConfirm, string cancelText, Action onCancel)
        {
            m_textConfirm.text = confirmText;
            m_onConfirm = onConfirm;
            m_textCancel.text = cancelText;
            m_onCancel = onCancel;
            m_btnCancel.gameObject.SetActive(cancelText != null);
        }

        // 先关本框再回调：回调里同步弹出的新框（如重试立刻又失败）不会被这次点击关掉。
        private void OnClickCancelBtn()
        {
            Close();
            m_onCancel?.Invoke();
        }

        private void OnClickConfirmBtn()
        {
            Close();
            m_onConfirm?.Invoke();
        }
    }
}
