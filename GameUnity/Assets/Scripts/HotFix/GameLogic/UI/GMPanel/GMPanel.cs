using System.Collections.Generic;
using DGame;
using GameProto;
using UnityEngine;

namespace GameLogic
{
	public partial class GMPanel
	{
		#region Overrider

		protected override void BindMemberProperty()
		{
			m_gmConfigs = TbGmConfig.DataList;
			// 内测不开放任意命令：只留 GM 表的快捷项和关闭，快捷项点了直接执行。
			m_freeCommands = !TbFuncParamConfig.InviteOnly;
			foreach (var control in new Component[] { m_inputGm, m_inputGmID, m_inputGmNum, m_inputGmExecute, m_btnExecute,
				         m_btnExecuteNoClose, m_btnLastExecute })
				control.gameObject.SetActive(m_freeCommands);
			CreateQuickGmButtons();
		}

		#endregion

		#region 字段

		private int m_gmCfgCommendIndex = 0;

		private bool m_freeCommands;

		private List<GmConfig> m_gmConfigs;

		#endregion

		#region 函数

		/// <summary>GM 表每一行一个快捷按钮，都由客户端 GM 执行。</summary>
		private void CreateQuickGmButtons()
		{
			for (int i = 0; i < m_gmConfigs.Count; i++)
			{
				var cfg = m_gmConfigs[i];
				var item = CreateWidgetByPrefab<QuickGmItem>(m_itemQuickGm, m_tfQuickList);
				item.gameObject.name = $"QuickGm{i}";
				item.Init(cfg.GmDesc, () => ExecuteCfgGM(cfg));
			}
		}

		private void ExecuteCfgGM(GmConfig cfg)
		{
			if (cfg != null)
			{
				ClearGmPanel();

				m_inputGm.text = cfg.GmOrder;

				if (cfg.OrderID > 0)
				{
					m_inputGmID.text = cfg.OrderID.ToString();
				}

				if (cfg.Num > 0)
				{
					m_inputGmNum.text = cfg.Num.ToString();
				}

				m_inputGmExecute.text = "1";

				// 直接执行；没有输入区时都直接执行。
				if (cfg.ExecuteDirectly || !m_freeCommands)
				{
					var saveGm = new CacheGm();
					saveGm.CacheCfg.GmOrder = m_inputGm.text;
					saveGm.CacheCfg.ExecuteClose = cfg.ExecuteClose;
					saveGm.BatchNum = int.Parse(m_inputGmExecute.text);
					OnExecuteCfgGM(0, saveGm);
				}
			}
		}

		private void OnExecuteCfgGM(int executeNum, CacheGm cacheGm, bool forceClose = true)
		{
			var curOrderStr = m_inputGm.text;

			if (!string.IsNullOrEmpty(m_inputGmID.text))
			{
				int.TryParse(m_inputGmID.text, out var inputFieldID);
				cacheGm.CacheCfg.OrderID = inputFieldID;
				curOrderStr += " " + inputFieldID;
			}

			if (!string.IsNullOrEmpty(m_inputGmNum.text))
			{
				uint.TryParse(m_inputGmNum.text, out var inputNum);
				cacheGm.CacheCfg.Num = (int)inputNum;
				curOrderStr += " " + inputNum;
			}

			ClientGM.Instance.HandleClientGm(curOrderStr);

			m_gmCfgCommendIndex = 0;

			if (executeNum == 0)
			{
				// 提取GM命令并且存储
				ClientGM.Instance.AddCommendCfg(cacheGm);

				ClearGmPanel();

				if (cacheGm.CacheCfg.ExecuteClose && forceClose)
				{
					Close();
				}
			}
		}

		private GmConfig GetGmCommandConfigByOrder(string order)
		{
			foreach (var item in m_gmConfigs)
			{
				if (item.GmOrder == order)
				{
					return item;
				}
			}

			return null;
		}

		private void ClearGmPanel()
		{
			m_inputGm.text = "";
			m_inputGmExecute.text = "";
			m_inputGmNum.text = "";
			m_inputGmID.text = "";
		}

		#endregion

		#region 事件

		private partial void OnClickLastExecuteBtn()
		{
			ClearGmPanel();

			if (ClientGM.Instance.GetCommendCfgByIndex(m_gmCfgCommendIndex, out var cfg))
			{
				++m_gmCfgCommendIndex;
			}
			else
			{
				m_gmCfgCommendIndex = cfg == null ? 0 : 1;
			}

			if (cfg != null)
			{
				m_inputGm.text = cfg.CacheCfg.GmOrder;
				if (cfg.CacheCfg.OrderID > 0)
				{
					m_inputGmID.text = cfg.CacheCfg.OrderID.ToString();
				}
				if (cfg.CacheCfg.Num > 0)
				{
					m_inputGmNum.text = cfg.CacheCfg.Num.ToString();
				}
				m_inputGmExecute.text = cfg.BatchNum.ToString();
			}
		}

		private partial void OnClickExecuteNoCloseBtn()
		{
			OnClickExecute(false);
		}

		private partial void OnClickCloseBtn()
		{
			Close();
		}

		private partial void OnClickExecuteBtn()
		{
			OnClickExecute();
		}

		private void OnClickExecute(bool forceClose = true)
		{
			if (!string.IsNullOrEmpty(m_inputGm.text))
			{
				// 执行次数留空按 1 次。
				var executeNum = string.IsNullOrEmpty(m_inputGmExecute.text) ? 1 : int.Parse(m_inputGmExecute.text);

				var cfg = GetGmCommandConfigByOrder(m_inputGm.text);
				if (cfg == null)
				{
					DLogger.Error("请输入正确的GM命令！");
					return;
				}

				var saveGm = new CacheGm();
				saveGm.CacheCfg.GmOrder = m_inputGm.text;
				saveGm.CacheCfg.ExecuteClose = cfg.ExecuteClose;
				saveGm.BatchNum = executeNum;
				if (executeNum > 0 && executeNum <= 10)
				{
					for (int i = 0; i < executeNum; i++)
					{
						OnExecuteCfgGM(executeNum - (i + 1), saveGm, forceClose);
					}
				}
			}
		}

		#endregion
	}
}
