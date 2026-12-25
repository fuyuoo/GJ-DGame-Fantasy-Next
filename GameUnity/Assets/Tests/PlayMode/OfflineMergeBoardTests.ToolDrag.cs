using System;
using System.Collections;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 道具棋子的操作在界面上的样子（#584）：瞄准的高亮、范围框与信息栏，用掉后整盘锁定到表现播完。
/// 棋盘是样片的固定局面加两台造型机、两枚磁铁；落点、计时、拒绝和提示的规则由 GameClientTests 的 ToolDragCases 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TOOL_STYLER = MergeToolSampleData.Source;
    private const int TOOL_OTHER_STYLER = MergeToolSampleData.Target;
    private const int TOOL_MAGNET = 37;
    private const int TOOL_OTHER_MAGNET = 42;
    // 有同款的 301，和它上方棋子密集的一格。
    private const int TOOL_PIECE = 29;
    private const int TOOL_AREA_CENTER = 24;

    /// <summary>
    /// 三档屏幕、中英文：五种效果的高亮格、范围框和提示都与预览查询一致，提示不被截断；范围框的坐标与棋盘格对齐。
    /// 每次都拖到盘外松手，什么也没变。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPreviewHighlightsTheArea() => Run(ToolPreviewScreens());

    private static IEnumerator ToolPreviewScreens()
    {
        // 先进登录场景，相机才能换成按目标分辨率出图。
        yield return LoadLogin();
        yield return OnEveryScreen("tool-preview", target =>
            OnPointerBoard(session => ToolPreviewSteps(session, target), ArrangeToolBoard));
    }

    private static IEnumerator ToolPreviewSteps(IMergeBoardSession session, RenderTexture target)
    {
        var before = session.State;
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                yield return Preview("wind", TOOL_STYLER, TOOL_AREA_CENTER, MergeToolEffect.Wind);
                yield return Preview("twin-wind", TOOL_STYLER, TOOL_AREA_CENTER, MergeToolEffect.TwinWind, TOOL_OTHER_STYLER);
                yield return Preview("magnet", TOOL_MAGNET, TOOL_PIECE, MergeToolEffect.Magnet);
                yield return Preview("twin-magnet", TOOL_MAGNET, TOOL_OTHER_MAGNET, MergeToolEffect.TwinMagnet);
                yield return Preview("storm", TOOL_MAGNET, TOOL_STYLER, MergeToolEffect.MagnetStorm);

                IEnumerator Preview(string name, int source, int cell, MergeToolEffect effect, int other = -1)
                {
                    string what = $"{target.name} {name} {locale}";
                    var pointer = ScreenPointer.Press(CellCenter(source), Find($"MergeCell{source}"));
                    if (other >= 0)
                    {
                        pointer.MoveTo(CellCenter(other));
                        yield return WaitFor(() => Exists("m_imgTwinPiece"), $"{what}：停够后合为一体", 3);
                    }
                    pointer.MoveTo(CellCenter(cell));
                    // 棋子平滑追上指针。
                    yield return new WaitForSecondsRealtime(0.4f);

                    bool wind = effect is MergeToolEffect.Wind or MergeToolEffect.TwinWind;
                    var plan = wind ? MergeTools.PlanStyler(session.Rules, session.State, source, cell, other)
                        : MergeTools.PlanMagnet(session.Rules, session.State, source, cell);
                    Assert.That(plan.Effect, Is.EqualTo(effect));
                    Assert.That(plan.Effective, Is.True, $"{what}：这个局面有效果");
                    var pairs = wind ? null : plan.Rounds[0].SelectMany(pair => new[] { pair.Source, pair.Target });
                    var lit = wind ? plan.Wind.SweptCells : effect == MergeToolEffect.Magnet ? pairs : pairs.Append(cell);
                    Assert.That(Enumerable.Range(0, before.Cells.Count).Where(TileShown), Is.EquivalentTo(lit), $"{what}：高亮的格子");
                    string message = effect switch
                    {
                        MergeToolEffect.Magnet => G.R(51000803, G.R(TbMergePieceConfig.DataMap[before.Cells[cell]].NameTextId), lit.Count()),
                        MergeToolEffect.TwinMagnet => G.R(51000805),
                        MergeToolEffect.MagnetStorm => G.R(51000806, plan.Wind.Products.Count),
                        _ => G.R(51000801, plan.Wind.Products.Count)
                    };
                    Assert.That(Shown("m_textGuideNote"), Is.EqualTo(message), $"{what}：提示");
                    Assert.That(Find("m_textGuideNote").GetComponent<Text>().cachedTextGenerator.characterCountVisible,
                        Is.GreaterThanOrEqualTo(message.Length), $"{what}：提示截断");
                    Assert.That(Exists("m_rectToolArea"), Is.EqualTo(wind), $"{what}：范围框");
                    if (wind)
                        AssertSameRect(ScreenRectOf("m_rectToolArea"), Union(ScreenRectOf("MergeCell0"),
                            ScreenRectOf($"MergeCell{before.Cells.Count - 1}")), $"{what}：范围框的坐标系铺满棋盘格");
                    yield return CaptureTarget(target, $"{target.name}-{name}-{locale}");

                    pointer.MoveTo(OffBoard());
                    Assert.That(Exists("m_rectToolArea") || Enumerable.Range(0, before.Cells.Count).Any(TileShown), Is.False, $"{what}：盘外收起");
                    pointer.Release();
                    yield return WaitSettled();
                    Assert.That(Exists("m_imgTwinPiece"), Is.False, $"{what}：变回一台");
                    Assert.That(session.State, Is.SameAs(before), $"{what}：盘外松手什么也没变");
                    AssertBoard(session.State);
                }
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }

        Rect ScreenRectOf(string name) => ScreenRect(Find(name), Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera);

        static Rect Union(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin),
            Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

        static void AssertSameRect(Rect actual, Rect expected, string what)
        {
            Assert.That(Vector2.Distance(actual.min, expected.min), Is.LessThan(1f), what);
            Assert.That(Vector2.Distance(actual.max, expected.max), Is.LessThan(1f), what);
        }
    }

    // 这一格垫着高亮底。
    private static bool TileShown(int cell) => Exists(Find($"MergeCell{cell}"), "m_goToolTile") && CellNode(cell, "m_goToolTile").activeSelf;

    // 中断表现和手势的两种途径，都走真实入口。
    private static (string What, Action Interrupt)[] Interruptions(IMergeBoardSession session) => new (string, Action)[]
    {
        ("切后台", () =>
        {
            SimulatePause(true);
            SimulatePause(false);
        }),
        ("快照恢复", () => GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session))
    };

    /// <summary>
    /// 拿着合为一体的两台造型机时切后台、恢复快照：当场变回两台、各在原格，高亮和范围框收起；迟到的移动和松手什么也不发生，
    /// 之后照常能拿起来用。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolDragReturnsWhenInterrupted() => Run(OnPointerBoard(ToolDragInterruptSteps, ArrangeToolBoard));

    private static IEnumerator ToolDragInterruptSteps(IMergeBoardSession session)
    {
        var before = session.State;
        foreach (var (what, interrupt) in Interruptions(session))
        {
            var pointer = ScreenPointer.Press(CellCenter(TOOL_STYLER), Find($"MergeCell{TOOL_STYLER}"));
            pointer.MoveTo(CellCenter(TOOL_OTHER_STYLER));
            yield return WaitFor(() => Exists("m_imgTwinPiece"), $"{what}：停够后合为一体", 3);
            pointer.MoveTo(CellCenter(TOOL_AREA_CENTER));
            Assert.That(Exists("m_rectToolArea") && TileShown(TOOL_AREA_CENTER) && PieceAlpha(TOOL_OTHER_STYLER) == 0, Is.True, $"{what}：之前在瞄准");

            interrupt();
            AssertReturned($"{what}当场");
            pointer.MoveTo(CellCenter(TOOL_PIECE));
            pointer.Release();
            yield return null;
            AssertReturned($"{what}后迟到的松手");
            AssertBoard(session.State);
        }
        DropTool(TOOL_STYLER, TOOL_AREA_CENTER);
        Assert.That(session.State, Is.Not.SameAs(before), "之后照常能用");
        yield return WaitForIdle();

        void AssertReturned(string what)
        {
            Assert.That(Settling() || Exists("m_imgTwinPiece"), Is.False, $"{what}：棋子回到格子，变回一台");
            Assert.That(Exists("m_rectToolArea") || Enumerable.Range(0, before.Cells.Count).Any(TileShown), Is.False, $"{what}：瞄准的画面收起");
            Assert.That(PieceAlpha(TOOL_OTHER_STYLER), Is.EqualTo(1), $"{what}：另一台重新显示");
            Assert.That(Exists("m_textGuideNote"), Is.False, $"{what}：提示收起");
            Assert.That(session.State, Is.SameAs(before), $"{what}：没有提交");
            Assert.That(IntroBoard().Idle, Is.True, $"{what}：没有表现在播");
        }

        static float PieceAlpha(int cell) => CellNode(cell, "m_rectItem").GetComponent<CanvasGroup>().alpha;
    }

    /// <summary>磁铁拖到空格没有同款：不提交，退回原格。</summary>
    [UnityTest]
    public IEnumerator ToolDragReturnsTheMagnetWithoutAMatch() => Run(OnPointerBoard(MagnetWithoutAMatchSteps, ArrangeToolBoard));

    private static IEnumerator MagnetWithoutAMatchSteps(IMergeBoardSession session)
    {
        int empty = Enumerable.Range(0, session.State.Cells.Count).First(cell => session.State.States[cell] == CellState.Empty);
        var before = session.State;
        yield return Drag(TOOL_MAGNET, empty);
        Assert.That(session.State, Is.SameAs(before), "没有效果时不提交");
        AssertBoard(session.State);
    }

    /// <summary>龙卷用掉后：棋子拿不起来，背包、商城打不开，棋盘还没到最终结果；播完后解锁并显示结果。</summary>
    [UnityTest]
    public IEnumerator ToolPlayLocksTheBoardUntilItEnds() => Run(OnPointerBoard(ToolPlaySteps, ArrangeToolBoard));

    private static IEnumerator ToolPlaySteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        var before = session.State;
        DropTool(TOOL_MAGNET, TOOL_OTHER_STYLER);
        Assert.That(session.State, Is.Not.SameAs(before), "松手提交");
        Assert.That(board.Idle || BoardShows(session.State), Is.False, "整盘锁定，还没显示最终结果");
        Assert.That(IconName(TOOL_MAGNET), Is.Null, "用掉的磁铁不见了");
        foreach (string button in new[] { "m_btnBag", "m_btnShop" })
            Find(button).GetComponent<Button>().onClick.Invoke();
        Assert.That(GameModule.UIModule.GetWindow<MergeBackpackUI>(), Is.Null, "背包打不开");
        Assert.That(GameModule.UIModule.GetWindow<MergeShopUI>(), Is.Null, "商城打不开");
        var played = session.State;
        int piece = Enumerable.Range(0, played.Cells.Count).First(cell => played.Cells[cell] != 0 && IconName(cell) != null);
        var pointer = ScreenPointer.Press(CellCenter(piece), Find($"MergeCell{piece}"));
        pointer.MoveTo(CellCenter(piece) + ScreenSize(Find("MergeCell0")) * 0.4f);
        Assert.That(Settling(), Is.False, "棋子拿不起来");
        pointer.Release();
        yield return WaitFor(() => board.Idle, "播完解锁", 10);
        Assert.That(session.State, Is.SameAs(played), "锁定期间没有别的操作");
        AssertBoard(session.State);
    }

    /// <summary>双磁铁播放中切后台、恢复快照：当场解锁、显示结果，信息栏恢复，没有残留。</summary>
    [UnityTest]
    public IEnumerator ToolPlayTwinMagnetReleasesWhenInterrupted() => Run(OnPointerBoard(TwinMagnetInterruptSteps, ArrangeToolBoard));

    private static IEnumerator TwinMagnetInterruptSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        int source = TOOL_MAGNET, target = TOOL_OTHER_MAGNET;
        foreach (var (what, interrupt) in Interruptions(session))
        {
            DropTool(source, target);
            Assert.That(board.Idle || BoardShows(session.State), Is.False, $"{what}：双磁铁在播，还没显示最终结果");
            Assert.That(session.State.Cells, Has.None.EqualTo(MergeToolSampleData.Magnet), $"{what}：两枚都用掉");
            yield return WaitFor(() => board.ToolShow.Load.Particles > 0, $"{what}：吸合开始", 3);
            Assert.That(Exists("m_textGuideNote"), Is.True, $"{what}：之前信息栏写着道具说明");
            interrupt();
            Assert.That(board.Idle, Is.True, $"{what}：当场解锁");
            AssertBoard(session.State);
            Assert.That(Exists("m_textGuideNote"), Is.False, $"{what}：信息栏恢复");
            yield return WaitFor(() => !WindSounds().Any(), $"{what}：短促的命中声放完", 2);
            AssertNoWindLeft(what);

            // 全盘已经吸完，GM 再放两枚磁铁和一对同款，供下一种途径用。
            var empty = Enumerable.Range(0, session.State.Cells.Count).Where(cell => session.State.States[cell] == CellState.Empty).Take(4).ToArray();
            (source, target) = (empty[0], empty[1]);
            foreach (int cell in empty)
                Submit(session, MergeCommand.GmPutPiece(cell, cell == source || cell == target ? MergeToolSampleData.Magnet : MAGNET_FILLER, 0), "GM 放棋子");
            yield return WaitForIdle();
        }
    }

    // 按下、拖到 target 格中心、松手，不等表现。
    private static void DropTool(int source, int target)
    {
        var drag = ScreenPointer.Press(CellCenter(source), Find($"MergeCell{source}"));
        drag.MoveTo(CellCenter(target));
        drag.Release();
    }

    /// <summary>样片的棋盘与那天的订单，两台造型机在样片的两格，两枚磁铁在另外两个空格。</summary>
    private static void ArrangeToolBoard(MergeRules production, MergeRuleSources tables)
    {
        ArrangeCells(production, tables, index =>
        {
            int piece = index is TOOL_MAGNET or TOOL_OTHER_MAGNET ? MergeToolSampleData.Magnet
                : MergeToolSampleData.Board[index] < 0 ? MergeToolSampleData.Dryer : MergeToolSampleData.Board[index];
            return (piece, piece == 0 ? CellState.Empty : CellState.Normal);
        });
        ArrangeSampleDay(tables);
    }
}
