using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 道具示范与拖动提示的画面（spec #615，票 #622）：高亮底、3×3 框、滑动的手指、跟着落点换的一句，以及对话让开能操作的棋子。
/// 选目标的次序、每种落点该说哪一句由 GameClientTests 的 ToolGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 三种道具都在下半部。唯一的订单要 504：发夹能把 502 升上去；四件 301 磁铁一轮都吸；造型机落在 905 上卷入最多。
    private const int DEMO_BUTTERFLY = 43, DEMO_STYLER = 45, DEMO_MAGNET = 47, DEMO_MATERIAL = 24, DEMO_MATCH = 26, DEMO_LANDING = 16;
    private const int DEMO_MATCH_ID = 301;
    // 周围 3×3 没有单品的空格。
    private const int DEMO_BARE = 58;
    private static readonly int[] s_demoMatches = { 8, 12, 22, 26 }, s_demoSwept = { 8, 16, 22, 24 };

    /// <summary>唯一的订单要一件 504，道具规则用固定的一份。</summary>
    private static void ArrangeToolGuideBoard(MergeRules production, MergeRuleSources tables, Func<int, int> pieceAt)
    {
        ArrangeCells(production, tables, index => pieceAt(index) is not 0 and var piece ? (piece, CellState.Normal) : (0, CellState.Empty));
        tables.Tools = MergeToolSampleData.Tools;
        tables.Orders = new[] { new MergeOrder(30031, new[] { new PieceCount(GUIDE_TOOL_NEED_ID, 1) }, Array.Empty<RewardEntry>()) };
        tables.Days = new[] { new MergeDay(1, production.Days[0].Rewards, new[] { 30031 }) };
    }

    /// <summary>打开引导，本机只记着 <paramref name="facts"/>。要在打开棋盘之前调：那时读一次记录，引导关着的话手上的道具直接算教完。</summary>
    private static void GuideOnRemembering(params MergeGuideFact[] facts)
    {
        GuideOn();
        var records = MergeGuideRecords.Offline(BoardGuideSaveData.Get);
        foreach (var fact in facts)
            records.Mark(fact);
    }

    /// <summary>
    /// 三档屏幕：造型机、发夹、磁铁依次示范，同款或 3×3 照选中的目标亮起，磁铁的手指从道具滑到目标；拖着它时文案和高亮跟着落点，
    /// 没有效果、背包、别的道具、订单卡上都收起，信息栏写预览；放回后恢复示范，拿起普通棋子时示范的高亮也收起。
    /// 三档共约 25 秒：每档三种道具、十余个落点，加上棋子收拢、手指滑动和对话淡入的真实时间。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolGuideFollowsTheDrag() => Run(ToolGuideDragScreens());

    private static IEnumerator ToolGuideDragScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("tool-demo", target => OnPointerBoard(session => ToolGuideDragSteps(session, target), (production, tables) =>
        {
            GuideOnRemembering(MergeGuideFact.IntroducedStyler, MergeGuideFact.IntroducedButterfly, MergeGuideFact.IntroducedMagnet);
            ArrangeToolGuideBoard(production, tables, index => index switch
            {
                DEMO_BUTTERFLY => MergeToolSampleData.Butterfly,
                DEMO_STYLER => MergeToolSampleData.Dryer,
                DEMO_MAGNET => MergeToolSampleData.Magnet,
                DEMO_MATERIAL => GUIDE_TOOL_MATERIAL_ID,
                DEMO_LANDING => 905,
                30 => 903,
                _ => s_demoMatches.Contains(index) ? DEMO_MATCH_ID : 0
            });
        }));
    }

    private static IEnumerator ToolGuideDragSteps(IMergeBoardSession session, RenderTexture target)
    {
        var (rules, state) = (session.Rules, session.State);
        var bag = ScreenCenter(Find("m_btnBag"));
        var card = ScreenCenter(Find(Find("MergeOrder0"), "m_rectCard"));
        ScreenPointer pointer = null;

        yield return Demo("dryer", 51000915, NoteOf(51000925), DEMO_STYLER, DEMO_LANDING, s_demoSwept, area: true);
        yield return LiftsAPiece();
        yield return Demo("dryer", 51000915, NoteOf(51000925), DEMO_STYLER, DEMO_LANDING, s_demoSwept, area: true, shot: false);
        pointer = Lift(DEMO_STYLER);
        int products = MergeTools.PlanStyler(rules, state, DEMO_STYLER, DEMO_LANDING).Wind.Products.Count;
        yield return Follows("dryer-3-drag", CellCenter(DEMO_LANDING), 51000918, G.R(51000801, products), 8, 24);
        yield return Follows("dryer-4-empty", CellCenter(DEMO_BARE), 51000919, NoteOf(51000802), 50, 59);
        int fills = MergeTools.PlanButterfly(rules, state, DEMO_STYLER, DEMO_BUTTERFLY).Fills.Count;
        yield return Hidden(null, CellCenter(DEMO_BUTTERFLY), G.R(51000862, fills), "造型机到发夹上");
        yield return Hidden(null, bag, null, "造型机到背包上");
        yield return PutBack();
        yield return Demo("dryer", 51000915, NoteOf(51000925), DEMO_STYLER, DEMO_LANDING, s_demoSwept, area: true, shot: false);
        yield return Click(Find("m_btnSkipTool"));

        string upgraded = NoteOf(51000860, GUIDE_TOOL_NEED_ID), material = NoteOf(51000926, GUIDE_TOOL_MATERIAL_ID, GUIDE_TOOL_NEED_ID);
        yield return Demo("butterfly", 51000910, material, DEMO_BUTTERFLY, DEMO_MATERIAL, Array.Empty<int>());
        pointer = Lift(DEMO_BUTTERFLY);
        yield return Follows("butterfly-3-drag", CellCenter(DEMO_MATERIAL), 51000916, upgraded, DEMO_MATERIAL);
        yield return Hidden(null, CellCenter(DEMO_LANDING), NoteOf(51000864), "发夹到用不上的单品上");
        yield return Hidden(null, card, upgraded, "发夹到订单卡上");
        yield return Hidden(null, CellCenter(DEMO_MAGNET), NoteOf(51000864), "发夹到磁铁上");
        yield return Hidden(null, bag, null, "发夹到背包上");
        yield return PutBack();
        yield return Demo("butterfly", 51000910, material, DEMO_BUTTERFLY, DEMO_MATERIAL, Array.Empty<int>(), shot: false);
        yield return Click(Find("m_btnSkipTool"));

        string matches = G.R(51000927, new MergeBoardTexts().PieceName(DEMO_MATCH_ID), s_demoMatches.Length);
        yield return HandSlides();
        yield return Demo("magnet", 51000912, matches, DEMO_MAGNET, DEMO_MATCH, s_demoMatches);
        yield return Tap(DEMO_MAGNET);
        yield return Demo("magnet-chosen", 51000913, matches, DEMO_MAGNET, DEMO_MATCH, s_demoMatches, number: 2);
        Assert.That(HandIn(DEMO_MATCH), Is.True, "选中磁铁后手指停在目标上");
        yield return Tap(DEMO_MAGNET);
        pointer = Lift(DEMO_MAGNET);
        yield return Follows("magnet-3-drag", CellCenter(DEMO_MATCH), 51000917,
            G.R(51000803, new MergeBoardTexts().PieceName(DEMO_MATCH_ID), s_demoMatches.Length), DEMO_MATCH);
        yield return Hidden("magnet-4-none", CellCenter(DEMO_LANDING), NoteOf(51000804), "磁铁到没有同款的单品上");
        yield return Hidden(null, CellCenter(DEMO_BUTTERFLY), NoteOf(51000864), "磁铁到发夹上");
        yield return Hidden(null, bag, null, "磁铁到背包上");
        yield return PutBack();
        yield return Demo("magnet", 51000912, matches, DEMO_MAGNET, DEMO_MATCH, s_demoMatches, shot: false);
        Assert.That(session.State, Is.SameAs(state), "全程没有用掉道具");

        string What(string what) => $"{target.name} {what}";

        IEnumerator Demo(string name, int text, string note, int cell, int goal, int[] lit, bool area = false, bool shot = true, int number = 1)
        {
            yield return WaitSays(text, What(name));
            yield return new WaitForSecondsRealtime(0.3f);
            // 造型机和磁铁的目标都离得远，箭头两头各一个框。
            AssertGuideDrawn(target, What(name), 2, Find($"MergeCell{cell}"), Find($"MergeCell{goal}"));
            Assert.That(Exists("m_imgGuideHand"), Is.True, What($"{name}：带手指"));
            AssertSkippable(note, What(name));
            AssertLit(What(name), lit, area);
            if (shot)
                yield return CaptureTarget(target, $"{target.name}-{name}-{number}");
        }

        // 高亮底正好在这些格子上，范围框只有造型机有。
        void AssertLit(string what, int[] lit, bool area)
        {
            Assert.That(Enumerable.Range(0, state.Cells.Count).Where(TileShown), Is.EquivalentTo(lit), $"{what}：高亮的格子");
            Assert.That(Exists("m_rectToolArea"), Is.EqualTo(area), $"{what}：3×3 框");
        }

        ScreenPointer Lift(int cell) => ScreenPointer.Press(CellCenter(cell), Find($"MergeCell{cell}"));

        // 取图时等棋子追上指针。
        IEnumerator MoveTo(Vector2 point)
        {
            pointer.MoveTo(point);
            yield return null;
            yield return null;
            if (Shooting)
                yield return new WaitForSecondsRealtime(0.4f);
        }

        IEnumerator Follows(string shot, Vector2 point, int text, string note, params int[] corners)
        {
            string what = What(shot);
            yield return MoveTo(point);
            Assert.That(Says(text), Is.True, $"{what}：换成跟着落点的一句，现在是 {(Exists("m_textGuideText") ? Shown("m_textGuideText") : "没有对话")}");
            AssertGuideDrawn(target, what, 1, corners.Select(cell => Find($"MergeCell{cell}")).ToArray());
            var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
            var box = IntroBoard().Guide.Boxes[0];
            var first = ScreenRect(Find($"MergeCell{corners[0]}"), camera);
            var last = ScreenRect(Find($"MergeCell{corners[^1]}"), camera);
            float unit = target.width / 1080f;
            Assert.That(box.X * unit, Is.EqualTo((first.xMin + last.xMax) / 2).Within(1.5f), $"{what}：高亮横向对着落点");
            Assert.That(target.height - box.Y * unit, Is.EqualTo((first.yMax + last.yMin) / 2).Within(1.5f), $"{what}：高亮纵向对着落点");
            Assert.That(Exists("m_imgGuideHand") || Exists("m_btnSkipTool"), Is.False, $"{what}：没有手指和跳过");
            AssertNote(note, what);
            yield return CaptureTarget(target, $"{target.name}-{shot}");
        }

        // 没有预览文字的地方（背包）只看教学收起。
        IEnumerator Hidden(string shot, Vector2 point, string note, string what)
        {
            yield return MoveTo(point);
            Assert.That(GuideShown(), Is.False, What($"{what}：教学收起"));
            Assert.That(Exists("m_btnSkipTool"), Is.False, What($"{what}：没有跳过"));
            if (note != null)
                AssertNote(note, What(what));
            else
                AssertLit(What(what), Array.Empty<int>(), false);
            if (shot != null)
                yield return CaptureTarget(target, $"{target.name}-{shot}");
        }

        IEnumerator PutBack()
        {
            // 顶栏既不是棋盘也不是订单卡，发夹在这里松手也不会用掉。
            pointer.MoveTo(ScreenCenter(Find("m_btnDay")));
            pointer.Release();
            yield return WaitSettled();
        }

        IEnumerator LiftsAPiece()
        {
            pointer = Lift(DEMO_MATCH);
            yield return MoveTo(CellCenter(DEMO_BARE));
            Assert.That(GuideShown(), Is.False, What("拿起普通棋子：教学收起"));
            Assert.That(Exists("m_btnSkipTool"), Is.False, What("拿起普通棋子：没有跳过"));
            Assert.That(Find("m_canvasInfoBar").GetComponent<Canvas>().overrideSorting, Is.False, What("拿起普通棋子：信息栏不压在棋子上面"));
            AssertLit(What("拿起普通棋子"), Array.Empty<int>(), false);
            yield return PutBack();
        }

        bool HandIn(int cell)
        {
            var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
            return ScreenRect(Find($"MergeCell{cell}"), camera).Contains(RectTransformUtility.WorldToScreenPoint(camera,
                Find("m_imgGuideHand").transform.position));
        }

        IEnumerator HandSlides()
        {
            yield return WaitFor(() => Exists("m_imgGuideHand") && HandIn(DEMO_MAGNET), What("手指先在磁铁上"), 5);
            yield return WaitFor(() => HandIn(DEMO_MATCH), What("手指滑到目标"), 3);
        }
    }

    // 磁铁在最后一行，对话平时摆在它上方，正好压着这几件。
    private const int CLEAR_MAGNET = 59;
    private static readonly int[] s_clearPieces = { 36, 38, 43, 4 };

    /// <summary>
    /// 三档屏幕：道具在最后一行时，对话摆在它上方。有空行时往上让，不盖任何棋子；满盘让不开时停在棋盘上沿。
    /// 三档各开两次棋盘。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolGuideDialogueKeepsClearOfPieces() => Run(ToolGuideClearScreens());

    private static IEnumerator ToolGuideClearScreens()
    {
        yield return LoadLogin();
        foreach (bool full in new[] { false, true })
        {
            yield return OnEveryScreen("tool-clear", target => OnPointerBoard(session => ToolGuideClearSteps(session, target, full),
                (production, tables) =>
                {
                    GuideOnRemembering();
                    ArrangeToolGuideBoard(production, tables, index => index == CLEAR_MAGNET ? MergeToolSampleData.Magnet
                        : full ? 1001 + (index + index / 7 * 2) % 4
                        : Array.IndexOf(s_clearPieces, index) is >= 0 and var at ? new[] { 301, 301, 903, 905 }[at] : 0);
                }));
        }
    }

    private static IEnumerator ToolGuideClearSteps(IMergeBoardSession session, RenderTexture target, bool full)
    {
        string name = full ? "full-notice" : "clear-notice", what = $"{target.name} {name}";
        yield return CheckSaid(target, name, G.R(51000904), 1, Find($"MergeCell{CLEAR_MAGNET}"));
        var (camera, _, _) = AssertGuideDrawn(target, what, 1);
        var dialogue = ScreenRect(Find("m_btnGuideDialogue"), camera);
        float top = ScreenRect(Find("MergeCell0"), camera).yMax;
        if (full)
        {
            Assert.That(session.State.Cells, Has.None.Zero, $"{what}：满盘");
            Assert.That(dialogue.yMax, Is.EqualTo(top).Within(1f), $"{what}：停在棋盘上沿");
            yield break;
        }
        Assert.That(dialogue.yMax, Is.LessThanOrEqualTo(top + 1f), $"{what}：还在棋盘里");
        foreach (int cell in s_clearPieces)
            Assert.That(dialogue.Overlaps(ScreenRect(Find($"MergeCell{cell}"), camera)), Is.False, $"{what}：对话 {dialogue} 不盖第 {cell} 格");
    }
}
