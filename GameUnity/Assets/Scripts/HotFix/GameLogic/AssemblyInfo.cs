using System.Runtime.CompilerServices;

// 放开的是整个 GameLogic 的 internal，只给下面两个测试程序集和工程的 Editor 工具；新增放开也写在这里。
// PlayMode：配置管理器的 OverrideForTests，以及棋盘页的入场（MergeBoardIntro）、声音与触感记录（MergeFeedbackOutput）、
// 界面接口（IMergeBoardView）、日程草稿的测试存储（StarScheduleDraft.Store）和离线会话等界面内部状态。
[assembly: InternalsVisibleTo("DGame.MergeBoard.PlayModeTests")]
// EditMode：配置管理器的 OverrideForTests、照片的画法（StarTemplate、StarPhotoComposer）、笔迹层数上限（StarSigningPrint）、动作数（StarScheduleUI.BEATS）和灯海段数（StarLights.ZONES）。
[assembly: InternalsVisibleTo("DGame.Tooling.Editor.Tests")]
// 照片遮罩生成器（Assets/Editor/StarPhotoMasks.cs）：轮廓折线（StarOutline）和各块着色范围。
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]
