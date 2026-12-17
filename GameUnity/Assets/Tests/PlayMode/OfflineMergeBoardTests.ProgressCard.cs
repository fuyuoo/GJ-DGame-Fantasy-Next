using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>订单栏进度卡（spec #216 进度卡状态表）：顺序、礼盒和进度、可领取表现与恢复后停下。状态与点击去向由 GameClientTests 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string GIFT_IDLE = "Img_daygift_idle";
    private const string ALL_DONE_CLOSE = "fx_bubble_b_close";

    private static Rect OrderBounds(GameObject node) =>
        SourceScreenRect(node, node.GetComponentInParent<GraphicRaycaster>().eventCamera);

    /// <summary>空仓时进度卡最左，有奖励时依次显示仓入口、进度卡和订单，各卡互不遮挡。</summary>
    [UnityTest]
    public IEnumerator ProgressCardSitsBetweenTheDepotAndTheOrders() =>
        Run(OnOrderRulesBoard((session, config) => ProgressCardSitsBetweenTheDepotAndTheOrdersSteps(session, config.Small)));

    private static IEnumerator ProgressCardSitsBetweenTheDepotAndTheOrdersSteps(IMergeBoardSession session, MergeOrder small)
    {
        yield return WaitForPresentation(session);
        Assert.That(Exists("MergeRewardDepot"), Is.False, "临时奖励仓为空时入口隐藏");
        var card = Find("MergeProgressCard");
        yield return CaptureSettled("progress-card-first");
        var first = OrderBounds(card);
        Assert.That(first.xMin, Is.GreaterThanOrEqualTo(0), "首卡不被裁切");
        var orders = OrderCards();
        Assert.That(orders, Has.Length.EqualTo(2));
        Assert.That(orders.Select(order => OrderBounds(order.gameObject).xMin), Is.All.GreaterThan(first.xMax));
        foreach (var order in orders)
        {
            var slots = OrderSlots(order.gameObject, "m_itemRequirement");
            Assert.That(slots, Has.Length.EqualTo(order.name == "MergeOrder0" ? 2 : 1));
            var bounds = slots.Select(item => OrderBounds(EnabledGraphic<Image>(Find(item, "m_imgBackground")).gameObject)).ToArray();
            var area = OrderBounds(Find(order.gameObject, "Requirements"));
            Assert.That((bounds.First().xMin + bounds.Last().xMax) / 2, Is.EqualTo(area.center.x).Within(1),
                "一项或两项需求在需求区居中");
            if (bounds.Length == 2)
                Assert.That(bounds[0].xMax, Is.LessThan(bounds[1].xMin), "两项需求之间留有空隙");
        }

        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(small.Requirements[0].PieceId), out var stored) &&
            stored == MergeRejection.None, Is.True, "GM 往临时奖励仓放一枚棋子");
        yield return WaitForPresentation(session);
        yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
        yield return CaptureSettled("progress-card-after-depot");
        var depot = OrderBounds(Find("MergeRewardDepot"));
        var moved = OrderBounds(card);
        Assert.That(depot.xMin, Is.EqualTo(first.xMin).Within(1), "仓入口接替进度卡占据首位");
        Assert.That(depot.xMax, Is.LessThan(moved.xMin));
        Assert.That(orders.Select(order => OrderBounds(order.gameObject).xMin), Is.All.GreaterThan(moved.xMax));

        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(small.Requirements[0].PieceId), out stored) &&
            stored == MergeRejection.None, Is.True, "再放一件奖励");
        yield return WaitForPresentation(session);
        for (int count = 2; count > 0; count--)
        {
            var entry = Find("MergeRewardDepot");
            Assert.That(EnabledGraphic<Text>(Find(entry, "m_textDepotCount")).text, Is.EqualTo(count.ToString()));
            yield return ClickDetailButton(Find(entry, "m_btnDepot"));
            Assert.That(session.State.RewardDepot, Has.Count.EqualTo(count - 1), "点击一次只领取一件");
            yield return WaitForPresentation(session);
        }
        Assert.That(Exists("MergeRewardDepot"), Is.False, "两次领取后仓入口隐藏");
    }

    /// <summary>横滑到末单，点可交付单需求的图标只打开详情，返回再滑回首项。</summary>
    [UnityTest]
    public IEnumerator OrderBarSwipesToTheLastRequirementAndBack() =>
        Run(OnProgressPopupBoard(rules =>
        {
            // 短屏可以同时显示两单。取三张各需一件的订单，全部满足后仍按原顺序显示。
            var orders = rules.Orders.Values.Where(order => order.Requirements.Count == 1 && order.Requirements[0].Count == 1)
                .OrderBy(order => order.Id).Take(3).Select(order => order.Id).ToArray();
            Assert.That(orders, Has.Length.EqualTo(3));
            return new[] { new MergeDay(1, rules.Days[0].Rewards, orders) }.Concat(rules.Days.Skip(1)).ToArray();
        }, SwipeOrders));

    private static IEnumerator SwipeOrders(IMergeBoardSession session)
    {
        var ids = session.Rules.Days[0].OrderIds;
        foreach (var id in ids)
            PutOrderPieces(session, session.Rules.Orders[id]);
        int piece = session.Rules.Orders[ids.Last()].Requirements.Single().PieceId;
        yield return WaitForPresentation(session);
        yield return CaptureSettled("order-swipe-start");
        var first = Find("MergeProgressCard");
        var last = Find($"MergeOrder{ids.Count - 1}");
        var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
        var viewport = OrderBounds(scroll.viewport.gameObject);
        var start = OrderBounds(first).xMin;
        Assert.That(start, Is.GreaterThanOrEqualTo(viewport.xMin));
        Assert.That(OrderBounds(last).xMax, Is.GreaterThan(viewport.xMax), "末单尚未完整露出");

        IEnumerator Swipe(float direction)
        {
            var pointer = Pointer();
            var half = Vector2.right * (direction * Screen.safeArea.width * 0.45f);
            pointer.position = ScreenCenter(scroll.viewport.gameObject) - half;
            var hit = RaycastTop(pointer.position);
            var drag = ExecuteEvents.GetEventHandler<IDragHandler>(hit);
            Assert.That(drag, Is.SameAs(scroll.gameObject), "滑动起点命中订单栏");
            pointer.pointerPressRaycast = new RaycastResult { module = hit.GetComponentInParent<GraphicRaycaster>() };
            ExecuteEvents.Execute(drag, pointer, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.Execute(drag, pointer, ExecuteEvents.beginDragHandler);
            for (int i = 0; i < 4; i++)
            {
                pointer.position += half / 2;
                ExecuteEvents.Execute(drag, pointer, ExecuteEvents.dragHandler);
                yield return null;
            }
            ExecuteEvents.Execute(drag, pointer, ExecuteEvents.endDragHandler);
            yield return WaitFor(() => Mathf.Abs(scroll.velocity.x) < 1, "横滑松手后惯性滚动结束");
        }

        yield return Swipe(-1);
        Assert.That(OrderBounds(last).xMax, Is.LessThanOrEqualTo(viewport.xMax));
        Assert.That(OrderBounds(last).xMin, Is.GreaterThanOrEqualTo(viewport.xMin));
        // 末单的顾客角色随卡滑入（#315），按订单表的来源角色显示。
        yield return WaitFor(() => CardRole(last) != null, "滑入视口的末单显示角色");
        // 托盘变窄后末单在凑齐时已露出一角，那一次的微笑可能还没播完：等它回到待机。
        yield return WaitFor(() => OrderRoleTrack(CardRole(last)).Animation.Name == RoleOf(ids.Last()).IdleAnimation, "末单微笑播完回到待机");
        AssertIdleRole(last, RoleOf(ids.Last()), "末单");
        yield return CaptureSettled("order-swipe-last");
        var deliver = Find(last, "m_btnDeliver");
        Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(RaycastTop(ScreenCenter(deliver))),
            Is.SameAs(deliver), "交付按钮中心可点");
        var need = OrderSlots(last, "m_itemRequirement").Single();
        yield return ClickDetailButton(Find(need, "m_btnIcon"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "末单需求打开详情");
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
        Assert.That(session.State.OrderDone, Is.All.False, "点需求未触发交付");
        AssertDetailSafeArea();
        yield return CaptureSettled("order-swipe-detail");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭末单需求详情");
        Assert.That(OrderBounds(first).xMin, Is.LessThan(viewport.xMin), "关闭详情后仍在末端");
        yield return Swipe(1);
        Assert.That(OrderBounds(first).xMin, Is.EqualTo(start).Within(1), "反向横滑回到首项");
        yield return CaptureSettled("order-swipe-back");
        yield return ClickDetailButton(Find(first, "m_btnProgressGift"));
        yield return WaitForProgressPopup();
    }

    /// <summary>交付一单后，滑条和文字显示相同的进度，礼盒位于进度条上方。</summary>
    [UnityTest]
    public IEnumerator ProgressCardShowsTheGiftAndCurrentProgress() =>
        Run(OnOrderRulesBoard(ProgressCardShowsTheGiftAndCurrentProgressSteps));

    private static IEnumerator ProgressCardShowsTheGiftAndCurrentProgressSteps(IMergeBoardSession session)
    {
        var order = Find("MergeOrder0");
        var slots = OrderSlots(order, "m_itemRequirement");
        Assert.That(slots, Has.Length.EqualTo(2));
        var backgrounds = slots.Select(slot => Find(slot, "m_imgBackground").GetComponent<Image>()).ToArray();
        IEnumerator WaitForBackgrounds(string expected) => WaitFor(
            () => backgrounds.All(image => image.isActiveAndEnabled && image.sprite?.name == expected),
            $"两项需求的底图均已显示 {expected}");
        yield return WaitForBackgrounds("MelodyOrderNeeded");
        PutOrderPieces(session, session.Rules.Orders[session.Rules.Days[0].OrderIds.First()]);
        yield return WaitForPresentation(session);
        yield return WaitForBackgrounds("MelodyOrderSatisfied");
        yield return CaptureSettled("progress-card-ready-to-deliver");
        yield return ClickDetailButton(Find(order, "m_btnDeliver"));
        Assert.That(session.State.OrderDone[0], Is.True);
        yield return WaitForPresentation(session);
        yield return CaptureSettled("progress-card-in-progress");
        AssertProgressCard("1/2", "受控订单交付一单");
        var card = Find("MergeProgressCard");
        var gift = Find(card, "m_btnProgressGift");
        var slider = Find(card, "m_sliderProgress").GetComponent<Slider>();
        Assert.That(EnabledGraphic<Image>(gift).sprite.name, Is.EqualTo("MelodyGift"));
        Assert.That(slider.isActiveAndEnabled, Is.True);
        var fillImage = EnabledGraphic<Image>(slider.fillRect.gameObject);
        Assert.That(fillImage.canvasRenderer.cull, Is.False, "进度条填充未被裁切隐藏");
        Assert.That(slider.normalizedValue, Is.EqualTo(0.5f));
        var track = OrderBounds(slider.gameObject);
        Assert.That(track.yMax, Is.LessThan(OrderBounds(gift).yMin));
        Assert.That(track.Contains(OrderBounds(Find(card, "m_textProgress")).center), Is.True);
        var fill = OrderBounds(slider.fillRect.gameObject);
        Assert.That(fill.xMax, Is.EqualTo(track.center.x).Within(1), "可见填充线到达一半");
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
        Assert.That(EnabledGraphic<Text>(Find(card, "m_textProgress")).text, Is.EqualTo($"{orderIds.Count}/{orderIds.Count}"));
        Assert.That(EnabledGraphic<Image>(gift.gameObject).sprite.name, Is.EqualTo("MelodyGift"));
        Assert.That(glow.activeInHierarchy, Is.True, "可领取时礼盒发光");
        yield return WaitFor(() => Particles(glow) > 0, "发光粒子在播", 1);
        Assert.That(gift.IsPlaying(GIFT_IDLE), Is.True, "礼盒循环片段在播");
        Assert.That(gift[GIFT_IDLE].wrapMode == WrapMode.Loop || gift.wrapMode == WrapMode.Loop, Is.True, "礼盒片段循环");
        yield return WaitFor(() => allDone.transform.localScale.x > 0.99f, "完成长条展开完毕", 1);
        yield return Capture("progress-card-claimable");

        var camera = gift.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(RaycastTop(RectTransformUtility.WorldToScreenPoint(camera, gift.transform.position)),
            Is.EqualTo(gift.gameObject), "可领取时点礼盒中心命中按钮");
        ClickButton(gift.GetComponent<Button>());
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
        Assert.That(EnabledGraphic<Text>(Find(card, "m_textProgress")).text, Is.EqualTo(text), because);
        Assert.That(Find(card, "m_goProgressAllDone").activeSelf, Is.False, $"{because}：完成长条隐藏");
        Assert.That(Find(card, "m_goProgressGlow").activeSelf, Is.False, $"{because}：发光隐藏");
        var gift = EnabledGraphic<Image>(Find(card, "m_btnProgressGift"));
        Assert.That(gift.GetComponent<Animation>().isPlaying, Is.False, $"{because}：礼盒不动");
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
}
