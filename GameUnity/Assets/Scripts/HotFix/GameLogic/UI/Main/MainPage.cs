using DGame;

namespace GameLogic
{
	public partial class MainPage
	{
		private partial void OnClickOnlineMergeBtn()
		{
			var session = GameModule.OnlineMergeBoard;
			GameModule.UIModule.ShowWindow<MergeBoardUI>(session);
			session.Open();
		}
	}
}
