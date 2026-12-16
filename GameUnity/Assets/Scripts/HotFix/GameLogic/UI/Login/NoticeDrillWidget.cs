using System.Linq;
using DGame;
using UnityEngine;

namespace GameLogic
{
	/// <summary>
	/// 登录页内测演练公告（spec #291）：标题、静态引用图、正文，带关闭和原公告入口。
	/// 甲版全部一次展开；计步与下一步节点已在 Prefab 预留并隐藏，分步显示的交互由乙版补丁带来。
	/// 图片是 Prefab 里 m_imgNoticeArt 的静态引用，随界面包投放。
	/// </summary>
	public partial class NoticeDrillWidget
	{
		private NoticeDrill m_drill;

		protected override void RegisterEvent()
		{
			AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => Refresh());
		}

		public void Open(NoticeDrill drill)
		{
			m_drill = drill;
			Refresh();
			Show(true);
		}

		/// <summary>与登录页账号框同一缩放，保持短屏下完整可见。</summary>
		public void Fit(float scale) => m_rectNoticePanel.localScale = Vector3.one * scale;

		private void Refresh()
		{
			if (m_drill == null)
				return;
			m_textNoticeTitle.text = G.R(m_drill.Title);
			m_textNoticeOrigin.text = G.R(51000218);
			m_textNoticeBody.text = string.Join("\n", m_drill.Pages.Select(id => G.R(id)));
			m_textNoticeStep.gameObject.SetActive(false);
			m_btnNoticeNext.gameObject.SetActive(false);
		}

		private partial void OnClickCloseNoticeBtn() => Show(false);

		private partial void OnClickNoticeOriginBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R(51000218), G.R(51000218));
		}

		private partial void OnClickNoticeNextBtn() { }
	}
}
