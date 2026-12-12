using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>订单栏进度卡（spec #216 进度卡状态表）：位置、来源布局、可领取表现与恢复后停下。状态与点击去向由 GameClientTests 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 来源订单栏的单元左边距（dump-order-01）。
    private const float ORDER_BAR_LEFT = 33f;
    // 来源进度卡节点矩形的屏幕像素换算到进度卡本地单位：页面根缩放 1.1296 × OrderPart 缩放 0.885。
    private const float SOURCE_ORDER_PART_SCALE = 1.1296f * 0.885f;
    private const string GIFT_IDLE = "Img_daygift_idle";
    private const string ALL_DONE_CLOSE = "fx_bubble_b_close";

    /// <summary>
    /// 来源 dump-order-05b（进度 2/3）里 <c>TodayReward</c> 下各节点的屏幕矩形减去 <c>TodayReward</c> 左下角 [438,1754]，按本工程节点名（见节点改名对照）。
    /// </summary>
    private static readonly (string Node, Rect Source)[] s_sourceProgressCardRects =
    {
        ("BigBg_daygift", Rect.MinMaxRect(0, 0, 205, 265)),
        ("m_btnProgressGift", Rect.MinMaxRect(17, 72, 194, 253)),
        ("m_sliderProgress", Rect.MinMaxRect(11, 27, 194, 76)),
        ("Img_green", Rect.MinMaxRect(15, 35, 125, 68)),
        ("m_textProgress", Rect.MinMaxRect(25, 36, 183, 67)),
        ("Img_player2", Rect.MinMaxRect(7, 24, 46, 83))
    };

    /// <summary>
    /// 进度卡排在临时奖励仓入口之后、订单卡之前：仓为空（入口隐藏）时在最左（左边距 33）、第一张订单卡之前；
    /// 仓里有棋子时排在仓入口之后、订单卡之前。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressCardSitsBetweenTheDepotAndTheOrders() =>
        Run(OnOrderRulesBoard((session, config) => ProgressCardSitsBetweenTheDepotAndTheOrdersSteps(session, config.Small)));

    private static IEnumerator ProgressCardSitsBetweenTheDepotAndTheOrdersSteps(IMergeBoardSession session, MergeOrder small)
    {
        yield return WaitForPresentation(session);
        Assert.That(Exists("MergeRewardDepot"), Is.False, "临时奖励仓为空时入口隐藏");
        var card = (RectTransform)Find("MergeProgressCard").transform;
        Assert.That(card.anchoredPosition.x, Is.EqualTo(ORDER_BAR_LEFT).Within(0.01f), "仓为空时进度卡排在最左");
        Assert.That(OrderCards().Select(order => ((RectTransform)order).anchoredPosition.x), Is.All.GreaterThan(card.anchoredPosition.x),
            "进度卡在第一张订单卡之前");
        yield return CaptureSettled("progress-card-first");

        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(small.Requirements[0].PieceId), out var stored) &&
            stored == MergeRejection.None, Is.True, "GM 往临时奖励仓放一枚棋子");
        yield return WaitForPresentation(session);
        yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
        var depot = (RectTransform)Find("MergeRewardDepot").transform;
        yield return WaitFor(() => card.anchoredPosition.x > depot.anchoredPosition.x && OrderCards()
                .All(order => ((RectTransform)order).anchoredPosition.x > card.anchoredPosition.x && !DG.Tweening.DOTween.IsTweening(order)),
            "仓非空时进度卡排在仓入口之后、订单卡之前");
        Assert.That(depot.anchoredPosition.x, Is.EqualTo(ORDER_BAR_LEFT).Within(0.01f), "仓入口在最左");
        yield return CaptureSettled("progress-card-after-depot");
    }

    /// <summary>
    /// 进行中（正式配置第 1 天交付 2 单，2/3，与来源 dump-order-05b 相同）：进度卡内各节点相对进度卡根节点 <c>m_goProgressCard</c>
    /// 的矩形换算到来源像素后，各边与来源相差不超过 <see cref="SOURCE_LAYOUT_TOLERANCE"/>；文字是“已完成 / 总数”；
    /// 完成长条、发光隐藏，礼盒不动。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressCardMatchesTheSourceLayout() => Run(OnProductionBoard(ProgressCardMatchesTheSourceLayoutSteps));

    private static IEnumerator ProgressCardMatchesTheSourceLayoutSteps(IMergeBoardSession session)
    {
        var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
        Assert.That(orderIds, Has.Count.EqualTo(3), "正式配置第 1 天 3 单，与来源相同");
        yield return WaitForPresentation(session);
        foreach (int orderId in orderIds.Take(2))
        {
            PutOrderPieces(session, session.Rules.Orders[orderId]);
            Assert.That(session.TrySubmit(MergeCommand.DeliverOrder(orderId), out var delivered) &&
                delivered == MergeRejection.None, Is.True, "交付订单");
            yield return WaitForPresentation(session);
        }
        AssertProgressCard("2/3", "交付 2 单后进行中");
        yield return CaptureSettled("progress-card-in-progress");

        var root = (RectTransform)Find(Find("MergeProgressCard"), "m_goProgressCard").transform;
        var offsets = s_sourceProgressCardRects.Select(item =>
        {
            var shown = LocalRect(root, Find(root.gameObject, item.Node));
            float offset = new[] { shown.xMin - item.Source.xMin, shown.yMin - item.Source.yMin,
                shown.xMax - item.Source.xMax, shown.yMax - item.Source.yMax }.Max(value => Mathf.Abs(value));
            return (Text: $"{item.Node} {RectText(shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
        }).ToArray();
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"与来源相对进度卡根节点的矩形偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素");
    }

    /// <summary>节点相对 <paramref name="root"/> 左下角的矩形，换算到来源屏幕像素。</summary>
    private static Rect LocalRect(RectTransform root, GameObject node)
    {
        var corners = new Vector3[4];
        ((RectTransform)node.transform).GetWorldCorners(corners);
        Vector2 min = (Vector2)root.InverseTransformPoint(corners[0]) - root.rect.min;
        Vector2 max = (Vector2)root.InverseTransformPoint(corners[2]) - root.rect.min;
        return Rect.MinMaxRect(min.x * SOURCE_ORDER_PART_SCALE, min.y * SOURCE_ORDER_PART_SCALE,
            max.x * SOURCE_ORDER_PART_SCALE, max.y * SOURCE_ORDER_PART_SCALE);
    }

    /// <summary>
    /// 全部订单完成并播完后进度卡可领取：完成长条显示、发光粒子在播、礼盒循环片段在播；
    /// 点礼盒后完成长条立即播收起片段、播完隐藏，同时弹出奖励弹窗，进度卡是领取中（满进度，发光与礼盒停下）。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressCardGlowsWhenClaimable() => Run(OnOrderRulesBoard(ProgressCardGlowsWhenClaimableSteps));

    private static IEnumerator ProgressCardGlowsWhenClaimableSteps(IMergeBoardSession session)
    {
        var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
        DeliverAll(session, orderIds);
        yield return WaitFor(ProgressClaimable, "订单动画全部结束后进度卡变为可领取", 30);
        var card = Find("MergeProgressCard");
        var glow = Find(card, "m_goProgressGlow");
        var gift = Find(card, "m_btnProgressGift").GetComponent<Animation>();
        var allDone = Find(card, "m_goProgressAllDone");
        Assert.That(Find(card, "m_textProgress").GetComponent<Text>().text, Is.EqualTo($"{orderIds.Count}/{orderIds.Count}"));
        Assert.That(glow.activeInHierarchy, Is.True, "可领取时礼盒发光");
        yield return WaitFor(() => Particles(glow) > 0, "发光粒子在播", 1);
        Assert.That(gift.IsPlaying(GIFT_IDLE), Is.True, "礼盒循环片段在播");
        Assert.That(gift[GIFT_IDLE].wrapMode == WrapMode.Loop || gift.wrapMode == WrapMode.Loop, Is.True, "礼盒片段循环");
        yield return WaitFor(() => allDone.transform.localScale.x > 0.99f, "完成长条展开完毕", 1);
        yield return Capture("progress-card-claimable");

        ClickButton(Find(card, "m_btnProgressGift").GetComponent<Button>());
        Assert.That(allDone.GetComponent<Animation>().IsPlaying(ALL_DONE_CLOSE), Is.True, "点下即开始播完成长条收起");
        Assert.That(glow.activeInHierarchy, Is.False, "领取中发光停下");
        Assert.That(gift.isPlaying, Is.False, "领取中礼盒停下");
        yield return WaitFor(() => Exists(nameof(MergeRewardPopupUI)), "弹出奖励弹窗", 1);
        yield return WaitFor(() => !allDone.activeSelf, "完成长条收起后隐藏", 1);
        AssertProgressCard($"{orderIds.Count}/{orderIds.Count}", "领取中：滑条满，完成长条已收起");
    }

    /// <summary>
    /// 可领取时恢复回交付最后一单之前（读回 GM 存档，棋盘页收到恢复事件）：进度卡回到进行中，
    /// 完成长条隐藏、发光停下隐藏、礼盒循环停下并复位，显示恢复后的进度。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressCardStopsGlowingWhenRestored() => Run(OnOrderRulesBoard(ProgressCardStopsGlowingWhenRestoredSteps));

    private static IEnumerator ProgressCardStopsGlowingWhenRestoredSteps(IMergeBoardSession session)
    {
        var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
        DeliverAll(session, orderIds.Take(orderIds.Count - 1));
        yield return WaitForPresentation(session);
        session.GetType().GetMethod("Save").Invoke(session, null);
        DeliverAll(session, orderIds.Skip(orderIds.Count - 1));
        yield return WaitFor(ProgressClaimable, "订单动画全部结束后进度卡变为可领取", 30);
        var card = Find("MergeProgressCard");
        var gift = Find(card, "m_btnProgressGift");
        yield return WaitFor(() => gift.GetComponent<Animation>().IsPlaying(GIFT_IDLE) && Particles(Find(card, "m_goProgressGlow")) > 0,
            "礼盒循环与发光在播", 1);

        session.GetType().GetMethod("Load").Invoke(session, null);
        Assert.That(session.State.DayRewardReady, Is.False, "恢复回交付最后一单之前");
        yield return WaitFor(() => !ProgressClaimable(), "恢复后进度卡不再可领取", 1);
        AssertProgressCard($"{orderIds.Count - 1}/{orderIds.Count}", "恢复回进行中");
        Assert.That(gift.transform.localScale, Is.EqualTo(Vector3.one), "礼盒复位");
        yield return CaptureSettled("progress-card-restored");
    }

    /// <summary>
    /// 进度卡不在可领取状态：文字是 <paramref name="text"/>，完成长条隐藏，发光隐藏，礼盒循环没有在播。
    /// </summary>
    private static void AssertProgressCard(string text, string because)
    {
        var card = Find("MergeProgressCard");
        Assert.That(Find(card, "m_textProgress").GetComponent<Text>().text, Is.EqualTo(text), because);
        Assert.That(Find(card, "m_goProgressAllDone").activeSelf, Is.False, $"{because}：完成长条隐藏");
        Assert.That(Find(card, "m_goProgressGlow").activeSelf, Is.False, $"{because}：发光隐藏");
        Assert.That(Find(card, "m_btnProgressGift").GetComponent<Animation>().isPlaying, Is.False, $"{because}：礼盒不动");
    }

    /// <summary>用 GM 指令摆出需求棋子，逐单直接交付（不经过订单卡）。</summary>
    private static void DeliverAll(IMergeBoardSession session, System.Collections.Generic.IEnumerable<int> orderIds)
    {
        foreach (int orderId in orderIds)
        {
            PutOrderPieces(session, session.Rules.Orders[orderId]);
            Assert.That(session.TrySubmit(MergeCommand.DeliverOrder(orderId), out var delivered) &&
                delivered == MergeRejection.None, Is.True, $"交付订单 {orderId}");
        }
    }

    /// <summary>
    /// 用正式订单与日奖励打开 GM 离线棋盘页（初始棋盘清空 4 个普通遮罩格，留出摆订单棋子的空格），
    /// 跑完 <paramref name="steps"/> 后关窗、清存档。
    /// </summary>
    private static IEnumerator OnProductionBoard(Func<IMergeBoardSession, IEnumerator> steps)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var cells = production.InitialBoard;
            var emptied = Enumerable.Range(0, cells.Count).Where(index => cells[index].State == CellState.NormalMask).Take(4).ToArray();
            Assert.That(emptied, Has.Length.EqualTo(4), "初始棋盘上有 4 个普通遮罩格可以清空");
            var tables = ControlledTables(production, "progress-test");
            tables.InitialCells = cells.Select((cell, index) => emptied.Contains(index)
                ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
                : cell).ToArray();
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }
}
