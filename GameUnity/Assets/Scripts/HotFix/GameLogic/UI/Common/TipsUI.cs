using DGame;

namespace GameLogic
{
	public partial class TipsUI
	{
		#region Override

		/// <summary>新提示替换正在显示的提示并重新计时；同一文案正在显示时不重新计时。首次显示也走这里。</summary>
		protected override void OnRefresh()
		{
			string tips = UserData.ToString();
			if (m_timer != null && m_textTipsContent.text == tips)
			{
				return;
			}

			CancelGameTimer();
			m_textTipsContent.text = tips;
			m_timer = GameModule.GameTimerModule.CreateUnscaledOnceGameTimer(TIPS_DURATION, OnTipsDurationEnd);
		}

		protected override ModelType GetModelType() => ModelType.NoneType;

		protected override UILayer windowLayer => UILayer.Tips;

		protected override void OnDestroy()
		{
			CancelGameTimer();
		}

		#endregion

		#region 字段

		private GameTimer m_timer;
		private const float TIPS_DURATION = 1.0f;

		#endregion

		#region 函数

		private void OnTipsDurationEnd(object[] args)
		{
			m_timer = null;
			Close();
		}

		private void CancelGameTimer()
		{
			GameModule.GameTimerModule.DestroyGameTimer(m_timer);
			m_timer = null;
		}

		#endregion
	}
}
