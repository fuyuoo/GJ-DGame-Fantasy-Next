using DGame;
using UnityEngine;

namespace GameLogic
{
	/// <summary>
	/// 登录页内测公告（spec #291）：标题、静态引用图、正文，带关闭和原公告入口。
	/// 图片是 Prefab 里 m_imgNoticeArt 的静态引用，随界面包投放。
	/// </summary>
	public partial class NoticeDrillWidget
	{
		protected override void RegisterEvent()
		{
			AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => Refresh());
		}

		public void Open()
		{
			Refresh();
			Show(true);
		}

		/// <summary>与登录页账号框同一缩放，保持短屏下完整可见。</summary>
		public void Fit(float scale) => m_rectNoticePanel.localScale = Vector3.one * scale;

		private void Refresh()
		{
			m_textNoticeTitle.text = G.R(PatchTexts.NOTICE_TITLE);
			m_textNoticeOrigin.text = G.R(51000218);
			m_textNoticeBody.text = G.R(PatchTexts.NOTICE_BODY);
		}

		private partial void OnClickCloseNoticeBtn() => Show(false);

		private partial void OnClickNoticeOriginBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R(51000218), G.R(51000218));
		}

		// Prefab 里隐藏的“下一步”按钮删掉、重新生成绑定后，这个空回调一起去掉。
		private partial void OnClickNoticeNextBtn() { }
	}
}
