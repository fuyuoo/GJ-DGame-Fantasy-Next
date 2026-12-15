using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using Spine.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 体力不足弹窗（#356）的界面、飞行、购买与商城共享报价。规则另由共享玩法和 ShopCases 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // #356 桌面 PSD，左上原点。面板和标题装饰的边界包含图层效果，文字与价格另验。
    private static readonly (string Node, Rect Source)[] s_sourceStaminaPopupRects =
    {
        ("Panel_Group", new Rect(24, 710, 1032, 1066)),
        ("Bg_title_tip", new Rect(0, 410, 1080, 450)),
        ("BigBg_s_paint01", new Rect(248, 1069, 559, 285)),
        ("EnergyBoltLeft", new Rect(348, 1079, 212, 253)),
        ("EnergyBoltRight", new Rect(527, 1099, 204, 227)),
        ("m_imgStaminaBolt", new Rect(449, 1068, 194, 232)),
        ("m_btnBuyStamina", new Rect(278, 1487, 526, 174)),
        ("m_btnCloseStaminaPopup", new Rect(927, 723, 120, 120)),
    };

    /// <summary>
    /// 受控的体力商品（数值取 spec #191 示例）：免费 <paramref name="free"/> 次，阶梯价 <paramref name="prices"/>（默认 [10, 20, 30]，
    /// 用例可另外指定长价），每次 <paramref name="perPurchase"/> 体力，购买后上限 <paramref name="cap"/>。
    /// 商品 ID、日重置偏移与货架字段沿用正式表，用例不断言它们。
    /// </summary>
    private static MergeShopSettings StaminaShop(MergeShopSettings production, int free, IReadOnlyList<int> prices = null,
        int perPurchase = 100, int cap = 999) =>
        new(production.StaminaProductId, perPurchase, free, prices ?? new[] { 10, 20, 30 }, cap,
            production.DayResetOffsetSeconds, production.Shelf);

    /// <summary>体力为 0 的受控棋盘（手动发射器在 <c>Emitter</c>），打开棋盘页后执行 <paramref name="steps"/>，最后关棋盘页并清理。</summary>
    private static IEnumerator OnStaminaBoard(Func<MergeShopSettings, MergeShopSettings> shop, int diamond,
        Func<IMergeBoardSession, int, IEnumerator> steps) => OnStaminaBoardWithRecovery(shop, diamond, steps, null);

    private static IEnumerator OnStaminaBoardWithRecovery(Func<MergeShopSettings, MergeShopSettings> shop, int diamond,
        Func<IMergeBoardSession, int, IEnumerator> steps, int? recoverSeconds)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, stamina: 0, diamond: diamond, shop: shop(production.Shop),
                staminaRecoverSeconds: recoverSeconds);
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
            DeleteGmSaves(slot);
        }
    }

    /// <summary>体力为 0 时点手动发射器：弹窗打开，开窗动效播完。</summary>
    private static IEnumerator OpenStaminaPopup(int emitter)
    {
        yield return Tap(emitter);
        yield return ActivateStaminaEmitter(emitter);
    }

    private static IEnumerator ActivateStaminaEmitter(int emitter)
    {
        yield return Tap(emitter);
        yield return WaitFor(() => Exists(nameof(MergeStaminaPopupUI)) && Exists("m_btnBuyStamina"), "弹出体力不足弹窗");
        yield return WaitFor(() => PlayingAnimations().Length == 0, "开窗动效播完");
    }

    /// <summary>体力为 0 时点手动发射器：弹出体力不足弹窗，不出现文字提示，没有棋盘反馈的声音和触感（#280）。</summary>
    [UnityTest]
    public IEnumerator StaminaPopupOpensWhenATapIsRejected() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaPopupOpensWhenATapIsRejectedSteps));

    private static IEnumerator StaminaPopupOpensWhenATapIsRejectedSteps(IMergeBoardSession session, int emitter)
    {
        var opening = session.State;
        using var log = new FeedbackLog();
        yield return OpenStaminaPopup(emitter);
        Assert.That(session.State, Is.SameAs(opening), "体力不足不产出");
        Assert.That(TipText(), Is.Null, "体力不足不给文字提示");
        yield return Frames(10);
        Assert.That(log.Sounds, Is.Empty, "体力不足没有拒绝声");
        Assert.That(log.Haptics, Is.Empty, "体力不足不震");
        yield return CaptureSettled("stamina-popup-open");
    }

    /// <summary>按 PSD 比较图层矩形，同时验证免费、现价与原价、末档以及长价的可见性。</summary>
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
        yield return OnStaminaBoard(shop => StaminaShop(shop, 0, new[] { 123456789, 1234567890 }), 0,
            (session, emitter) => AssertStaminaPopupState(session, emitter, "long", false, 123456789, 1234567890));
    }

    private static IEnumerator AssertStaminaPopupState(IMergeBoardSession session, int emitter, string state, bool free,
        int price, int originalPrice)
    {
        yield return OpenStaminaPopup(emitter);
        yield return CaptureSettled($"stamina-popup-{state}");

        var popup = Find(nameof(MergeStaminaPopupUI));
        var rules = session.Rules;
        var title = EnabledGraphic<Text>(Find(popup, "m_textStaminaTitle"));
        Assert.That(title.text, Is.EqualTo(G.R(51000019)), "标题");
        Assert.That(title.color.a * title.canvasRenderer.GetInheritedAlpha(), Is.GreaterThan(0));
        Assert.That(Shown("m_textStaminaRecovery"),
            Is.EqualTo(G.R(Texts.StaminaRecovery, rules.Settings.StaminaRecoverSeconds / 60)), "说明文字的分钟数取配置");
        Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo($"+{rules.Shop.StaminaPerPurchase}"), "每次购买的体力");
        Assert.That(Exists("m_textStaminaFree"), Is.EqualTo(free), $"{state}：免费文字");
        if (free)
            Assert.That(Shown("m_textStaminaFree"), Is.EqualTo(G.R(Texts.Free)));
        foreach (var node in new[] { "m_textStaminaPrice", "m_imgStaminaPriceDiamond" })
            Assert.That(Exists(node), Is.EqualTo(!free), $"{state}：当前价与钻石图标 {node}");
        if (!free)
            Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo(price.ToString()), $"{state}：当前价");
        bool original = originalPrice >= 0;
        foreach (var node in new[] { "m_textStaminaOriginalPrice", "m_imgStaminaOriginalDiamond", "m_imgStaminaStrike" })
            Assert.That(Exists(node), Is.EqualTo(original), $"{state}：划线原价一排 {node}");
        if (original)
            Assert.That(Shown("m_textStaminaOriginalPrice"), Is.EqualTo(originalPrice.ToString()), $"{state}：划线原价");

        foreach (var node in new[] { "m_imgStaminaPriceDiamond", "m_imgStaminaOriginalDiamond", "m_imgStaminaStrike" })
        {
            if (!Exists(node))
                continue;
            var image = EnabledGraphic<Image>(Find(popup, node));
            Assert.That(image.sprite, Is.Not.Null, node);
            Assert.That(image.color.a * image.canvasRenderer.GetInheritedAlpha(), Is.GreaterThan(0), node);
        }

        var camera = popup.GetComponentInParent<GraphicRaycaster>().eventCamera;
        AssertStaminaLayout(popup, camera);
        var priceNode = Find(popup, "m_textStaminaPrice").GetComponent<Text>();
        var originalNode = Find(popup, "m_textStaminaOriginalPrice").GetComponent<Text>();
        if (free)
            Assert.That(priceNode.text, Is.Empty, "免费时清空当前价");
        if (!original)
            Assert.That(originalNode.text, Is.Empty, "无原价时清空划线价");
        if (!free)
        {
            var button = ScreenRect(Find("m_btnBuyStamina"), camera);
            Assert.That(Contains(button, ScreenRect(priceNode.gameObject, camera)), Is.True);
            Assert.That(Contains(button, ScreenRect(Find("m_imgStaminaPriceDiamond"), camera)), Is.True);
            AssertSingleLine(priceNode);
        }
        if (original)
            AssertSingleLine(originalNode);
    }

    private static void AssertSingleLine(Text text)
    {
        Assert.That(text.isActiveAndEnabled, Is.True, text.name);
        Assert.That(text.cachedTextGenerator.lineCount, Is.EqualTo(1), text.name);
        Assert.That(text.cachedTextGenerator.characterCountVisible, Is.EqualTo(text.text.Length), text.name);
    }

    private static void AssertStaminaLayout(GameObject popup, Camera camera)
    {
        var viewport = new Rect(0, 0, camera.pixelWidth, camera.pixelHeight);
        var cover = Find(popup, "Bigbg_cover");
        var dim = ScreenRect(cover, camera);
        Assert.That(cover.GetComponent<CanvasRenderer>().GetInheritedAlpha(), Is.EqualTo(191f / 255f).Within(0.01f),
            "遮罩保持原稿约 75% 压暗，透出棋盘");
        Assert.That(Contains(dim, viewport), Is.True, $"全屏压暗 {dim} 盖满屏幕");
        float scale = 1080f / viewport.width;
        foreach (var (name, source) in s_sourceStaminaPopupRects)
        {
            var node = Find(popup, name);
            var image = node.GetComponent<Image>();
            Assert.That(image.isActiveAndEnabled && image.sprite != null && image.color.a > 0, Is.True, name);
            var rect = ScreenRect(node, camera);
            var center = (rect.center - viewport.center) * scale;
            var psd = new Vector2(540 + center.x, 1200 - center.y);
            Assert.That(Vector2.Distance(psd, source.center), Is.LessThan(SOURCE_LAYOUT_TOLERANCE), $"{name} 中心 {psd}");
            Assert.That(Vector2.Distance(rect.size * scale, source.size), Is.LessThan(SOURCE_LAYOUT_TOLERANCE), $"{name} 尺寸");
        }
    }

    [UnityTest]
    public IEnumerator StaminaPopupShowsLightningAndGlow() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaPopupShowsLightningAndGlowSteps));

    private static IEnumerator StaminaPopupShowsLightningAndGlowSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        var popup = Find(nameof(MergeStaminaPopupUI));
        Assert.That(popup.GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, "不再驱动吉祥物");
        var main = Find(popup, "m_imgStaminaBolt").GetComponent<Image>();
        Assert.That(main.isActiveAndEnabled, Is.True);
        Assert.That(main.sprite.name, Is.EqualTo("MelodyEnergyBolt"));
        var glow = Find(popup, "fx_shop_diamond_glow");
        yield return WaitFor(() => glow.GetComponentsInChildren<ParticleSystem>().Any(p => p.particleCount > 0),
            "闪电背后的粒子光效在播");
        yield return CaptureSettled("stamina-popup-glow");
    }

    [UnityTest]
    public IEnumerator StaminaPopupFitsScreensAndReadsBothLanguages() => Run(StaminaPopupScreens());

    private static IEnumerator StaminaPopupScreens()
    {
        yield return LoadLogin();
        var previous = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.EN, LocalAreaType.CN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                int minutes = locale == LocalAreaType.EN ? 7 : 2;
                int amount = locale == LocalAreaType.EN ? 135 : 80;
                foreach (var size in s_boardScreens)
                {
                    var target = new RenderTexture(size.x, size.y, 24) { name = $"stamina-{size.x}x{size.y}-{locale}" };
                    var cameras = Camera.allCameras;
                    try
                    {
                        foreach (var camera in cameras)
                            camera.targetTexture = target;
                        yield return null;
                        yield return OnStaminaBoardWithRecovery(shop => StaminaShop(shop, 1, perPurchase: amount), 0,
                            (session, emitter) => CheckStaminaScreen(session, emitter, target, amount, minutes), minutes * 60);
                    }
                    finally
                    {
                        foreach (var camera in cameras.Where(c => c != null))
                            camera.targetTexture = null;
                        target.Release();
                        UnityEngine.Object.Destroy(target);
                    }
                }
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(previous);
        }
    }

    private static IEnumerator CheckStaminaScreen(IMergeBoardSession session, int emitter, RenderTexture target, int amount, int minutes)
    {
        yield return OpenStaminaPopup(emitter);
        var popup = Find(nameof(MergeStaminaPopupUI));
        var camera = popup.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var viewport = new Rect(0, 0, target.width, target.height);
        Assert.That(new Vector2(camera.pixelWidth, camera.pixelHeight), Is.EqualTo(viewport.size));
        AssertStaminaLayout(popup, camera);
        Assert.That(Shown("m_textStaminaTitle"), Is.EqualTo(G.R(51000019)));
        Assert.That(Shown("m_textStaminaRecovery"), Is.EqualTo(G.R(Texts.StaminaRecovery, minutes)));
        Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo($"+{amount}"));
        Assert.That(Shown("m_textStaminaFree"), Is.EqualTo(G.R(Texts.Free)));
        foreach (var name in new[] { "m_textStaminaTitle", "m_textStaminaRecovery", "m_textStaminaAmount", "m_textStaminaFree" })
            AssertSingleLine(Find(name).GetComponent<Text>());
        yield return CaptureTarget(target, target.name);

        void Press(string name)
        {
            var button = Find(name);
            var rect = ScreenRect(button, camera);
            Assert.That(Contains(viewport, rect), Is.True, name);
            ScreenPointer.Press(rect.center, button).Release();
        }

        var before = session.State;
        var plus = ScreenRect(Find("m_btnStaminaAdd"), camera).center;
        Assert.That(RaycastTop(plus).transform.IsChildOf(popup.transform), Is.True, "遮罩挡住顶栏");
        ScreenPointer.Press(plus).Release();
        yield return new WaitForSeconds(0.25f);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.True, "点空白不关窗");
        Assert.That(Exists(nameof(MergeShopUI)), Is.False, "点空白不穿透");
        Press("m_btnCloseStaminaPopup");
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "关闭按钮关窗");
        Assert.That(session.State, Is.SameAs(before), "遮罩和关闭按钮不购买");
        // 关闭未改变棋盘选中状态，已选中的发射器再点一次直接生产。
        yield return ActivateStaminaEmitter(emitter);
        Press("m_btnBuyStamina");
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)) && PresentationLanded(session), "购买关窗并到账");
        Assert.That(Shown("m_textStamina"), Is.EqualTo(amount.ToString()));
    }

    [UnityTest]
    public IEnumerator StaminaPopupRoundTripBuysFreeThenPaid() =>
        Run(OnStaminaBoardWithRecovery(shop => StaminaShop(shop, 1, perPurchase: TbGameConfig.EmitterStaminaCost),
            50, BuyFreeThenPaid, recoverSeconds: 120));

    private static IEnumerator BuyFreeThenPaid(IMergeBoardSession session, int emitter)
    {
        int amount = session.Rules.Settings.EmitterStaminaCost;
        yield return OpenStaminaPopup(emitter);
        Assert.That(Shown("m_textStaminaFree"), Is.EqualTo(G.R(Texts.Free)));
        Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo($"+{amount}"));
        yield return CaptureSettled("stamina-roundtrip-1-free");
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        yield return WaitForPresentation(session);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False);
        Assert.That((session.State.Stamina, session.State.Diamond, session.State.StaminaFreeUsed,
            session.State.StaminaPriceTier), Is.EqualTo((amount, 50, 1, 0)));
        yield return ClickDetailButton(Find("m_btnStaminaAdd"));
        yield return WaitFor(() => Exists("m_btnBuyShopStamina"), "顶栏加号进入商城");
        yield return CaptureSettled("stamina-roundtrip-2-shop");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo("10"));
        yield return ClickDetailButton(Find("m_btnCloseShop"));
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "核价后关闭商城");

        // 仍选中首次缺体力的发射器。一份刚好够发射一次，再点才会再次缺体力。
        yield return Tap(emitter);
        yield return WaitForIdle();
        Assert.That(session.State.Stamina, Is.Zero);
        AssertTopBar(session.State);
        yield return ActivateStaminaEmitter(emitter);
        Assert.That(Exists("m_textStaminaFree"), Is.False);
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("10"));
        yield return CaptureSettled("stamina-roundtrip-3-paid");
        var buy = Find("m_btnBuyStamina");
        ScreenPointer.Press(ScreenCenter(buy), buy).Release();
        Assert.That(Shown("m_textDiamond"), Is.EqualTo("40"), "购买当帧扣钻");
        Assert.That(Shown("m_textStamina"), Is.EqualTo("0"), "到账前顶栏不变");
        yield return WaitForPresentation(session);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False);
        Assert.That((session.State.Stamina, session.State.Diamond, session.State.StaminaFreeUsed,
            session.State.StaminaPriceTier), Is.EqualTo((amount, 40, 1, 1)));
        AssertTopBar(session.State);
        yield return CaptureSettled("stamina-roundtrip-4-landed");
    }

    private static IEnumerator SpendFreeShopStaminaAndOpenPopup(IMergeBoardSession session, int emitter)
    {
        yield return ClickDetailButton(Find("m_btnStaminaAdd"));
        yield return WaitFor(() => Exists("m_btnBuyShopStamina") && PlayingAnimations().Length == 0, "商城开窗动效播完");
        yield return ClaimFreeShopStamina(session);
        yield return CloseShopToBoard(session, "领完免费体力关闭商城");
        yield return SpendStaminaAndReopenOffer(session, emitter);
    }

    private static IEnumerator ClaimFreeShopStamina(IMergeBoardSession session)
    {
        int diamond = session.State.Diamond;
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(G.R(Texts.Free)));
        yield return ClickDetailButton(Find("m_btnBuyShopStamina"));
        yield return WaitForPresentation(session);
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "商城购买后留页");
        Assert.That(session.State.Stamina, Is.EqualTo(session.Rules.Settings.EmitterStaminaCost));
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo("10"));
        Assert.That((session.State.Diamond, session.State.StaminaFreeUsed, session.State.StaminaPriceTier),
            Is.EqualTo((diamond, 1, 0)));
    }

    private static IEnumerator SpendStaminaAndReopenOffer(IMergeBoardSession session, int emitter)
    {
        // 一份正好够一次发射。选中、产出后再点同一个手动发射器。
        yield return Tap(emitter);
        yield return Tap(emitter);
        yield return WaitForIdle();
        Assert.That(session.State.Stamina, Is.Zero);
        yield return ActivateStaminaEmitter(emitter);
        Assert.That(Exists("m_textStaminaFree"), Is.False, "商城已领免费");
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("10"));
        Assert.That(Shown("m_textStaminaOriginalPrice"), Is.EqualTo("20"));
    }

    [UnityTest]
    public IEnumerator StaminaPopupRoundTripKeepsShopPriceAfterRejection() =>
        Run(OnStaminaBoardWithRecovery(shop => StaminaShop(shop, 1, new[] { 10, 20 }, TbGameConfig.EmitterStaminaCost),
            9, RejectAfterShopPurchase, recoverSeconds: 120));

    private static IEnumerator RejectAfterShopPurchase(IMergeBoardSession session, int emitter)
    {
        yield return SpendFreeShopStaminaAndOpenPopup(session, emitter);
        var popup = Find(nameof(MergeStaminaPopupUI));
        var before = session.State;
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        yield return WaitFor(() => TipText() == G.R(Texts.NoDiamond), "余额 9 钻不足以购买首档");
        Assert.That(FlyingIcons(), Is.Empty);
        yield return CaptureSequence("stamina-roundtrip-rejected", 1, 0);
        SimulatePause(true);
        yield return null;
        SimulatePause(false);
        yield return null;
        Assert.That(Find(nameof(MergeStaminaPopupUI)), Is.SameAs(popup));
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("10"));
        yield return ClickDetailButton(Find("m_btnCloseStaminaPopup"));
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "拒绝后可手动关闭弹窗");
        yield return ActivateStaminaEmitter(emitter);
        yield return WaitFor(() => TipText() == null, "重开后缺钻提示正常消失", 4);
        Assert.That(Exists("m_textStaminaFree"), Is.False);
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("10"));
        Assert.That(session.State, Is.SameAs(before), "拒绝、暂停与重开不改余额和报价");
        Assert.That((before.Stamina, before.Diamond, before.StaminaFreeUsed, before.StaminaPriceTier),
            Is.EqualTo((0, 9, 1, 0)));
        AssertTopBar(before);
        yield return CaptureSettled("stamina-roundtrip-reopened");
        yield return ClickDetailButton(Find("m_btnCloseStaminaPopup"));
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "关闭重开后的弹窗");
    }

    [UnityTest]
    public IEnumerator StaminaPopupSharesTheShopOfferInBothDirections() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1, new[] { 10, 20, 20 }, TbGameConfig.EmitterStaminaCost),
            50, ShareStaminaOffer));

    private static IEnumerator ShareStaminaOffer(IMergeBoardSession session, int emitter)
    {
        yield return SpendFreeShopStaminaAndOpenPopup(session, emitter);
        yield return BuyFromPopupAndCheckShop(session, "stamina");
    }

    private static IEnumerator BuyFromPopupAndCheckShop(IMergeBoardSession session, string prefix)
    {
        yield return CaptureSettled($"{prefix}-popup-after-shop");
        int balance = session.State.Diamond - session.Rules.Shop.StaminaPrices[0];
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        yield return WaitForPresentation(session);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False);
        Assert.That((session.State.StaminaFreeUsed, session.State.StaminaPriceTier), Is.EqualTo((1, 1)));
        Assert.That((session.State.Diamond, session.State.Stamina),
            Is.EqualTo((balance, session.Rules.Shop.StaminaPerPurchase)), "按首档扣钻，到账一份");
        AssertTopBar(session.State);
        yield return OpenShop("m_btnStaminaAdd");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo("20"), "弹窗买过后商城进入下一档");
        yield return CaptureSettled($"{prefix}-shop-after-popup");
        yield return CloseShop();
    }

    [UnityTest]
    public IEnumerator StaminaPopupSharesPurchasesFromBackpackToShopAndBack() =>
        Run(OnStaminaBoardWithRecovery(shop => ShelfShop(
            StaminaShop(shop, 1, new[] { 10, 20, 20 }, TbGameConfig.EmitterStaminaCost), 1, fallbackPool: NonOrderPool()),
            1000, BuyThroughBackpackAndShop, recoverSeconds: 120));

    private static IEnumerator BuyThroughBackpackAndShop(IMergeBoardSession session, int emitter)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批货架已生成");
        yield return WaitForPresentation(session);
        int piece = session.State.ShelfPieces[0];
        int index = session.State.Backpack.Count;
        yield return StoreAndInspect(session, piece);
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("退回背包，原格仍能再次进店");
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.True);
        var button = BagSlot(index, "m_btnPiece").GetComponent<Button>();
        yield return WaitFor(() => button.IsInteractable() && button.image.canvasRenderer.GetColor().a >= .999f,
            "详情关闭后背包格恢复可操作且颜色复原");
        yield return CaptureSettled("energy-chain-bag");
        yield return OpenBagDetail(index, piece);
        yield return CaptureSettled("energy-chain-detail");
        yield return ClickDetailButton(Find("m_btnDetailGoShop"));
        yield return WaitFor(() => !DetailShown() && !Exists(nameof(MergeBackpackUI)) && Exists(nameof(MergeShopUI)),
            "背包与详情退出，进入商城");
        yield return WaitForShelf(session);
        yield return CaptureSettled("energy-chain-shop");

        var before = session.State;
        int price = MergeGame.ShelfSlotPrice(session.Rules, before, 0).Price;
        Assert.That(before.ShelfPieces[0], Is.EqualTo(piece));
        yield return ClickDetailButton(Find(ShelfSlot(0), "m_btnBuyShelf"));
        yield return WaitForPresentation(session);
        Assert.That(session.State.Diamond, Is.EqualTo(before.Diamond - price));
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot.Append(piece)));
        Assert.That(DepotCount(), Is.EqualTo(before.RewardDepot.Count + 1));
        yield return CaptureSettled("energy-chain-depot");

        yield return ClaimFreeShopStamina(session);
        yield return CaptureSettled("energy-chain-claimed");
        yield return CloseShopToBoard(session, "从背包进店领体力后直接返回棋盘");
        Assert.That(GameModule.UIModule.GetWindow<MergeBackpackUI>(), Is.Null);
        yield return CaptureSettled("energy-chain-ready");
        yield return SpendStaminaAndReopenOffer(session, emitter);
        yield return BuyFromPopupAndCheckShop(session, "energy-chain");
        Assert.That(GameModule.UIModule.GetTopWindow(), Is.EqualTo(typeof(GmMergeBoardUI).FullName));
        Assert.That(session.State.Backpack, Is.EqualTo(before.Backpack));
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot.Append(piece)));
        AssertTopBar(session.State);
        yield return CaptureSettled("energy-chain-board");
    }

    [UnityTest]
    public IEnumerator StaminaPopupPaidPurchaseLandsOnceAtTheCap() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 0, new[] { 20, 20 }, cap: 100), 60, BuyAtStaminaCap));

    private static IEnumerator BuyAtStaminaCap(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("20"));
        Assert.That(Exists("m_imgStaminaStrike") || Exists("m_textStaminaOriginalPrice"), Is.False,
            "连续同价，当前虽非末档但价格已等于末档");
        var button = Find("m_btnBuyStamina");
        float previousTimeScale = Time.timeScale;
        var flights = new List<Flight>();
        var readings = new List<(int Frame, string Stamina)>();
        try
        {
            Time.timeScale = REWARD_FLY_TIME_SCALE;
            ScreenPointer.Press(ScreenCenter(button), button).Release();
            Assert.That(Shown("m_textDiamond"), Is.EqualTo("40"), "点击时立即扣钻");
            Assert.That(Shown("m_textStamina"), Is.EqualTo("0"));
            yield return TrackFlightsWhileShooting(session, flights,
                () => readings.Add((Time.frameCount, Shown("m_textStamina"))),
                () => FlyingIcons().Length > 0, "stamina-paid-fly", 20, 0.4f);
        }
        finally
        {
            Time.timeScale = previousTimeScale;
        }
        Assert.That(flights.Count, Is.EqualTo(4));
        int first = flights.Min(icon => icon.LastFrame);
        int last = flights.Max(icon => icon.LastFrame);
        Assert.That(readings.Where(r => r.Frame < first).Select(r => r.Stamina), Is.Not.Empty.And.All.EqualTo("0"));
        Assert.That(readings.Where(r => r.Frame > first && r.Frame <= last).Select(r => r.Stamina),
            Is.Not.Empty.And.All.EqualTo("100"), "首枚消失时已到账，后续图标仍在飞");
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False);
        Assert.That((session.State.Stamina, session.State.Diamond, session.State.StaminaPriceTier), Is.EqualTo((100, 40, 1)));
        AssertTopBar(session.State);
    }

    /// <summary>
    /// 免费买一次：弹窗关闭；体力图标在奖励飞行层、排在弹窗之上，从前景闪电主图中心起飞，落到顶栏体力图标；
    /// 落地前体力数字不变，表现播完后体力加一份；同时连拍附件。
    /// </summary>
    [UnityTest]
    public IEnumerator StaminaPopupBuysAndFliesToTheTopBar() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 50, StaminaPopupBuysAndFliesToTheTopBarSteps));

    private static IEnumerator StaminaPopupBuysAndFliesToTheTopBarSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        int stamina = int.Parse(Shown("m_textStamina"));
        var bolt = Find("m_imgStaminaBolt");
        var camera = bolt.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var origin = ScreenRect(bolt, camera).center;
        var target = Find("m_tfEnergyImg").transform.position;
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        var popupCanvas = Find(nameof(MergeStaminaPopupUI)).GetComponent<Canvas>();
        bool aboveWhilePopupShown = false;
        var flights = new List<Flight>();
        var readings = new List<(int Frame, string Stamina)>();
        // 0.2 倍速播放，第一枚出现起每 0.4 秒连拍一张，盖过弹窗收起与起飞到落地。
        float previousTimeScale = Time.timeScale;
        try
        {
            Time.timeScale = REWARD_FLY_TIME_SCALE;
            var buy = Find("m_btnBuyStamina");
            ScreenPointer.Press(ScreenRect(buy, camera).center, buy).Release();
            Assert.That(Exists("m_textStaminaFree") && !Exists("m_imgStaminaPriceDiamond"), Is.True,
                "领取免费体力后的收起帧仍显示本次报价");
            // 余额足够下第二单，收起期间连点仍只领取一次。
            ScreenPointer.Press(ScreenRect(buy, camera).center, buy).Release();
            Assert.That((session.State.StaminaFreeUsed, session.State.StaminaPriceTier, session.State.Diamond),
                Is.EqualTo((1, 0, 50)));
            yield return TrackFlightsWhileShooting(session, flights, () =>
            {
                readings.Add((Time.frameCount, Shown("m_textStamina")));
                if (popupCanvas != null && FlyingIcons().Length > 0)
                {
                    Assert.That(flyCanvas.overrideSorting && flyCanvas.sortingOrder > popupCanvas.sortingOrder, Is.True,
                        "弹窗收起期间奖励飞行层排在弹窗之上");
                    aboveWhilePopupShown = true;
                }
            }, () => FlyingIcons().Length > 0, "stamina-popup-fly", 20, 0.4f);
        }
        finally
        {
            Time.timeScale = previousTimeScale;
        }
        Assert.That(aboveWhilePopupShown, Is.True, "飞行开始时弹窗还在收起");
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False, "买成功后弹窗关闭");
        var texture = RewardFlyTexture(RewardType.Stamina);
        var icons = flights.Where(flight => flight.Texture == texture).ToArray();
        Assert.That(icons.Length, Is.EqualTo(4), "体力 100 飞 4 枚");
        foreach (var flight in icons)
        {
            Assert.That(flight.Layer, Is.EqualTo("m_tfRewardFly"));
            Assert.That(Vector2.Distance(RectTransformUtility.WorldToScreenPoint(camera, flight.Start), origin), Is.LessThan(1f),
                "从前景闪电主图中心起飞");
            Assert.That(Vector3.Distance(flight.Last, target), Is.LessThan(0.1f * Vector3.Distance(flight.Start, target)),
                "落在顶栏体力图标");
        }
        int first = icons.Min(icon => icon.LastFrame);
        Assert.That(readings.Where(item => item.Frame < first).Select(item => item.Stamina), Is.Not.Empty.And.All.EqualTo(stamina.ToString()),
            "首枚到达前体力数字不变");
        Assert.That(Shown("m_textStamina"), Is.EqualTo((stamina + session.Rules.Shop.StaminaPerPurchase).ToString()),
            "到达后体力数字增加");
        Assert.That(flyCanvas.overrideSorting, Is.False, "飞完回到随棋盘页排序");
        AssertTopBar(session.State);

        yield return OpenShop("m_btnStaminaAdd");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo("10"), "弹窗先领免费，商城显示第一档付费价");
        Assert.That(Exists("m_imgShopStaminaDiamond"), Is.True);
        yield return CaptureSettled("stamina-shop-after-free-popup");
        yield return CloseShop();
    }

    internal static IEnumerator BuyGmStaminaOverOnlineBoard(IMergeBoardSession online)
    {
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var ui = GameModule.UIModule;
        try
        {
            int amount = online.Rules.Shop.StaminaPerPurchase == 37 ? 41 : 37;
            var shop = StaminaShop(online.Rules.Shop, 0, new[] { 13, 20 }, amount);
            var config = ProductionRules(online.Rules, stamina: 0, diamond: 20, shop: shop);
            var gm = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, gm);
            ui.ShowWindowAsync<GMPanel>();
            yield return SelectGmBoard();
            yield return WaitFor(() => ui.GetWindow<GmMergeBoardUI>() is GmMergeBoardUI { Idle: true }, "GM 棋盘已打开");
            var board = Find(nameof(GmMergeBoardUI));
            var cell = Find(board, $"MergeCell{config.Emitter}");
            ScreenPointer.Press(ScreenCenter(cell), cell).Release();
            yield return null;
            ScreenPointer.Press(ScreenCenter(cell), cell).Release();
            yield return WaitFor(() => ui.GetTopWindow() == typeof(MergeStaminaPopupUI).FullName &&
                PlayingAnimations().Length == 0, "GM 弹窗置顶");
            Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo($"+{amount}"));
            Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("13"));
            var popup = Find(nameof(MergeStaminaPopupUI));
            AssertStaminaLayout(popup, popup.GetComponentInParent<GraphicRaycaster>().eventCamera);
            yield return ClickDetailButton(Find("m_btnBuyStamina"));
            Assert.That((gm.State.Stamina, gm.State.Diamond, gm.State.StaminaPriceTier),
                Is.EqualTo((amount, 7, 1)), "按 GM 报价扣费到账");
            yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)) &&
                ui.GetWindow<GmMergeBoardUI>() is GmMergeBoardUI { Idle: true }, "GM 购买完成");
            yield return ClickDetailButton(Find(board, "m_btnCloseBoard"));
        }
        finally
        {
            ui.CloseWindow<MergeStaminaPopupUI>();
            ui.CloseWindow<GMPanel>();
            ui.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    [UnityTest]
    public IEnumerator StaminaPopupBlocksEarlierGestures() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, StaminaGestureOwnership));

    private static IEnumerator StaminaGestureOwnership(IMergeBoardSession session, int emitter)
    {
        yield return Tap(emitter);
        var source = Find($"MergeCell{emitter}");
        var target = Find($"MergeCell{emitter + 1}");
        var item = Find(source, "m_rectItem").transform;
        Vector2 start = ScreenCenter(source);
        var opening = session.State;

        // 首指已拿起棋子时，第二指点已选发射器不能同时激活它。
        var drag = ScreenPointer.Press(start, source, 1);
        drag.MoveTo(start + Vector2.down * 30);
        Assert.That(item.parent.name, Is.EqualTo("m_tfFly"));
        yield return Tap(emitter);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)), Is.False);
        drag.MoveTo(start);
        drag.Release();
        yield return WaitSettled();

        // 反过来，首指点按开窗前第二指已按下，关窗后才松手也不能移动棋子。
        var tap = ScreenPointer.Press(start, source);
        var late = ScreenPointer.Press(start, source, 1);
        tap.Release();
        yield return WaitFor(() => Exists("m_btnCloseStaminaPopup") && PlayingAnimations().Length == 0, "首指打开体力弹窗");
        yield return ClickDetailButton(Find("m_btnCloseStaminaPopup"));
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "关闭体力弹窗");
        late.MoveTo(ScreenCenter(target));
        late.Release();
        Assert.That(session.State, Is.SameAs(opening), "第二指不能迟到提交");
        yield return Drag(emitter, emitter + 1);
        Assert.That(session.State.Cells[emitter + 1], Is.EqualTo(opening.Cells[emitter]), "关窗后新手势有效");
    }

    [UnityTest]
    public IEnumerator StaminaPopupBlocksBoardNavigation() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 0), 0, NavigateStaminaPopup));

    private static IEnumerator NavigateStaminaPopup(IMergeBoardSession session, int emitter)
    {
        var events = EventSystem.current;
        var bag = Find("m_btnBag");
        bag.GetComponent<Button>().Select();
        Assert.That(events.currentSelectedGameObject, Is.SameAs(bag));
        yield return OpenStaminaPopup(emitter);
        var previousFocus = events.currentSelectedGameObject;
        var buy = Find("m_btnBuyStamina");
        var close = Find("m_btnCloseStaminaPopup");
        ScreenPointer.Press(ScreenCenter(buy), buy).Release();
        yield return WaitFor(() => TipText() == G.R(Texts.NoDiamond), "缺钻购买被拒");
        Assert.That(events.currentSelectedGameObject, Is.SameAs(buy));
        void Move(MoveDirection direction, Vector2 vector) => ExecuteEvents.Execute(events.currentSelectedGameObject,
            new AxisEventData(events) { moveDir = direction, moveVector = vector }, ExecuteEvents.moveHandler);
        void Submit() => ExecuteEvents.Execute(events.currentSelectedGameObject, new BaseEventData(events), ExecuteEvents.submitHandler);

        Move(MoveDirection.Down, Vector2.down);
        var selected = events.currentSelectedGameObject;
        Submit();
        yield return null;
        Assert.That(selected, Is.SameAs(buy), $"开窗焦点 {previousFocus?.name}，向下提交穿透到 {selected?.name}");
        Assert.That(previousFocus, Is.Not.SameAs(bag), "开窗时清除棋盘焦点");
        Assert.That(Exists(nameof(MergeBackpackUI)) || Exists(nameof(MergeShopUI)) || Exists(nameof(MergePieceDetailUI)), Is.False);
        Move(MoveDirection.Up, Vector2.up);
        Assert.That(events.currentSelectedGameObject, Is.SameAs(close));
        Move(MoveDirection.Down, Vector2.down);
        Assert.That(events.currentSelectedGameObject, Is.SameAs(buy));
        Move(MoveDirection.Up, Vector2.up);
        Submit();
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "提交关闭按钮关窗");
        bag.GetComponent<Button>().Select();
        Submit();
        yield return WaitFor(() => Exists("m_btnCloseBag"), "关窗后可以用提交键打开背包");
        yield return Click(Find("m_btnCloseBag"));
    }

    /// <summary>钻石不足时点购买：弹窗不关，提示“钻石不足”，体力与钻石不变。</summary>
    [UnityTest]
    public IEnumerator StaminaPopupStaysOpenWithoutDiamonds() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 0), 0, StaminaPopupStaysOpenWithoutDiamondsSteps));

    private static IEnumerator StaminaPopupStaysOpenWithoutDiamondsSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        var opening = session.State;
        Assert.That(SoundConfigMgr.Instance.TryGetValue(MergeSounds.CannotBuy, out var sound), Is.True);
        bool CannotBuyPlaying() => UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)
            .Any(source => source.isPlaying && source.clip != null && source.clip.name == sound.Location);
        Assert.That(CannotBuyPlaying(), Is.False);
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        yield return WaitFor(CannotBuyPlaying, "钻石不足播放不可购买音效", 2);
        yield return WaitFor(() => TipText() == G.R(Texts.NoDiamond), "提示“钻石不足”");
        Assert.That(FlyingIcons(), Is.Empty);
        yield return new WaitForSeconds(0.5f);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)) && Exists("m_btnBuyStamina"), Is.True, "弹窗不关");
        Assert.That(Find("m_rectStaminaPanel").transform.localScale, Is.EqualTo(Vector3.one), "没有播关窗动效");
        Assert.That(session.State, Is.SameAs(opening), "被拒不改状态");
        yield return CaptureSettled("stamina-popup-no-diamond");
    }

    [UnityTest]
    public IEnumerator StaminaPopupRejectsOverCapWithoutUsingTheOffer() => Run(RejectOverCap());

    private static IEnumerator RejectOverCap()
    {
        // 开窗时恰好能买，窗口内恢复一点后超限。分别验证付费、免费和同时缺钻。
        foreach (var (free, diamonds) in new[] { (0, 10), (1, 0), (0, 9) })
            yield return OnStaminaBoardWithRecovery(shop => StaminaShop(shop, free, cap: 100), diamonds,
                RejectAfterRecovery, recoverSeconds: 4);
    }

    private static IEnumerator RejectAfterRecovery(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        var opening = session.State;
        bool noDiamond = session.Rules.Shop.StaminaFreePurchases == 0 && opening.Diamond < 10;
        yield return WaitFor(() => Shown("m_textStamina") == "1", "开窗后自然恢复一点");
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        string expected = G.R(noDiamond ? Texts.NoDiamond : Texts.StaminaCap);
        yield return WaitFor(() => TipText() == expected, $"优先判钻石，再判购买后上限，提示 {expected}");
        Assert.That(FlyingIcons(), Is.Empty);
        Assert.That(session.State, Is.SameAs(opening), "拒绝不变更存档");
        Assert.That((session.State.StaminaFreeUsed, session.State.StaminaPriceTier), Is.EqualTo((0, 0)));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(opening.Diamond.ToString()));
        yield return new WaitForSeconds(0.3f);
        Assert.That(Exists(nameof(MergeStaminaPopupUI)) && Exists("m_btnBuyStamina"), Is.True);
        Assert.That(Exists("m_textStaminaFree"), Is.EqualTo(session.Rules.Shop.StaminaFreePurchases > 0));
        yield return CaptureSequence($"stamina-popup-over-{opening.Diamond}", 1, 0);
    }

    [UnityTest]
    public IEnumerator StaminaPopupResetsOnlyPaidPricesAcrossPause() =>
        Run(OnStaminaBoardWithRecovery(shop =>
        {
            // 只移动临时档的业务日起点，真实时钟和正式表不动。
            int offset = (int)((DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 10) % MergeGame.SecondsPerDay);
            return new MergeShopSettings(shop.StaminaProductId, 3, 1, new[] { 12, 24 }, 100, offset, shop.Shelf);
        }, 60, ResetPaidStaminaPrice, recoverSeconds: 120));

    private static IEnumerator ResetPaidStaminaPrice(IMergeBoardSession session, int emitter)
    {
        var shop = session.Rules.Shop;
        long reset = MergeGame.NextBusinessDayStart(shop, session.LogicalTime);
        // 在同一会话用掉一次免费和一次首档，随后只观察未购买的弹窗。
        for (int i = 0; i < 2; i++)
            Assert.That(session.TrySubmit(MergeCommand.BuyStamina(shop.StaminaProductId), out var result) &&
                result == MergeRejection.None, Is.True);
        yield return WaitForPresentation(session);
        var board = (IMergeBoardView)GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        board.OpenStaminaPopup();
        yield return WaitFor(() => Exists("m_btnBuyStamina"), "打开末档报价");
        yield return CaptureSettled("stamina-popup-before-reset");
        var popup = Find(nameof(MergeStaminaPopupUI));
        string countdown = Shown("m_textStaminaCountdown");
        yield return WaitFor(() => Shown("m_textStaminaCountdown") != countdown, "弹窗下方仍在计时");
        Assert.That(session.LogicalTime, Is.LessThan(reset));
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("24"));
        Assert.That(Exists("m_imgStaminaStrike") || Exists("m_textStaminaOriginalPrice"), Is.False);
        SimulatePause(true);
        yield return WaitFor(() => session.LogicalTime >= reset, "跨过受控业务日起点");
        SimulatePause(false);
        yield return null;
        Assert.That(Find(nameof(MergeStaminaPopupUI)), Is.SameAs(popup));
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("12"));
        Assert.That(Shown("m_textStaminaOriginalPrice"), Is.EqualTo("24"));
        Assert.That(Exists("m_imgStaminaStrike") && Exists("m_imgStaminaOriginalDiamond"), Is.True);
        Assert.That(Exists("m_textStaminaFree"), Is.False);
        var now = session.Project();
        Assert.That((now.StaminaFreeUsed, now.StaminaPriceTier), Is.EqualTo((1, 0)));
        yield return CaptureSettled("stamina-popup-after-reset");
        yield return ClickDetailButton(Find("m_btnCloseStaminaPopup"));
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "关闭跨日弹窗");
        board.OpenStaminaPopup();
        yield return WaitFor(() => Exists("m_btnBuyStamina") && PlayingAnimations().Length == 0, "重开首档报价");
        Assert.That(Shown("m_textStaminaAmount"), Is.EqualTo("+3"));
        Assert.That(Shown("m_textStaminaPrice"), Is.EqualTo("12"));
        yield return ClickDetailButton(Find("m_btnBuyStamina"));
        yield return WaitForPresentation(session);
        Assert.That((session.State.Diamond, session.State.Stamina, session.State.StaminaFreeUsed), Is.EqualTo((36, 9, 1)));
    }

    [UnityTest]
    public IEnumerator StaminaPopupPausesDuringPurchaseWithoutRepeatingIt() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 0), 60, PauseStaminaPurchase));

    private static IEnumerator PauseStaminaPurchase(IMergeBoardSession session, int emitter)
    {
        yield return OpenStaminaPopup(emitter);
        int purchases = 0;
        void Count(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session && commit.Command.Kind == MergeCommandType.BuyStamina)
                purchases++;
        }

        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(Count);
        try
        {
            var button = Find("m_btnBuyStamina");
            ScreenPointer.Press(ScreenCenter(button), button).Release();
            Assert.That(Shown("m_textDiamond"), Is.EqualTo("50"));
            Assert.That(Shown("m_textStamina"), Is.EqualTo("0"));
            Assert.That(FlyingIcons(), Is.Not.Empty, "奖励已起飞，收起动画尚未结束");
            SimulatePause(true);
            Assert.That(GameModule.UIModule.GetWindow<MergeStaminaPopupUI>(), Is.Null, "切后台当帧完成收起");
            Assert.That(Shown("m_textStamina"), Is.EqualTo("100"), "跳过飞行直接到账");
            yield return null;
            SimulatePause(false);
            yield return CaptureSettled("stamina-popup-resumed");
            Assert.That(Exists(nameof(MergeStaminaPopupUI), false), Is.False);
            Assert.That(FlyingIcons(), Is.Empty);
            Assert.That(Shown("m_textDiamond"), Is.EqualTo("50"));
            Assert.That(Shown("m_textStamina"), Is.EqualTo("100"));
            Assert.That((session.State.Diamond, session.State.Stamina, purchases), Is.EqualTo((50, 100, 1)));
            yield return ClickDetailButton(Find("m_btnStaminaAdd"));
            yield return WaitFor(() => Exists("m_btnBuyShopStamina"), "回前台可以从顶栏打开商城");
            Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo("20"));
            yield return CloseShop();
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(Count);
        }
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

        var buy = Find("m_btnBuyStamina").GetComponent<Button>().onClick;
        var close = Find("m_btnCloseStaminaPopup").GetComponent<Button>().onClick;
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)), "快照恢复后弹窗关闭", 2);

        yield return WaitForIdle();
        yield return OpenStaminaPopup(emitter);
        var current = Find(nameof(MergeStaminaPopupUI));
        // 模拟中断前已排队、到新窗口打开后才送达的按钮事件。
        buy.Invoke();
        close.Invoke();
        yield return CaptureSettled("stamina-popup-reopened");
        Assert.That(Find(nameof(MergeStaminaPopupUI)), Is.SameAs(current));
        Assert.That(session.State.StaminaFreeUsed, Is.Zero, "旧按钮不再提交");
        Assert.That(Exists("m_textStaminaFree"), Is.True);
        var glow = Find(current, "fx_shop_diamond_glow");
        var cover = Find(current, "Bigbg_cover");
        var button = Find("m_btnCloseStaminaPopup");
        ScreenPointer.Press(ScreenCenter(button), button).Release();
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return null;
        Assert.That(current == null && glow == null && cover == null, Is.True, "收起中恢复，光效与遮罩也被销毁");
        yield return WaitForIdle();
        yield return OpenStaminaPopup(emitter);
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(MergeStaminaPopupUI)) && !Exists("MergeCell0"), "关棋盘页后弹窗不留下", 2);
        Assert.That(Exists(nameof(MergeStaminaPopupUI), false), Is.False);
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新进入棋盘");
        yield return ClickDetailButton(Find("m_btnShop"));
        yield return WaitFor(() => Exists("m_btnBuyShopStamina"), "重新进入后商店按钮可操作");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(G.R(Texts.Free)));
        yield return CloseShop();
    }
}
