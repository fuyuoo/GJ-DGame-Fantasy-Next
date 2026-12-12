using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using Spine.Unity;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 体力不足弹窗（#197，来源 UI_Energy_Recharge）：只看界面节点、动效与飞行。买体力的判定、扣钻与落地时机、提示文字由
/// 共享玩法与 GameClientTests 的 ShopCases 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 来源 <c>dump-shop-08-popup-priced.txt</c>（有价态）里的屏幕矩形（左下原点），按本工程节点名列出；
    /// 末档态 <c>dump-shop-09</c> 除划线原价一排隐藏外相同。来源名见节点改名对照。
    /// </summary>
    private static readonly (string Node, Rect Source)[] s_sourceStaminaPopupRects =
    {
        ("m_canvasGroupStaminaMascotBody", Rect.MinMaxRect(441, 1322, 779, 1661)),
        ("m_goStaminaMascotPaw", Rect.MinMaxRect(441, 1322, 779, 1661)),
        ("m_rectStaminaPanel", Rect.MinMaxRect(0, 854, 1220, 2192)),
        ("BigBg_p_shop_energy", Rect.MinMaxRect(0, 854, 1220, 2192)),
        ("m_textStaminaRecovery", Rect.MinMaxRect(99, 1868, 1115, 1922)),
        ("TXT_1_23_90_25_2", Rect.MinMaxRect(238, 2043, 972, 2144)),
        ("fx_shop_diamond_glow", Rect.MinMaxRect(548, 1466, 672, 1579)),
        ("BigBg_shop_outofenergy_pic", Rect.MinMaxRect(224, 1246, 995, 1817)),
        ("m_btnBuyStamina", Rect.MinMaxRect(310, 915, 910, 1125)),
        ("m_imgStaminaPriceDiamond", Rect.MinMaxRect(665, 981, 774, 1070)),
        ("m_textStaminaPrice", Rect.MinMaxRect(413, 925, 642, 1135)),
        ("m_imgStaminaOriginalDiamond", Rect.MinMaxRect(647, 1136, 733, 1207)),
        ("m_textStaminaOriginalPrice", Rect.MinMaxRect(505, 1134, 636, 1214)),
        ("m_imgStaminaStrike", Rect.MinMaxRect(469, 1150, 747, 1194)),
        ("m_textStaminaAmount", Rect.MinMaxRect(450, 1223, 755, 1358)),
        ("m_btnCloseStaminaPopup", Rect.MinMaxRect(1047, 2037, 1183, 2173)),
    };

    /// <summary>
    /// 受控的体力商品（数值取 spec #191 示例）：免费 <paramref name="free"/> 次，阶梯价 <paramref name="prices"/>（默认 [10, 20, 30]，
    /// 都是两位数，价格行矩形按两位数宽度比对），每次 <paramref name="perPurchase"/> 体力，购买后上限 <paramref name="cap"/>。
    /// 商品 ID、日重置偏移与货架字段沿用正式表，用例不断言它们。
    /// </summary>
    private static MergeShopSettings StaminaShop(MergeShopSettings production, int free, IReadOnlyList<int> prices = null,
        int perPurchase = 100, int cap = 999) =>
        new(production.StaminaProductId, perPurchase, free, prices ?? new[] { 10, 20, 30 }, cap,
            production.DayResetOffsetSeconds, production.ShelfUnlockDay, production.ShelfRefreshSeconds,
            production.ShelfRefreshPrices, production.ShelfPurchaseLimits, production.ShelfFallbackPool,
            production.ShelfLastOneWeight, production.ShelfLowerLevelChance, production.ShelfDiscountSlotWeights,
            production.ShelfDiscounts);

    /// <summary>体力为 0 的受控棋盘（手动发射器在 <c>Emitter</c>），打开棋盘页后执行 <paramref name="steps"/>，最后关棋盘页并清理。</summary>
    private static IEnumerator OnStaminaBoard(Func<MergeShopSettings, MergeShopSettings> shop, int diamond,
        Func<IMergeBoardSession, int, IEnumerator> steps)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, stamina: 0, diamond: diamond, shop: shop(production.Shop));
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session, config.Emitter);
            if (Exists("m_btnCloseBoard"))
                yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeStaminaPopupUI>();
            GameModule.UIModule.CloseWindow<MergeShopUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>体力为 0 时点手动发射器：弹窗打开，开窗动效播完。</summary>
    private static IEnumerator OpenStaminaPopup(int emitter)
    {
        yield return Tap(emitter);
        yield return Tap(emitter);
        yield return WaitFor(() => Exists(nameof(MergeStaminaPopupUI)) && Exists("m_btnBuyStamina"), "弹出体力不足弹窗");
        yield return WaitFor(() => PlayingAnimations().Length == 0, "开窗动效播完");
    }

    /// <summary>体力为 0 时点手动发射器：弹出体力不足弹窗，不出现文字提示。</summary>
    [UnityTest]
    public IEnumerator StaminaPopupOpensWhenATapIsRejected() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaPopupOpensWhenATapIsRejectedSteps));

    private static IEnumerator StaminaPopupOpensWhenATapIsRejectedSteps(IMergeBoardSession session, int emitter)
    {
        var opening = session.State;
        yield return OpenStaminaPopup(emitter);
        Assert.That(session.State, Is.SameAs(opening), "体力不足不产出");
        Assert.That(TipText(), Is.Null, "体力不足不给文字提示");
        yield return CaptureSettled("stamina-popup-open");
    }

    /// <summary>
    /// 弹窗按来源 1080 宽适配：免费、有价、末档三种状态下，开窗动效播完后关键节点的屏幕矩形换算到来源屏幕尺寸，
    /// 各边与来源 dump 相差不超过 <see cref="SOURCE_LAYOUT_TOLERANCE"/> 像素（只比显示的节点）；全屏压暗盖满屏幕；
    /// 文字与显隐照来源 UI_Energy_Recharge_Logic：免费只显示“免费”，有价显示当前价与钻石，有原价时显示划线原价一排。
    /// </summary>
    [UnityTest]
    public IEnumerator StaminaPopupMatchesTheSourceLayout() => Run(StaminaPopupMatchesTheSourceLayoutSteps());

    private static IEnumerator StaminaPopupMatchesTheSourceLayoutSteps()
    {
        // 免费：受控商城免费 1 次。有价：没有免费次数，阶梯 [10, 20, 30]，第一档 10、原价取末档 30。末档：只有一档 30，没有原价。
        yield return OnStaminaBoard(shop => StaminaShop(shop, 1), 0,
            (session, emitter) => AssertStaminaPopupState(session, emitter, "free", true, 0, -1));
        yield return OnStaminaBoard(shop => StaminaShop(shop, 0), 0,
            (session, emitter) => AssertStaminaPopupState(session, emitter, "priced", false, 10, 30));
        yield return OnStaminaBoard(shop => StaminaShop(shop, 0, new[] { 30 }), 0,
            (session, emitter) => AssertStaminaPopupState(session, emitter, "last-tier", false, 30, -1));
    }

    private static IEnumerator AssertStaminaPopupState(IMergeBoardSession session, int emitter, string state, bool free,
        int price, int originalPrice)
    {
        yield return OpenStaminaPopup(emitter);
        yield return CaptureSettled($"stamina-popup-{state}");

        var popup = Find(nameof(MergeStaminaPopupUI));
        var rules = session.Rules;
        var title = Find(popup, "TXT_1_23_90_25_2");
        Assert.That(title.GetComponent<Text>().text, Is.EqualTo(G.R(title.GetComponent<UITextIDBinder>().TextID)), "标题");
        Assert.That(Shown("m_textStaminaRecovery"),
            Is.EqualTo(G.R(Texts.StaminaRecovery, rules.Settings.StaminaRecoverSeconds / 60)), "说明文字的分钟数取配置");
        Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo($"+{rules.Shop.StaminaPerPurchase}"), "每次购买的体力");
        Assert.That(Exists("m_textStaminaFree"), Is.EqualTo(free), $"{state}：免费文字");
        if (free)
            Assert.That(Shown("m_textStaminaFree"), Is.EqualTo(G.R(Texts.Free)));
        Assert.That(Exists("m_textStaminaPrice") && Exists("m_imgStaminaPriceDiamond"), Is.EqualTo(!free),
            $"{state}：当前价与钻石图标");
        if (!free)
            Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo(price.ToString()), $"{state}：当前价");
        bool original = originalPrice >= 0;
        foreach (var node in new[] { "m_textStaminaOriginalPrice", "m_imgStaminaOriginalDiamond", "m_imgStaminaStrike" })
            Assert.That(Exists(node), Is.EqualTo(original), $"{state}：划线原价一排 {node}");
        if (original)
            Assert.That(Shown("m_textStaminaOriginalPrice"), Is.EqualTo(originalPrice.ToString()), $"{state}：划线原价");

        var camera = popup.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var offsets = s_sourceStaminaPopupRects.Where(item => Find(popup, item.Node).activeInHierarchy).Select(item =>
        {
            var shown = SourceScreenRect(Find(popup, item.Node), camera);
            float offset = new[] { shown.xMin - item.Source.xMin, shown.yMin - item.Source.yMin,
                shown.xMax - item.Source.xMax, shown.yMax - item.Source.yMax }.Max(value => Mathf.Abs(value));
            return (Text: $"{item.Node} {RectText(shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
        }).ToArray();
        Assert.That(offsets.Length, Is.GreaterThanOrEqualTo(10), $"{state}：比较的节点数");
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"{state}：与来源屏幕矩形的偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素（{Screen.width}×{Screen.height} 换算到 1220×2656）");
        var dim = SourceScreenRect(Find(popup, "Bigbg_cover"), camera);
        Assert.That(dim.xMin <= 0 && dim.yMin <= 0 && dim.xMax >= s_sourceScreen.x && dim.yMax >= s_sourceScreen.y, Is.True,
            $"全屏压暗 {RectText(dim)} 盖满屏幕");
    }

    /// <summary>两个吉祥物 Spine（身体、爪子）有骨骼数据，经 <see cref="SkeletonGraphic.Animation"/> 取到的 idle 循环在播。</summary>
    [UnityTest]
    public IEnumerator StaminaPopupPlaysItsSpine() => Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaPopupPlaysItsSpineSteps));

    private static IEnumerator StaminaPopupPlaysItsSpineSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        var graphics = new[] { "m_canvasGroupStaminaMascotBody", "m_goStaminaMascotPaw" }
            .Select(node => (Node: node, Graphic: Find(node).GetComponent<SkeletonGraphic>())).ToArray();
        var before = new Dictionary<string, float>();
        foreach (var (node, graphic) in graphics)
        {
            Assert.That(graphic, Is.Not.Null, $"{node} 是 SkeletonGraphic");
            Assert.That(graphic.SkeletonDataAsset.GetSkeletonData(true), Is.Not.Null, $"{node} 有骨骼数据");
            var track = ((IAnimationStateComponent)graphic.Animation).AnimationState.GetTrack(0);
            Assert.That(track, Is.Not.Null, $"{node} 第 0 轨有动画");
            Assert.That(track.Animation.Name, Is.EqualTo("idle"), $"{node} 播 idle");
            Assert.That(track.Loop, Is.True, $"{node} 循环");
            before[node] = track.TrackTime;
        }
        yield return new WaitForSeconds(0.3f);
        foreach (var (node, graphic) in graphics)
            Assert.That(((IAnimationStateComponent)graphic.Animation).AnimationState.GetTrack(0).TrackTime,
                Is.GreaterThan(before[node]), $"{node} 的动画在推进");
        yield return CaptureSettled("stamina-popup-spine");
    }

    /// <summary>
    /// 免费买一次：弹窗关闭；体力图标在奖励飞行层、排在弹窗之上，从吉祥物身体节点处起飞，落到顶栏体力图标；
    /// 落地前体力数字不变，表现播完后体力加一份；同时连拍附件。
    /// </summary>
    [UnityTest]
    public IEnumerator StaminaPopupBuysAndFliesToTheTopBar() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaPopupBuysAndFliesToTheTopBarSteps));

    private static IEnumerator StaminaPopupBuysAndFliesToTheTopBarSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        int stamina = int.Parse(Shown("m_textStamina"));
        var origin = Find("m_canvasGroupStaminaMascotBody").transform.position;
        var target = Find("m_tfEnergyImg").transform.position;
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        var popupCanvas = Find(nameof(MergeStaminaPopupUI)).GetComponent<Canvas>();
        bool aboveWhilePopupShown = false;
        var flights = new List<Flight>();
        // 0.2 倍速播放，第一枚出现起每 0.4 秒连拍一张，盖过弹窗收起与起飞到落地。
        Time.timeScale = REWARD_FLY_TIME_SCALE;
        yield return Click(Find("m_btnBuyStamina"));
        yield return TrackFlightsWhileShooting(session, flights, () =>
        {
            if (popupCanvas != null && FlyingIcons().Length > 0)
            {
                Assert.That(flyCanvas.overrideSorting && flyCanvas.sortingOrder > popupCanvas.sortingOrder, Is.True,
                    "弹窗收起期间奖励飞行层排在弹窗之上");
                aboveWhilePopupShown = true;
            }
        }, () => FlyingIcons().Length > 0, "stamina-popup-fly", 20, 0.4f);
        Time.timeScale = 1f;
        Assert.That(aboveWhilePopupShown, Is.True, "飞行开始时弹窗还在收起");
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False, "买成功后弹窗关闭");
        var texture = RewardFlyTexture(RewardType.Stamina);
        var icons = flights.Where(flight => flight.Texture == texture).ToArray();
        Assert.That(icons.Length, Is.EqualTo(4), "体力 100 飞 4 枚");
        foreach (var flight in icons)
        {
            Assert.That(flight.Layer, Is.EqualTo("m_tfRewardFly"));
            Assert.That(Vector3.Distance(flight.Start, origin), Is.LessThan(0.15f * Vector3.Distance(origin, target)),
                "从吉祥物身体节点处起飞");
            Assert.That(Vector3.Distance(flight.Last, target), Is.LessThan(0.1f * Vector3.Distance(flight.Start, target)),
                "落在顶栏体力图标");
        }
        Assert.That(Shown("m_textStamina"), Is.EqualTo((stamina + session.Rules.Shop.StaminaPerPurchase).ToString()),
            "到达后体力数字增加");
        Assert.That(flyCanvas.overrideSorting, Is.False, "飞完回到随棋盘页排序");
        AssertTopBar(session.State);
    }

    /// <summary>钻石不足时点购买：弹窗不关，提示“钻石不足”，体力与钻石不变。</summary>
    [UnityTest]
    public IEnumerator StaminaPopupStaysOpenWithoutDiamonds() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 0), 0, StaminaPopupStaysOpenWithoutDiamondsSteps));

    private static IEnumerator StaminaPopupStaysOpenWithoutDiamondsSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        var opening = session.State;
        yield return Click(Find("m_btnBuyStamina"));
        yield return WaitFor(() => TipText() == G.R(Texts.NoDiamond), "提示“钻石不足”");
        yield return new WaitForSeconds(0.5f);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)) && Exists("m_btnBuyStamina"), Is.True, "弹窗不关");
        Assert.That(Find("m_rectStaminaPanel").transform.localScale, Is.EqualTo(Vector3.one), "没有播关窗动效");
        Assert.That(session.State, Is.SameAs(opening), "被拒不改状态");
        yield return CaptureSettled("stamina-popup-no-diamond");
    }

    /// <summary>
    /// 切后台再回来弹窗仍在；快照恢复（棋盘页收到恢复事件）后弹窗关闭；再打开后关掉棋盘页，弹窗不留下。
    /// </summary>
    [UnityTest]
    public IEnumerator StaminaPopupSurvivesPauseAndClosesOnRestore() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaPopupSurvivesPauseAndClosesOnRestoreSteps));

    private static IEnumerator StaminaPopupSurvivesPauseAndClosesOnRestoreSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        SimulatePause(true);
        yield return null;
        SimulatePause(false);
        yield return null;
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.True, "切后台再回来弹窗仍在");

        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "快照恢复后弹窗关闭", 2);

        yield return WaitForIdle();
        yield return OpenStaminaPopup(emitter);
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)) && !Exists("MergeCell0"), "关棋盘页后弹窗不留下", 2);
    }
}
