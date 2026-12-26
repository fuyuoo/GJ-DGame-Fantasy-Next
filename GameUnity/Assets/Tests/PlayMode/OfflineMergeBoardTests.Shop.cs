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
/// 商城体力舞台（#349）与顶栏入口：只看界面节点、动效、排序与飞行。买体力的判定、扣钻与落地时机、
/// 提示文字由共享玩法与 GameClientTests 的 ShopCases 覆盖。棋盘夹具与体力不足弹窗共用 <see cref="OnStaminaBoard"/>（体力 0）。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TEXT_SHOP_ENERGY = 51000044;

    private static readonly string[] s_hiddenShopNodes =
        { "BgTabGroup", "ShopItem_2", "DiamondPage", "LoadingMask", "ShopNameText", "m_imgShopLineRight", "m_imgShopLineLeft" };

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

    // #355 只点一次关闭，确认商城及来源弹窗已退出，顶栏和棋盘都能直接接收输入。
    private static IEnumerator CloseShopToBoard(IMergeBoardSession session, string source)
    {
        yield return ClickDetailButton(Find("m_btnCloseShop"));
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "商城关闭", 3);
        yield return null; // 顶栏排序恢复后等待 Canvas 重建。
        Assert.That(GameModule.UIModule.GetWindow<MergeShopUI>(), Is.Null);
        Assert.That(GameModule.UIModule.GetWindow<MergePieceDetailUI>(), Is.Null);
        Assert.That(GameModule.UIModule.GetWindow<MergeProgressPopupUI>(), Is.Null);
        Assert.That(Find("m_canvasTopBar").GetComponent<Canvas>().overrideSorting, Is.False);
        var entry = Find("m_btnShop");
        Assert.That(RaycastTop(ScreenCenter(entry)).transform.IsChildOf(entry.transform), Is.True, source);
        int cell = FirstMove(session).Source;
        Assert.That(RaycastTop(CellCenter(cell)).transform.IsChildOf(Find($"MergeCell{cell}").transform), Is.True, source);
        AssertTopBar(session.State);
    }

    private static IEnumerator VisitShopFromDetail(IMergeBoardSession session, int piece, string source)
    {
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
        Assert.That(Exists("m_btnDetailGoShop"), Is.True, "链上有在售：显示“在商城中查看”");
        yield return ClickDetailButton(Find("m_btnDetailGoShop"));
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)) && !Exists(nameof(MergeProgressPopupUI)) &&
                                   Exists(nameof(MergeShopUI)), "详情与来源弹窗退出，只打开一个商城", 3);
        yield return WaitForShelf(session);
        yield return CaptureSettled($"shop-round-{source}-shop");
        AssertShopStage(true);
        yield return CloseShopToBoard(session, source);
        yield return CaptureSettled($"shop-round-{source}-board");
    }

    /// <summary>
    /// 商店按钮和体力“+”都打开商城；商城打开时商店按钮隐藏、顶栏排在商城之上，关闭后恢复；钻石“+”（来源 DiamondAddBtn）不显示。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopOpensFromTheTopBar() => Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, ShopOpensFromTheTopBarSteps));

    private static IEnumerator ShopOpensFromTheTopBarSteps(IMergeBoardSession session, int emitter)
    {
        var topBar = Find("m_canvasTopBar").GetComponent<Canvas>();
        foreach (var entry in new[] { "m_btnShop", "m_btnStaminaAdd" })
        {
            Assert.That(Exists("m_btnShop"), Is.True, "商城关着时商店按钮显示");
            Assert.That(Exists("m_btnStaminaAdd"), Is.True, "体力“+”显示");
            Assert.That(Exists("DiamondAddBtn"), Is.False, "钻石“+”不显示");
            Assert.That(topBar.overrideSorting, Is.False, "商城关着时顶栏随棋盘页排序");

            var button = Find(entry);
            var camera = button.GetComponentInParent<GraphicRaycaster>().eventCamera;
            var center = RectTransformUtility.WorldToScreenPoint(camera, button.transform.position);
            Assert.That(Screen.safeArea.Contains(center), Is.True, $"{entry} 位于安全区");
            var hit = RaycastTop(center);
            Assert.That(hit.transform.IsChildOf(button.transform), Is.True, $"点 {entry} 命中了 {hit.name}");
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

    /// <summary>真实体力报价，开关窗动效和未生成货架时的舞台。</summary>
    [UnityTest]
    public IEnumerator ShopMatchesTheSourceLayout() => Run(ShopMatchesTheSourceLayoutSteps());

    private static IEnumerator ShopMatchesTheSourceLayoutSteps()
    {
        yield return OnStaminaBoard(shop => StaminaShop(ShelfShop(shop, 2), 1), 0,
            (session, emitter) => AssertShopState(session, "free", true));
        yield return OnStaminaBoard(shop => StaminaShop(ShelfShop(shop, 2), 0), 0,
            (session, emitter) => AssertShopState(session, "priced", false));
    }

    private static IEnumerator AssertShopState(IMergeBoardSession session, string state, bool free)
    {
        yield return Click(Find("m_btnShop"));
        yield return WaitFor(() => Exists("m_btnBuyShopStamina"), "商城商品出现");
        yield return CaptureSequence($"shop-{state}-open", 5, 0.08f);
        yield return WaitForIdle();
        yield return CaptureSettled($"shop-{state}");

        var shop = Find(nameof(MergeShopUI));
        foreach (var node in s_hiddenShopNodes)
            Assert.That(Exists(shop, node), Is.False, $"{state}：{node} 不迁");
        Assert.That(Exists("m_goShelfCountdown") || Exists("m_goShelf"), Is.False, $"{state}：货架未解锁，货架区隐藏");
        Assert.That(Shown("m_canvasGroupEnergyTitle"), Is.EqualTo(G.R(TEXT_SHOP_ENERGY)));
        AssertShopStage(false);
        Assert.That(Shown("m_textShopStaminaAmount"), Is.EqualTo(session.Rules.Shop.StaminaPerPurchase.ToString()), "每次体力");
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(free ? G.R(Texts.Free) : session.Rules.Shop.StaminaPrices[0].ToString()), $"{state}：价格");
        Assert.That(Exists("m_imgShopStaminaDiamond"), Is.EqualTo(!free), $"{state}：钻石图");
        if (!free)
            Assert.That(Find("m_imgShopStaminaDiamond").GetComponent<Image>().sprite.name, Is.EqualTo(DiamondIcon));

        yield return Click(Find("m_btnCloseShop"));
        yield return CaptureSequence($"shop-{state}-close", 5, 0.07f);
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "商城关闭");
    }

    private static void AssertShopStage(bool shelfShown)
    {
        var shop = Find(nameof(MergeShopUI));
        var camera = shop.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var viewport = ScreenRect(Find(shop, "Viewport"), camera);
        var stage = ScreenRect(Find(shop, "MelodyShopStage"), camera);
        float unit = viewport.width / 1080;
        Assert.That(stage.width, Is.EqualTo(1041 * unit).Within(2), "PSD 舞台原宽");
        Assert.That(stage.height, Is.EqualTo(610 * unit).Within(2), "PSD 舞台原高");
        Assert.That(stage.center.x, Is.EqualTo(viewport.center.x).Within(2));
        if (shelfShown)
            Assert.That(stage.center.y, Is.GreaterThan(viewport.center.y), "货架出现，舞台上移");
        else
            Assert.That(stage.center.y, Is.EqualTo(viewport.center.y).Within(2), "体力舞台单独展示时居中");
        foreach (var layer in new[] { "MelodyShopStage", "MelodyShopBeamLeft", "MelodyShopBeamRight", "MelodyShopStarLeft", "MelodyShopStarRight" })
            Assert.That(Find(shop, layer).GetComponent<Image>().sprite.name, Is.EqualTo(layer));
        foreach (var node in new[] { "m_goShelfCountdown", "m_goShelf", "m_itemShelfSlot1", "m_btnRefreshShelf", "m_textShelfCountdown" })
            Assert.That(Exists(node), Is.EqualTo(shelfShown), node);
        var bolt = Find("m_imgShopStaminaIcon");
        Assert.That(bolt.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyShopBolt"));
        Assert.That(ScreenRect(bolt, camera).center.x, Is.EqualTo(stage.center.x).Within(2));
        var buy = Find("m_btnBuyShopStamina");
        Assert.That(buy.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyShopBuyEnergy"));
        Assert.That(RaycastTop(ScreenCenter(buy)).transform.IsChildOf(buy.transform), Is.True);
    }

    /// <summary>
    /// 免费买一次：商城不关；体力图标在奖励飞行层，排在顶栏与商城之上，从商品图标处起飞、落到顶栏体力图标；
    /// 第一枚到达前体力数字不变，播完后加一份；免费这次的飞行连拍附件。免费买过后显示第一档价格和钻石图；再买一次，钻石立即扣减，体力仍等飞行落地。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopStaminaPurchaseFliesToTheTopBar() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 100, ShopStaminaPurchaseFliesToTheTopBarSteps));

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
        // 0.2 倍速播放，第一枚出现起每 0.4 秒连拍一张，盖过起飞到落地。
        yield return AtTimeScale(REWARD_FLY_TIME_SCALE, BuyAndTrack());

        IEnumerator BuyAndTrack()
        {
            yield return Click(Find("m_btnBuyShopStamina"));
            yield return TrackFlightsWhileShooting(session, flights, () =>
            {
                shown.Add((Time.frameCount, Shown("m_textStamina")));
                // 最后一枚到达的那一帧排序已复原，图标要到帧末才销毁：只核对排序打开期间的层次。
                if (FlyingIcons().Length == 0 || !flyCanvas.overrideSorting)
                    return;
                Assert.That(flyCanvas.sortingOrder > topBar.sortingOrder && topBar.sortingOrder > shopCanvas.sortingOrder, Is.True,
                    "飞行层在顶栏之上、顶栏在商城之上");
                above = true;
            }, () => FlyingIcons().Length > 0, "shop-stamina-fly", 20, 0.4f);
        }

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

    /// <summary>
    /// 商城里连买（spec #191「飞行起点」：起点由紧接着的那一次提交消费）：第一份体力还在飞（表现队列忙）时再买一份，再点一次被拒
    /// （买完超过上限）。两次被接受的购买各从商品图标处飞 4 枚；飞行期间奖励飞行层一直排在顶栏与商城之上，最后一条飞完才复原。
    /// 被拒的那次不留下起飞点：之后不经商城、直接向会话提交的买体力不飞，直接兑现。
    /// </summary>
    [UnityTest]
    public IEnumerator ShopConsecutivePurchasesFlyFromTheirOwnClicks() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 5, perPurchase: 10, cap: 29), 0,
            ShopConsecutivePurchasesFlyFromTheirOwnClicksSteps));

    private static IEnumerator ShopConsecutivePurchasesFlyFromTheirOwnClicksSteps(IMergeBoardSession session, int emitter)
    {
        // 受控商城：免费 5 次、每次 10 体力、买完上限 29。体力 0 → 10 → 20，第三次买完会到 30，被拒。
        yield return OpenShop("m_btnShop");
        var buy = Find("m_btnBuyShopStamina");
        var origin = Find("m_imgShopStaminaIcon").transform.position;
        var target = Find("m_tfEnergyImg").transform.position;
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        var topBar = Find("m_canvasTopBar").GetComponent<Canvas>();
        var shopCanvas = Find(nameof(MergeShopUI)).GetComponent<Canvas>();
        var texture = RewardFlyTexture(RewardType.Stamina);
        var unsorted = new List<int>();
        bool capTip = false;
        void OnFrame()
        {
            capTip |= TipText() == G.R(Texts.StaminaCap);
            if (FlyingIcons().Length == 0)
                return;
            if (!flyCanvas.overrideSorting)
            {
                unsorted.Add(Time.frameCount);
                return;
            }
            Assert.That(flyCanvas.sortingOrder > topBar.sortingOrder && topBar.sortingOrder > shopCanvas.sortingOrder, Is.True,
                "飞行层在顶栏之上、顶栏在商城之上");
        }

        // 每次点购买后的下一帧记下新出现的图标位置：图标在起点处等错峰再弹出，此时还在起点附近。
        var starts = new Dictionary<int, Vector3>();
        int NoteStarts()
        {
            int added = 0;
            foreach (var icon in FlyingIcons())
            {
                if (starts.ContainsKey(icon.GetInstanceID()))
                    continue;
                starts[icon.GetInstanceID()] = icon.position;
                added++;
            }
            return added;
        }

        var flights = new List<Flight>();
        yield return Click(buy);
        Assert.That(NoteStarts(), Is.EqualTo(4), "第一次购买飞 4 枚");
        yield return new WaitForSeconds(0.2f);
        Assert.That(FlyingIcons().Length, Is.GreaterThan(0), "第二次购买时第一份体力还在飞");
        yield return Click(buy);
        Assert.That(NoteStarts(), Is.EqualTo(4), "第一份还在飞时再买一份，同样飞 4 枚");
        yield return Click(buy);
        Assert.That(NoteStarts(), Is.EqualTo(0), "被拒的那次不飞");
        Assert.That(session.State.Stamina, Is.EqualTo(20), "前两次被接受，第三次买完超过上限被拒");
        yield return TrackFlights(session, flights, OnFrame);
        Assert.That(capTip, Is.True, "第三次提示体力已达上限");
        var icons = flights.Where(flight => flight.Texture == texture).ToArray();
        Assert.That(icons.Length, Is.EqualTo(8), "两次被接受的购买各飞 4 枚");
        foreach (var start in starts.Values)
            Assert.That(Vector3.Distance(start, origin), Is.LessThan(0.15f * Vector3.Distance(origin, target)),
                "从商品图标处起飞");
        int end = icons.Max(flight => flight.LastFrame);
        Assert.That(unsorted.Where(frame => frame < end), Is.Empty, "最后一条飞完之前奖励飞行层一直排在商城之上");
        Assert.That(flyCanvas.overrideSorting, Is.False, "最后一条飞完后回到随棋盘页排序");
        Assert.That(Shown("m_textStamina"), Is.EqualTo("20"));

        // 点一次发射器花掉体力，让直接提交的买体力能被接受。
        yield return CloseShop();
        yield return Tap(emitter);
        yield return Tap(emitter);
        yield return WaitForPresentation(session);
        int stamina = session.State.Stamina;
        Assert.That(stamina + 10, Is.LessThanOrEqualTo(29), "点发射器花掉了体力");
        Assert.That(session.TrySubmit(MergeCommand.BuyStamina(session.Rules.Shop.StaminaProductId), out var rejection) &&
            rejection == MergeRejection.None, Is.True, "直接提交买体力被接受");
        var direct = new List<Flight>();
        yield return TrackFlights(session, direct);
        Assert.That(direct.Where(flight => flight.Texture == texture), Is.Empty, "被拒那次的起飞点没有留下：直接提交的不飞");
        Assert.That(Shown("m_textStamina"), Is.EqualTo((stamina + 10).ToString()), "直接兑现");
    }

    [UnityTest]
    public IEnumerator ShopUsesEachStaminaTierAndStaysOpenOnRejection() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1, new[] { 10, 20, 30 }), 60, ShopStaminaTierSteps));

    private static IEnumerator ShopStaminaTierSteps(IMergeBoardSession session, int emitter)
    {
        yield return OpenShop("m_btnShop");
        int diamond = 60;
        var shop = Find(nameof(MergeShopUI));
        foreach (int price in new[] { 0, 10, 20, 30 })
        {
            Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo(price == 0 ? G.R(Texts.Free) : price.ToString()));
            yield return ClickDetailButton(Find("m_btnBuyShopStamina"));
            diamond -= price;
            Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()));
            Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
        }
        yield return WaitForPresentation(session);
        Assert.That(Shown("m_textStamina"), Is.EqualTo("400"));
        Assert.That(Shown("m_textShopStaminaPrice"), Is.EqualTo("30"), "末档重复");
        var before = session.State;
        yield return ClickDetailButton(Find("m_btnBuyShopStamina"));
        yield return WaitFor(() => TipText() == G.R(Texts.NoDiamond), "钻石不足时保留商城并提示");
        Assert.That(Find(nameof(MergeShopUI)), Is.SameAs(shop));
        Assert.That(session.State, Is.SameAs(before));
        Assert.That(FlyingIcons(), Is.Empty);
        AssertTopBar(session.State);
    }

    /// <summary>切后台不关商城，期间买过一次后回前台显示最新价格；快照恢复（棋盘页收到恢复事件）后商城关闭、顶栏复原。</summary>
    [UnityTest]
    public IEnumerator ShopSurvivesPauseAndClosesOnRestore() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, ShopSurvivesPauseAndClosesOnRestoreSteps));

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
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, ClosingTheBoardWithTheShopOpenLeavesNothingSteps));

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
