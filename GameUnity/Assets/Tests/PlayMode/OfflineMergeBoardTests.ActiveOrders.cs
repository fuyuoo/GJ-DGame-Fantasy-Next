using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 在场订单、可变需求和道具棋子在界面上的样子（#559）。哪些订单在场、补位与入场标记由 GameClientTests 的 <c>OrderCases</c> 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 三档屏幕：正式配置快进到当天订单多于在场上限的第一天，订单栏只有在场的几张卡，进度总数是当天全部订单；
    /// 滑到末尾时末单的奖励条不被裁切。交付第一单后补进来的卡弹出入场。
    /// </summary>
    [UnityTest]
    public IEnumerator FullOrderBarFitsEveryScreen() => Run(FullOrderBarScreens());

    private static IEnumerator FullOrderBarScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("order-bar-full", FullOrderBarSteps, () => GameModule.UIModule.CloseWindow<GmMergeBoardUI>());
    }

    private static IEnumerator FullOrderBarSteps(RenderTexture target)
    {
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            var rules = session.Rules;
            int limit = rules.Settings.ActiveOrderLimit;
            int day = rules.Days.First(item => item.OrderIds.Count > limit).Day;
            FastForwardTo(session, day);
            MakeRoom(session, CurrentOrder(session, rules.Days[day - 1].OrderIds[0]));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return WaitForPlacement();
            int done = session.State.OrderDone.Count(item => item);
            Assert.That(OrderCards(), Has.Length.EqualTo(limit), "订单栏只有在场的订单");
            AssertOrderBar(session);
            yield return WaitForVisibleOrderRoles(target.name);
            yield return CaptureSettled(target.name, target: target);

            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
            scroll.horizontalNormalizedPosition = 1;
            yield return null;
            yield return WaitForVisibleOrderRoles(target.name);
            var screen = scroll.GetComponentInParent<GraphicRaycaster>().eventCamera;
            var last = OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).Last().gameObject;
            Assert.That(ScreenRect(Find(last, "m_itemReward0"), screen).xMax,
                Is.LessThanOrEqualTo(ScreenRect(scroll.viewport.gameObject, screen).xMax + 0.5f), "末单奖励条不被裁切");
            yield return CaptureSettled($"{target.name}-last", target: target);
            if (target.height != 2400)
                yield break;

            // 补位：交付在场的第一单，完成表现落地后候场的第一单从 0 弹到原大小。
            scroll.horizontalNormalizedPosition = 0;
            var before = MergeOrders.Active(rules, session.State);
            var first = CurrentOrder(session, rules.Days[day - 1].OrderIds[before[0]]);
            PutOrderPieces(session, first);
            yield return WaitForPresentation(session);
            Submit(session, MergeCommand.DeliverOrder(first.Id), "交付在场的第一单");
            int refilled = MergeOrders.Active(rules, session.State).Except(before).Single();
            Assert.That(Exists($"MergeOrder{refilled}"), Is.False, "完成表现落地前不补位");
            yield return WaitFor(() => Exists($"MergeOrder{refilled}"), "补位的订单卡出现");
            var card = Find(Find($"MergeOrder{refilled}"), "m_rectCard").transform;
            Assert.That(card.localScale.x, Is.LessThan(0.9f), "补位的卡从小弹出");
            yield return WaitForIdle();
            yield return WaitFor(() => Mathf.Abs(card.localScale.x - 1f) < 1e-3f, "入场后是原大小");
            yield return WaitForIcons(session);
            yield return WaitForPlacement();
            Assert.That(session.State.OrderDone.Count(item => item), Is.EqualTo(done + 1));
            AssertOrderBar(session);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 可变需求定为第二候选（开局手上只有它）：订单卡、GM 摆放和日程入口的图标都按它，不按表里写的首选。
    /// GM 只摆在场订单的，不摆候场的。做完全部 6 单进日程，后台镜头的图标只有 4 个、左右对称。
    /// </summary>
    [UnityTest]
    public IEnumerator VariableNeedDrivesTheCardGmAndSchedule() => Run(OnPointerBoard(VariableNeedSteps, ArrangeVariableNeed));

    private const int VARIABLE_ORDERS = 6;

    // 7 种互不相同的产品：第 0 种是首选，第 1 种是手上有的第二候选，其余各给一张固定订单。
    private static int[] VariablePieces(MergeRules rules) =>
        rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).Select(piece => piece.Id).OrderBy(id => id)
            .Take(VARIABLE_ORDERS + 1).ToArray();

    private static void ArrangeVariableNeed(MergeRules production, MergeRuleSources tables)
    {
        var pieces = VariablePieces(production);
        int firstId = production.Orders.Keys.Max() + 1;
        tables.Orders = Enumerable.Range(0, VARIABLE_ORDERS).Select(index => index == 0
            ? new MergeOrder(firstId, new[] { new PieceCount(pieces[0], 2) }, Array.Empty<RewardEntry>(), 0, new[] { pieces[0], pieces[1] })
            : new MergeOrder(firstId + index, new[] { new PieceCount(pieces[index + 1], 1) }, Array.Empty<RewardEntry>())).ToArray();
        tables.Days = new[] { new MergeDay(1, new[] { new RewardEntry(RewardType.Diamond, 0, 1) }, tables.Orders.Select(order => order.Id).ToArray()) };
        tables.Schedules = new[] { production.Schedules[1] };
        ArrangeCells(production, tables, index => index == 0 ? (pieces[1], CellState.Normal) : (0, CellState.Empty));
    }

    private static IEnumerator VariableNeedSteps(IMergeBoardSession session)
    {
        var pieces = VariablePieces(session.Rules);
        var orderIds = session.Rules.Days[0].OrderIds;
        int preferred = pieces[0], chosen = pieces[1], queued = pieces[VARIABLE_ORDERS];
        int Placed(int piece) => session.State.Cells.Count(cell => cell == piece);
        string chosenIcon = TbMergePieceConfig.DataMap[chosen].Icon;

        Assert.That(EnabledGraphic<Image>(Find(OrderSlots(Find("MergeOrder0"), "m_itemRequirement")[0], "m_btnIcon")).sprite.name,
            Is.EqualTo(chosenIcon), "订单卡显示手上有的第二候选");
        AssertOrderBar(session);

        ClientGM.Instance.HandleClientGm("merge_put_orders");
        Assert.That((Placed(chosen), Placed(preferred), Placed(queued)), Is.EqualTo((2, 0, 0)), "补齐当前需求，不摆首选和候场单的棋子");
        yield return WaitForPresentation(session);
        AssertOrderBar(session);

        Submit(session, MergeCommand.DeliverOrder(orderIds[0]), "交付可变需求的订单");
        ClientGM.Instance.HandleClientGm("merge_put_orders");
        Assert.That(Placed(queued), Is.EqualTo(1), "补位后摆出它要的棋子");
        foreach (int id in orderIds.Skip(1))
            Submit(session, MergeCommand.DeliverOrder(id), $"交付 {id}");
        yield return WaitForPresentation(session);

        yield return PressStar("m_btnStarEntry");
        try
        {
            yield return WaitFor(() => Exists("m_imgLook3"), "后台镜头显示订单的棋子");
            var looks = Enumerable.Range(0, 4).Select(index => Find($"m_imgLook{index}")).ToArray();
            Assert.That(looks.Select(look => look.GetComponent<Image>().sprite.name), Is.EqualTo(
                new[] { pieces[2], pieces[3], pieces[4], chosen }.Select(piece => TbMergePieceConfig.DataMap[piece].Icon)), "图标按当前需求，第一单排在最后");
            Assert.That(looks.Average(look => ((RectTransform)look.transform).anchoredPosition.x), Is.EqualTo(0f).Within(1e-3f), "4 个图标左右对称");
            yield return CaptureSettled("schedule-looks");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
        }
        yield return null;
    }

    /// <summary>交付前置单后，追加单的卡出现在订单栏最前，排在先前就能交付的卡前面。</summary>
    [UnityTest]
    public IEnumerator UnlockedOrderCardComesFirst() => Run(OnPointerBoard(UnlockedOrderSteps, ArrangeUnlockedOrder));

    // 当天三单：0 是前置单，1 开局就能交付，2 是 0 的追加单、还缺棋子。
    private static void ArrangeUnlockedOrder(MergeRules production, MergeRuleSources tables)
    {
        var pieces = VariablePieces(production);
        int firstId = production.Orders.Keys.Max() + 1;
        tables.Orders = Enumerable.Range(0, 3).Select(index => new MergeOrder(firstId + index,
            new[] { new PieceCount(pieces[index], 1) }, Array.Empty<RewardEntry>(), index == 2 ? firstId : 0)).ToArray();
        tables.Days = new[] { new MergeDay(1, new[] { new RewardEntry(RewardType.Diamond, 0, 1) }, tables.Orders.Select(order => order.Id).ToArray()) };
        tables.Schedules = Array.Empty<MergeSchedule>();
        ArrangeCells(production, tables, index => index < 2 ? (pieces[index], CellState.Normal) : (0, CellState.Empty));
    }

    private static IEnumerator UnlockedOrderSteps(IMergeBoardSession session)
    {
        string[] Cards() => OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).Select(card => card.name).ToArray();
        Assert.That(Cards(), Is.EqualTo(new[] { "MergeOrder0", "MergeOrder1" }), "追加单还没解锁");
        Submit(session, MergeCommand.DeliverOrder(session.Rules.Days[0].OrderIds[0]), "交付前置单");
        yield return WaitFor(() => Exists("MergeOrder2"), "追加单出现");
        yield return WaitForPresentation(session);
        yield return WaitForPlacement();
        Assert.That(Cards(), Is.EqualTo(new[] { "MergeOrder2", "MergeOrder1" }), "追加单排最前");
        AssertOrderBar(session);
        yield return CaptureSettled("unlocked-order");
    }

    /// <summary>棋子表里每条说明的中英文都放得进信息栏，不被截断；405（实际选中）和 1108（较长）取图。</summary>
    [UnityTest]
    public IEnumerator PieceDescriptionsFitTheInfoBar() => Run(OnPointerBoard(PieceDescriptionSteps));

    private static IEnumerator PieceDescriptionSteps(IMergeBoardSession session)
    {
        var language = GameModule.LocalizationModule.CurrentLanguage;
        int cell = Enumerable.Range(0, session.State.Cells.Count).First(i => session.State.States[i] == CellState.Empty);
        Submit(session, MergeCommand.GmPutPiece(cell, 405, 0), "GM 放 405");
        yield return WaitForPresentation(session);
        yield return Tap(cell);
        var description = Find("m_textFeedback").GetComponent<Text>();
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                Assert.That(description.text, Is.EqualTo(G.R(TbMergePieceConfig.DataMap[405].DescTextId)), "显示 405 的说明");
                yield return CaptureSettled($"piece-description-{locale}");
                foreach (var row in TbMergePieceConfig.DataList)
                {
                    description.text = G.R(row.DescTextId);
                    Canvas.ForceUpdateCanvases();
                    Assert.That(description.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(description.text.Length),
                        $"{row.Id} 的说明截断 {locale}：{description.text}");
                    if (row.Id == 1108)
                        yield return CaptureSettled($"piece-description-long-{locale}");
                }
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    /// <summary>
    /// 三种道具棋子放到棋盘上单独点：中英文都显示名称和说明，没有等级、满级标、详情入口和处置按钮。
    /// 棋盘上没有别的棋子，发夹没有可补的订单，点了不会用掉。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPiecesShowNameWithoutLevel() =>
        Run(OnPointerBoard(ToolPieceSteps, (production, tables) => ArrangeCells(production, tables, _ => (0, CellState.Empty))));

    private static IEnumerator ToolPieceSteps(IMergeBoardSession session)
    {
        var tools = session.Rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Tool).Select(piece => piece.Id).OrderBy(id => id).ToArray();
        Assert.That(tools, Has.Length.EqualTo(3), "登记了三种道具棋子");
        var cells = Enumerable.Range(0, session.State.Cells.Count).Where(cell => session.State.States[cell] == CellState.Empty).Take(3).ToArray();
        for (int i = 0; i < tools.Length; i++)
            Submit(session, MergeCommand.GmPutPiece(cells[i], tools[i], 0), $"GM 放道具 {tools[i]}");
        yield return WaitForPresentation(session);

        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                for (int i = 0; i < tools.Length; i++)
                {
                    // 先点空格取消选中：选着另一件道具时再点就是使用。
                    yield return Tap(session.State.Cells.Count - 1);
                    Assert.That(Shown("m_textFeedback"), Is.Empty, "取消选中");
                    yield return Tap(cells[i]);
                    Assert.That(session.State.Cells[cells[i]], Is.EqualTo(tools[i]), "没有用掉");
                    var row = TbMergePieceConfig.DataMap[tools[i]];
                    Assert.That(IconName(cells[i]), Is.EqualTo(row.Icon));
                    Assert.That(Shown("m_textInfoTitle"), Is.EqualTo(G.R(row.NameTextId)), "只有名称");
                    var description = Find("m_textFeedback").GetComponent<Text>();
                    Assert.That(description.text, Is.EqualTo(G.R(row.DescTextId)).And.Not.Empty, "说明");
                    foreach (string button in new[] { "m_btnPieceDetail", "m_btnSell", "m_btnDelete" })
                        Assert.That(Exists(button), Is.False, $"{tools[i]} 没有 {button}");
                    Assert.That(MaxLevelShown(cells[i]), Is.False, "没有满级标");
                    yield return CaptureSettled($"tool-{tools[i]}-{locale}");
                    Assert.That(description.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(description.text.Length), $"说明截断 {locale}");
                }
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }
}
