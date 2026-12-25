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
/// 第 2 天、第 4 天和棋盘已满的引导（spec #570，票 #574）：三档屏幕上每种目标真的画出来，订单栏滑到目标后才高亮、不跟玩家抢。
/// 该说哪一句的细节由 GameClientTests 的 BoardGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int GUIDE_BOX_ID = 403, GUIDE_DOUBLE_ID = 405, GUIDE_BAG_ID = 901, GUIDE_POUCH_ID = 604;
    private const int SAY_BRUSH_ORDER = 51000493, SAY_BRUSH_PAIR = 51000495, SAY_BRUSH_BAG = 51000501, SAY_BRUSH_MORE = 51000505,
        SAY_BRUSH_DEPOT = 51000507, SAY_POUCH = 51000509, SAY_FULL = 51000514, SAY_DOUBLE = 51000524, SAY_UPGRADE = 51000526,
        SAY_DEPOT = 51000530, SAY_NEW_BAG_LEAD = 51000490, SAY_NEW_BAG = 51000491;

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

    /// <summary>当天第一张化妆品订单（化妆包造得出第一项需求）在订单序列里的位置，订单卡名是 <c>MergeOrder{位置}</c>。</summary>
    private static int MakeupOrderIndex(IMergeBoardSession session)
    {
        var rules = session.Rules;
        var chains = rules.Pieces[GUIDE_POUCH_ID].Emitter.DropBag.Select(drop => rules.Pieces[drop.PieceId].ChainId).ToArray();
        return rules.Days[session.State.Day - 1].OrderIds.ToList()
            .FindIndex(id => chains.Contains(rules.Pieces[rules.Orders[id].Requirements[0].PieceId].ChainId));
    }

    private static string TextOf(int text, int piece) => G.R(text, new MergeBoardTexts().PieceName(piece));

    /// <summary>
    /// 三档屏幕上的第 2 天：取出收纳盒 → 合收纳盒 → 合衣箱 → 点双层衣箱 → 看到新包袋和它的订单。
    /// 三档共约 12 秒，都是合成、产出与淡入的真实时间。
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
        Assert.That(Shown("m_textGuideLead"), Is.EqualTo(TextOf(SAY_NEW_BAG_LEAD, GUIDE_BAG_ID)), "上行说出包袋的名称");
        int need = session.Rules.Orders[session.Rules.Days[1].OrderIds[0]].Requirements[0].PieceId;
        AssertNote(NoteOf(NOTE_NEW_BAG, GUIDE_BAG_ID, need), "新包袋");
    }

    /// <summary>
    /// 三档屏幕上的第 4 天：滑到化妆品订单 → 取刷子 → 再取一把 → 合刷子 → 从背包取刷子 → 点化妆包。除合刷子外都带手指。
    /// 三档共约 23 秒，都是合成、手指轻点与淡入的真实时间。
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

        var card = OrderCards().First(item => item.name == $"MergeOrder{MakeupOrderIndex(session)}").gameObject;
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
    /// 三档屏幕上的蝴蝶发夹（spec #615，票 #621）：只在临时奖励仓 → 取到棋盘上说明 → 示范，材料紧挨着发夹也分开画两个框 → 点它用掉。
    /// 停留时间每档约 3 秒；次序、计时和记录由 GameClientTests 的 ToolGuide 用例覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolGuideShowsOnTheBoard() => Run(GuideToolScreens());

    // 唯一的订单要 504，材料 502 在第 1 格；取出的发夹落在第一个空格，也就是第 0 格。
    private const int GUIDE_TOOL = 0, GUIDE_TOOL_MATERIAL = 1, GUIDE_TOOL_MATERIAL_ID = 502, GUIDE_TOOL_NEED_ID = 504;

    private static IEnumerator GuideToolScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("tool-guide", target => OnPointerBoard(session => GuideToolScreen(session, target), (production, tables) =>
        {
            // 棋盘页打开时读一次记录，上一档屏幕用掉发夹的“教完”要先忘掉。
            MergeGuideRecords.Offline(BoardGuideSaveData.Get).Clear();
            ArrangeCells(production, tables, index => index == GUIDE_TOOL_MATERIAL
                ? (GUIDE_TOOL_MATERIAL_ID, CellState.Normal) : (0, CellState.Empty));
            tables.Orders = new[] { new MergeOrder(1, new[] { new PieceCount(GUIDE_TOOL_NEED_ID, 1) }, Array.Empty<RewardEntry>()) };
            tables.Days = new[] { new MergeDay(1, production.Days[0].Rewards, new[] { 1 }) };
        }));
    }

    /// <summary>满盘时阿律说“腾出空格后点这里取出”，照着点仓：不弹“棋盘已满”、不响（策划版 <c>command</c>）；点掉对话后再点照常提示。</summary>
    [UnityTest]
    public IEnumerator BoardGuideKeepsTheFullBoardQuiet() => Run(OnPointerBoard(FullDepotSteps, (production, tables) =>
    {
        MergeGuideRecords.Offline(BoardGuideSaveData.Get).Clear();
        ArrangeCells(production, tables, _ => (GUIDE_TOOL_MATERIAL_ID, CellState.Normal));
        tables.Orders = new[] { new MergeOrder(1, new[] { new PieceCount(GUIDE_TOOL_NEED_ID, 1) }, Array.Empty<RewardEntry>()) };
        tables.Days = new[] { new MergeDay(1, production.Days[0].Rewards, new[] { 1 }) };
    }));

    private static IEnumerator FullDepotSteps(IMergeBoardSession session)
    {
        GuideOn();
        yield return null;
        Submit(session, MergeCommand.GmStoreReward(session.Rules.Tools.Butterfly.PieceId), "临时奖励仓放一只发夹");
        yield return WaitSays(51000908, "满盘");
        yield return WaitFor(() => TipText() == null, "之前的提示消失", 5);
        using var log = new FeedbackLog();
        yield return ClickDetailButton(Find("m_btnDepot"));
        for (float until = Time.realtimeSinceStartup + 0.5f; Time.realtimeSinceStartup < until;)
        {
            Assert.That(TipText(), Is.Null, "对话在时不提示");
            yield return null;
        }
        Assert.That(log.Sounds, Is.Empty, "对话在时不响");
        Assert.That(session.State.RewardDepot, Has.Count.EqualTo(1), "取不出来");

        yield return ClickDetailButton(Find("m_btnGuideDialogue"));
        yield return WaitFor(() => !Exists("m_btnGuideDialogue"), "对话收起", 1);
        yield return ClickDetailButton(Find("m_btnDepot"));
        yield return WaitForTip(51000021, "对话收起后点仓");
        Assert.That(log.Sounds.Select(sound => sound.Cause), Has.Member(MergeSoundCause.BoardFullRejected), "对话收起后照常响");
    }

    private static IEnumerator GuideToolScreen(IMergeBoardSession session, RenderTexture target)
    {
        int butterfly = session.Rules.Tools.Butterfly.PieceId;
        // 先打开引导：关着时得到的道具直接算教完。
        GuideOn();
        yield return null;
        Submit(session, MergeCommand.GmStoreReward(butterfly), "临时奖励仓放一只发夹");
        yield return CheckSaid(target, "1-depot", G.R(51000908), 1, Find("m_btnDepot"));
        Assert.That(Exists("m_imgGuideHand"), Is.False, "仓里那句没有手指");
        AssertSkippable(NoteOf(51000921), "只在仓里");

        Submit(session, MergeCommand.ClaimReward(butterfly), "取出发夹");
        Assert.That(session.State.Cells[GUIDE_TOOL], Is.EqualTo(butterfly), "发夹落在第一个空格");
        yield return CheckSaid(target, "2-notice", G.R(51000903), 1, Find($"MergeCell{GUIDE_TOOL}"));
        Assert.That(Exists("m_imgGuideHand"), Is.True, "已有材料，说明时手指指着发夹");
        AssertSkippable(NoteOf(51000923), "说明");

        yield return CheckSaid(target, "3-demo", G.R(51000910), 2, Find($"MergeCell{GUIDE_TOOL}"), Find($"MergeCell{GUIDE_TOOL_MATERIAL}"));
        Assert.That(Exists("m_imgGuideHand"), Is.True, "手指指着发夹");
        AssertSkippable(NoteOf(51000926, GUIDE_TOOL_MATERIAL_ID, GUIDE_TOOL_NEED_ID), "示范");

        yield return Tap(GUIDE_TOOL);
        Assert.That(session.State.Cells[GUIDE_TOOL_MATERIAL], Is.EqualTo(GUIDE_TOOL_NEED_ID), "点发夹升级亮格里的单品");
        // 订单备齐了，接着教交付。
        yield return WaitSays(SAY_DELIVER, "用过之后不再教发夹");
        Assert.That(MergeGuideRecords.Offline(BoardGuideSaveData.Get).Has(MergeGuideFact.TaughtButterfly), Is.True, "记下教完");
        Assert.That(Exists("m_btnSkipTool"), Is.False, "跳过收起");
    }

    /// <summary>信息栏写着 <paramref name="note"/>，旁边有“跳过”：两者不重叠，短句只有一行。</summary>
    private static void AssertSkippable(string note, string what)
    {
        AssertNote(note, what);
        Assert.That(Shown("m_textSkipTool"), Is.EqualTo(G.R(51000006)), $"{what}：跳过");
        var text = Find("m_textGuideNote").GetComponent<Text>();
        var camera = text.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(ScreenRect(text.gameObject, camera).xMax, Is.LessThanOrEqualTo(ScreenRect(Find("m_btnSkipTool"), camera).xMin), $"{what}：短句让位");
        Assert.That(text.cachedTextGenerator.lineCount, Is.EqualTo(1), $"{what}：短句一行");
    }

    /// <summary>
    /// 过了手指开放日，发夹只在仓里那句照样计时，说完就收起（票 #621）；再给一件磁铁，点信息栏的“跳过”只结束磁铁的教学，
    /// 信息栏换成常驻提示，发夹仍等着示范。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolGuideSkipsOneToolAfterTheHandDays() => Run(OnPointerBoard(SkipToolSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator SkipToolSteps(IMergeBoardSession session)
    {
        var tools = session.Rules.Tools;
        yield return OpenOnDay(session, BoardGuideConfigMgr.Instance.Config.HandLastDay + 1);
        GuideOn();
        yield return null;
        Submit(session, MergeCommand.GmStoreReward(tools.Butterfly.PieceId), "临时奖励仓放一只发夹");
        yield return WaitSays(51000908, "发夹在仓里");
        yield return WaitFor(() => !Says(51000908), "说完收起", BoardGuideConfigMgr.Instance.Config.ToolNoticeSeconds + 2);
        Assert.That(Exists("m_btnSkipTool"), Is.False, "说完后没有跳过");

        Submit(session, MergeCommand.GmStoreReward(tools.MagnetPieceId), "临时奖励仓放一件磁铁");
        yield return WaitSays(51000908, "磁铁在仓里");
        AssertSkippable(NoteOf(51000921), "磁铁在仓里");
        yield return Click(Find("m_btnSkipTool"));
        yield return null;
        Assert.That(Says(51000908), Is.False, "跳过后不再说");
        Assert.That(Exists("m_btnSkipTool"), Is.False, "跳过收起");
        AssertTip(session, "换成常驻提示");
        var records = MergeGuideRecords.Offline(BoardGuideSaveData.Get);
        Assert.That(records.Has(MergeGuideFact.TaughtMagnet), Is.True, "磁铁算教完");
        Assert.That(records.Has(MergeGuideFact.TaughtButterfly), Is.False, "发夹不受影响");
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
        // 化妆品订单排在当天最前；备齐另一单，让备齐的那张排到它前面，等补位滑完。
        int makeup = MakeupOrderIndex(session), front = makeup == 0 ? 1 : 0;
        PutOrderPieces(session, CurrentOrder(session, session.Rules.Days[3].OrderIds[front]));
        yield return new WaitForSecondsRealtime(0.5f);
        yield return WaitForIdle();
        var cards = OrderCards();
        var card = cards.First(item => item.name == $"MergeOrder{makeup}");
        var content = (RectTransform)Find("m_rectOrderContent").transform;
        float home = cards.First(item => item.name == $"MergeOrder{front}").localPosition.x - card.localPosition.x;
        Assert.That(content.anchoredPosition.x, Is.Zero.Within(1e-3f), "一开始在最前");
        Assert.That(FullyInView(card), Is.False, "化妆品订单没有完整露出");

        // 玩家滑走后停手多久滑回来，引导画面出现后从动效资源现读。
        float back = 0;

        // 每帧看：没到位不高亮。
        IEnumerator ShownAt(float x, string what)
        {
            float end = Time.realtimeSinceStartup + 4 + back;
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
        back = IntroBoard().Guide.Settings.RailReturnSeconds;

        using (var touch = new VirtualTouch())
        {
            var from = ScreenCenter(Find("m_rectOrderScroll"));
            yield return touch.Press(1, from);
            for (int step = 1; step <= 10; step++)
                yield return touch.Move(1, from + Vector2.right * step * ScreenSize(card.gameObject).x / 9);
            yield return null;
            float held = content.anchoredPosition.x;
            Assert.That(held, Is.GreaterThan(home + 100), "玩家把订单栏滑走了");
            for (float end = Time.realtimeSinceStartup + back + 0.4f; Time.realtimeSinceStartup < end;)
            {
                Assert.That(GuideShown(), Is.False, "按着订单栏时收起");
                Assert.That(content.anchoredPosition.x, Is.EqualTo(held).Within(1f), "按着时不抢");
                yield return null;
            }
            yield return touch.Release(1);
            for (float end = Time.realtimeSinceStartup + back * 0.75f; Time.realtimeSinceStartup < end;)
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

    /// <summary>教看化妆品订单时，点那张卡的角色处也打开它的详情；别的卡、说这句之前和看过之后，角色处都不接点击。</summary>
    [UnityTest]
    public IEnumerator BoardGuideOpensTheTaughtOrderFromTheWholeCard() => Run(OnPointerBoard(WholeCardSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator WholeCardSteps(IMergeBoardSession session)
    {
        yield return OpenOnDay(session, 4);
        var cards = OrderCards();
        int makeup = MakeupOrderIndex(session);
        GameObject Body(int index) => Find(cards.First(item => item.name == $"MergeOrder{index}").gameObject, "m_rectCard");
        var taught = Body(makeup);
        // 卡中心是角色，需求图标在它下面。
        bool Clickable(GameObject body) => UnityEngine.EventSystems.ExecuteEvents
            .GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(RaycastTop(ScreenCenter(body))) == body;
        Assert.That(Clickable(taught), Is.False, "没有引导时角色处不接点击");

        GuideOn();
        yield return WaitSays(SAY_BRUSH_ORDER, "教看化妆品订单");
        Assert.That(Clickable(taught), Is.True, "教的这张整张能点");
        Assert.That(Clickable(Body(makeup + 1)), Is.False, "旁边的卡照旧");
        yield return ClickDetailButton(taught);
        yield return WaitFor(DetailShown, "详情打开");
        int need = session.Rules.Orders[session.Rules.Days[3].OrderIds[makeup]].Requirements[0].PieceId;
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(new MergeBoardTexts().PieceName(need)), "打开的是它要的棋子");
        yield return CloseDetailOnce();
        yield return WaitSays(TextOf(SAY_BRUSH_DEPOT, GUIDE_BRUSH_ID), "看过之后说下一句");
        Assert.That(Clickable(taught), Is.False, "看过之后角色处不接点击");
        Assert.That(taught.GetComponent<UnityEngine.UI.Button>().enabled, Is.False, "教过的那张恢复原样");
    }

    /// <summary>引导关着时，按住订单栏不打断“订单刚备齐时回到最前”的滑动。</summary>
    [UnityTest]
    public IEnumerator BoardGuideOffLeavesTheOrderBarAlone() => Run(OnPointerBoard(GuideOffSlideSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator GuideOffSlideSteps(IMergeBoardSession session)
    {
        var content = (RectTransform)Find("m_rectOrderContent").transform;
        using var touch = new VirtualTouch();
        yield return SlideOrderBar(touch, -0.7f);
        yield return new WaitForSecondsRealtime(0.5f);
        float away = content.anchoredPosition.x;
        Assert.That(away, Is.LessThan(-100f), "玩家把订单栏滑走了");

        float timeScale = Time.timeScale;
        try
        {
            // 放慢，好在滑动途中按下。
            Time.timeScale = 0.1f;
            PutOrderPieces(session, session.Rules.Orders[session.Rules.Days[0].OrderIds[0]]);
            yield return WaitFor(() => content.anchoredPosition.x > away + 1f, "开始滑回最前");
            yield return touch.Press(1, ScreenCenter(Find("m_rectOrderScroll")));
            Assert.That(content.anchoredPosition.x, Is.LessThan(-1f), "按下时还没滑到");
            yield return WaitFor(() => content.anchoredPosition.x > -1f, "按着也滑到最前", 6);
            yield return touch.Release(1);
        }
        finally
        {
            Time.timeScale = timeScale;
        }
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
