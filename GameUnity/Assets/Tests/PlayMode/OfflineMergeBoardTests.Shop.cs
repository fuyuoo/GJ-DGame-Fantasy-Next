using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 商城窗口（#198，来源 UI_Shop_Merge 体力页）与顶栏入口：只看界面节点、动效、排序与飞行。买体力的判定、扣钻与落地时机、
/// 提示文字由共享玩法与 GameClientTests 的 ShopCases 覆盖。棋盘夹具与体力不足弹窗共用 <see cref="OnStaminaBoard"/>（体力 0）。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TEXT_SHOP_TITLE = 51000043;
    private const int TEXT_SHOP_ENERGY = 51000044;

    /// <summary>
    /// 取图说明第 9 节的预期矩形表（来源 1220×2656 屏幕像素，左下原点）：与来源位置相同的节点，以及单个体力商品按
    /// GoodsGrid 居中后右移 190 px 的商品格。本工程节点名见节点改名对照；数量文字以外的价格行按状态另列。
    /// </summary>
    private static readonly (string Node, Rect Source)[] s_sourceShopRects =
    {
        ("BackGround", Rect.MinMaxRect(-99, -64, 1279, 2728)),
        ("m_btnCloseShop", Rect.MinMaxRect(1085, 2458, 1195, 2568)),
        ("m_rectShopPanel", Rect.MinMaxRect(-3, 33, 1217, 2321)),
        ("m_canvasGroupShopName", Rect.MinMaxRect(398, 2368, 810, 2454)),
        ("ShopNameText", Rect.MinMaxRect(424, 2343, 795, 2479)),
        ("m_imgShopLineRight", Rect.MinMaxRect(613, 2311, 1226, 2339)),
        ("m_imgShopLineLeft", Rect.MinMaxRect(4, 2311, 617, 2339)),
        ("EnergyPage", Rect.MinMaxRect(-3, 173, 1217, 2272)),
        ("Viewport", Rect.MinMaxRect(-3, 173, 1217, 2272)),
        ("m_canvasGroupShopGoods", Rect.MinMaxRect(-3, 1432, 1217, 2272)),
        ("EnergyGoodsItem_01", Rect.MinMaxRect(-3, 1452, 1217, 2252)),
        ("TitleImage", Rect.MinMaxRect(154, 2066, 1059, 2230)),
        ("TitleText", Rect.MinMaxRect(500, 2116, 710, 2223)),
        ("GoodsGrid", Rect.MinMaxRect(-3, 1603, 1217, 2066)),
        ("m_rectShopStaminaItem", Rect.MinMaxRect(432, 1496, 782, 2056)),
        ("m_imgShopStaminaIcon", Rect.MinMaxRect(474, 1726, 744, 1996)),
        ("m_textShopStaminaAmount", Rect.MinMaxRect(508, 1687, 716, 1765)),
    };

    /// <summary>免费态（钻石图隐藏）与有价态的价格行。</summary>
    private static readonly (string Node, Rect Source)[] s_sourceShopFreeRects =
    {
        ("m_textShopStaminaPrice", Rect.MinMaxRect(547, 1529, 677, 1634)),
    };

    private static readonly (string Node, Rect Source)[] s_sourceShopPricedRects =
    {
        ("m_textShopStaminaPrice", Rect.MinMaxRect(531, 1529, 608, 1634)),
        ("m_imgShopStaminaDiamond", Rect.MinMaxRect(613, 1541, 693, 1621)),
    };

    /// <summary>来源有、本 spec 隐藏且不迁的节点：页签栏、体力宝箱格、道具格整排、货架区、钻石页。</summary>
    private static readonly string[] s_hiddenShopNodes =
        { "BgTabGroup", "ShopItem_2", "EnergyGoodsItem_02", "EnergyGoodsItem_03", "DiamondPage", "LoadingMask" };

    /// <summary>点顶栏入口打开商城，等开窗动效播完。</summary>
    private static IEnumerator OpenShop(string entry)
    {
        yield return Click(Find(entry));
        yield return WaitFor(() => Exists(nameof(MergeShopUI)) && Exists("m_btnBuyShopStamina"), $"点 {entry} 打开商城");
        yield return WaitFor(() => PlayingAnimations().Length == 0, "商城开窗动效播完");
    }

    private static IEnumerator CloseShop()
    {
        yield return Click(Find("m_btnCloseShop"));
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "商城关闭", 3);
    }

    /// <summary>
    /// 商店按钮和体力“+”都打开商城；商城打开时商店按钮隐藏、顶栏排在商城之上，关闭后恢复；钻石“+”（来源 DiamondAddBtn）不显示。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopOpensFromTheTopBar() => Run(OnStaminaBoard(shop => shop, 0, ShopOpensFromTheTopBarSteps));

    private static IEnumerator ShopOpensFromTheTopBarSteps(IMergeBoardSession session, int emitter)
    {
        var topBar = Find("m_canvasTopBar").GetComponent<Canvas>();
        foreach (var entry in new[] { "m_btnShop", "m_btnStaminaAdd" })
        {
            Assert.That(Exists("m_btnShop"), Is.True, "商城关着时商店按钮显示");
            Assert.That(Exists("m_btnStaminaAdd"), Is.True, "体力“+”显示");
            Assert.That(Exists("DiamondAddBtn"), Is.False, "钻石“+”不显示");
            Assert.That(topBar.overrideSorting, Is.False, "商城关着时顶栏随棋盘页排序");

            yield return OpenShop(entry);
            var shopCanvas = Find(nameof(MergeShopUI)).GetComponent<Canvas>();
            Assert.That(Exists("m_btnShop"), Is.False, $"{entry}：商城打开时商店按钮隐藏");
            Assert.That(Exists("m_btnStaminaAdd") && !Exists("DiamondAddBtn"), Is.True, $"{entry}：体力“+”仍在，钻石“+”仍不显示");
            Assert.That(topBar.overrideSorting && topBar.sortingOrder > shopCanvas.sortingOrder, Is.True,
                $"{entry}：顶栏排在商城之上");
            yield return CaptureSettled($"shop-open-from-{entry}");

            yield return CloseShop();
            Assert.That(Exists("m_btnShop"), Is.True, $"{entry}：商城关闭后商店按钮恢复");
            Assert.That(topBar.overrideSorting, Is.False, $"{entry}：商城关闭后顶栏随棋盘页排序");
        }
    }

    /// <summary>
    /// 免费态与有价态：开窗动效播完后，预期矩形表里的节点屏幕矩形换算到来源屏幕尺寸，各边相差不超过
    /// <see cref="SOURCE_LAYOUT_TOLERANCE"/> 像素；页签栏、体力宝箱格、道具格、货架区不存在；标题、横幅、数量与价格文字照来源。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopMatchesTheSourceLayout() => Run(ShopMatchesTheSourceLayoutSteps());

    private static IEnumerator ShopMatchesTheSourceLayoutSteps()
    {
        yield return OnStaminaBoard(shop => shop, 0,
            (session, emitter) => AssertShopState(session, "free", true, s_sourceShopFreeRects));
        yield return OnStaminaBoard(shop => StaminaShop(shop, 0), 0,
            (session, emitter) => AssertShopState(session, "priced", false, s_sourceShopPricedRects));
    }

    private static IEnumerator AssertShopState(IMergeBoardSession session, string state, bool free,
        (string Node, Rect Source)[] priceRects)
    {
        yield return OpenShop("m_btnShop");
        yield return CaptureSettled($"shop-{state}");

        var shop = Find(nameof(MergeShopUI));
        foreach (var node in s_hiddenShopNodes)
            Assert.That(Exists(shop, node), Is.False, $"{state}：{node} 不迁");
        foreach (var (node, id) in new[] { ("ShopNameText", TEXT_SHOP_TITLE), ("TitleText", TEXT_SHOP_ENERGY) })
            Assert.That(Find(shop, node).GetComponent<Text>().text, Is.EqualTo(G.R(id)), $"{state}：{node}");
        Assert.That(Shown("m_textShopStaminaAmount"), Is.EqualTo(session.Rules.Shop.StaminaPerPurchase.ToString()), "每次体力");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(free ? G.R(Texts.Free) : "10"), $"{state}：价格");
        Assert.That(Exists("m_imgShopStaminaDiamond"), Is.EqualTo(!free), $"{state}：钻石图");

        var camera = shop.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var offsets = s_sourceShopRects.Concat(priceRects).Select(item =>
        {
            var shown = Normalized(SourceScreenRect(Find(shop, item.Node), camera));
            float offset = new[] { shown.xMin - item.Source.xMin, shown.yMin - item.Source.yMin,
                shown.xMax - item.Source.xMax, shown.yMax - item.Source.yMax }.Max(value => Mathf.Abs(value));
            return (Text: $"{item.Node} {RectText(shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
        }).ToArray();
        Debug.Log($"[ShopLayout] {state}\n{string.Join("\n", offsets.Select(item => item.Text))}");
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"{state}：与来源屏幕矩形的偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素（{Screen.width}×{Screen.height} 换算到 1220×2656）");
        yield return CloseShop();
    }

    // 水平翻转的分隔线世界角点左右颠倒，按最小、最大值重排。
    private static Rect Normalized(Rect rect) => Rect.MinMaxRect(Mathf.Min(rect.xMin, rect.xMax),
        Mathf.Min(rect.yMin, rect.yMax), Mathf.Max(rect.xMin, rect.xMax), Mathf.Max(rect.yMin, rect.yMax));

    /// <summary>
    /// 免费买一次：商城不关；体力图标在奖励飞行层，排在顶栏与商城之上，从商品图标处起飞、落到顶栏体力图标；
    /// 第一枚到达前体力数字不变，播完后加一份。免费买过后显示第一档价格和钻石图；再买一次，钻石立即扣减，体力仍等飞行落地。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopStaminaPurchaseFliesToTheTopBar() =>
        Run(OnStaminaBoard(shop => shop, 100, ShopStaminaPurchaseFliesToTheTopBarSteps));

    private static IEnumerator ShopStaminaPurchaseFliesToTheTopBarSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenShop("m_btnStaminaAdd");
        int stamina = int.Parse(Shown("m_textStamina"));
        int diamond = int.Parse(Shown("m_textDiamond"));
        int amount = session.Rules.Shop.StaminaPerPurchase;
        var origin = Find("m_imgShopStaminaIcon").transform.position;
        var target = Find("m_tfEnergyImg").transform.position;
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        var topBar = Find("m_canvasTopBar").GetComponent<Canvas>();
        var shopCanvas = Find(nameof(MergeShopUI)).GetComponent<Canvas>();
        bool above = false;
        var shown = new List<(int Frame, string Stamina)>();
        var flights = new List<Flight>();
        yield return Click(Find("m_btnBuyShopStamina"));
        yield return TrackFlights(session, flights, () =>
        {
            shown.Add((Time.frameCount, Shown("m_textStamina")));
            // 最后一枚到达的那一帧排序已复原，图标要到帧末才销毁：只核对排序打开期间的层次。
            if (FlyingIcons().Length == 0 || !flyCanvas.overrideSorting)
                return;
            Assert.That(flyCanvas.sortingOrder > topBar.sortingOrder && topBar.sortingOrder > shopCanvas.sortingOrder, Is.True,
                "飞行层在顶栏之上、顶栏在商城之上");
            above = true;
        });
        Assert.That(above, Is.True, "飞行期间奖励飞行层排到顶栏与商城之上");
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "买成功后商城不关");
        var texture = RewardFlyTexture(RewardType.Stamina);
        var icons = flights.Where(flight => flight.Texture == texture).ToArray();
        Assert.That(icons.Length, Is.EqualTo(4), "体力 100 飞 4 枚");
        foreach (var flight in icons)
        {
            Assert.That(flight.Layer, Is.EqualTo("m_tfRewardFly"));
            Assert.That(Vector3.Distance(flight.Start, origin), Is.LessThan(0.15f * Vector3.Distance(origin, target)),
                "从商品图标处起飞");
            Assert.That(Vector3.Distance(flight.Last, target), Is.LessThan(0.1f * Vector3.Distance(flight.Start, target)),
                "落在顶栏体力图标");
        }
        int firstArrival = icons.Min(flight => flight.LastFrame);
        Assert.That(shown.Where(item => item.Frame < firstArrival).Select(item => item.Stamina), Is.All.EqualTo(stamina.ToString()),
            "第一枚到达前体力数字不变");
        Assert.That(Shown("m_textStamina"), Is.EqualTo((stamina + amount).ToString()), "到达后体力加一份");
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()), "免费不扣钻");
        Assert.That(flyCanvas.overrideSorting, Is.False, "飞完回到随棋盘页排序");

        int price = session.Rules.Shop.StaminaPrices[0];
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(price.ToString()), "免费买过后显示第一档价格");
        Assert.That(Exists("m_imgShopStaminaDiamond"), Is.True, "有价时显示钻石图");
        yield return CaptureSettled("shop-after-free-purchase");

        yield return Click(Find("m_btnBuyShopStamina"));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - price).ToString()), "钻石立即扣减");
        Assert.That(Shown("m_textStamina"), Is.EqualTo((stamina + amount).ToString()), "体力等飞行落地");
        yield return WaitForPresentation(session);
        Assert.That(Shown("m_textStamina"), Is.EqualTo((stamina + 2 * amount).ToString()), "落地后体力再加一份");
        AssertTopBar(session.State);
    }

    /// <summary>切后台不关商城，期间买过一次后回前台显示最新价格；快照恢复（棋盘页收到恢复事件）后商城关闭、顶栏复原。</summary>
    [UnityTest]
    public IEnumerator ShopSurvivesPauseAndClosesOnRestore() =>
        Run(OnStaminaBoard(shop => shop, 0, ShopSurvivesPauseAndClosesOnRestoreSteps));

    private static IEnumerator ShopSurvivesPauseAndClosesOnRestoreSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenShop("m_btnShop");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(G.R(Texts.Free)));
        SimulatePause(true);
        yield return null;
        Assert.That(session.TrySubmit(MergeCommand.BuyStamina(session.Rules.Shop.StaminaProductId), out var rejection) &&
            rejection == MergeRejection.None, Is.True, "后台期间买掉免费次数");
        SimulatePause(false);
        yield return null;
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "切后台再回来商城仍在");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(session.Rules.Shop.StaminaPrices[0].ToString()),
            "回前台显示最新价格");
        Assert.That(Exists("m_imgShopStaminaDiamond"), Is.True);

        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "快照恢复后商城关闭", 2);
        Assert.That(Exists("m_btnShop"), Is.True, "商店按钮恢复");
        Assert.That(Find("m_canvasTopBar").GetComponent<Canvas>().overrideSorting, Is.False, "顶栏随棋盘页排序");
    }

    /// <summary>商城开着、体力正在飞时关掉棋盘页：商城窗口、飞行层与飞行图标都不留下。</summary>
    [UnityTest]
    public IEnumerator ClosingTheBoardWithTheShopOpenLeavesNothing() =>
        Run(OnStaminaBoard(shop => shop, 0, ClosingTheBoardWithTheShopOpenLeavesNothingSteps));

    private static IEnumerator ClosingTheBoardWithTheShopOpenLeavesNothingSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenShop("m_btnShop");
        yield return Click(Find("m_btnBuyShopStamina"));
        yield return WaitFor(() => FlyingIcons().Length > 0, "体力开始飞");
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)) && !Exists("MergeCell0"), "关棋盘页后商城关闭", 2);
        Assert.That(Exists("m_tfRewardFly", false) || Exists("MergeRewardFly", false), Is.False, "飞行层与飞行图标不留下");
    }
}
