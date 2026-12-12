using UnityEngine;
using UnityEngine.UI;
using DGame;
using Fantasy;
using GameProto;

namespace GameLogic
{
	public partial class RecommendSvrItem
	{
		#region Override

		#endregion
		
		#region 字段
		
		private CSServerInfo m_serverInfo;

		#endregion
		
		#region 函数
		
		public void Init(CSRecentServerRoleInfo recommendSvr)
		{
			if (recommendSvr == null)
			{
				return;
			}

			m_textLevel.text = G.R(51000100, recommendSvr.Level);
			m_serverInfo = LoginDataMgr.Instance.GetServerInfo(recommendSvr.ServerID);
			if (m_serverInfo == null)
			{
				return;
			}
			m_textName.text = m_serverInfo.Name;
			if (ServerStateConfigMgr.Instance.TryGetValue(m_serverInfo.State, out var stateCfg))
			{
				m_imgState.color = stateCfg.Color.ParseColor();
			}

			m_textNew.text = G.R(51000225);
			m_goNew.SetActive(m_serverInfo.State == StateTipsItem.NewServer);
			SetSelected(m_serverInfo.ServerID == LoginDataMgr.Instance.CurServerInfo?.ServerID);
			BindClickEvent(_ => ((SelectServerUI)ParentWindow).SelectServer(m_serverInfo));
		}

		public override void UpdateSelectState()
		{
			m_goNoSelect.SetActive(!m_isSelected);
			m_goSelect.SetActive(m_isSelected);
		}

		#endregion
		
		#region 事件

		#endregion
	}
}
