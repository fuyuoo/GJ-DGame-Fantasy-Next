using System.Linq;
using DGame;
using UnityEngine;

namespace GameLogic
{
	/// <summary>
	/// 登录页内测演练公告（spec #291）：标题、静态引用图、正文，带关闭和原公告入口。
	/// 一次展开还是分步显示由传入的 <see cref="NoticeDrill"/> 决定：有步骤计数的分页显示并带下一步，没有的全部一次展开。
	/// 图片是 Prefab 里 m_imgNoticeArt 的静态引用，随界面包投放。
	/// </summary>
	public partial class NoticeDrillWidget
	{
		private NoticeDrill m_drill;
		private int m_page;

		protected override void RegisterEvent()
		{
			AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => Refresh());
		}

		public void Open(NoticeDrill drill)
		{
			m_drill = drill;
			m_page = 0;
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
			bool stepped = m_drill.StepCounter != 0;
			m_textNoticeBody.text = stepped
				? G.R(m_drill.Pages[m_page])
				: string.Join("\n", m_drill.Pages.Select(id => G.R(id)));
			m_textNoticeStep.gameObject.SetActive(stepped);
			m_btnNoticeNext.gameObject.SetActive(stepped && m_page < m_drill.Pages.Length - 1);
			if (!stepped)
				return;
			m_textNoticeStep.text = G.R(m_drill.StepCounter, m_page + 1, m_drill.Pages.Length);
			m_textNoticeNext.text = G.R(m_drill.Next);
		}

		private partial void OnClickCloseNoticeBtn() => Show(false);

		private partial void OnClickNoticeOriginBtn()
		{
			GameEvent.Get<ICommonUI>().ShowComTipsUI(G.R(51000218), G.R(51000218));
		}

		private partial void OnClickNoticeNextBtn()
		{
			m_page++;
			Refresh();
		}
	}
}
