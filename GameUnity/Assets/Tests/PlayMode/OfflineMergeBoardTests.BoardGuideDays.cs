using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 第 2 天、第 4 天和棋盘已满的引导（spec #570，票 #574）：三档屏幕上每种目标真的画出来，订单栏滑到目标后才高亮、不跟玩家抢。
/// 该说哪一句的细节由 GameClientTests 的 BoardGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int GUIDE_BOX_ID = 403, GUIDE_DOUBLE_ID = 405, GUIDE_BAG_ID = 901, GUIDE_POUCH_ID = 604;
    private const int SAY_BRUSH_ORDER = 51000493, SAY_BRUSH_PAIR = 51000495, SAY_BRUSH_BAG = 51000501, SAY_BRUSH_MORE = 51000505,
        SAY_BRUSH_DEPOT = 51000507, SAY_POUCH = 51000509, SAY_FULL = 51000514, SAY_DOUBLE = 51000524, SAY_UPGRADE = 51000526,
        SAY_DEPOT = 51000530, SAY_NEW_BAG = 51000491;

    /// <summary>空棋盘加正式的订单和日程；双层衣箱只产出第一个包袋，不用等它随机出来。</summary>
    private static void ArrangeEmptyGuideBoard(MergeRules production, MergeRuleSources tables)
    {
        ArrangeCells(production, tables, _ => (0, CellState.Empty));
        tables.Schedules = production.Schedules.Values.ToArray();
        tables.Pieces = production.Pieces.Values.Select(piece => piece.Id != GUIDE_DOUBLE_ID ? piece :
            WithRules(piece, piece.AfterMergeDrops, new MergeEmitterRule(mode: piece.Emitter.Mode,
                dropBag: new[] { new PieceCount(GUIDE_BAG_ID, 1) }, usesPerLayer: 20, layers: 1, chargeSeconds: 600,
                skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: piece.Emitter.DepletedPieceId))).ToArray();
    }

    /// <summary>关着棋盘页快进到第 <paramref name="day"/> 天，忘掉离线棋盘的记录（棋盘页打开时读一次），再打开它。</summary>
    private static IEnumerator OpenOnDay(IMergeBoardSession session, int day)
    {
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return null;
        FastForwardTo(session, day);
        MergeGuideRecords.Offline(BoardGuideSaveData.Get).Clear();
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session);
        yield return WaitForIdle();
    }

    private static void PutGuidePiece(IMergeBoardSession session, int cell, int piece) =>
        Submit(session, MergeCommand.GmPutPiece(cell, piece, 0), $"格 {cell} 放 {piece}");

    private static string TextOf(int text, int piece) => G.R(text, new MergeBoardTexts().PieceName(piece));

    /// <summary>
    /// 三档屏幕上的第 2 天：取出收纳盒 → 合收纳盒 → 合衣箱 → 点双层衣箱 → 看到新包袋和它的订单。
    /// 三档共约 30 秒，都是合成、产出与淡入的真实时间。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideSecondDayFitsEveryScreen() => Run(GuideDayScreens("board-guide-day2", SecondDayScreen));

    private static IEnumerator GuideDayScreens(string prefix, Func<IMergeBoardSession, RenderTexture, IEnumerator> steps)
    {
        yield return LoadLogin();
        yield return OnEveryScreen(prefix, target => OnPointerBoard(session => steps(session, target), ArrangeEmptyGuideBoard));
    }

    private static IEnumerator SecondDayScreen(IMergeBoardSession session, RenderTexture target)
    {
        const int box = 30, suitcase = 33;
        yield return OpenOnDay(session, 2);
        PutGuidePiece(session, box, GUIDE_BOX_ID);
        PutGuidePiece(session, suitcase, GUIDE_SUITCASE_ID);
        Assert.That(session.State.RewardDepot, Is.EqualTo(new[] { GUIDE_BOX_ID }), "第 1 天的奖励在临时奖励仓里");
        GuideOn();
        GameObject CellAt(int cell) => Find($"MergeCell{cell}");

        yield return CheckSaid(target, "1-depot", G.R(SAY_DEPOT), 1, Find("m_btnDepot"));
        AssertNote(NoteOf(NOTE_DEPOT), "取奖励");
        Submit(session, MergeCommand.ClaimReward(GUIDE_BOX_ID), "取出收纳盒");
        int taken = session.State.Cells.ToList().IndexOf(GUIDE_BOX_ID);
        yield return CheckSaid(target, "2-box", G.R(SAY_UPGRADE_BOX), 2, CellAt(taken), CellAt(box));
        Submit(session, MergeCommand.Drag(taken, box), "合收纳盒");
        yield return CheckSaid(target, "3-suitcase", G.R(SAY_UPGRADE), 2, CellAt(box), CellAt(suitcase));
        // 刚合出的衣箱选中着：标题照旧，只换说明。
        AssertNoNote(TextOf(NOTE_UPGRADE, GUIDE_DOUBLE_ID), "合衣箱");
        Assert.That(Exists("m_goInfoTitle"), Is.True, "合衣箱：标题照旧");
        Submit(session, MergeCommand.Drag(box, suitcase), "合衣箱");
        yield return CheckSaid(target, "4-double", G.R(SAY_DOUBLE), 1, CellAt(suitcase));
        // 照玩家的操作先选中再点：衣箱选中着，信息栏仍换成新包袋的短句。
        yield return Tap(box);
        yield return Tap(suitcase);
        yield return Tap(suitcase);
        int bag = session.State.Cells.ToList().IndexOf(GUIDE_BAG_ID);
        var wanted = OrderCards().First(card => card.name == "MergeOrder0").gameObject;
        yield return CheckSaid(target, "5-new-bag", G.R(SAY_NEW_BAG), 2, CellAt(bag), OrderSlots(wanted, "m_itemRequirement")[0]);
        int need = session.Rules.Orders[session.Rules.Days[1].OrderIds[0]].Requirements[0].PieceId;
        AssertNote(NoteOf(NOTE_NEW_BAG, GUIDE_BAG_ID, need), "新包袋");
    }

    /// <summary>
    /// 三档屏幕上的第 4 天：滑到化妆品订单 → 取刷子 → 再取一把 → 合刷子 → 从背包取刷子 → 点化妆包。除合刷子外都带手指。
    /// 三档共约 40 秒，都是合成、手指轻点与淡入的真实时间。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideMakeupDayFitsEveryScreen() => Run(GuideDayScreens("board-guide-day4", MakeupDayScreen));

    private static IEnumerator MakeupDayScreen(IMergeBoardSession session, RenderTexture target)
    {
        yield return OpenOnDay(session, 4);
        GuideOn();
        GameObject CellAt(int cell) => Find($"MergeCell{cell}");
        IEnumerator CheckHand(string shot, string text, GameObject node)
        {
            yield return CheckSaid(target, shot, text, 1, node);
            string what = $"{target.name} {shot}";
            Assert.That(Exists("m_imgGuideHand"), Is.True, $"{what}：带手指");
            AssertNote(NoteOf(NOTE_POUCH, GUIDE_POUCH_ID), what);
            var (camera, parts, nodes) = AssertGuideDrawn(target, what, 1, node);
            yield return WatchHand(target, what, camera, parts, nodes[0]);
        }

        var card = OrderCards().First(item => item.name == "MergeOrder1").gameObject;
        yield return CheckHand("1-order", G.R(SAY_BRUSH_ORDER), Find(card, "m_rectCard"));
        yield return SeeMakeupOrder(card);
        yield return CheckHand("2-depot", TextOf(SAY_BRUSH_DEPOT, GUIDE_BRUSH_ID), Find("m_btnDepot"));
        Submit(session, MergeCommand.ClaimReward(GUIDE_BRUSH_ID), "取一把刷子");
        yield return CheckHand("3-one-more", G.R(SAY_BRUSH_MORE), Find("m_btnDepot"));
        Submit(session, MergeCommand.ClaimReward(GUIDE_BRUSH_ID), "再取一把");
        yield return CheckSaid(target, "4-brushes", G.R(SAY_BRUSH_PAIR), 1, CellAt(0), CellAt(1));
        AssertNote(NoteOf(NOTE_BRUSH_PAIR, session.Rules.Pieces[GUIDE_BRUSH_ID].MergeResultId), "合刷子");
        Submit(session, MergeCommand.StoreToBag(1), "刷子入包");
        yield return CheckHand("5-bag", TextOf(SAY_BRUSH_BAG, GUIDE_BRUSH_ID), Find("m_btnBag"));
        PutGuidePiece(session, 38, GUIDE_POUCH_ID);
        yield return CheckHand("6-pouch", G.R(SAY_POUCH), CellAt(38));
    }

    /// <summary>从订单栏点开化妆品订单的需求详情，再关掉。</summary>
    private static IEnumerator SeeMakeupOrder(GameObject card)
    {
        yield return ClickDetailButton(Find(OrderSlots(card, "m_itemRequirement")[0], "m_btnIcon"));
        yield return WaitFor(() => Exists("m_btnCloseDetail"), "详情打开");
        Assert.That(GuideShown(), Is.False, "详情开着时收起");
        yield return CloseDetailOnce();
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)), "详情关闭");
    }

    /// <summary>三档屏幕上的满盘：还有同款可合，停手够久后教把没有同款、订单不要的一件拖进背包。</summary>
    [UnityTest]
    public IEnumerator BoardGuideFullBoardFitsEveryScreen() => Run(FullBoardScreens());

    private static IEnumerator FullBoardScreens()
    {
        const int odd = 24;
        yield return LoadLogin();
        yield return OnEveryScreen("board-guide-full", target => OnPointerBoard(_ => FullBoardScreen(target, odd), (production, tables) =>
        {
            var wanted = production.Days[0].OrderIds.SelectMany(id => production.Orders[id].Requirements).Select(need => need.PieceId);
            var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0 &&
                !wanted.Contains(piece.Id)).Select(piece => piece.Id).OrderBy(id => id).Where(id => id is not (301 or 302)).Take(5).ToArray();
            ArrangeCells(production, tables, index => (index == odd ? products[4] : products[index % 4], CellState.Normal));
        }));
    }

    private static IEnumerator FullBoardScreen(RenderTexture target, int odd)
    {
        GuideOn();
        yield return CheckSaid(target, "1-bag", G.R(SAY_FULL), 2, Find($"MergeCell{odd}"), Find("m_btnBag"));
        AssertNote(NoteOf(NOTE_FULL), "满盘");
    }

    /// <summary>
    /// 目标在屏外时订单栏自己滑过去，到位后才高亮。玩家按住订单栏滑走后不抢，高亮收起；松手停够了才滑回来。
    /// 看过订单后，下一句的目标是临时奖励仓，再滑回最前。按住的一段要等过停手时间，约 8 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideSlidesTheOrderBarToTheTarget() => Run(OnPointerBoard(SlideSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator SlideSteps(IMergeBoardSession session)
    {
        yield return OpenOnDay(session, 4);
        var cards = OrderCards();
        var card = cards.First(item => item.name == "MergeOrder1");
        var content = (RectTransform)Find("m_rectOrderContent").transform;
        float home = cards.First(item => item.name == "MergeOrder0").localPosition.x - card.localPosition.x;
        Assert.That(content.anchoredPosition.x, Is.Zero.Within(1e-3f), "一开始在最前");
        Assert.That(FullyInView(card), Is.False, "化妆品订单没有完整露出");

        // 每帧看：没到位不高亮。
        IEnumerator ShownAt(float x, string what)
        {
            float end = Time.realtimeSinceStartup + 4;
            bool moved = false;
            while (!GuideShown())
            {
                moved |= Mathf.Abs(content.anchoredPosition.x - x) > 1.5f;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(end), $"{what}：没有出现，订单栏在 {content.anchoredPosition.x}");
                yield return null;
            }
            Assert.That(moved, Is.True, $"{what}：滑动期间没有高亮");
            Assert.That(content.anchoredPosition.x, Is.EqualTo(x).Within(1.5f), $"{what}：到位后才高亮");
        }

        GuideOn();
        yield return ShownAt(home, "滑到化妆品订单");
        Assert.That(FullyInView(card) && Says(SAY_BRUSH_ORDER), Is.True, "订单完整露出");

        using (var touch = new VirtualTouch())
        {
            var from = ScreenCenter(Find("m_rectOrderScroll"));
            yield return touch.Press(1, from);
            for (int step = 1; step <= 10; step++)
                yield return touch.Move(1, from + Vector2.right * step * ScreenSize(card.gameObject).x / 9);
            yield return null;
            float held = content.anchoredPosition.x;
            Assert.That(held, Is.GreaterThan(home + 100), "玩家把订单栏滑走了");
            for (float end = Time.realtimeSinceStartup + 2.4f; Time.realtimeSinceStartup < end;)
            {
                Assert.That(GuideShown(), Is.False, "按着订单栏时收起");
                Assert.That(content.anchoredPosition.x, Is.EqualTo(held).Within(1f), "按着时不抢");
                yield return null;
            }
            yield return touch.Release(1);
            for (float end = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < end;)
            {
                Assert.That(content.anchoredPosition.x, Is.GreaterThan(home + 100), "刚松手不抢");
                yield return null;
            }
            yield return ShownAt(home, "停手够久滑回来");
        }

        yield return SeeMakeupOrder(card.gameObject);
        yield return ShownAt(0, "滑回临时奖励仓");
        Assert.That(Says(TextOf(SAY_BRUSH_DEPOT, GUIDE_BRUSH_ID)), Is.True, "下一句是取刷子");
    }

    /// <summary>订单卡左右都在订单栏视口里。</summary>
    private static bool FullyInView(Transform card)
    {
        var viewport = Find("m_rectOrderScroll");
        var camera = viewport.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>().eventCamera;
        Rect view = ScreenRect(viewport, camera), body = ScreenRect(Find(card.gameObject, "m_rectCard"), camera);
        return body.xMin >= view.xMin - 1 && body.xMax <= view.xMax + 1;
    }
}
