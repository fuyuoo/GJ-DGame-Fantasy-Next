using DGame;
using GameProto;

namespace GameLogic
{
	public partial class StateTipsItem
	{
		internal const int NewServer = 1;

		#region 函数

		public void Init(ServerStateConfig config)
		{
			if (config == null)
			{
				return;
			}

			m_textState.text = config.ID switch
			{
				NewServer => G.R(51000225),
				2 => G.R(51000226),
				3 => G.R(51000227),
				_ => config.StateName
			};
			m_imgState.color = config.Color.ParseColor();
			if (!string.IsNullOrEmpty(config.Location))
			{
				m_imgState.SetSprite(config.Location);
			}
		}

		#endregion

		#region 事件

		#endregion
	}
}
