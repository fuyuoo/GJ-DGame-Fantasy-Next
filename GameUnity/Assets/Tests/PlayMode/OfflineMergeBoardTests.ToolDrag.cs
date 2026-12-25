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
/// 道具棋子的操作在界面上的样子（#584、#611）：瞄准的高亮、范围框与信息栏，用掉后整盘锁定到表现播完。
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
                        yield return WaitFor(() => Exists("TwinPiece"), $"{what}：停够后合为一体", 3);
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
                    Assert.That(Exists("TwinPiece"), Is.False, $"{what}：变回一台");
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

    /// <summary>道具瞄准时，这一格垫着高亮底。</summary>
    private static bool TileShown(int cell) => Exists(Find($"MergeCell{cell}"), "m_goToolTile") && CellNode(cell, "m_goToolTile").activeSelf;

    /// <summary>
    /// 三档屏幕、中英文：蝴蝶发夹拖到订单卡、棋子和另三件道具上，高亮格、范围框和提示都与预览查询一致，提示不被截断；
    /// 不合适的棋子提示没有材料。最后在不合适的棋子上松手退回并选中，在订单卡上松手补上那一单。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPreviewShowsTheButterflyTarget() => Run(ButterflyPreviewScreens());

    private static IEnumerator ButterflyPreviewScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("tool-butterfly", target =>
            OnPointerBoard(session => ButterflyPreviewSteps(session, target), ArrangeButterflyBoard));
    }

    private static IEnumerator ButterflyPreviewSteps(IMergeBoardSession session, RenderTexture target)
    {
        var before = session.State;
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                yield return Preview("order", -1, MergeToolEffect.Butterfly, 51000860);
                yield return Preview("piece", BUTTERFLY_MATERIAL, MergeToolEffect.Butterfly, 51000860);
                yield return Preview("twin", BUTTERFLY_OTHER, MergeToolEffect.TwinButterfly, 51000861);
                yield return Preview("wind", BUTTERFLY_STYLER, MergeToolEffect.ButterflyWind, 51000862);
                yield return Preview("magnet", BUTTERFLY_MAGNET, MergeToolEffect.ButterflyMagnet, 51000863);
                yield return Preview("nothing", BUTTERFLY_UNSUITABLE, MergeToolEffect.Butterfly, 51000864);

                IEnumerator Preview(string name, int cell, MergeToolEffect effect, int text)
                {
                    string what = $"{target.name} {name} {locale}";
                    var pointer = ScreenPointer.Press(CellCenter(BUTTERFLY), Find($"MergeCell{BUTTERFLY}"));
                    pointer.MoveTo(cell < 0 ? ButterflyOrderCard() : CellCenter(cell));
                    // 棋子平滑追上指针。
                    yield return new WaitForSecondsRealtime(0.4f);

                    var plan = cell < 0 ? MergeTools.PlanButterfly(session.Rules, session.State, BUTTERFLY, BUTTERFLY, BUTTERFLY_ORDER)
                        : MergeTools.PlanButterfly(session.Rules, session.State, BUTTERFLY, cell);
                    Assert.That(plan.Effect, Is.EqualTo(effect));
                    Assert.That(plan.Effective, Is.EqualTo(text != 51000864), $"{what}：有没有效果");
                    var lit = !plan.Effective ? Enumerable.Empty<int>() : effect switch
                    {
                        MergeToolEffect.ButterflyWind => plan.Wind.SweptCells,
                        MergeToolEffect.ButterflyMagnet => plan.Rounds[0].SelectMany(pair => new[] { pair.Source, pair.Target }),
                        _ => plan.Fills.Select(fill => fill.Source)
                    };
                    Assert.That(Enumerable.Range(0, before.Cells.Count).Where(TileShown), Is.EquivalentTo(lit), $"{what}：高亮的格子");
                    string message = text switch
                    {
                        51000864 => G.R(text),
                        51000861 or 51000862 => G.R(text, plan.Fills.Count),
                        _ => G.R(text, G.R(TbMergePieceConfig.DataMap[plan.Fills[0].PieceId].NameTextId))
                    };
                    Assert.That(Shown("m_textGuideNote"), Is.EqualTo(message), $"{what}：提示");
                    Assert.That(Find("m_textGuideNote").GetComponent<Text>().cachedTextGenerator.characterCountVisible,
                        Is.GreaterThanOrEqualTo(message.Length), $"{what}：提示截断");
                    Assert.That(Exists("m_rectToolArea"), Is.EqualTo(effect == MergeToolEffect.ButterflyWind), $"{what}：范围框");
                    yield return CaptureTarget(target, $"{target.name}-butterfly-{name}-{locale}");

                    // 顶栏既不是棋盘也不是订单卡。
                    pointer.MoveTo(ScreenCenter(Find("m_btnDay")));
                    Assert.That(Exists("m_rectToolArea") || Enumerable.Range(0, before.Cells.Count).Any(TileShown), Is.False, $"{what}：移开收起");
                    pointer.Release();
                    yield return WaitSettled();
                    Assert.That(session.State, Is.SameAs(before), $"{what}：在别处松手什么也没变");
                    AssertBoard(session.State);
                }
            }

            yield return Drag(BUTTERFLY, BUTTERFLY_UNSUITABLE);
            Assert.That(session.State, Is.SameAs(before), "不合适的棋子不提交");
            Assert.That(TipText(), Is.EqualTo(G.R(51000868)), "提示原因");
            Assert.That(Shown("m_textInfoTitle"), Is.EqualTo(G.R(TbMergePieceConfig.DataMap[BUTTERFLY_PIECE].NameTextId)), "选中发夹");
            GameModule.UIModule.CloseWindow<TipsUI>();

            var drop = ScreenPointer.Press(CellCenter(BUTTERFLY), Find($"MergeCell{BUTTERFLY}"));
            drop.MoveTo(ButterflyOrderCard());
            drop.Release();
            Assert.That(session.State.Cells[BUTTERFLY], Is.Zero, "在订单卡上松手用掉");
            Assert.That(session.State.Cells[BUTTERFLY_MATERIAL], Is.EqualTo(BUTTERFLY_ORDER_PIECE), "补的是那张订单");
            yield return WaitForIdle();
            AssertBoard(session.State);
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }

        static Vector2 ButterflyOrderCard() => ScreenCenter(Find(Find("MergeOrder1"), "m_rectCard"));
    }

    private const int BUTTERFLY_PIECE = 1602;
    private const int BUTTERFLY = 22, BUTTERFLY_OTHER = 26, BUTTERFLY_MAGNET = 43, BUTTERFLY_STYLER = 47;
    // 第二张订单（指着的那张）要 504，唯一的材料 502；903 和两张订单都不同链。
    private const int BUTTERFLY_ORDER = 2, BUTTERFLY_ORDER_PIECE = 504, BUTTERFLY_MATERIAL = 32, BUTTERFLY_UNSUITABLE = 39;

    /// <summary>两只发夹、一枚磁铁、一台造型机；第一张订单要 304，盘上四件 301，四种效果都能用。</summary>
    private static void ArrangeButterflyBoard(MergeRules production, MergeRuleSources tables)
    {
        ArrangeCells(production, tables, index =>
        {
            int piece = index switch
            {
                BUTTERFLY or BUTTERFLY_OTHER => BUTTERFLY_PIECE,
                BUTTERFLY_MAGNET => MergeToolSampleData.Magnet,
                BUTTERFLY_STYLER => MergeToolSampleData.Dryer,
                30 or 31 or 37 or 38 => 301,
                BUTTERFLY_MATERIAL => 502,
                BUTTERFLY_UNSUITABLE => 903,
                24 => 902,
                _ => 0
            };
            return (piece, piece == 0 ? CellState.Empty : CellState.Normal);
        });
        tables.Orders = new[] { Order(1, 304), Order(BUTTERFLY_ORDER, BUTTERFLY_ORDER_PIECE) };
        tables.Days = new[] { new MergeDay(1, production.Days[0].Rewards, new[] { 1, BUTTERFLY_ORDER }) };

        static MergeOrder Order(int id, int piece) => new MergeOrder(id, new[] { new PieceCount(piece, 1) }, Array.Empty<RewardEntry>());
    }

    /// <summary>蝴蝶发夹的四种效果各用一次：松手即提交并锁住整盘，还没显示结果；播完解锁，棋盘与逻辑一致。</summary>
    [UnityTest]
    public IEnumerator ToolPlayReachesTheButterflyResult() => Run(ButterflyPlaySteps());

    private static IEnumerator ButterflyPlaySteps()
    {
        foreach (var (target, effect) in new[]
        {
            (BUTTERFLY_MATERIAL, MergeToolEffect.Butterfly), (BUTTERFLY_OTHER, MergeToolEffect.TwinButterfly),
            (BUTTERFLY_STYLER, MergeToolEffect.ButterflyWind), (BUTTERFLY_MAGNET, MergeToolEffect.ButterflyMagnet)
        })
            yield return OnPointerBoard(session => Use(session, target, effect), ArrangeButterflyBoard);

        static IEnumerator Use(IMergeBoardSession session, int target, MergeToolEffect effect)
        {
            var board = IntroBoard();
            var plan = MergeTools.PlanButterfly(session.Rules, session.State, BUTTERFLY, target);
            Assert.That(plan.Effect, Is.EqualTo(effect));
            var pointer = ScreenPointer.Press(CellCenter(BUTTERFLY), Find($"MergeCell{BUTTERFLY}"));
            pointer.MoveTo(CellCenter(target));
            pointer.Release();

            Assert.That(session.State.Cells[BUTTERFLY], Is.Not.EqualTo(BUTTERFLY_PIECE), $"{effect}：松手用掉");
            foreach (var fill in plan.Fills)
                Assert.That(session.State.Cells[fill.Target], Is.EqualTo(fill.PieceId), $"{effect}：补上的棋子");
            Assert.That(board.Idle || BoardShows(session.State), Is.False, $"{effect}：整盘锁定，还没显示最终结果");
            yield return WaitFor(() => board.Idle, $"{effect}：播完解锁", 10);
            AssertBoard(session.State);
        }
    }

    /// <summary>
    /// 龙卷用掉后：棋子拿不起来，背包、商城打不开，棋盘还没到最终结果；播完后解锁并显示结果。
    /// 接着用双磁铁，播放中切后台：当场解锁、显示结果。没有同款的磁铁退回原格。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayLocksTheBoardUntilItEnds() => Run(OnPointerBoard(ToolPlaySteps, ArrangeToolBoard));

    private static IEnumerator ToolPlaySteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        // 空格没有同款，磁铁回到原格。
        int empty = Enumerable.Range(0, session.State.Cells.Count).First(cell => session.State.States[cell] == CellState.Empty);
        var before = session.State;
        yield return Drag(TOOL_MAGNET, empty);
        Assert.That(session.State, Is.SameAs(before), "没有效果时不提交");
        AssertBoard(session.State);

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

        // GM 放回一枚磁铁，和剩下的一枚叠放。
        int put = Enumerable.Range(0, played.Cells.Count).First(cell => played.States[cell] == CellState.Empty);
        Submit(session, MergeCommand.GmPutPiece(put, MergeToolSampleData.Magnet, 0), "GM 放磁铁");
        yield return WaitForIdle();
        DropTool(put, TOOL_OTHER_MAGNET);
        Assert.That(board.Idle, Is.False, "双磁铁在播");
        Assert.That(session.State.Cells, Has.None.EqualTo(MergeToolSampleData.Magnet), "两枚都用掉");
        SimulatePause(true);
        SimulatePause(false);
        Assert.That(board.Idle, Is.True, "切后台当场解锁");
        AssertBoard(session.State);

        static void DropTool(int source, int target)
        {
            var drag = ScreenPointer.Press(CellCenter(source), Find($"MergeCell{source}"));
            drag.MoveTo(CellCenter(target));
            drag.Release();
        }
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
        tables.Days = new[] { new MergeDay(1, production.Days[0].Rewards, production.Days[MergeToolSampleData.Day - 1].OrderIds) };
    }
}
