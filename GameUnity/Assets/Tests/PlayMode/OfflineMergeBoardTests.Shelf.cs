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
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 商城货架区（#206，来源 UI_Shop_Merge 的 EnergyGoodsItem_02 横幅与 EnergyGoodsItem_03）：只看界面节点、布局、飞行与显示。
/// 结算时机、价格、提示与兑现时机由共享玩法和 GameClientTests 的货架用例覆盖。解锁日与刷新间隔用规则覆盖，不打到第 4 天、不等 6 小时。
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

    /// <summary>
    /// 取图说明 11.6 方案 A 的预期矩形表（来源 1220×2656 屏幕像素，左下原点，列表未滚动）；格 1 的子节点按表后列出的相对偏移换算。
    /// 本工程节点名见节点改名对照。
    /// </summary>
    private static readonly (string Node, Rect Source)[] s_sourceShelfRects =
    {
        ("m_textShelfCountdown", Rect.MinMaxRect(155, 1290, 1059, 1406)),
        ("lineImage", Rect.MinMaxRect(134, 1199, 1039, 1204)),
        ("m_itemShelfSlot1", Rect.MinMaxRect(52, 583, 402, 1143)),
        ("m_itemShelfSlot2", Rect.MinMaxRect(432, 583, 782, 1143)),
        ("m_itemShelfSlot3", Rect.MinMaxRect(812, 583, 1162, 1143)),
        ("m_itemShelfSlot4", Rect.MinMaxRect(52, -37, 402, 523)),
        ("m_itemShelfSlot5", Rect.MinMaxRect(432, -37, 782, 523)),
        ("m_itemShelfSlot6", Rect.MinMaxRect(812, -37, 1162, 523)),
        ("m_btnRefreshShelf", Rect.MinMaxRect(379, -265, 879, -105)),
    };

    /// <summary>格 1 内的节点（相对格子左下角：图标与底框 (62,288)–(292,518)，剩余 (0,186)–(325,263)，按钮 (25,22)–(325,147)，角标 (0,423)–(168,560)）。</summary>
    private static readonly (string Node, Rect Source)[] s_sourceShelfSlotRects =
    {
        ("m_imgShelfIcon", Rect.MinMaxRect(114, 871, 344, 1101)),
        ("m_goShelfOrderFrame", Rect.MinMaxRect(114, 871, 344, 1101)),
        ("m_textShelfRemaining", Rect.MinMaxRect(52, 769, 377, 846)),
        ("m_btnBuyShelf", Rect.MinMaxRect(77, 605, 377, 730)),
        ("m_btnShelfInfo", Rect.MinMaxRect(334, 1073, 404, 1143)),
        ("m_goShelfDiscount", Rect.MinMaxRect(52, 1006, 220, 1143)),
    };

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

    private static string SlotText(int slot, string node) => Find(ShelfSlot(slot), node).GetComponent<Text>().text;

    private static Sprite SlotIcon(int slot) => Find(ShelfSlot(slot), "m_imgShelfIcon").GetComponent<Image>().sprite;

    /// <summary>6 格的图标（异步加载）、剩余、价格与售罄显示都和逻辑状态一致；付费刷新价同样。</summary>
    private static bool ShelfShowsState(IMergeBoardSession session)
    {
        var state = session.State;
        var rules = session.Rules;
        for (int slot = 0; slot < MergeShopSettings.ShelfSlots; slot++)
        {
            int piece = state.ShelfPieces[slot];
            var price = MergeGame.ShelfSlotPrice(rules, state, slot);
            bool soldOut = state.ShelfRemaining[slot] == 0;
            var icon = SlotIcon(slot);
            if (icon == null || icon.name != TbMergePieceConfig.DataMap[piece].Icon ||
                SlotText(slot, "m_textShelfRemaining") != G.R(TEXT_SHELF_REMAINING, state.ShelfRemaining[slot]) ||
                SlotText(slot, "m_textShelfPrice") != (soldOut ? G.R(TEXT_SHELF_SOLD_OUT) : price.Price.ToString()) ||
                Find(ShelfSlot(slot), "m_goShelfDiscount").activeSelf != price.Discounted)
                return false;
        }
        return Shown("m_textShelfRefreshPrice") == G.R(TEXT_SHELF_REFRESH, MergeGame.ShelfRefreshPrice(rules, state));
    }

    private static IEnumerator WaitForShelf(IMergeBoardSession session) =>
        WaitFor(() => ShelfShowsState(session), "货架 6 格与付费刷新价按逻辑状态显示");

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
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanRetry => false;
        public int PendingCount => 0;
        public bool? NeedsReplay => null;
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
        MergeRules Rules(int day) => ProductionRules(production, shop: ShelfShop(production.Shop, day)).Rules;
        var unlocked = Rules(1);
        var locked = Rules(2);
        try
        {
            foreach (var size in s_boardScreens)
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                var target = new RenderTexture(size.x, size.y, 24) { name = $"shop-{size.x}x{size.y}-{locale}" };
                var cameras = Camera.allCameras;
                try
                {
                    foreach (var camera in cameras)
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
                    yield return CaptureTarget(target, $"{target.name}-zero");

                    Assert.That(source.TrySubmit(MergeCommand.SettleShop(), out var result) && result == MergeRejection.None, Is.True);
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(session);
                    yield return WaitForShelf(session);
                    yield return null;
                    Assert.That(session.State.ShelfRevision, Is.EqualTo(1));
                    AssertShopStage(true);
                    var slotCenter = ScreenCenter(Find(ShelfSlot(0), "m_btnBuyShelf"));
                    Assert.That(RaycastTop(slotCenter).transform.IsChildOf(ShelfSlot(0).transform), Is.True);
                    yield return CaptureTarget(target, $"{target.name}-shelf");

                    var scroll = Find("EnergyScrollView").GetComponent<ScrollRect>();
                    scroll.verticalNormalizedPosition = 0;
                    yield return null;
                    var refresh = Find("m_btnRefreshShelf");
                    var refreshCenter = ScreenCenter(refresh);
                    Assert.That(RaycastTop(refreshCenter).transform.IsChildOf(refresh.transform), Is.True, "到底后刷新按钮可达");
                    yield return CaptureTarget(target, $"{target.name}-bottom");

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
                }
                finally
                {
                    GameModule.UIModule.CloseWindow<MergeShopUI>();
                    GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                    foreach (var camera in cameras.Where(camera => camera != null))
                        camera.targetTexture = null;
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
                yield return null;
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
            File.Delete(save);
        }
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
            File.Delete(save);
        }
    }

    /// <summary>
    /// 方案 A 布局：预期矩形表里的节点（倒计时横幅、分隔线、6 格、更换商品按钮，及格 1 的图标、底框、剩余、按钮、“!”、角标）屏幕矩形
    /// 换算到来源屏幕尺寸后各边相差不超过 <see cref="SOURCE_LAYOUT_TOLERANCE"/> 像素；两个道具格不迁，每格都显示“!”；
    /// 倒计时横幅显示“距离商品刷新：X时X分”；打折格的角标写减去的比例。截图：列表顶部与滚到底部各一张。
    /// </summary>
    [UnityTest]
    public IEnumerator ShelfMatchesTheSourceLayout() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1, discountSlotWeights: new[] { 0, 0, 1 }), ShelfMatchesTheSourceLayoutSteps));

    private static IEnumerator ShelfMatchesTheSourceLayoutSteps(IMergeBoardSession session, int emitter)
    {
        var shop = Find(nameof(MergeShopUI));
        var countdown = Find("m_goShelfCountdown");
        Assert.That(Exists(countdown, "GoodsGrid") || Exists(shop, "ShopItem_1") || Exists(shop, "ShopItem_2"), Is.False,
            "两个道具格不迁");
        Assert.That(Find(countdown, "TitleImage").activeInHierarchy, Is.True, "倒计时横幅显示");
        long left = MergeGame.NextShelfRefreshTime(session.Rules.Shop, session.LogicalTime) - session.LogicalTime;
        Assert.That(Shown("m_textShelfCountdown"),
            Is.EqualTo(G.R(TEXT_SHELF_COUNTDOWN, left / 3600, left % 3600 / 60)).Or.EqualTo(
                G.R(TEXT_SHELF_COUNTDOWN, (left + 1) / 3600, (left + 1) % 3600 / 60)), "倒计时按时、分向下取整");
        var state = session.State;
        for (int slot = 0; slot < MergeShopSettings.ShelfSlots; slot++)
        {
            Assert.That(Find(ShelfSlot(slot), "m_btnShelfInfo").activeSelf, Is.True, $"格 {slot + 1}：有棋子就显示“!”");
            if (state.ShelfFirstDiscounts[slot] != 0)
                Assert.That(SlotText(slot, "m_textShelfDiscount"),
                    Is.EqualTo(G.R(TEXT_SHELF_DISCOUNT, 100 - state.ShelfFirstDiscounts[slot] / 100)), $"格 {slot + 1}：折扣角标");
        }
        Assert.That(Enumerable.Range(0, MergeShopSettings.ShelfSlots).Count(slot => state.ShelfFirstDiscounts[slot] != 0),
            Is.EqualTo(2), "受控货架打折 2 格");

        var camera = shop.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var first = ShelfSlot(0);
        var measured = new List<(string Node, Rect Shown, Rect Source)>
        {
            ("倒计时 TitleImage", SourceScreenRect(Find(countdown, "TitleImage"), camera), Rect.MinMaxRect(155, 1244, 1059, 1408))
        };
        measured.AddRange(s_sourceShelfRects.Select(item => (item.Node, SourceScreenRect(Find(shop, item.Node), camera), item.Source)));
        measured.AddRange(s_sourceShelfSlotRects.Select(item =>
            ($"格 1 {item.Node}", SourceScreenRect(Find(first, item.Node), camera), item.Source)));
        // 舞台替换后，货架整体以上方的倒计时横幅为参照，格子与按钮沿用原相对矩形。
        AssertShopStage(true);
        var translation = measured[0].Shown.center - measured[0].Source.center;
        var offsets = measured.Select(item =>
            {
                item.Source.position += translation;
                float offset = new[] { item.Shown.xMin - item.Source.xMin, item.Shown.yMin - item.Source.yMin,
                    item.Shown.xMax - item.Source.xMax, item.Shown.yMax - item.Source.yMax }.Max(value => Mathf.Abs(value));
                return (Text: $"{item.Node} {RectText(item.Shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
            }).ToArray();
        Debug.Log($"[ShelfLayout]\n{string.Join("\n", offsets.Select(item => item.Text))}");
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"与来源屏幕矩形的偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素（{Screen.width}×{Screen.height} 换算到 1220×2656）");

        yield return CaptureSettled("shelf-top");
        Find("EnergyScrollView").GetComponent<ScrollRect>().verticalNormalizedPosition = 0;
        yield return null;
        yield return CaptureSettled("shelf-bottom");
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
        var scroll = Find("EnergyScrollView").GetComponent<ScrollRect>();
        scroll.verticalNormalizedPosition = discounted >= 3 ? 0 : 1;
        yield return CaptureSettled("shelf-discount");

        yield return Click(Find(ShelfSlot(0), "m_btnBuyShelf"));
        yield return WaitForPresentation(session);
        yield return WaitForShelf(session);
        var sold = ShelfSlot(0);
        Assert.That(SlotText(0, "m_textShelfPrice"), Is.EqualTo(G.R(TEXT_SHELF_SOLD_OUT)), "售罄");
        Assert.That(SlotText(0, "m_textShelfRemaining"), Is.EqualTo(G.R(TEXT_SHELF_REMAINING, 0)), "剩余：0");
        Assert.That(Find(sold, "m_imgShelfDiamond").activeSelf, Is.False, "售罄隐藏钻石图");
        yield return WaitFor(() => Find(sold, "m_btnBuyShelf").GetComponent<Image>().sprite.name == "bt_s_game_grey", "售罄换灰按钮");
        Assert.That(Find(sold, "m_imgShelfIcon").activeSelf, Is.True, "售罄格图标照常显示");

        int diamond = int.Parse(Shown("m_textDiamond"));
        int depot = session.State.RewardDepot.Count;
        int revision = session.State.ShelfRevision;
        yield return Click(Find(sold, "m_btnBuyShelf"));
        yield return null;
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()), "再点售罄格钻石不变");
        Assert.That(session.State.RewardDepot.Count, Is.EqualTo(depot), "不提交，仓不变");
        Assert.That(session.State.ShelfRevision, Is.EqualTo(revision));
        Assert.That(TipText(), Is.Null.Or.Empty, "不提示");

        int piece = session.State.ShelfPieces[discounted];
        int original = session.Rules.Pieces[piece].ShopDiamondPrice;
        Assert.That(Find(ShelfSlot(discounted), "m_goShelfDiscount").activeSelf, Is.True, "打折格显示角标");
        Assert.That(SlotText(discounted, "m_textShelfPrice"), Is.Not.EqualTo(original.ToString()), "首购是折后价");
        yield return Click(Find(ShelfSlot(discounted), "m_btnBuyShelf"));
        yield return WaitForPresentation(session);
        yield return WaitForShelf(session);
        Assert.That(Find(ShelfSlot(discounted), "m_goShelfDiscount").activeSelf, Is.False, "买过一次角标消失");
        Assert.That(SlotText(discounted, "m_textShelfPrice"), Is.EqualTo(original.ToString()), "买过一次显示原价");
        scroll.verticalNormalizedPosition = 1;
        yield return CaptureSettled("shelf-sold-out");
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
