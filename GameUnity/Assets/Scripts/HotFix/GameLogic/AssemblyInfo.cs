using System.Runtime.CompilerServices;

// 放开的是整个 GameLogic 的 internal，只给下面两个测试程序集；新增放开也写在这里。
// PlayMode：配置管理器的 OverrideForTests，以及棋盘页的入场（MergeBoardIntro）、声音与触感记录（MergeFeedbackOutput）、
// 界面接口（IMergeBoardView）和离线会话等界面内部状态。
[assembly: InternalsVisibleTo("DGame.MergeBoard.PlayModeTests")]
// EditMode：配置管理器的 OverrideForTests。
[assembly: InternalsVisibleTo("DGame.Tooling.Editor.Tests")]
