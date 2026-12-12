using UnityEngine;
using UnityEngine.UI;
using DGame;
using GameProto;

namespace GameLogic
{
	public partial class MainLoginUI
	{
		#region Ovrrider

		public override bool CanEscClose => false;

		protected override void BindMemberProperty()
		{
			m_toggleUserPrivacy.SetIsOnWithoutNotify(LoginDataMgr.Instance.IsAgreeUserPrivacy);
			m_quickAuthSaveData = QuickAuthSaveData.Get;
			m_inputAccount.SetTextWithoutNotify(m_quickAuthSaveData.Uid);
			m_inputPassword.SetTextWithoutNotify(m_quickAuthSaveData.Pwd);
		}

		protected override void RegisterEvent()
		{
			AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => RefreshAccountText());
			AddUIEvent(ILoginUI_Event.OnLoginAuthSuccess, OnLoginAuthSuccess);
			AddUIEvent(ILoginUI_Event.OnLoginGateSuccess, Close);
		}

		protected override void OnCreate()
		{
			FitLogin();
			RefreshAccountText();
			ShowAssetBundleVersion();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
			var gm = Object.Instantiate(m_btnNotify, m_btnNotify.transform.parent);
			gm.name = "MergeGmEntry";
			gm.GetComponentInChildren<Text>().text = "GM";
			gm.onClick = new Button.ButtonClickedEvent();
			gm.onClick.AddListener(() => GameModule.UIModule.ShowWindowAsync<GMPanel>());
#endif
		}

		protected override void OnUpdate()
		{
			if (m_windowSize != rectTransform.rect.size)
				FitLogin();
		}

		#endregion

		#region 字段

		private QuickAuthSaveData m_quickAuthSaveData;
		private Vector2 m_windowSize;
		
		#endregion

		#region 函数

		private void ShowAssetBundleVersion()
		{
			m_textVersion.text = GameModule.ResourceModule.PackageVersion;
		}

		private void RefreshAccountText()
		{
			m_textOpenLogin.text = m_textLogin.text = G.R(51000210);
			m_textAccountTitle.text = G.R(51000211);
			m_textAccountLabel.text = G.R(51000212);
			m_textPasswordLabel.text = G.R(51000213);
			m_textAccountHint.text = G.R(51000214);
			m_textPasswordHint.text = G.R(51000215);
			m_textRegister.text = G.R(51000216);
			m_textSwitchAccount.text = G.R(51000217);
		}

		private void FitLogin()
		{
			SetUIFit(m_rectContainer);
			m_windowSize = rectTransform.rect.size;
			var area = m_rectContainer.rect.size;
			var design = m_rectLoginArt.sizeDelta;
			// 原稿上下各留 120 像素可裁空间，短屏再整体缩小，保持五人、Logo 与按钮相对位置。
			float scale = Mathf.Min(area.x / design.x, area.y / (design.y - 240f));
			m_rectLoginArt.localScale = Vector3.one * scale;
			m_rectAccountPanel.localScale = Vector3.one * scale;
			m_rectAccountPanel.anchoredPosition = Vector2.down * (40f * scale);

			var background = m_rectLoginBackground.sizeDelta;
			float cover = Mathf.Max(m_windowSize.x / background.x, m_windowSize.y / background.y);
			m_rectLoginBackground.localScale = Vector3.one * Mathf.Max(scale, cover);
		}

		private void RefreshServerInfo()
		{
			var curServerInfo = LoginDataMgr.Instance.CurServerInfo;

			if (curServerInfo == null)
			{
				return;
			}

			if (ServerStateConfigMgr.Instance.TryGetValue(curServerInfo.State, out var stateConfig))
			{
				m_imgServer.color = stateConfig.Color.ParseColor();
			}
			m_textServer.text = curServerInfo.Name;
		}

		private void SaveQuickAuthData()
		{
			m_quickAuthSaveData.Uid = m_inputAccount.text;
			m_quickAuthSaveData.Pwd = m_inputPassword.text;
			m_quickAuthSaveData.Save();
		}

		#endregion

		#region 事件

		private partial void OnClickOpenLoginBtn()
		{
			m_btnOpenLogin.gameObject.SetActive(false);
			m_goAccountNode.SetActive(true);
		}

		private partial void OnClickAgeTipsBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R("适龄提醒"), G.R("适龄提醒"));
		}

		private partial void OnToggleUserPrivacyChange(bool isOn)
		{
			LoginDataMgr.Instance.SetAgreeUserPrivacy(isOn);
		}

		private partial void OnClickUserAgreementBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R("用户协议"), G.R("用户协议"), true);
		}

		private partial void OnClickUserPrivacyBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R("隐私保护指引"), G.R("隐私保护指引"), true);
		}

		private partial void OnClickStartGameBtn()
		{
			if (!m_toggleUserPrivacy.isOn)
			{
				GameModule.UIModule.ShowTipsUI(G.R("请阅读并同意，服务协议和隐私保护指引"));
				return;
			}

			if (string.IsNullOrWhiteSpace(m_quickAuthSaveData.Token))
			{
				GameModule.UIModule.ShowTipsUI(51000235);
				return;
			}

			if (LoginDataMgr.Instance.CurServerInfo == null 
			    || LoginDataMgr.Instance.CurServerInfo.ServerID <= 0)
			{
				GameModule.UIModule.ShowWindowAsync<SelectServerUI>();
				return;
			}

			LoginNetMgr.Instance.LoginGateRequest().Coroutine();
		}

		private partial void OnClickSelectServerBtn()
		{
			GameModule.UIModule.ShowWindowAsync<SelectServerUI>();
		}

		private partial void OnClickUserBtn()
		{
			m_goAccountNode.SetActive(true);
		}

		private partial void OnClickNotifyBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R("公告"), G.R("公告"));
		}

		private partial void OnClickCloseAccountBtn()
		{
			m_goAccountNode.SetActive(false);
			m_btnOpenLogin.gameObject.SetActive(!m_goLoginReady.activeSelf);
		}

		private bool HasCredentials()
		{
			if (!string.IsNullOrWhiteSpace(m_inputAccount.text) && !string.IsNullOrWhiteSpace(m_inputPassword.text))
				return true;
			GameModule.UIModule.ShowTipsUI(1010);
			return false;
		}

		private partial void OnClickLoginBtn()
		{
			if (!HasCredentials())
				return;
			SaveQuickAuthData();
			LoginNetMgr.Instance.LoginAuthRequest(m_inputAccount.text, m_inputPassword.text).Coroutine();
		}

		private partial void OnClickRegisterBtn()
		{
			if (!HasCredentials())
				return;
			LoginNetMgr.Instance.RegisterRequest(m_inputAccount.text, m_inputPassword.text).Coroutine();
		}

		private void OnLoginAuthSuccess()
		{
			m_goAccountNode.SetActive(false);
			m_btnOpenLogin.gameObject.SetActive(false);
			m_goLoginReady.SetActive(true);
			m_btnUser.gameObject.SetActive(true);
			RefreshServerInfo();
		}

		#endregion
	}
}
