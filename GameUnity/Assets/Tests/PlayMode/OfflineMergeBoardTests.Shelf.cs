using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// #352–#355 棋子货架。以受控经营日和库存检查显示、触摸滚动、点击、飞行及换批复用。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TEXT_SHELF_REMAINING = 51000047;
    private const int TEXT_SHELF_SOLD_OUT = 51000048;
    private const int TEXT_SHELF_DISCOUNT = 51000049;
    private const int TEXT_SHELF_REFRESH = 51000050;
    private const int TEXT_SHELF_COUNTDOWN = 51000051;
    private const int SOUND_SHELF_ARRIVE = 1100039;
    // 来源飞行落点：固定视口点 (0.04, 0.85)，1220×2656 下为 (48.8, 2257.6)。
    private static readonly Vector2 s_shelfFlyTarget = new(0.04f * 1220, 0.85f * 2656);

    private const int TEXT_PIECES = 51000310;
    private const int SOUND_CANNOT_BUY = 1100040;

    /// <summary>
    /// 受控的货架：解锁经营日 <paramref name="unlockDay"/>，刷新间隔 <paramref name="refreshSeconds"/> 秒（不传照正式表），
    /// 限购固定为 <see cref="s_shelfLimits"/>，<paramref name="discountSlotWeights"/> 可指定打折 0、1、2 格的权重。
    /// 其余字段（体力商品、兜底池、折扣档）照正式表；<paramref name="fallbackPool"/> 不为空时换掉兜底池。
    /// </summary>
    private static MergeShopSettings ShelfShop(MergeShopSettings production, int unlockDay, int? refreshSeconds = null,
        IReadOnlyList<int> discountSlotWeights = null, IReadOnlyList<int> fallbackPool = null)
    {
        var shelf = production.Shelf;
        return new MergeShopSettings(production.StaminaProductId, production.StaminaPerPurchase, production.StaminaFreePurchases,
            production.StaminaPrices, production.StaminaCapAfterPurchase, production.DayResetOffsetSeconds,
            new MergeShelfSettings(unlockDay, refreshSeconds ?? shelf.RefreshSeconds, shelf.RefreshPrices, s_shelfLimits,
                fallbackPool ?? shelf.FallbackPool, shelf.LastOneWeight, shelf.LowerLevelChance,
                discountSlotWeights ?? shelf.DiscountSlotWeights, shelf.Discounts));
    }

    // 受控限购：第 1 格限购 1（买一次即售罄），其余格大于 1（打折格买一次后仍可买、显示原价）。
    private static readonly int[] s_shelfLimits = { 1, 2, 2, 3, 3, 3 };

    /// <summary>货架在第 1 天就解锁、钻石 1000 的受控棋盘：打开棋盘页、等首次商城结算，再打开商城执行 <paramref name="steps"/>。</summary>
    private static IEnumerator OnShelfBoard(Func<MergeShopSettings, MergeShopSettings> shop,
        Func<IMergeBoardSession, int, IEnumerator> steps) =>
        OnStaminaBoard(shop, 1000, (session, emitter) => OpenShelf(session, emitter, steps));

    private static IEnumerator OpenShelf(IMergeBoardSession session, int emitter, Func<IMergeBoardSession, int, IEnumerator> steps)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "进入棋盘页后空闲时提交商城结算，货架生成");
        yield return WaitForPresentation(session);
        yield return OpenShop("m_btnShop");
        yield return WaitForShelf(session);
        yield return steps(session, emitter);
    }

    private static GameObject ShelfSlot(int slot) => Find($"m_itemShelfSlot{slot + 1}");

    private static string SlotText(int slot, string node)
    {
        var text = Find(ShelfSlot(slot), node).GetComponent<Text>();
        Assert.That(text.isActiveAndEnabled, Is.True, $"格 {slot + 1}：{node} 应显示");
        return text.text;
    }

    /// <summary>只保留本轮首个差异。图标异步加载时逐帧重查，超时才拼接诊断。</summary>
    private static (int? Slot, string Field, string Expected, string Actual)? ShelfMismatch(IMergeBoardSession session)
    {
        var state = session.State;
        var rules = session.Rules;
        for (int slot = 0; slot < MergeShopSettings.ShelfSlots; slot++)
        {
            var image = Find(ShelfSlot(slot), "m_imgShelfIcon").GetComponent<Image>();
            var icon = image.sprite == null ? null : image.sprite.name;
            var expectedIcon = TbMergePieceConfig.DataMap[state.ShelfPieces[slot]].Icon;
            if (icon == null || icon != expectedIcon)
                return (slot + 1, "图标", expectedIcon, icon ?? "<空>");
            if (!image.isActiveAndEnabled)
                return (slot + 1, "图标显隐", "显示", "隐藏");

            var remaining = SlotText(slot, "m_textShelfRemaining");
            var expectedRemaining = G.R(TEXT_SHELF_REMAINING, state.ShelfRemaining[slot]);
            if (remaining != expectedRemaining)
                return (slot + 1, "余量", expectedRemaining, remaining);

            var price = MergeGame.ShelfSlotPrice(rules, state, slot);
            bool soldOut = state.ShelfRemaining[slot] == 0;
            var expectedPrice = soldOut ? G.R(TEXT_SHELF_SOLD_OUT) : price.Price.ToString();
            var actualPrice = SlotText(slot, "m_textShelfPrice");
            if (actualPrice != expectedPrice)
                return (slot + 1, "售价", expectedPrice, actualPrice);
        }
        var refreshPrice = Shown("m_textShelfRefreshPrice");
        var expectedRefreshPrice = G.R(TEXT_SHELF_REFRESH, MergeGame.ShelfRefreshPrice(rules, state));
        if (refreshPrice != expectedRefreshPrice)
            return (null, "付费刷新价", expectedRefreshPrice, refreshPrice);
        return null;
    }

    private static IEnumerator WaitForShelfState(IMergeBoardSession session)
    {
        // 与 WaitFor 保持相同的等待时长和最后一次复查，按最后一轮的当前批次报告差异。
        var deadline = Time.realtimeSinceStartup + 15;
        while (ShelfMismatch(session) != null && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (ShelfMismatch(session) is { } mismatch)
        {
            var location = mismatch.Slot.HasValue ? $"货架第 {mismatch.Slot} 格" : "整架";
            Assert.Fail($"{location} · {mismatch.Field} · 期望「{mismatch.Expected}」 · 实际「{mismatch.Actual}」");
        }
    }

    private static IEnumerator WaitForShelf(IMergeBoardSession session)
    {
        yield return WaitForShelfState(session);
        for (int slot = 0; slot < MergeShopSettings.ShelfSlots; ++slot)
        {
            var card = ShelfSlot(slot);
            bool inStock = session.State.ShelfRemaining[slot] > 0;
            var diamond = Find(card, "m_imgShelfDiamond").GetComponent<Image>();
            Assert.That(diamond.isActiveAndEnabled, Is.EqualTo(inStock), $"格 {slot + 1}：仅在售时显示钻石");
            if (inStock)
                Assert.That(diamond.sprite.name, Is.EqualTo(DiamondIcon));
            int discount = session.State.ShelfFirstDiscounts[slot];
            var badge = Find(card, "m_goShelfDiscount").GetComponent<Image>();
            Assert.That(badge.isActiveAndEnabled, Is.EqualTo(discount != 0), $"格 {slot + 1}：首购角标");
            Assert.That(Find(card, "m_textShelfDiscount").GetComponent<Text>().isActiveAndEnabled,
                Is.EqualTo(discount != 0), $"格 {slot + 1}：首购折扣文字");
            if (discount != 0)
                Assert.That(SlotText(slot, "m_textShelfDiscount"), Is.EqualTo(G.R(TEXT_SHELF_DISCOUNT, 100 - discount / 100)));
            Assert.That(Find(card, "m_btnBuyShelf").GetComponent<Button>().IsInteractable(), Is.True,
                $"格 {slot + 1}：图标就绪后价格按钮可点击，售罄也有音效");
        }
    }

    // 用真实离线会话的状态与投影，暂停自动提交，便于观察首批生成前的短暂窗口。
    private sealed class ShelfPreview : IMergeBoardSession
    {
        private readonly IMergeBoardSession m_source;
        public ShelfPreview(IMergeBoardSession source) { m_source = source; Rules = source.Rules; }
        public MergeRules Rules { get; set; }
        public IMergeQuery State => m_source.State;
        public long LogicalTime => m_source.LogicalTime;
        public IMergeQuery Project() => m_source.Project();
        public bool CanSubmit => false;
        public EMergeSessionStatus Status => EMergeSessionStatus.Ready;
        public ESessionFailure Failure => ESessionFailure.None;
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanRetry => false;
        public int PendingCount => 0;
        public bool SyncDelayed => false;
        public bool SwitchPaused => false;
        public bool? NeedsReplay => null;
        public bool DroppedPending => false;
        public MergeSavedProgress? SavedProgress => null;
        public string Notice => null;
        public void Retry() => throw new InvalidOperationException();
        public bool TrySubmit(MergeCommand command, out MergeRejection rejection) =>
            throw new InvalidOperationException("禁止在不可提交状态发指令");
    }

    [UnityTest]
    public IEnumerator ShopStageFollowsShelfUnlockDayAndFirstBatch() => Run(ShopStageScreens());

    private static IEnumerator ShopStageScreens()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        var save = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var production = new OfflineMergeBoardSession(save).Rules;
        MergeRules Rules(int day) => ProductionRules(production,
            shop: ShelfShop(production.Shop, day, discountSlotWeights: new[] { 0, 0, 1 })).Rules;
        var unlocked = Rules(1);
        var locked = Rules(2);
        try
        {
            foreach (var size in s_boardScreens)
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                var target = new RenderTexture(size.x, size.y, 24) { name = $"shop-{size.x}x{size.y}-{locale}" };
                var targets = Camera.allCameras.ToDictionary(camera => camera, camera => camera.targetTexture);
                try
                {
                    foreach (var camera in targets.Keys)
                        camera.targetTexture = target;
                    yield return null;
                    var source = new OfflineMergeBoardSession(save, unlocked);
                    var session = new ShelfPreview(source);
                    GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                    yield return OpenBoard(session);
                    yield return OpenShop("m_btnShop");
                    Assert.That(Shown("m_textDay"), Is.EqualTo("1"));
                    Assert.That(session.State.ShelfRevision, Is.Zero);
                    Assert.That(Shown("m_canvasGroupEnergyTitle"), Is.EqualTo(G.R(TEXT_SHOP_ENERGY)));
                    AssertShopStage(false);
                    AssertShopViewport(target);
                    var shop = Find(nameof(MergeShopUI));
                    yield return ClickDetailButton(Find("m_btnStaminaAdd"));
                    Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
                    Assert.That(session.State.ShelfRevision, Is.Zero);
                    AssertShopStage(false);
                    yield return CaptureTarget(target, $"{target.name}-zero");

                    Assert.That(source.TrySubmit(MergeCommand.SettleShop(), out var result) && result == MergeRejection.None, Is.True);
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(session);
                    yield return WaitForShelf(session);
                    yield return null;
                    Assert.That(session.State.ShelfRevision, Is.EqualTo(1));
                    AssertShopStage(true);
                    AssertShelfCards(session);
                    var slotCenter = ScreenCenter(Find(ShelfSlot(0), "m_btnBuyShelf"));
                    Assert.That(RaycastTop(slotCenter).transform.IsChildOf(ShelfSlot(0).transform), Is.True);
                    yield return CaptureTarget(target, $"{target.name}-shelf");

                    var scroll = Find("m_scrollShop").GetComponent<ScrollRect>();
                    using var touch = new VirtualTouch();
                    yield return SwipeShelf(touch, "m_btnBuyShelf", 500);
                    if (scroll.content.rect.height > scroll.viewport.rect.height)
                        Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(0).Within(0.01f), "滚动到末尾");
                    var refresh = Find("m_btnRefreshShelf");
                    var refreshCenter = ScreenCenter(refresh);
                    Assert.That(RaycastTop(refreshCenter).transform.IsChildOf(refresh.transform), Is.True, "到底后刷新按钮可达");
                    foreach (int slot in new[] { 3, 4, 5 })
                    {
                        var buy = Find(ShelfSlot(slot), "m_btnBuyShelf");
                        Assert.That(RaycastTop(ScreenCenter(buy)).transform.IsChildOf(buy.transform), Is.True, "末行价格可达");
                    }
                    yield return CaptureTarget(target, $"{target.name}-bottom");
                    yield return ClickDetailButton(Find("m_btnStaminaAdd"));
                    yield return ClickDetailButton(Find("m_btnStaminaAdd"));
                    Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
                    Assert.That(session.State.ShelfRevision, Is.EqualTo(1));
                    Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0).Within(1), "店内体力加号滚回舞台");
                    AssertShopStage(true);

                    // 同一批、同一个显示日，换成解锁日 2 的规则，再恢复并重开。
                    session.Rules = locked;
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                    yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "恢复时商城关闭");
                    yield return OpenShop("m_btnShop");
                    Assert.That(Shown("m_textDay"), Is.EqualTo("1"));
                    Assert.That(session.State.ShelfRevision, Is.EqualTo(1));
                    AssertShopStage(false);
                    foreach (var center in new[] { slotCenter, refreshCenter })
                    {
                        var hit = RaycastTop(center);
                        Assert.That(hit.transform.IsChildOf(Find(nameof(MergeShopUI)).transform), Is.True, "原货架位置仍被商城遮挡");
                        Assert.That(hit.GetComponentInParent<Button>(), Is.Null, "隐藏后原货架位置不再响应按钮");
                    }
                    yield return CaptureTarget(target, $"{target.name}-locked");

                    var other = locale == LocalAreaType.CN ? LocalAreaType.EN : LocalAreaType.CN;
                    GameModule.LocalizationModule.SetLanguage(other);
                    session.Rules = unlocked;
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(session);
                    yield return WaitForShelf(session);
                    Assert.That(Shown("PiecesTitle"), Is.EqualTo(G.R(TEXT_PIECES)), "隐藏期间切换语言后重新显示");
                    GameModule.LocalizationModule.SetLanguage(locale);
                    yield return null;
                    Assert.That(Shown("PiecesTitle"), Is.EqualTo(G.R(TEXT_PIECES)), "货架可见时切换语言");
                }
                finally
                {
                    GameModule.UIModule.CloseWindow<MergeShopUI>();
                    GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                    foreach (var camera in targets.Keys.Where(camera => camera != null))
                        camera.targetTexture = targets[camera];
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
                yield return null;
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
            DeleteGmSaves(save);
        }
    }

    private static IEnumerator SwipeShelf(VirtualTouch touch, string node, float distance)
    {
        var start = ScreenCenter(Find(ShelfSlot(0), node));
        var button = Find(ShelfSlot(0), node == "m_btnBuyShelf" ? node : "m_btnShelfInfo");
        Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(RaycastTop(start)), Is.EqualTo(button), node);
        yield return touch.Press(1, start);
        yield return touch.Move(1, start + Vector2.up * 40);
        yield return touch.Move(1, start + Vector2.up * distance);
        yield return touch.Release(1);
        Assert.That(DetailShown() || Settling(), Is.False, $"{node} 起拖不能弹详情或拿起棋子");
    }

    private static void AssertShopViewport(RenderTexture target)
    {
        var shop = Find(nameof(MergeShopUI));
        var camera = shop.GetComponent<GraphicRaycaster>().eventCamera;
        var viewport = ScreenRect(Find(shop, "Viewport"), camera);
        var close = ScreenRect(Find("m_btnCloseShop"), camera);
        float scale = (float)target.height / Screen.height;
        Assert.That(viewport.yMin, Is.GreaterThanOrEqualTo(Screen.safeArea.yMin * scale - 1), target.name);
        Assert.That(close.yMax, Is.LessThanOrEqualTo(Screen.safeArea.yMax * scale + 1), target.name);
        Assert.That(viewport.yMax, Is.LessThanOrEqualTo(close.yMin + 1), "关闭键不压滚动区域");
        foreach (var node in new[] { "m_btnDay", "m_btnStaminaAdd", "m_textStamina", "m_textGold", "m_textDiamond" })
        {
            var bounds = ScreenRect(Find(node), camera);
            Assert.That(close.Overlaps(bounds), Is.False, $"关闭键避开 {node}");
            Assert.That(viewport.yMax, Is.LessThanOrEqualTo(bounds.yMin + 1), $"滚动区域避开 {node}");
        }
    }

    [UnityTest]
    public IEnumerator ShopSwipesAndReturnsFromDetail() =>
        Run(OnShortShopScreen(_ => OnShelfBoard(shop => ShelfShop(shop, 1), ShopSwipeSteps)));

    private static IEnumerator OnShortShopScreen(Func<RenderTexture, IEnumerator> steps)
    {
        yield return LoadLogin();
        var targets = Camera.allCameras.ToDictionary(camera => camera, camera => camera.targetTexture);
        var target = new RenderTexture(1080, 1920, 24);
        try
        {
            foreach (var camera in targets.Keys)
                camera.targetTexture = target;
            yield return null;
            yield return steps(target);
        }
        finally
        {
            foreach (var camera in targets.Keys.Where(camera => camera != null))
                camera.targetTexture = targets[camera];
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }

    private static IEnumerator ShopSwipeSteps(IMergeBoardSession session, int emitter)
    {
        var shop = Find(nameof(MergeShopUI));
        var scroll = Find("m_scrollShop").GetComponent<ScrollRect>();
        var plus = Find("m_btnStaminaAdd");
        using var log = new CommitLog(session);
        using var touch = new VirtualTouch();
        foreach (var node in new[] { "m_imgShelfIcon", "m_btnShelfInfo", "m_btnBuyShelf" })
        {
            yield return SwipeShelf(touch, node, 90);
            Assert.That(scroll.velocity.y, Is.GreaterThan(0), $"{node} 起拖后有惯性");
            Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(0));
            yield return touch.Tap(2, ScreenCenter(plus));
            yield return null;
            Assert.That(scroll.velocity.y, Is.Zero, "回舞台时停止惯性");
            Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0).Within(1));
            Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
        }

        yield return SwipeShelf(touch, "m_imgShelfIcon", 90);
        float offset = scroll.content.anchoredPosition.y;
        Assert.That(offset, Is.GreaterThan(0));
        var info = Find(ShelfSlot(1), "m_btnShelfInfo");
        yield return ClickDetailButton(info);
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "货架详情已打开");
        var detail = Find(nameof(MergePieceDetailUI));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(session.State.ShelfPieces[1])));
        foreach (var point in new[] { ScreenCenter(plus), ScreenCenter(Find("m_btnDay")), ScreenCenter(Find("m_btnCloseShop")),
                     ScreenCenter(Find(ShelfSlot(1), "m_btnBuyShelf")), CellCenter(emitter) })
        {
            var hit = RaycastTop(point);
            Assert.That(hit.transform.IsChildOf(detail.transform), Is.True, $"详情应遮住 {point}，实际命中 {hit.name}");
        }
        yield return touch.Tap(3, ScreenCenter(plus));
        Assert.That(DetailShown(), Is.True, "点击遮罩不会穿透至顶栏");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("回到原货架位置");
        Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
        Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(offset).Within(1), "开关详情保留滚动位置");
        Assert.That(RaycastTop(ScreenCenter(info)).transform.IsChildOf(info.transform), Is.True, "关闭详情后货架可点");
        Assert.That(log.Commits, Is.Empty, "浏览期间没有购买、刷新、结算或棋盘操作");
        AssertTopBar(session.State);
        yield return ClickDetailButton(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        Assert.That(ProgressPopupText("m_tmpProgressDay"), Is.EqualTo(session.State.Day.ToString()));
        yield return ClickDetailButton(Find("m_btnCloseProgressPopup"));
        yield return WaitFor(() => !Exists(nameof(MergeProgressPopupUI)), "关进度弹窗回到商城");
        yield return ClickDetailButton(Find("m_btnCloseShop"));
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "商城关闭");
        yield return null; // 顶栏恢复排序后，等 Canvas 在帧末重建商店按钮的射线区域。
        Assert.That(RaycastTop(CellCenter(emitter)).transform.IsChildOf(Find($"MergeCell{emitter}").transform), Is.True);
        var entry = Find("m_btnShop");
        yield return ClickDetailButton(entry);
        yield return WaitFor(() => Exists(nameof(MergeShopUI)), "恢复后的商店入口可以再次开店");
    }

    [UnityTest]
    public IEnumerator ShopKeepsSoldOutShelfAfterReopen() =>
        Run(OnStaminaBoard(shop => ShelfShop(shop, 1), 10000, ShopSoldOutSteps));

    private static IEnumerator ShopSoldOutSteps(IMergeBoardSession session, int emitter)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批生成");
        int revision = session.State.ShelfRevision;
        for (int i = 0; i < MergeShopSettings.ShelfSlots; ++i)
        {
            int stock = session.State.ShelfRemaining[i];
            for (int n = 0; n < stock; ++n)
                Assert.That(session.TrySubmit(MergeCommand.BuyShelfPiece(revision, i), out var result) &&
                    result == MergeRejection.None, Is.True, $"买完第 {i + 1} 格");
        }
        yield return WaitForPresentation(session);
        Assert.That(session.State.ShelfRemaining, Is.All.EqualTo(0));
        for (int i = 0; i < 2; ++i)
        {
            yield return OpenShop("m_btnShop");
            yield return WaitForShelf(session);
            AssertShopStage(true);
            Assert.That(session.State.ShelfRevision, Is.EqualTo(revision));
            Assert.That(Find("m_btnRefreshShelf").GetComponent<Button>().IsInteractable(), Is.True);
            yield return CloseShop();
        }
    }

    /// <summary>真实换天表现完成后，自动提交一次首批结算。</summary>
    [UnityTest]
    public IEnumerator ShopHidesTheShelfBeforeUnlockDay() => Run(ShopHidesTheShelfBeforeUnlockDaySteps());

    private static IEnumerator ShopHidesTheShelfBeforeUnlockDaySteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var save = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, save, null)).Rules;
            var rules = OrderRules(production, oneOrderFirstDay: true, shop: ShelfShop(production.Shop, 2)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, save, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);

            yield return OpenShop("m_btnShop");
            Assert.That(session.State.Day, Is.EqualTo(MergeGame.FirstDay));
            Assert.That(Exists("m_goShelfCountdown") || Exists("m_goShelf"), Is.False, "解锁日之前没有货架区");
            Assert.That(session.State.ShelfRevision, Is.EqualTo(0), "解锁日之前不结算");
            yield return CaptureSettled("shelf-locked");
            yield return CloseShop();

            var settlementDays = new List<string>();
            void RecordDay(IMergeBoardSession owner, MergeCommitted commit)
            {
                if (owner == session && commit.Command.Kind == MergeCommandType.SettleShop)
                    settlementDays.Add(Shown("m_textDay"));
            }

            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(RecordDay);
            try
            {
                yield return CompleteDayAndClaim(session, "shelf-unlock");
                yield return WaitFor(() => session.State.ShelfRevision > 0, "到解锁日后空闲时提交商城结算");
                yield return WaitForPresentation(session);
                yield return OpenShop("m_btnShop");
            }
            finally
            {
                GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(RecordDay);
            }
            Assert.That(session.State.Day, Is.EqualTo(2));
            Assert.That(settlementDays, Is.EqualTo(new[] { "2" }), "显示经营日切换后只结算一次");
            Assert.That(Exists("m_goShelfCountdown") && Exists("m_goShelf"), Is.True, "到解锁日有货架区");
            yield return WaitForShelf(session);
            Assert.That(Enumerable.Range(0, MergeShopSettings.ShelfSlots).Count(slot => Find(ShelfSlot(slot), "m_imgShelfIcon").activeSelf),
                Is.EqualTo(6), "6 格都有棋子");
            AssertShopStage(true);
            yield return CaptureSettled("shelf-unlocked");
            yield return CloseShop();
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<MergeShopUI>();
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(save);
        }
    }

    /// <summary>#355 同一临时档从锁定到首批，再购买、换批、补体力。日奖励提供本局的购物预算。</summary>
    [UnityTest]
    public IEnumerator ShopUnlocksAndCompletesPurchasesInOneSession() =>
        Run(OnShortShopScreen(target => OnProgressPopupBoard(ShopRoundDays, session => ShopRound(session, target),
            shop => StaminaShop(ShelfShop(shop, MergeGame.FirstDay + 1), free: 0))));

    private static IReadOnlyList<MergeDay> ShopRoundDays(MergeRules rules)
    {
        var first = rules.Days[0];
        var rewards = new[] { new RewardEntry(RewardType.Diamond, 0, 1000) }
            .Concat(first.Rewards.Where(reward => reward.Type == RewardType.Piece)).ToArray();
        return new[] { new MergeDay(first.Day, rewards, first.OrderIds) }.Concat(rules.Days.Skip(1)).ToArray();
    }

    private static IEnumerator ShopRound(IMergeBoardSession session, RenderTexture target)
    {
        yield return OpenShop("m_btnShop");
        AssertShopStage(false);
        Assert.That(session.State.ShelfRevision, Is.Zero);
        yield return CaptureTarget(target, "shop-round-locked");
        yield return CloseShop();

        using var log = new CommitLog(session);
        yield return CompleteDayAndClaim(session, "shop-day");
        yield return WaitFor(() => session.State.ShelfRevision > 0, "换天后生成首批");
        Assert.That(Shown("m_textDay"), Is.EqualTo(session.Rules.Shop.Shelf.UnlockDay.ToString()));
        Assert.That(session.State.ShelfRevision, Is.EqualTo(1));
        yield return CaptureTarget(target, "shop-round-new-day");
        var before = session.State;
        const int slot = 5;
        yield return ShopRoundPurchases(session, target, slot);
        yield return CloseShopToBoard(session, "purchases");
        Assert.That(log.Commits.Select(commit => commit.Command.Kind).Where(kind =>
                kind is MergeCommandType.SettleShop or MergeCommandType.BuyShelfPiece or
                    MergeCommandType.RefreshShelf or MergeCommandType.BuyStamina),
            Is.EqualTo(new[] { MergeCommandType.SettleShop, MergeCommandType.BuyShelfPiece,
                MergeCommandType.RefreshShelf, MergeCommandType.BuyStamina }), "每步只提交一次");
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot.Append(before.ShelfPieces[slot])));
        Assert.That(DepotCount(), Is.EqualTo(before.RewardDepot.Count + 1));
        yield return CaptureTarget(target, "shop-round-purchases-board");
    }

    private static IEnumerator ShopRoundPurchases(IMergeBoardSession session, RenderTexture target, int slot)
    {
        yield return OpenShop("m_btnShop");
        yield return WaitForShelf(session);
        AssertShopStage(true);
        yield return CaptureTarget(target, "shop-round-first");
        var shop = Find(nameof(MergeShopUI));
        var scroll = Find("m_scrollShop").GetComponent<ScrollRect>();
        // 整局沿用换天用的射线指针。输入模块的分帧触摸与惯性另由 ShopSwipesAndReturnsFromDetail 验证。
        var price = Find(ShelfSlot(0), "m_btnBuyShelf");
        var start = ScreenCenter(price);
        var pointer = ScreenPointer.Press(start, price);
        pointer.MoveTo(start + Vector2.up * 40);
        pointer.MoveTo(start + Vector2.up * 500);
        pointer.Release();
        yield return null;
        float offset = scroll.content.anchoredPosition.y;
        Assert.That(offset, Is.GreaterThan(0), "从价格处上拖后货架应向上滚动");
        Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(0).Within(0.01f));
        yield return CaptureTarget(target, "shop-round-bottom");

        yield return OpenDetailFromShelf(slot);
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(session.State.ShelfPieces[slot])));
        Assert.That(Exists("m_btnDetailGoShop"), Is.False);
        yield return CaptureTarget(target, "shop-round-detail");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭末行详情");
        Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
        Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(offset).Within(1), "关详情后保留末行位置");
        var before = session.State;
        int balance = before.Diamond - int.Parse(SlotText(slot, "m_textShelfPrice"));
        yield return BuyShelfOnce(session, slot);
        Assert.That(DepotCount(), Is.EqualTo(before.RewardDepot.Count + 1));
        yield return CaptureTarget(target, "shop-round-piece");

        balance -= session.Rules.Shop.Shelf.RefreshPrices[0];
        yield return ClickDetailButton(Find("m_btnRefreshShelf"));
        Assert.That(session.State.ShelfRevision, Is.EqualTo(before.ShelfRevision + 1));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(balance.ToString()));
        yield return WaitForShelf(session);
        Assert.That(session.State.ShelfRemaining, Is.EqualTo(s_shelfLimits));
        yield return WaitFor(() => PlayingAnimations().Length == 0, "刷新按钮反馈播完");
        yield return CaptureTarget(target, "shop-round-refresh");

        yield return ClickDetailButton(Find("m_btnStaminaAdd"));
        Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0).Within(1));
        AssertShopStage(true);
        balance -= session.Rules.Shop.StaminaPrices[0];
        yield return ClickDetailButton(Find("m_btnBuyShopStamina"));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(balance.ToString()));
        yield return WaitForPresentation(session);
        Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
        Assert.That(session.State.Stamina, Is.EqualTo(before.Stamina + session.Rules.Shop.StaminaPerPurchase));
        Assert.That(session.State.Diamond, Is.EqualTo(balance));
        AssertTopBar(session.State);
        yield return CaptureTarget(target, "shop-round-stamina");
    }

    // 对照原稿 1080 宽三列两行，生产商品、余量和订单关系仍随当前批次变化。
    private static void AssertShelfCards(IMergeBoardSession session)
    {
        var shop = Find(nameof(MergeShopUI));
        var camera = shop.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var viewport = ScreenRect(Find(shop, "Viewport"), camera);
        float unit = viewport.width / 1080;
        var first = ScreenRect(ShelfSlot(0), camera);
        Assert.That(Shown("PiecesTitle"), Is.EqualTo(G.R(TEXT_PIECES)));
        Assert.That(ScreenRect(Find("PiecesTitle"), camera).yMin, Is.GreaterThan(first.yMax));
        var needed = OrderPieces(session);
        for (int slot = 0; slot < MergeShopSettings.ShelfSlots; ++slot)
        {
            var card = ShelfSlot(slot);
            var rect = ScreenRect(card, camera);
            Assert.That(card.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyShopBase"));
            Assert.That(Find(card, "m_btnShelfInfo").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyDetailInfo"));
            Assert.That(rect.width, Is.EqualTo(313 * unit).Within(2));
            Assert.That(rect.height, Is.EqualTo(422 * unit).Within(2));
            Assert.That(rect.xMin, Is.EqualTo(viewport.xMin + (58 + 330 * (slot % 3)) * unit).Within(2));
            Assert.That(rect.yMax, Is.EqualTo(first.yMax - 445 * (slot / 3) * unit).Within(2));
            var icon = ScreenRect(Find(card, "m_imgShelfIcon"), camera);
            var remaining = ScreenRect(Find(card, "m_textShelfRemaining"), camera);
            var buy = Find(card, "m_btnBuyShelf");
            var button = ScreenRect(buy, camera);
            Assert.That(button.width, Is.EqualTo(258 * unit).Within(2));
            Assert.That(button.height, Is.EqualTo(92 * unit).Within(2));
            Assert.That(icon.yMin, Is.GreaterThan(remaining.yMax));
            Assert.That(remaining.yMin, Is.GreaterThan(button.yMax));
            Assert.That(Find(card, "m_goShelfOrderFrame").activeInHierarchy, Is.EqualTo(needed.Contains(session.State.ShelfPieces[slot])));
            Assert.That(buy.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyShopBuyPiece"));
            Assert.That(Find(card, "m_goShelfDiscount").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyShopHotBadge"));
            foreach (var text in card.GetComponentsInChildren<Text>())
                Assert.That(text.cachedTextGenerator.characterCountVisible, Is.EqualTo(text.text.Length), text.name);
        }
        var countdown = ScreenRect(Find("m_textShelfCountdown"), camera);
        Assert.That(countdown.yMax, Is.LessThan(ScreenRect(ShelfSlot(5), camera).yMin));
        Assert.That(countdown.yMin, Is.GreaterThan(ScreenRect(Find("m_btnRefreshShelf"), camera).yMax));
    }

    [UnityTest]
    public IEnumerator ShelfMatchesTheSourceLayout() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1, discountSlotWeights: new[] { 0, 0, 1 }), ShelfMatchesTheSourceLayoutSteps));

    private static IEnumerator ShelfMatchesTheSourceLayoutSteps(IMergeBoardSession session, int emitter)
    {
        var shop = Find(nameof(MergeShopUI));
        var countdown = Find("m_goShelfCountdown");
        Assert.That(Exists(countdown, "GoodsGrid") || Exists(shop, "ShopItem_1") || Exists(shop, "ShopItem_2"), Is.False,
            "两个道具格不迁");
        Assert.That(Find(countdown, "m_textShelfCountdown").activeInHierarchy, Is.True, "刷新倒计时显示");
        long left = MergeGame.NextShelfRefreshTime(session.Rules.Shop, session.LogicalTime) - session.LogicalTime;
        Assert.That(Shown("m_textShelfCountdown"),
            Is.EqualTo(G.R(TEXT_SHELF_COUNTDOWN, left / 3600, left % 3600 / 60)).Or.EqualTo(
                G.R(TEXT_SHELF_COUNTDOWN, (left + 1) / 3600, (left + 1) % 3600 / 60)), "倒计时按时、分向下取整");
        var state = session.State;
        for (int slot = 0; slot < MergeShopSettings.ShelfSlots; slot++)
            Assert.That(Find(ShelfSlot(slot), "m_btnShelfInfo").activeSelf, Is.True, $"格 {slot + 1}：有棋子就显示“!”");
        Assert.That(Enumerable.Range(0, MergeShopSettings.ShelfSlots).Count(slot => state.ShelfFirstDiscounts[slot] != 0),
            Is.EqualTo(2), "受控货架打折 2 格");

        AssertShopStage(true);
        AssertShelfCards(session);

        yield return CaptureSettled("shelf-top");
        Find("m_scrollShop").GetComponent<ScrollRect>().verticalNormalizedPosition = 0;
        yield return null;
        yield return CaptureSettled("shelf-bottom");
    }

    [UnityTest]
    public IEnumerator ShelfWaitsForTheCurrentIconBeforeBuying() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), ShelfWaitsForTheCurrentIconSteps));

    private static IEnumerator ShelfWaitsForTheCurrentIconSteps(IMergeBoardSession session, int emitter)
    {
        var shop = GameModule.UIModule.GetWindow<MergeShopUI>();
        var slot = shop.ChildList.OfType<MergeShelfSlot>().Single(item => item.Index == 0);
        var views = ((MergeShopData)shop.UserData).View.ShelfSlots;
        var button = Find(ShelfSlot(0), "m_btnBuyShelf").GetComponent<Button>();
        var before = session.State;
        // 取消换图请求以稳定保留空图时段，不依赖图标是否已缓存。同一棋子重绘不重启加载。
        slot.Show(views[1], new System.Threading.CancellationToken(canceled: true));
        slot.Show(views[1], default);
        yield return null;
        Assert.That(Find(ShelfSlot(0), "m_imgShelfIcon").GetComponent<Image>().isActiveAndEnabled, Is.False);
        Assert.That(button.IsInteractable(), Is.False);
        Assert.That(Find(ShelfSlot(1), "m_btnBuyShelf").GetComponent<Button>().IsInteractable(), Is.True);
        yield return ClickDetailButton(button.gameObject);
        Assert.That(session.State, Is.SameAs(before), "空图时点击不提交、不扣钻");
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(before.Diamond.ToString()));
        slot.Show(views[0], default);
        yield return WaitForShelf(session);
        yield return BuyShelfOnce(session, 0);
    }

    [UnityTest]
    public IEnumerator ShelfCardSeparatesDetailsAndPurchase() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), ShelfCardClicks));

    private static IEnumerator ShelfCardClicks(IMergeBoardSession session, int emitter)
    {
        var stock = session.State.ShelfRemaining.ToArray();
        int diamond = int.Parse(Shown("m_textDiamond"));
        var gap = (ScreenCenter(ShelfSlot(0)) + ScreenCenter(ShelfSlot(1))) / 2;
        var hit = RaycastTop(gap);
        Assert.That(hit.transform.IsChildOf(Find(nameof(MergeShopUI)).transform), Is.True);
        Assert.That(hit.GetComponentInParent<Button>(), Is.Null);
        ExecuteEvents.ExecuteHierarchy(hit, new PointerEventData(EventSystem.current) { position = gap }, ExecuteEvents.pointerClickHandler);
        yield return null;
        Assert.That(DetailShown(), Is.False);
        yield return CheckShelfDetails(session, 1);
        Assert.That(session.State.ShelfRemaining, Is.EqualTo(stock));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()));
        yield return BuyShelfOnce(session, 1);
    }

    private static IEnumerator CheckShelfDetails(IMergeBoardSession session, int slot)
    {
        foreach (string node in new[] { "m_imgShelfIcon", "m_btnShelfInfo" })
        {
            var point = ScreenCenter(Find(ShelfSlot(slot), node));
            var hit = RaycastTop(point);
            Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit),
                Is.EqualTo(Find(ShelfSlot(slot), "m_btnShelfInfo")), node);
            var pointer = new PointerEventData(EventSystem.current) { position = point };
            ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerClickHandler);
            yield return WaitFor(() => DetailShown() && !DetailAnimating(), node);
            Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(session.State.ShelfPieces[slot])));
            Assert.That(Exists("m_btnDetailGoShop"), Is.False);
            yield return CloseDetailOnce();
            yield return WaitDetailClosed("关闭货架详情");
        }
    }

    private static IEnumerator BuyShelfOnce(IMergeBoardSession session, int slot)
    {
        var stock = session.State.ShelfRemaining.ToArray();
        int diamond = int.Parse(Shown("m_textDiamond"));
        int price = int.Parse(SlotText(slot, "m_textShelfPrice"));
        yield return ClickDetailButton(Find(ShelfSlot(slot), "m_btnBuyShelf"));
        stock[slot]--;
        Assert.That(session.State.ShelfRemaining, Is.EqualTo(stock), "只购买该格一次");
        Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - price).ToString()));
        Assert.That(DetailShown(), Is.False);
        yield return WaitForPresentation(session);
        yield return WaitForShelf(session);
    }

    /// <summary>
    /// 买一格：钻石立即扣减；被点格子的图标克隆一份在奖励飞行层（排在顶栏与商城之上）飞，原图标留着；
    /// 落在固定视口点 (0.04, 0.85)（±4 像素），落地前临时奖励仓角标不变，落地后加一；连拍附件。
    /// </summary>
    [UnityTest]
    public IEnumerator ShelfPurchaseFliesToTheDepot() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), ShelfPurchaseFliesToTheDepotSteps));

    private static IEnumerator ShelfPurchaseFliesToTheDepotSteps(IMergeBoardSession session, int emitter)
    {
        const int slot = 1;
        var state = session.State;
        int piece = state.ShelfPieces[slot];
        int price = MergeGame.ShelfSlotPrice(session.Rules, state, slot).Price;
        int diamond = int.Parse(Shown("m_textDiamond"));
        int depotBefore = DepotCount();
        string icon = TbMergePieceConfig.DataMap[piece].Icon;
        var origin = Find(ShelfSlot(slot), "m_imgShelfIcon");
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        var topBar = Find("m_canvasTopBar").GetComponent<Canvas>();
        var shop = Find(nameof(MergeShopUI));
        var shopCanvas = shop.GetComponent<Canvas>();
        var camera = shop.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var depots = new List<(int Frame, int Count)>();
        bool above = false, originKept = true;
        var flights = new List<Flight>();
        Time.timeScale = REWARD_FLY_TIME_SCALE;
        yield return Click(Find(ShelfSlot(slot), "m_btnBuyShelf"));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - price).ToString()), "钻石立即扣减");
        yield return TrackFlightsWhileShooting(session, flights, () =>
        {
            depots.Add((Time.frameCount, DepotCount()));
            originKept &= origin.activeInHierarchy && origin.GetComponent<Image>().sprite.name == icon;
            if (FlyingIcons().Length == 0 || !flyCanvas.overrideSorting)
                return;
            Assert.That(flyCanvas.sortingOrder > topBar.sortingOrder && topBar.sortingOrder > shopCanvas.sortingOrder, Is.True,
                "飞行层在顶栏之上、顶栏在商城之上");
            above = true;
        }, () => FlyingIcons().Length > 0, "shelf-fly", 12, 0.4f);
        Time.timeScale = 1f;

        var flight = flights.Single();
        Assert.That(flight.Layer, Is.EqualTo("m_tfRewardFly"));
        Assert.That(flight.Icon, Is.EqualTo(icon), "飞的是这一格的棋子图标");
        Assert.That(above, Is.True, "飞行期间奖励飞行层排在顶栏与商城之上");
        Assert.That(originKept, Is.True, "原图标不动");
        Vector2 SourceScreen(Vector3 world) => Vector2.Scale(RectTransformUtility.WorldToScreenPoint(camera, world),
            new Vector2(s_sourceScreen.x / Screen.width, s_sourceScreen.y / Screen.height));
        var start = (RectTransform)origin.transform;
        Assert.That(Vector2.Distance(SourceScreen(flight.Start), SourceScreen(start.TransformPoint(start.rect.center))),
            Is.LessThan(1f), "从被点格子的图标中心起飞");
        var landed = SourceScreen(flight.Last);
        Assert.That(Vector2.Distance(landed, s_shelfFlyTarget), Is.LessThanOrEqualTo(SOURCE_LAYOUT_TOLERANCE),
            $"落在固定视口点 (0.04, 0.85)：实际 {landed}，来源 {s_shelfFlyTarget}");
        Assert.That(depots.Where(item => item.Frame < flight.LastFrame).Select(item => item.Count),
            Is.Not.Empty.And.All.EqualTo(depotBefore), "落地前仓角标不变");
        Assert.That(depots.Where(item => item.Frame > flight.LastFrame).Select(item => item.Count),
            Is.Not.Empty.And.All.EqualTo(depotBefore + 1), "落地后仓角标加一");
        Assert.That(session.State.RewardDepot.Last(), Is.EqualTo(piece), "棋子进临时奖励仓");
        Assert.That(flyCanvas.overrideSorting, Is.False, "飞完回到随棋盘页排序");
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "买完商城不关");
    }

    [UnityTest]
    public IEnumerator ShelfConsecutivePurchasesSurviveRestore() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), ShelfConsecutivePurchasesSteps));

    private static IEnumerator ShelfConsecutivePurchasesSteps(IMergeBoardSession session, int emitter)
    {
        int before = DepotCount();
        int diamond = session.State.Diamond;
        var pieces = session.State.ShelfPieces.Take(2).ToArray();
        var scale = Time.timeScale;
        try
        {
            Time.timeScale = REWARD_FLY_TIME_SCALE;
            for (int slot = 0; slot < pieces.Length; slot++)
            {
                var icon = Find(ShelfSlot(slot), "m_imgShelfIcon");
                var origin = ScreenCenter(icon);
                diamond -= int.Parse(SlotText(slot, "m_textShelfPrice"));
                yield return ClickDetailButton(Find(ShelfSlot(slot), "m_btnBuyShelf"));
                Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()));
                Assert.That(SlotText(slot, "m_textShelfRemaining"), Is.EqualTo(G.R(TEXT_SHELF_REMAINING, s_shelfLimits[slot] - 1)));
                Assert.That(FlyingIcons(), Has.Length.EqualTo(slot + 1));
                var flight = FlyingIcons().Single(item => item.GetComponent<Image>().sprite.name == TbMergePieceConfig.DataMap[pieces[slot]].Icon);
                Assert.That(Vector2.Distance(ScreenCenter(flight.gameObject), origin), Is.LessThan(1f), "每件从对应格子起飞");
                Assert.That(DepotCount(), Is.EqualTo(before), "飞行中不提前显示到账");
            }
            Assert.That(session.State.RewardDepot.Skip(before), Is.EqualTo(pieces));
            DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        }
        finally
        {
            Time.timeScale = scale;
        }
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)) && FlyingIcons().Length == 0, "恢复时关闭商城、清理两条飞行");
        Assert.That(Find("m_tfRewardFly").GetComponent<Canvas>().overrideSorting, Is.False);
        Assert.That(DepotCount(), Is.EqualTo(before + 2), "按恢复后的状态显示两件");
        yield return OpenShop("m_btnShop");
        yield return WaitForShelf(session);
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()));
        yield return BuyShelfOnce(session, 1);
        Assert.That(DepotCount(), Is.EqualTo(before + 3), "重开后可点击，旧回调不重复入仓");
        Assert.That(session.State.RewardDepot.Skip(before), Is.EqualTo(new[] { pieces[0], pieces[1], pieces[1] }));
        Assert.That(FlyingIcons(), Is.Empty);
    }

    [UnityTest]
    public IEnumerator ShelfRejectsAnExpiredPurchaseDuringFlight() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1, refreshSeconds: 8), ShelfExpiresDuringFlightSteps));

    private static IEnumerator ShelfExpiresDuringFlightSteps(IMergeBoardSession session, int emitter)
    {
        // 真实逻辑时钟继续走，放慢飞行跨过刷新点。表现未落地前，空闲结算不会抢先换批。
        int interval = session.Rules.Shop.Shelf.RefreshSeconds;
        yield return WaitFor(() => session.LogicalTime % interval is >= 2 and <= 5, "离刷新点还剩 3–6 秒");
        int revision = session.State.ShelfRevision;
        int before = DepotCount();
        var scale = Time.timeScale;
        try
        {
            Time.timeScale = 0.05f;
            yield return ClickDetailButton(Find(ShelfSlot(0), "m_btnBuyShelf"));
            var purchased = session.State;
            Assert.That(purchased.RewardDepot.Count, Is.EqualTo(before + 1));
            yield return WaitFor(() => MergeGame.IsShelfExpired(session.Rules, session.Project()), "第一件在飞时货架到期");
            yield return ClickDetailButton(Find(ShelfSlot(1), "m_btnBuyShelf"));
            yield return WaitFor(() => TipText() == G.R(51000053), "过期购买提示货架已刷新");
            Assert.That(session.State, Is.SameAs(purchased), "不再扣钻、不扣库存、不发第二件");
            Assert.That(Shown("m_textDiamond"), Is.EqualTo(purchased.Diamond.ToString()));
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1));
            Assert.That(DepotCount(), Is.EqualTo(before));
            Assert.That(Exists(nameof(MergeShopUI)), Is.True);
        }
        finally
        {
            Time.timeScale = scale;
        }
        yield return WaitForPresentation(session);
        yield return WaitFor(() => session.State.ShelfRevision == revision + 1, "首件落地后自动结算新一批");
        yield return WaitForShelf(session);
        Assert.That(DepotCount(), Is.EqualTo(before + 1));
    }

    [UnityTest]
    public IEnumerator ShelfRefreshUpdatesTheOpenDetail() =>
        Run(OnOrderShelfBoard(ShelfRefreshUpdatesTheOpenDetailSteps, closeShop: false));

    private static IEnumerator ShelfRefreshUpdatesTheOpenDetailSteps(IMergeBoardSession session, int piece)
    {
        yield return OpenDetailFromShelf(0);
        var card = ChainCard(piece);
        Assert.That(Find(card, "m_btnDetailCardBuy").activeInHierarchy, Is.True);
        Assert.That(Find(card, "m_textDetailCardPrice").GetComponent<Text>().text, Is.EqualTo(SlotText(0, "m_textShelfPrice")));

        // 填上订单缺口，受控兜底池没有这枚棋子。由会话换批，详情始终在最上层。
        var (_, need) = OrderRequirement(session, piece);
        for (int i = 0; i < need; i++)
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, piece, 0), out var placed)
                && placed == MergeRejection.None, Is.True);
        yield return WaitForPresentation(session);
        Assert.That(Find(ChainCard(piece), "m_btnDetailCardBuy").activeInHierarchy, Is.True, "换批前仍在售");
        int revision = session.State.ShelfRevision;
        Assert.That(session.TrySubmit(MergeCommand.RefreshShelf(revision), out var result) && result == MergeRejection.None, Is.True);
        yield return WaitForShelf(session);
        Assert.That(session.State.ShelfRevision, Is.EqualTo(revision + 1));
        Assert.That(session.State.ShelfPieces, Has.No.Member(piece));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
        Assert.That(Find(ChainCard(piece), "m_btnDetailCardBuy").activeSelf, Is.False, "下架后详情撤下直购");
        yield return CaptureSettled("shelf-detail-after-refresh");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭详情，显示新一批");
        yield return WaitForShelf(session);
    }

    /// <summary>临时奖励仓角标：入口不显示时为 0。</summary>
    private static int DepotCount()
    {
        if (!Exists("MergeRewardDepot"))
            return 0;
        var count = Find(Find("MergeRewardDepot"), "m_textDepotCount");
        return count.activeInHierarchy ? int.Parse(count.GetComponent<Text>().text) : 0;
    }

    /// <summary>
    /// 限购 1 的第 1 格买一次后显示售罄：价格位写“售罄”、钻石图隐藏、按钮换灰底、“剩余：0”；再点不提交、不提示，钻石与仓不变。
    /// 打折格（限购大于 1）买一次后角标消失、显示原价。到账音效 1100039 经 SoundConfigMgr 取到并能加载。截图：折扣格与售罄格。
    /// </summary>
    [UnityTest]
    public IEnumerator ShelfSlotSellsOut() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1, discountSlotWeights: new[] { 0, 0, 1 }), ShelfSlotSellsOutSteps));

    private static IEnumerator ShelfSlotSellsOutSteps(IMergeBoardSession session, int emitter)
    {
        Assert.That(SoundConfigMgr.Instance.TryGetValue(SOUND_SHELF_ARRIVE, out var sound), Is.True, "音效表有 1100039");
        var clip = GameModule.ResourceModule.LoadAsset<AudioClip>(sound.Location);
        Assert.That(clip, Is.Not.Null, $"1100039 的音频 {sound.Location} 能加载");
        GameModule.ResourceModule.UnloadAsset(clip);

        int discounted = Enumerable.Range(1, MergeShopSettings.ShelfSlots - 1).First(slot => session.State.ShelfFirstDiscounts[slot] != 0);
        var scroll = Find("m_scrollShop").GetComponent<ScrollRect>();
        scroll.verticalNormalizedPosition = discounted >= 3 ? 0 : 1;
        yield return CaptureSettled("shelf-discount");

        yield return ClickDetailButton(Find(ShelfSlot(0), "m_btnBuyShelf"));
        yield return WaitForPresentation(session);
        yield return WaitForShelf(session);
        var sold = ShelfSlot(0);
        Assert.That(SlotText(0, "m_textShelfPrice"), Is.EqualTo(G.R(TEXT_SHELF_SOLD_OUT)), "售罄");
        Assert.That(SlotText(0, "m_textShelfRemaining"), Is.EqualTo(G.R(TEXT_SHELF_REMAINING, 0)), "剩余：0");
        Assert.That(Find(sold, "m_imgShelfDiamond").activeSelf, Is.False, "售罄隐藏钻石图");
        var button = Find(sold, "m_btnBuyShelf");
        Assert.That(button.GetComponent<Image>().material.IsKeywordEnabled("GRAY_ON"), Is.True, "售罄价格按钮灰显");
        Assert.That(Find(sold, "m_imgShelfIcon").activeSelf, Is.True, "售罄格图标照常显示");

        int diamond = int.Parse(Shown("m_textDiamond"));
        int depot = session.State.RewardDepot.Count;
        int revision = session.State.ShelfRevision;
        var soundPath = SoundConfigMgr.Instance.GetOrDefault(SOUND_CANNOT_BUY).Location;
        yield return ClickDetailButton(button);
        yield return WaitFor(() => UnityEngine.Object.FindObjectsOfType<AudioSource>().Any(source =>
            source.isPlaying && source.clip != null && source.clip.name == soundPath), "售罄点击播放不可购买音效", 3);
        yield return CheckShelfDetails(session, 0);
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()), "再点售罄格钻石不变");
        Assert.That(session.State.RewardDepot.Count, Is.EqualTo(depot), "不提交，仓不变");
        Assert.That(session.State.ShelfRevision, Is.EqualTo(revision));
        Assert.That(TipText(), Is.Null.Or.Empty, "不提示");

        int piece = session.State.ShelfPieces[discounted];
        int original = session.Rules.Pieces[piece].ShopDiamondPrice;
        Assert.That(Find(ShelfSlot(discounted), "m_goShelfDiscount").activeSelf, Is.True, "打折格显示角标");
        Assert.That(SlotText(discounted, "m_textShelfPrice"), Is.Not.EqualTo(original.ToString()), "首购是折后价");
        yield return ClickDetailButton(Find(ShelfSlot(discounted), "m_btnBuyShelf"));
        yield return WaitForPresentation(session);
        yield return WaitForShelf(session);
        Assert.That(Find(ShelfSlot(discounted), "m_goShelfDiscount").activeSelf, Is.False, "买过一次角标消失");
        Assert.That(SlotText(discounted, "m_textShelfPrice"), Is.EqualTo(original.ToString()), "买过一次显示原价");
        scroll.verticalNormalizedPosition = 1;
        yield return CaptureSettled("shelf-sold-out");
    }

    [UnityTest]
    public IEnumerator ShelfReusesSoldCardsForTheNextBatch() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), ShelfReusesSoldCardsSteps));

    private static IEnumerator ShelfReusesSoldCardsSteps(IMergeBoardSession session, int emitter)
    {
        yield return BuyShelfOnce(session, 0);
        var button = Find(ShelfSlot(0), "m_btnBuyShelf").GetComponent<Image>();
        Assert.That(button.material.IsKeywordEnabled("GRAY_ON"), Is.True);
        int revision = session.State.ShelfRevision;
        var scroll = Find("m_scrollShop").GetComponent<ScrollRect>();
        scroll.verticalNormalizedPosition = 0;
        yield return null;
        for (int i = 0; i < 2; ++i)
        {
            yield return ClickDetailButton(Find("m_btnRefreshShelf"));
            Assert.That(session.State.ShelfRevision, Is.EqualTo(++revision));
        }
        yield return WaitForShelf(session);
        scroll.verticalNormalizedPosition = 1;
        yield return CaptureSettled("shelf-restored");
        Assert.That(button.material.IsKeywordEnabled("GRAY_ON"), Is.False);
        AssertShelfCards(session);
        yield return CheckShelfDetails(session, 0);
        yield return BuyShelfOnce(session, 1);
    }

    [UnityTest]
    public IEnumerator ShelfFitsLongPrices() => Run(OnDetailBoard(ShelfLongPriceSteps, juicePrice: 88888));

    private static IEnumerator ShelfLongPriceSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "受控货架上架");
        yield return OpenShop("m_btnShop");
        yield return WaitForShelf(session);
        yield return CaptureSettled("shelf-long-price");
        var buy = Find(ShelfSlot(0), "m_btnBuyShelf");
        var text = Find(buy, "m_textShelfPrice").GetComponent<Text>();
        Assert.That(text.text, Is.EqualTo("88888"));
        Assert.That(text.cachedTextGenerator.characterCountVisible, Is.EqualTo(5));
        var camera = buy.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var button = ScreenRect(buy, camera);
        var diamond = ScreenRect(Find(buy, "m_imgShelfDiamond"), camera);
        var price = ScreenRect(text.gameObject, camera);
        Assert.That(price.xMin, Is.GreaterThan(button.xMin));
        Assert.That(price.xMax, Is.LessThan(diamond.xMin));
        Assert.That(diamond.xMax, Is.LessThan(button.xMax));
        yield return CloseShop();
    }

    /// <summary>
    /// 点“更换商品”：钻石立即扣第一档刷新价，6 格整批换成新一批（图标、剩余、价格、角标与逻辑状态一致，货架版本加一），
    /// 按钮显示下一档刷新价。截图：刷新后。
    /// </summary>
    [UnityTest]
    public IEnumerator ShelfPaidRefreshReplacesTheShelf() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), ShelfPaidRefreshReplacesTheShelfSteps));

    private static IEnumerator ShelfPaidRefreshReplacesTheShelfSteps(IMergeBoardSession session, int emitter)
    {
        var prices = session.Rules.Shop.Shelf.RefreshPrices;
        Assert.That(Shown("m_textShelfRefreshPrice"), Is.EqualTo(G.R(TEXT_SHELF_REFRESH, prices[0])), "刷新价第一档");
        int diamond = int.Parse(Shown("m_textDiamond"));
        int revision = session.State.ShelfRevision;
        yield return Click(Find("m_btnRefreshShelf"));
        Assert.That(session.State.ShelfRevision, Is.EqualTo(revision + 1), "付费刷新换了一批");
        Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - prices[0]).ToString()), "钻石立即扣第一档刷新价");
        yield return WaitForShelf(session);
        Assert.That(Shown("m_textShelfRefreshPrice"), Is.EqualTo(G.R(TEXT_SHELF_REFRESH, prices[1])), "刷新价进到下一档");
        yield return CaptureSettled("shelf-paid-refresh");
    }

    /// <summary>
    /// 刷新间隔覆盖成 10 秒：付费刷新一次（刷新价到第二档）后等倒计时归零，商城开着、棋盘空闲时自动结算换批，
    /// 6 格按新一批显示，刷新价回第一档；倒计时写“0时0分”。
    /// </summary>
    [UnityTest]
    public IEnumerator ShelfRefreshesWhenTheCountdownEnds() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1, refreshSeconds: 10), ShelfRefreshesWhenTheCountdownEndsSteps));

    private static IEnumerator ShelfRefreshesWhenTheCountdownEndsSteps(IMergeBoardSession session, int emitter)
    {
        const int interval = 10;
        var prices = session.Rules.Shop.Shelf.RefreshPrices;
        // 离刷新点至少 3 秒时付费刷新，免得刚好过期被拒。
        yield return WaitFor(() => session.LogicalTime % interval is >= 1 and <= 6, "离下一个刷新点还有 4 秒以上", 15);
        int revision = session.State.ShelfRevision;
        yield return Click(Find("m_btnRefreshShelf"));
        Assert.That(session.State.ShelfRevision, Is.EqualTo(revision + 1), "付费刷新换了一批");
        yield return WaitForShelf(session);
        Assert.That(Shown("m_textShelfRefreshPrice"), Is.EqualTo(G.R(TEXT_SHELF_REFRESH, prices[1])), "刷新价到第二档");
        Assert.That(Shown("m_textShelfCountdown"), Is.EqualTo(G.R(TEXT_SHELF_COUNTDOWN, 0, 0)), "不到 1 分钟写 0时0分");

        yield return WaitFor(() => session.State.ShelfRevision == revision + 2, "倒计时归零后自动结算换批", 15);
        Assert.That(session.State.ShelfPaidRefreshes, Is.EqualTo(0), "自动刷新后付费刷新次数归零");
        yield return WaitForShelf(session);
        Assert.That(Shown("m_textShelfRefreshPrice"), Is.EqualTo(G.R(TEXT_SHELF_REFRESH, prices[0])), "刷新价回第一档");
        yield return CaptureSettled("shelf-auto-refresh");
    }
}
