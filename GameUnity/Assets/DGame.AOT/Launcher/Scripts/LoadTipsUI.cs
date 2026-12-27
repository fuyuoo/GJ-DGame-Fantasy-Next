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
        private Button m_btnUpdate;
        private Text m_textUpdate;
        private Button m_btnCancel;
        private Text m_textCancel;

        protected override void ScriptGenerator()
        {
            m_textDesc = FindChildComponent<Text>("BgImage/m_textDesc");
            m_btnConfirm = FindChildComponent<Button>("BgImage/ButtonGroup/m_btnConfirm");
            m_textConfirm = FindChildComponent<Text>("BgImage/ButtonGroup/m_btnConfirm/m_textConfirm");
            m_btnUpdate = FindChildComponent<Button>("BgImage/ButtonGroup/m_btnUpdate");
            m_textUpdate = FindChildComponent<Text>("BgImage/ButtonGroup/m_btnUpdate/m_textUpdate");
            m_btnCancel = FindChildComponent<Button>("BgImage/ButtonGroup/m_btnCancel");
            m_textCancel = FindChildComponent<Text>("BgImage/ButtonGroup/m_btnCancel/m_textCancel");
            m_btnConfirm.onClick.AddListener(OnClickConfirmBtn);
            m_btnUpdate.onClick.AddListener(OnClickUpdateBtn);
            m_btnCancel.onClick.AddListener(OnClickCancelBtn);
        }

        #endregion

        public Action OnConfirmClick { get; set; }
        public Action OnUpdateClick { get; set; }
        public Action OnCancelClick { get; set; }

        public override void OnInit(object data)
        {
            base.OnInit(data);
            // 按钮文字取随包启动文本（Resources/Config/UpdateUIDefine.json），与正文同一语言
            m_textCancel.text = UpdateUIDefine.Instance.Dialog_Cancel_Text;
            m_textUpdate.text = UpdateUIDefine.Instance.Dialog_Update_Text;
            m_textConfirm.text = UpdateUIDefine.Instance.Dialog_Confirm_Text;

            m_btnUpdate.gameObject.SetActive(false);
            m_btnCancel.gameObject.SetActive(false);
            m_btnConfirm.gameObject.SetActive(false);

            m_textDesc.text = data?.ToString();
        }

        public void SetAllCallback(Action onConfirm, Action onUpdate, Action onCancel)
        {
            m_btnUpdate.gameObject.SetActive(false);
            m_btnCancel.gameObject.SetActive(false);
            m_btnConfirm.gameObject.SetActive(false);
            if (onConfirm != null)
            {
                OnConfirmClick = onConfirm;
                m_btnConfirm.gameObject.SetActive(true);
            }
            if (onUpdate != null)
            {
                OnUpdateClick = onUpdate;
                m_btnUpdate.gameObject.SetActive(true);
            }
            if (onCancel != null)
            {
                OnCancelClick = onCancel;
                m_btnCancel.gameObject.SetActive(true);
            }
        }

        internal void SetButtonTexts(string confirm, string cancel)
        {
            m_textConfirm.text = confirm ?? UpdateUIDefine.Instance.Dialog_Confirm_Text;
            m_textCancel.text = cancel ?? UpdateUIDefine.Instance.Dialog_Cancel_Text;
        }

        // 先关本框再回调：回调里同步弹出的新框（如重试立刻又失败）不会被这次点击关掉。
        private void OnClickUpdateBtn()
        {
            Close();
            OnUpdateClick?.Invoke();
        }

        private void OnClickCancelBtn()
        {
            Close();
            OnCancelClick?.Invoke();
        }

        private void OnClickConfirmBtn()
        {
            Close();
            OnConfirmClick?.Invoke();
        }
    }
}