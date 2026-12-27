using System.Collections;
using System.Collections.Generic;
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
/// 合成链详情页的订单与商城入口（#214、#234）：订单需求图标与货架格“!”打开详情、需求图标的购物车、货架格订单关系底框、
/// 链卡直购的飞行、“在商城中查看”。在售、直购提交、购物车与底框的判定由 GameClientTests 的 DetailShopCases 覆盖，这里只看界面。
/// 货架用规则覆盖在第 1 天解锁；货架生成时第 0 格取订单缺口棋子（spec #200 第 3 步），所以订单需求棋子必定在售。
/// 正式兜底池就是第 1 天订单的那几颗棋子，这里换成订单表里没有的 6 颗可售棋子，需求不再是缺口后换批就不会再卖它。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 货架第 1 天解锁、钻石 1000 的受控棋盘（见 <see cref="OnShelfBoard"/>），关掉商城回到棋盘，
    /// 以货架第 0 格的棋子（订单栏里的一项需求）执行 <paramref name="steps"/>。
    /// </summary>
    private static IEnumerator OnOrderShelfBoard(System.Func<IMergeBoardSession, int, IEnumerator> steps, bool closeShop = true) =>
        OnShelfBoard(shop => ShelfShop(shop, 1, fallbackPool: NonOrderPool()),
            (session, emitter) => OrderShelfSteps(session, steps, closeShop));

    /// <summary>订单表里没有出现过的可售棋子，按 ID 取 6 颗。</summary>
    private static int[] NonOrderPool()
    {
        var ordered = TbMergeOrderConfig.DataList.SelectMany(order => order.Requirements).Select(need => need.PieceId).ToHashSet();
        return TbMergePieceConfig.DataList.Where(piece => piece.ShopDiamondPrice > 0 && !ordered.Contains(piece.Id))
            .OrderBy(piece => piece.Id).Select(piece => piece.Id).Take(MergeShopSettings.ShelfSlots).ToArray();
    }

    private static IEnumerator OrderShelfSteps(IMergeBoardSession session, System.Func<IMergeBoardSession, int, IEnumerator> steps,
        bool closeShop)
    {
        int piece = session.State.ShelfPieces[0];
        Assert.That(OrderPieces(session), Does.Contain(piece), "货架第 0 格是订单需求棋子");
        if (closeShop)
            yield return CloseShop();
        yield return steps(session, piece);
    }

    /// <summary>订单栏里在场订单的全部需求棋子。</summary>
    private static HashSet<int> OrderPieces(IMergeBoardSession session)
    {
        var state = session.State;
        var orderIds = session.Rules.Days[state.Day - 1].OrderIds;
        return MergeOrders.Active(session.Rules, state)
            .SelectMany(index => MergeOrders.Needs(session.Rules, state, orderIds[index]).Select(need => need.PieceId)).ToHashSet();
    }

    /// <summary>订单栏里要 <paramref name="piece"/> 的第一项需求（<c>m_itemRequirementN</c>）及其需要的数量。</summary>
    private static (GameObject Item, int Need) OrderRequirement(IMergeBoardSession session, int piece)
    {
        var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
        foreach (var card in OrderCards())
        {
            var needs = MergeOrders.Needs(session.Rules, session.State, orderIds[int.Parse(card.name.Substring("MergeOrder".Length))]);
            for (int i = 0; i < needs.Count; i++)
            {
                if (needs[i].PieceId == piece)
                    return (OrderSlots(card.gameObject, "m_itemRequirement")[i], needs[i].Count);
            }
        }
        Assert.Fail($"订单栏里没有要 {piece} 的需求");
        return default;
    }

    private static bool ShopBadgeShown(IMergeBoardSession session, int piece) =>
        Find(OrderRequirement(session, piece).Item, "m_goShopBadge").activeSelf;

    private static bool CheckShown(IMergeBoardSession session, int piece) =>
        Find(OrderRequirement(session, piece).Item, "m_goCheck").activeSelf;

    /// <summary>点订单卡上 <paramref name="piece"/> 的需求图标，等详情页开窗动画播完。</summary>
    private static IEnumerator OpenDetailFromOrder(IMergeBoardSession session, int piece)
    {
        yield return ClickDetailButton(Find(OrderRequirement(session, piece).Item, "m_btnIcon"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "点需求图标打开详情页、开窗动画播完");
        AssertDetailSafeArea();
    }

    private static IEnumerator OpenDetailFromShelf(int slot)
    {
        yield return ClickDetailButton(Find(ShelfSlot(slot), "m_btnShelfInfo"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "从货架进入详情、开窗动画播完");
        AssertDetailSafeArea();
    }

    /// <summary>详情页里 <paramref name="piece"/> 的链卡。</summary>
    internal static GameObject ChainCard(int piece) => DetailCards("m_gridDetailChain").Single(card =>
        Find(card, "m_btnDetailCard").GetComponent<Image>().sprite.name == TbMergePieceConfig.DataMap[piece].Icon);

    /// <summary>
    /// 点订单需求图标打开的是需求棋子；从栈底关回棋盘时，棋盘上需求棋子来源链的发射器被提示。
    /// 来源发射器（来源链里等级最低的发射器）用 GM 放到空格上。回到棋盘后从货架打开同一颗棋子并直购。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailOpensFromAnOrderRequirement() => Run(OnOrderShelfBoard(DetailOpensFromAnOrderRequirementSteps));

    private static IEnumerator DetailOpensFromAnOrderRequirementSteps(IMergeBoardSession session, int piece)
    {
        int sourceChain = TbMergePieceConfig.DataMap[piece].SourceChainId;
        Assert.That(sourceChain, Is.Not.Zero, $"需求棋子 {piece} 有生产来源链");
        int emitter = session.Rules.Pieces.Values.Where(item => item.ChainId == sourceChain && item.Kind == PieceKind.Emitter)
            .OrderBy(item => item.Level).First().Id;
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, emitter, 0), out var put) &&
            put == MergeRejection.None, Is.True, "GM 把来源发射器放到空格上");
        yield return WaitForPresentation(session);
        int cell = Enumerable.Range(0, session.State.Cells.Count).First(index =>
            session.State.Cells[index] == emitter && session.State.States[index] == CellState.Normal);

        yield return OpenDetailFromOrder(session, piece);
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)), "打开的是需求棋子");
        yield return CaptureSettled("detail-from-order");
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        var levels = DetailCards("m_gridDetailChain");
        Assert.That(levels, Has.Length.GreaterThan(1), "来源链有多个等级");
        var another = levels.First(card => !Find(card, "m_imgDetailCardSelected").activeSelf);
        yield return ClickDetailButton(Find(another, "m_btnDetailCard"));
        Assert.That(Find(another, "m_imgDetailCardSelected").activeInHierarchy, Is.True, "切换来源等级");
        yield return CaptureSettled("detail-order-source-level");
        yield return CloseDetailOnce();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)), "切级不叠层，返回原订单需求");
        yield return CloseDetailOnce();
        yield return AssertHinted(new[] { cell }, new int[0], "detail-order-source-hint");
        yield return WaitDetailClosed("关回棋盘");

        yield return OpenShop("m_btnShop");
        yield return WaitForShelf(session);
        int price = int.Parse(SlotText(0, "m_textShelfPrice"));
        int diamond = session.State.Diamond;
        int before = DepotCount();
        yield return OpenDetailFromShelf(0);
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)), "仍是订单需求棋子");
        Assert.That(Exists("m_btnDetailGoShop"), Is.False, "货架入口不沿用订单的跳转按钮");
        yield return CaptureSettled("detail-order-reopened-from-shelf");
        yield return ClickDetailButton(Find(ChainCard(piece), "m_btnDetailCardBuy"));
        yield return WaitForPresentation(session);
        Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - price).ToString()), "按货架价扣钻");
        Assert.That(session.State.ShelfRemaining[0], Is.Zero, "买完最后一件");
        Assert.That(DepotCount(), Is.EqualTo(before + 1), "落地后入仓");
        Assert.That(session.State.RewardDepot.Last(), Is.EqualTo(piece));
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("货架入口只关一次即回到商城");
        yield return WaitForShelf(session);
        yield return CaptureSettled("detail-order-purchased");

        // 订单可交付时交付按钮压在需求图标下沿：点需求图标中心仍打开详情，不被交付按钮抢走。先关掉商城露出订单栏。
        yield return CloseShop();
        var order = session.Rules.Days[session.State.Day - 1].OrderIds.Select((id, index) => (Order: session.Rules.Orders[id], Index: index))
            .First(entry => !session.State.OrderDone[entry.Index] && entry.Order.Requirements.Any(need => need.PieceId == piece)).Order;
        PutOrderPieces(session, order);
        yield return WaitForPresentation(session);
        var requirement = OrderRequirement(session, piece).Item;
        var deliver = Find(OrderCards().Single(card => requirement.transform.IsChildOf(card)).gameObject, "m_btnDeliver");
        yield return WaitFor(() => deliver.activeInHierarchy, "订单可交付，交付按钮出现");
        yield return OpenDetailFromOrder(session, piece);
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)), "可交付时点需求图标中心打开的仍是需求棋子");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭可交付订单的需求详情");
    }

    /// <summary>商城货架格的“!”打开这一格棋子的详情页，叠在商城与顶栏之上，没有“在商城中查看”；关掉后商城还在。</summary>
    [UnityTest]
    public IEnumerator DetailOpensFromAShelfSlot() => Run(OnOrderShelfBoard(DetailOpensFromAShelfSlotSteps, closeShop: false));

    private static IEnumerator DetailOpensFromAShelfSlotSteps(IMergeBoardSession session, int piece)
    {
        const int slot = 2;
        int shelfPiece = session.State.ShelfPieces[slot];
        yield return OpenDetailFromShelf(slot);
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(shelfPiece)), "打开的是这一格的棋子");
        Assert.That(Exists("m_btnDetailGoShop"), Is.False, "从商城进来没有“在商城中查看”");
        int detail = Find(nameof(MergePieceDetailUI)).GetComponent<Canvas>().sortingOrder;
        Assert.That(detail, Is.GreaterThan(Find(nameof(MergeShopUI)).GetComponent<Canvas>().sortingOrder)
            .And.GreaterThan(Find("m_canvasTopBar").GetComponent<Canvas>().sortingOrder), "详情页叠在商城和顶栏之上");
        yield return CaptureSettled("detail-from-shelf");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关掉详情页");
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "商城还在");
    }

    /// <summary>
    /// 订单需求棋子还缺且在售时，需求图标右下显示购物车：买到售罄后消失；付费换批（棋子仍缺，再次上架）后出现；
    /// GM 放够这一项需求后购物车隐藏：整单仍缺别的需求时这一项显示小勾，整单已齐（可交付）时小勾也隐藏。截图：购物车、需求已够的订单。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRequirementShowsTheShopBadgeWhenOnTheShelf() =>
        Run(OnOrderShelfBoard(OrderRequirementShowsTheShopBadgeWhenOnTheShelfSteps));

    private static IEnumerator OrderRequirementShowsTheShopBadgeWhenOnTheShelfSteps(IMergeBoardSession session, int piece)
    {
        void Submit(MergeCommand command, string expected) =>
            Assert.That(session.TrySubmit(command, out var rejection) && rejection == MergeRejection.None, Is.True, expected);

        yield return WaitForIcons(session);
        Assert.That(ShopBadgeShown(session, piece), Is.True, "在售且未够时显示购物车");
        Assert.That(CheckShown(session, piece), Is.False, "未够时没有小勾");
        yield return CaptureSettled("order-shop-badge");

        // 受控限购：第 0 格限购 1，买一次即售罄。
        Submit(MergeCommand.BuyShelfPiece(session.State.ShelfRevision, 0), "买下第 0 格");
        yield return WaitForPresentation(session);
        Assert.That(MergeGame.TryFindShelfSale(session.Rules, session.State, piece, out _), Is.False, "售罄");
        Assert.That(ShopBadgeShown(session, piece), Is.False, "买完购物车消失");

        // 当天有几张订单时第 0 格在几个缺口里随机取：付费换批到它再上架为止（同来源取图的做法）。
        bool OnSale() => MergeGame.TryFindShelfSale(session.Rules, session.State, piece, out _);
        IEnumerator RefreshUntil(bool onSale, string expected)
        {
            for (int i = 0; i < 8 && (i == 0 || OnSale() != onSale); i++)
                Submit(MergeCommand.RefreshShelf(session.State.ShelfRevision), "付费换批");
            yield return WaitForPresentation(session);
            var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
            Assert.That(OnSale(), Is.EqualTo(onSale), $"{expected}：棋子 {piece}，货架 [{string.Join(",", session.State.ShelfPieces)}]，" +
                $"订单 [{string.Join("; ", orderIds.Select(id => string.Join(",", session.Rules.Orders[id].Requirements.Select(need => $"{need.PieceId}×{need.Count}"))))}]，" +
                $"兜底池 [{string.Join(",", session.Rules.Shop.Shelf.FallbackPool)}]");
        }

        yield return RefreshUntil(true, "仍是缺口，换批后再次上架");
        Assert.That(ShopBadgeShown(session, piece), Is.True, "再次在售时显示");

        var (_, need) = OrderRequirement(session, piece);
        for (int i = 0; i < need; i++)
            Submit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, piece, 0), "GM 把需求棋子放到空格上");
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        Assert.That(ShopBadgeShown(session, piece), Is.False, "需求已够时购物车隐藏");
        var item = OrderRequirement(session, piece).Item;
        var card = OrderCards().Single(cardRoot => item.transform.IsChildOf(cardRoot));
        var order = session.Rules.Orders[session.Rules.Days[session.State.Day - 1].OrderIds[int.Parse(card.name.Substring("MergeOrder".Length))]];
        Assert.That(CheckShown(session, piece), Is.EqualTo(order.Requirements.Count > 1), "整单未齐时已够项显示小勾，整单已齐时隐藏");
        yield return CaptureSettled("order-shop-badge-enough");
    }

    /// <summary>卖订单需求棋子的货架格显示订单关系底框，其余格不显示。截图：带底框的货架。</summary>
    [UnityTest]
    public IEnumerator ShelfSlotShowsTheOrderFrame() => Run(OnOrderShelfBoard(ShelfSlotShowsTheOrderFrameSteps, closeShop: false));

    private static IEnumerator ShelfSlotShowsTheOrderFrameSteps(IMergeBoardSession session, int piece)
    {
        var needed = OrderPieces(session);
        var framed = Enumerable.Range(0, MergeShopSettings.ShelfSlots)
            .Select(slot => Find(ShelfSlot(slot), "m_goShelfOrderFrame").activeSelf).ToArray();
        Assert.That(framed, Is.EqualTo(session.State.ShelfPieces.Select(needed.Contains).ToArray()),
            "底框只在卖订单需求棋子的格子上");
        Assert.That(framed.Contains(true) && framed.Contains(false), Is.True, "受控货架里两种格子都有");
        Assert.That(Find(ShelfSlot(0), "m_goShelfOrderFrame").GetComponent<Image>().sprite.name, Is.EqualTo("cp_s_lattice3"),
            "底框用来源订单缺口项的 cp_s_lattice3");
        yield return CaptureSettled("shelf-order-frame");
    }

    /// <summary>
    /// 链卡在售时显示购买按钮与当前价；点购买钻石立即扣减，链卡图标克隆一份在奖励飞行层（排在详情页之上）飞向临时奖励仓入口，
    /// 落地前仓角标不变、落地后加一；限购 1 的那格买完后剩余为 0，购买按钮在落地后才消失。
    /// 声道空闲时记录这次成功点击加飞行中售罄连点的音效：1100037 两次、1100040 一次（与连点同帧）、1100039 在落地时一次，之后不补播。
    /// 截图：带购买按钮的链卡、直购连拍、落地后。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailBuyFliesToTheDepot() => Run(OnOrderShelfBoard(DetailBuyFliesToTheDepotSteps));

    private static IEnumerator DetailBuyFliesToTheDepotSteps(IMergeBoardSession session, int piece)
    {
        using var log = new FeedbackLog();
        yield return OpenDetailFromOrder(session, piece);
        yield return BuyLastDetailPiece(session, piece, "detail-buy", log: log);
        yield return CaptureSettled("detail-buy-landed");
    }

    /// <summary>
    /// 从商城直购后棋子还在飞时按返回键：详情播关闭动画；动画中再按一次不起作用，商城还开着；棋子照常落进临时奖励仓。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailBackKeyDuringTheBuyFlight() =>
        Run(OnOrderShelfBoard(DetailBackKeyDuringTheBuyFlightSteps, closeShop: false));

    private static IEnumerator DetailBackKeyDuringTheBuyFlightSteps(IMergeBoardSession session, int piece)
    {
        yield return OpenDetailFromShelf(0);
        int before = DepotCount();
        // 放慢：两次按键都落在飞行和关闭动画里。
        yield return AtTimeScale(REWARD_FLY_TIME_SCALE, BuyAndLeave());

        IEnumerator BuyAndLeave()
        {
            yield return ClickDetailButton(Find(ChainCard(piece), "m_btnDetailCardBuy"));
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1), "棋子在飞");
            yield return PressBoardEscape();
            Assert.That(DetailAnimating(), Is.True, "返回键让详情播关闭动画");
            yield return PressBoardEscape();
            Assert.That(DetailAnimating(), Is.True, "第二次按键落在关闭动画里");
            Assert.That(Exists(nameof(MergeShopUI)), Is.True, "关闭动画中再按不关商城");
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1), "关详情不中断飞行");
            Assert.That(DepotCount(), Is.EqualTo(before), "还没落地");
        }

        yield return WaitDetailClosed("详情关闭");
        yield return WaitForPresentation(session);
        Assert.That(session.State.RewardDepot.Last(), Is.EqualTo(piece), "棋子进临时奖励仓");
        Assert.That(DepotCount(), Is.EqualTo(before + 1), "落地后仓角标加一");
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "商城还开着");
    }

    /// <summary>
    /// 订单、信息栏、商城、今日进度四种入口：来源层按一次返回键退回原来的棋子，底层按一次只关详情，回到打开它的地方。
    /// 订单和信息栏回棋盘时照样提示来源发射器；商城列表位置不变，再按一次才关商城；进度弹窗同样再按一次才关。
    /// 用短屏，货架能滚动。背包入口由 <see cref="BackpackDetailReturnsLayerByLayer"/> 覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailBackKeyReturnsOneLayerFromEveryEntry() =>
        Run(OnShortShopScreen(target => OnProgressPopupBoard(WithOrderPieceRewards, session => DetailBackKeySteps(session, target),
            shop => ShelfShop(shop, 1, fallbackPool: NonOrderPool()))));

    private static IEnumerator DetailBackKeySteps(IMergeBoardSession session, RenderTexture target)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "货架生成");
        yield return WaitForPresentation(session);
        int piece = session.State.ShelfPieces[0];
        int sourceChain = TbMergePieceConfig.DataMap[piece].SourceChainId;
        int emitter = session.Rules.Pieces.Values.Where(item => item.ChainId == sourceChain && item.Kind == PieceKind.Emitter)
            .OrderBy(item => item.Level).First().Id;
        yield return PutPiece(emitter);
        int emitterCell = CellOf(emitter);

        yield return OpenDetailFromOrder(session, piece);
        yield return BackToTheBottomLayer(piece, "订单");
        yield return PressBoardEscape();
        yield return AssertHinted(new[] { emitterCell }, new int[0], "detail-back-order-hint");
        yield return AssertBackOnBoard("订单");
        yield return Shot("订单", "3-详情关闭");

        yield return PutPiece(piece);
        yield return OpenDetailFromInfoBar(CellOf(piece));
        yield return BackToTheBottomLayer(piece, "信息栏");
        yield return PressBoardEscape();
        yield return AssertHinted(new[] { emitterCell }, new int[0], "detail-back-info-hint");
        yield return AssertBackOnBoard("信息栏");
        yield return Shot("信息栏", "3-详情关闭");

        yield return OpenShop("m_btnShop");
        yield return WaitForShelf(session);
        var scroll = Find("m_scrollShop").GetComponent<ScrollRect>();
        SwipeBag(Find(ShelfSlot(0), "m_btnBuyShelf"), 500);
        yield return null;
        const int slot = 5;
        yield return OpenDetailFromShelf(slot);
        float offset = scroll.content.anchoredPosition.y;
        Assert.That(offset, Is.GreaterThan(0), "货架滚动过");
        yield return BackToTheBottomLayer(session.State.ShelfPieces[slot], "商城");
        yield return PressBoardEscape();
        yield return WaitDetailClosed("商城：底层按一次关详情");
        yield return Shot("商城", "3-详情关闭");
        Assert.That(Exists(nameof(MergeShopUI)), Is.True, "商城还在");
        Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(offset).Within(1), "商城列表位置不变");
        yield return PressBoardEscape();
        yield return WaitFor(() => !Exists(nameof(MergeShopUI)), "再按一次关商城", 3);
        yield return AssertBackOnBoard("商城");

        int reward = session.Rules.Days[0].Rewards.ToList().FindIndex(item => item.PieceId == piece);
        yield return ClickDetailButton(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        yield return ClickDetailButton(Find(ProgressRewardItems()[reward], "m_btnRewardDetail"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "从今日进度打开详情页、开窗动画播完");
        yield return BackToTheBottomLayer(piece, "今日进度");
        yield return PressBoardEscape();
        yield return WaitDetailClosed("今日进度：底层按一次关详情");
        yield return Shot("今日进度", "3-详情关闭");
        Assert.That(Exists(nameof(MergeProgressPopupUI)), Is.True, "进度弹窗还在");
        yield return PressBoardEscape();
        yield return WaitFor(() => !Exists(nameof(MergeProgressPopupUI)), "再按一次关进度弹窗", 3);
        yield return AssertBackOnBoard("今日进度");

        IEnumerator PutPiece(int id)
        {
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, id, 0), out var put) &&
                put == MergeRejection.None, Is.True, $"GM 把 {id} 放到空格上");
            yield return WaitForPresentation(session);
        }

        int CellOf(int id) => Enumerable.Range(0, session.State.Cells.Count).First(index =>
            session.State.Cells[index] == id && session.State.States[index] == CellState.Normal);

        // 只在取图时拍，平时一帧也不等。
        IEnumerator Shot(string entry, string stage)
        {
            if (Shooting)
                yield return CaptureTarget(target, $"detail-back-{entry}-{stage}");
        }

        // 详情开着、停在 bottom：点来源发射器压一层，按一次返回键退回 bottom，详情不关。
        IEnumerator BackToTheBottomLayer(int bottom, string entry)
        {
            Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(bottom)), $"{entry}：打开的棋子");
            yield return ClickDetailButton(Find("m_btnDetailSource"));
            Assert.That(Shown("m_textDetailName"), Is.Not.EqualTo(PieceName(bottom)), $"{entry}：进入来源层");
            yield return Shot(entry, "1-来源层");
            yield return PressBoardEscape();
            Assert.That(DetailShown() && !DetailAnimating(), Is.True, $"{entry}：来源层按一次不关详情");
            Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(bottom)), $"{entry}：退回上一颗棋子");
            yield return Shot(entry, "2-按一次返回键");
        }

        static IEnumerator AssertBackOnBoard(string entry)
        {
            yield return WaitDetailClosed($"{entry}：详情关闭");
            Assert.That(GameModule.UIModule.ContainsWindow<GmMergeBoardUI>(), Is.True, $"{entry}：棋盘还在");
        }
    }

    /// <summary>从订单进入：买走同链最后一件后的画面，见 <see cref="BuyLastChainSale"/>。</summary>
    [UnityTest]
    public IEnumerator OrderShopHidesNavigationWhileTheLastPieceFlies() =>
        Run(OnPointerBoard(OrderLastChainSale, ArrangeLastChainSale));

    /// <summary>从背包进入：同 <see cref="OrderShopHidesNavigationWhileTheLastPieceFlies"/>，之后仍能退回背包。</summary>
    [UnityTest]
    public IEnumerator BackpackShopHidesNavigationWhileTheLastPieceFlies() =>
        Run(OnPointerBoard(BackpackLastChainSale, ArrangeLastChainSale));

    // 只缺一种产品，选该链最低在售等级，其余货架格用别的链补齐。
    private static void ArrangeLastChainSale(MergeRules production, MergeRuleSources tables)
    {
        var products = production.Pieces.Values.Where(p => p.Kind == PieceKind.Product && p.ShelfSellable)
            .OrderBy(p => p.Level).ThenBy(p => p.Id).ToArray();
        var product = products.First();
        var pool = products.Where(p => p.ChainId != product.ChainId).Take(MergeShopSettings.ShelfSlots)
            .Select(p => p.Id).ToArray();
        tables.Shop = ShelfShop(production.Shop, 1, fallbackPool: pool);
        tables.Orders = new[] { new MergeOrder(1, new[] { new PieceCount(product.Id, 1) },
            System.Array.Empty<RewardEntry>()) };
        tables.Days = new[] { new MergeDay(1, System.Array.Empty<RewardEntry>(), new[] { 1 }) };
        tables.Settings = BagSettings(production.Settings, 1, 1, product.ShopDiamondPrice);
        tables.BackpackExpansions = System.Array.Empty<MergeBackpackExpansion>();
        ArrangeCells(production, tables, _ => (0, CellState.Empty));
    }

    private static IEnumerator OrderLastChainSale(IMergeBoardSession session)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批货架已生成");
        int piece = session.State.ShelfPieces[0];
        yield return OpenDetailFromOrder(session, piece);
        yield return BuyLastChainSale(session, piece, "order-last-sale");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("仍能正常退回棋盘");
    }

    private static IEnumerator BackpackLastChainSale(IMergeBoardSession session)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批货架已生成");
        int piece = session.State.ShelfPieces[0];
        yield return StoreAndInspect(session, piece);
        yield return BuyLastChainSale(session, piece, "bag-last-sale");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("仍能正常退回背包");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    /// <summary>
    /// 详情开着时买走同链最后一件：飞行中商城入口已消失，购买按钮和面板的屏幕位置不变，在原位置再点提示已售罄；
    /// 落地后购买按钮消失、面板收缩。截图：购买前、飞行中、落地后。
    /// </summary>
    private static IEnumerator BuyLastChainSale(IMergeBoardSession session, int piece, string prefix)
    {
        Assert.That(Exists("m_btnDetailGoShop"), Is.True, "购买前显示商城入口");
        yield return CaptureSettled($"{prefix}-1-before");
        var buy = Find(ChainCard(piece), "m_btnDetailCardBuy");
        var panel = Find("m_imgDetailPanel");
        var camera = panel.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Rect buyRect = ScreenRect(buy, camera), panelRect = ScreenRect(panel, camera);
        yield return AtTimeScale(REWARD_FLY_TIME_SCALE, BuyTwice());

        IEnumerator BuyTwice()
        {
            yield return ClickDetailButton(buy);
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1));
            Assert.That(buy.activeInHierarchy, Is.True, "飞行中暂留直购按钮");
            Assert.That(Exists("m_btnDetailGoShop"), Is.False, "同链售罄立即隐藏商城入口");
            AssertSameRect(ScreenRect(buy, camera), buyRect, "飞行中购买按钮留在原位");
            AssertSameRect(ScreenRect(panel, camera), panelRect, "飞行中面板不收缩");

            var hit = RaycastTop(buyRect.center);
            Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit), Is.EqualTo(buy), $"原位置命中 {hit.name}");
            yield return ClickDetailButton(buy);
            yield return WaitForTip(TEXT_SOLD_OUT,"原位置再点提示已售罄");
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1), "再点不起飞，第一件仍在飞");
            if (Shooting)
                yield return Capture($"{prefix}-2-flying");
        }

        yield return WaitForPresentation(session);
        Assert.That(buy.activeInHierarchy, Is.False, "落地后移除直购按钮");
        Assert.That(Exists("m_btnDetailGoShop"), Is.False, "落地后没有商城入口");
        Assert.That(ScreenRect(panel, camera).height, Is.LessThan(panelRect.height - 1f), "落地后面板收缩");
        yield return CaptureSettled($"{prefix}-3-landed");
    }

    private static void AssertSameRect(Rect actual, Rect expected, string what)
    {
        Assert.That(Vector2.Distance(actual.min, expected.min), Is.LessThan(1e-3f), $"{what}：{actual} 应为 {expected}");
        Assert.That(Vector2.Distance(actual.max, expected.max), Is.LessThan(1e-3f), $"{what}：{actual} 应为 {expected}");
    }

    [UnityTest]
    public IEnumerator BackpackShopBuysTheLastPieceWithAFullBag() => Run(OnOrderShelfBoard(BuyWithFullBag));

    private static IEnumerator BuyWithFullBag(IMergeBoardSession session, int piece)
    {
        yield return StoreAndInspect(session, piece);
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        for (int i = session.State.Backpack.Count; i < session.State.BackpackCapacity; i++)
        {
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var put) &&
                put == MergeRejection.None, Is.True);
            Assert.That(session.TrySubmit(MergeCommand.StoreToBag(cell), out var stored) &&
                stored == MergeRejection.None, Is.True);
        }
        yield return WaitForPresentation(session);
        Assert.That(session.State.Backpack.Count, Is.EqualTo(session.State.BackpackCapacity));
        var before = session.State;
        var bag = Find(nameof(MergeBackpackUI)).GetComponent<Canvas>();
        yield return BuyLastDetailPiece(session, piece, "bag-buy", bag);
        Assert.That(session.State.Backpack, Is.EqualTo(before.Backpack));
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot.Append(piece)));
        Assert.That(session.State.ShelfRemaining[0], Is.EqualTo(before.ShelfRemaining[0] - 1));
        yield return CaptureSettled("bag-buy-landed");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("返回满包");
        AssertBag(session);
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    /// <summary>
    /// 直购限购 1 的最后一件并在飞行中再点一次。给了 <paramref name="log"/> 时先等非循环音效都播完（界面音效声道空闲），
    /// 再核对两次点击与落地的音效时点（见 <see cref="AssertSoldOutTapSounds"/>）。
    /// </summary>
    private static IEnumerator BuyLastDetailPiece(IMergeBoardSession session, int piece, string prefix, Canvas bag = null,
        FeedbackLog log = null)
    {
        var card = ChainCard(piece);
        var buy = Find(card, "m_btnDetailCardBuy");
        int price = MergeGame.ShelfSlotPrice(session.Rules, session.State, 0).Price;
        Assert.That(buy.activeInHierarchy, Is.True, "在售的链卡显示购买按钮");
        var shelf = session.State.ShelfPieces.ToList();
        var cards = DetailCards("m_gridDetailChain");
        var chain = session.Rules.Pieces.Values.Where(p => p.ChainId == session.Rules.Pieces[piece].ChainId)
            .OrderBy(p => p.Level).ThenBy(p => p.Id).ToArray();
        Assert.That(cards, Has.Length.EqualTo(chain.Length), "每级一张链卡");
        for (int i = 0; i < cards.Length; i++)
        {
            var item = cards[i];
            string cardIcon = EnabledGraphic<Image>(Find(item, "m_btnDetailCard")).sprite.name;
            Assert.That(cardIcon, Is.EqualTo(TbMergePieceConfig.DataMap[chain[i].Id].Icon), $"链卡 {i}");
            int slot = shelf.IndexOf(chain[i].Id);
            bool onSale = slot >= 0 && session.State.ShelfRemaining[slot] > 0;
            Assert.That(Find(item, "m_btnDetailCardBuy").activeInHierarchy, Is.EqualTo(onSale), $"链卡 {cardIcon} 单独判断在售");
            Assert.That(Find(item, "m_textDetailCardPrice").GetComponent<Text>().isActiveAndEnabled, Is.EqualTo(onSale));
            if (onSale)
                Assert.That(Find(item, "m_textDetailCardPrice").GetComponent<Text>().text,
                    Is.EqualTo(MergeGame.ShelfSlotPrice(session.Rules, session.State, slot).Price.ToString()), cardIcon);
        }
        yield return CaptureSettled($"{prefix}-button");
        if (log != null)
            yield return WaitFor(() => Object.FindObjectsOfType<AudioSource>().All(source => !source.isPlaying || source.loop),
                "商城开关与开窗等非循环音效都播完，界面音效声道空闲", 5);
        int soundMark = log?.AllSounds.Count ?? 0;
        var played = new HashSet<int>();

        int diamond = int.Parse(Shown("m_textDiamond"));
        int depotBefore = DepotCount();
        string icon = TbMergePieceConfig.DataMap[piece].Icon;
        var origin = (RectTransform)Find(card, "m_btnDetailCard").transform;
        var originCenter = origin.TransformPoint(origin.rect.center);
        var flyCanvas = Find("m_tfRewardFly").GetComponent<Canvas>();
        var detailCanvas = Find(nameof(MergePieceDetailUI)).GetComponent<Canvas>();
        var depots = new List<(int Frame, int Count, bool Buy, bool Above)>();
        Vector3 depot = default;
        var flights = new List<Flight>();
        bool rejected = false;
        yield return AtTimeScale(REWARD_FLY_TIME_SCALE, BuyAndTrack());

        IEnumerator BuyAndTrack()
        {
            yield return ClickDetailButton(buy);
            Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - price).ToString()), "钻石立即扣减");
            Assert.That(FlyingIcons(), Has.Length.EqualTo(1), "第一件还在飞行");
            yield return ClickDetailButton(buy);
            Assert.That(Shown("m_textDiamond"), Is.EqualTo((diamond - price).ToString()), "最后一件连点只扣一次");
            yield return TrackFlights(session, flights, () =>
            {
                rejected |= TipText() == G.R(TEXT_SOLD_OUT);
                depots.Add((Time.frameCount, DepotCount(), buy.activeInHierarchy,
                    flyCanvas.overrideSorting && flyCanvas.sortingOrder > detailCanvas.sortingOrder &&
                    (bag == null || flyCanvas.sortingOrder > bag.sortingOrder)));
                if (Exists("MergeRewardDepot"))
                    depot = Find(Find("MergeRewardDepot"), "m_imgDepotTop").transform.position;
                if (log != null)
                    played.UnionWith(s_buySounds.Where(PlayingClip));
            }, new Burst($"{prefix}-fly", bag == null ? 8 : 12, 0.4f, () => FlyingIcons().Length > 0));
        }

        Assert.That(rejected, Is.True, "落地前再点提示售罄");
        var flight = flights.Single();
        Assert.That(flight.Layer, Is.EqualTo("m_tfRewardFly"));
        Assert.That(flight.Icon, Is.EqualTo(icon), "飞的是链卡上的棋子图标");
        // 落地时先兑现仓角标并恢复排序，Destroy 的图标到帧末才消失，不能用对象是否仍在判断飞行期。
        Assert.That(depots.Where(item => item.Count == depotBefore).Select(item => item.Above),
            Is.Not.Empty.And.All.True, "落地前每帧奖励飞行层都在详情页之上");
        var camera = detailCanvas.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Vector2 ScreenOf(Vector3 world) => RectTransformUtility.WorldToScreenPoint(camera, world);
        Assert.That(Vector2.Distance(ScreenOf(flight.Start), ScreenOf(originCenter)), Is.LessThan(1f), "从链卡图标中心起飞");
        Assert.That(Vector2.Distance(ScreenOf(flight.Last), ScreenOf(depot)), Is.LessThanOrEqualTo(SOURCE_LAYOUT_TOLERANCE),
            "落在临时奖励仓入口");
        Assert.That(depots.Where(item => item.Frame < flight.LastFrame).Select(item => item.Count),
            Is.Not.Empty.And.All.EqualTo(depotBefore), "落地前仓角标不变");
        Assert.That(depots.Where(item => item.Frame > flight.LastFrame).Select(item => item.Count),
            Is.Not.Empty.And.All.EqualTo(depotBefore + 1), "落地后仓角标加一");
        Assert.That(depots.Where(item => item.Frame < flight.LastFrame).Select(item => item.Buy),
            Is.Not.Empty.And.All.True, "落地前购买按钮还在");
        Assert.That(depots.Where(item => item.Frame > flight.LastFrame).Select(item => item.Buy),
            Is.Not.Empty.And.All.False, "剩余为 0：落地后购买按钮消失");
        Assert.That(session.State.RewardDepot.Last(), Is.EqualTo(piece), "棋子进临时奖励仓");
        Assert.That(DetailShown(), Is.True, "买完详情页不关");
        Assert.That(flyCanvas.overrideSorting, Is.False, "飞完回到随棋盘页排序");
        if (log == null)
            yield break;
        var landing = (After: depots.Where(item => item.Count == depotBefore).Max(item => item.Frame),
            Until: depots.Where(item => item.Count == depotBefore + 1).Min(item => item.Frame));
        yield return AssertSoldOutTapSounds(log, soundMark, played, landing);
    }

    /// <summary>直购点击、不可购买与到账三条音效。</summary>
    private static readonly int[] s_buySounds = { MergeSounds.BuyClick, MergeSounds.CannotBuy, SOUND_SHELF_ARRIVE };

    /// <summary>
    /// 自 <paramref name="mark"/> 起：首购点击 1100037、飞行中售罄连点同帧 1100037 与 1100040、落地帧（仓角标变化的那一帧，
    /// 在 <paramref name="landing"/> 的最后未变帧与首个已变帧之间）1100039，都是界面音效的发起，并都实际起播；再等 1 秒不补播。
    /// </summary>
    private static IEnumerator AssertSoldOutTapSounds(FeedbackLog log, int mark, HashSet<int> played, (int After, int Until) landing)
    {
        MergeSoundRecord[] Records() => log.AllSounds.Skip(mark).Where(item => s_buySounds.Contains(item.SoundId)).ToArray();
        yield return WaitFor(() => played.Contains(SOUND_SHELF_ARRIVE) || PlayingClip(SOUND_SHELF_ARRIVE), "到账音效实际起播", 3);
        var records = Records();
        Debug.Log($"[DetailBuySounds] landing={landing} played=[{string.Join(",", played)}]\n{string.Join("\n", records)}");
        Assert.That(records.Select(item => item.SoundId), Is.EqualTo(new[]
            { MergeSounds.BuyClick, MergeSounds.BuyClick, MergeSounds.CannotBuy, SOUND_SHELF_ARRIVE }),
            "成功点击加售罄连点：1100037 两次、1100040 一次，落地 1100039 一次");
        Assert.That(records.Select(item => (item.Cause, item.Outcome)),
            Is.All.EqualTo((MergeSoundCause.Window, MergeSoundOutcome.Requested)), "都是界面音效的发起");
        Assert.That(records[1].Frame, Is.GreaterThan(records[0].Frame), "连点在首购之后的帧");
        Assert.That(records[2].Frame, Is.EqualTo(records[1].Frame), "售罄连点的不可购买与点击同帧");
        Assert.That(records[3].Frame, Is.InRange(landing.After, landing.Until).And.GreaterThan(records[2].Frame),
            "到账音效在落地帧发起");
        Assert.That(played, Is.SupersetOf(new[] { MergeSounds.BuyClick, MergeSounds.CannotBuy }), "点击与不可购买都实际起播");
        yield return new WaitForSecondsRealtime(1f);
        Assert.That(Records(), Has.Length.EqualTo(records.Length), "过期回调不补播");
    }

    /// <summary>货架进入，用受控限购两件的格子连续直购。每次按当前价扣钻，落地后返回同一批货架。</summary>
    [UnityTest]
    public IEnumerator DetailBuysBothPiecesFromTheShelf() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), DetailBuysBothPiecesFromTheShelfSteps));

    private static IEnumerator DetailBuysBothPiecesFromTheShelfSteps(IMergeBoardSession session, int emitter)
    {
        int slot = System.Array.IndexOf(s_shelfLimits, 2);
        int piece = session.State.ShelfPieces[slot];
        int diamond = session.State.Diamond;
        int before = DepotCount();
        int firstPrice = int.Parse(SlotText(slot, "m_textShelfPrice"));
        int original = session.Rules.Pieces[piece].ShopDiamondPrice;
        yield return OpenDetailFromShelf(slot);
        var buy = Find(ChainCard(piece), "m_btnDetailCardBuy");
        var camera = buy.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(RaycastTop(RectTransformUtility.WorldToScreenPoint(camera, buy.transform.position))
            .transform.IsChildOf(buy.transform), Is.True, "直购按钮可以命中");
        var label = Find(buy, "m_textDetailCardPrice").GetComponent<Text>();
        yield return AtTimeScale(REWARD_FLY_TIME_SCALE, BuyBoth());

        IEnumerator BuyBoth()
        {
            for (int i = 0; i < 2; i++)
            {
                int price = i == 0 ? firstPrice : original;
                Assert.That(label.text, Is.EqualTo(price.ToString()), $"第 {i + 1} 件点击前显示当前价");
                diamond -= price;
                yield return Click(buy);
                Assert.That(Shown("m_textDiamond"), Is.EqualTo(diamond.ToString()), "按当前价扣钻");
                Assert.That(session.State.ShelfRemaining[slot], Is.EqualTo(1 - i), "库存逐件扣除");
                Assert.That(DepotCount(), Is.EqualTo(before), "尚未落地");
            }
            Assert.That(FlyingIcons(), Has.Length.EqualTo(2), "每次购买各飞一件");
            yield return CaptureSequence("detail-buy-both", 3, 0.3f);
        }

        yield return WaitForPresentation(session);
        Assert.That(DepotCount(), Is.EqualTo(before + 2), "两件落地后仓角标加二");
        Assert.That(session.State.RewardDepot.Skip(before), Is.EqualTo(new[] { piece, piece }), "两件均进临时奖励仓");
        Assert.That(buy.activeSelf, Is.False, "落地后售罄");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关掉详情回到商城");
        yield return WaitForShelf(session);
        Assert.That(SlotText(slot, "m_textShelfPrice"), Is.EqualTo(G.R(TEXT_SHELF_SOLD_OUT)), "货架显示售罄");
        yield return CaptureSettled("detail-shelf-sold-out");
    }

    /// <summary>订单入口、链上有在售时显示“在商城中查看”；点击关掉详情页并打开商城。截图：带按钮的详情页。</summary>
    [UnityTest]
    public IEnumerator GoShopClosesTheDetailAndOpensTheShop() => Run(OnOrderShelfBoard(GoShopClosesTheDetailAndOpensTheShopSteps));

    private static IEnumerator GoShopClosesTheDetailAndOpensTheShopSteps(IMergeBoardSession session, int piece)
    {
        yield return OpenDetailFromOrder(session, piece);
        yield return CaptureSettled("detail-go-shop");
        yield return VisitShopFromDetail(session, piece, "order");
    }

    [UnityTest]
    public IEnumerator BackpackShopRejectsWithoutLosingContext() =>
        Run(OnStaminaBoard(shop => ShelfShop(shop, 1), 0, RejectBackpackPurchase));

    private static IEnumerator RejectBackpackPurchase(IMergeBoardSession session, int emitter)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批货架已生成");
        int piece = session.State.ShelfPieces[0];
        yield return StoreAndInspect(session, piece);
        var before = session.State;
        yield return ClickDetailButton(Find(ChainCard(piece), "m_btnDetailCardBuy"));
        yield return WaitFor(() => TipText() == G.R(51000020), "直购提示钻石不足");
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
        Assert.That(Exists("m_btnCloseBag"), Is.True);
        Assert.That(session.State.Diamond, Is.EqualTo(before.Diamond));
        Assert.That(session.State.ShelfRemaining, Is.EqualTo(before.ShelfRemaining));
        Assert.That(session.State.RewardDepot, Is.EqualTo(before.RewardDepot));
        Assert.That(FlyingIcons(), Is.Empty);
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("拒绝后正常返回背包");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    [UnityTest]
    public IEnumerator BackpackShopFlightsSurviveInterruptions() =>
        Run(OnShelfBoard(shop => ShelfShop(shop, 1), InterruptBackpackPurchases));

    private static IEnumerator InterruptBackpackPurchases(IMergeBoardSession session, int emitter)
    {
        yield return CloseShop();
        int slot = System.Array.IndexOf(s_shelfLimits, 3);
        int piece = session.State.ShelfPieces[slot];
        yield return StoreAndInspect(session, piece);
        var before = session.State;
        yield return AtTimeScale(REWARD_FLY_TIME_SCALE, InterruptEachFlight());

        IEnumerator InterruptEachFlight()
        {
            for (int i = 0; i < 3; i++)
            {
                yield return ClickDetailButton(Find(ChainCard(piece), "m_btnDetailCardBuy"));
                Assert.That(FlyingIcons(), Has.Length.EqualTo(1));
                Assert.That(DepotCount(), Is.EqualTo(before.RewardDepot.Count + i));
                if (i == 0)
                {
                    yield return CloseDetailOnce();
                    yield return WaitDetailClosed("飞行中关闭详情");
                    yield return OpenBagDetail(0, piece);
                }
                else if (i == 1)
                {
                    SimulatePause(true);
                    yield return null;
                    SimulatePause(false);
                    Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
                }
                else
                {
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                    yield return WaitDetailClosed("飞行中恢复权威快照清栈");
                    AssertBag(session);
                }
                yield return WaitForPresentation(session);
                Assert.That(Find("m_tfRewardFly").GetComponent<Canvas>().overrideSorting, Is.False);
                Assert.That(DepotCount(), Is.EqualTo(before.RewardDepot.Count + i + 1));
                Assert.That(session.State.RewardDepot.Skip(before.RewardDepot.Count), Is.EqualTo(Enumerable.Repeat(piece, i + 1)));
                Assert.That(session.State.ShelfRemaining[slot], Is.EqualTo(2 - i));
            }
        }

        yield return OpenBagDetail(0, piece);
        Assert.That(Find(ChainCard(piece), "m_btnDetailCardBuy").activeSelf, Is.False, "恢复后仍售罄");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("没有残留遮挡");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    [UnityTest]
    public IEnumerator BackpackShopReturnsToTheBoard() => Run(OnOrderShelfBoard(BackpackShopSteps));

    private static IEnumerator BackpackShopSteps(IMergeBoardSession session, int piece)
    {
        yield return StoreAndInspect(session, piece);
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        Assert.That(Exists("m_btnDetailGoShop"), Is.False, "来源发射器没有商城入口");
        yield return CloseDetailOnce();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
        yield return ClickDetailButton(Find("m_btnDetailGoShop"));
        yield return WaitFor(() => !DetailShown() && Exists(nameof(MergeShopUI)), "转到商城");
        yield return WaitForShelf(session);
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False, "前往商城同时关闭背包");
        yield return CaptureSettled("bag-go-shop");
        yield return CloseShop();
        Assert.That(DetailShown() || Exists(nameof(MergeBackpackUI)), Is.False);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "回到棋盘后能重新打开背包");
        yield return OpenBagDetail(0, piece);
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("重开没有残留的详情层");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    internal static IEnumerator StoreAndInspect(IMergeBoardSession session, int piece)
    {
        int index = session.State.Backpack.Count;
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var put) &&
            put == MergeRejection.None, Is.True);
        yield return WaitForPresentation(session);
        yield return DragToBag(cell);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包");
        yield return OpenBagDetail(index, piece);
    }

    /// <summary>受控五位价与钻石在按钮内完整显示，购买按钮下沿与下一行数量角标分别命中。</summary>
    [UnityTest]
    public IEnumerator DetailBuyButtonFitsLongPrices() =>
        Run(OnDetailBoard(DetailBuyButtonFitsLongPricesSteps, juicePrice: 88888));

    private static IEnumerator DetailBuyButtonFitsLongPricesSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "受控货架上架");
        Assert.That(session.State.ShelfPieces[0], Is.EqualTo(302), "上架唯一缺口棋子");
        yield return OpenDetailFromOrder(session, 302);
        var camera = Find(nameof(MergePieceDetailUI)).GetComponentInParent<GraphicRaycaster>().eventCamera;
        var viewport = Find("m_scrollDetail").GetComponent<ScrollRect>().viewport;
        var buy = Find(ChainCard(302), "m_btnDetailCardBuy");
        var bounds = SourceScreenRect(buy, camera);
        var view = SourceScreenRect(viewport.gameObject, camera);
        Assert.That(buy.activeInHierarchy && view.Contains(bounds.min) && view.Contains(bounds.max), Is.True, "302 购买按钮在视口内");
        var text = Find(buy, "m_textDetailCardPrice").GetComponent<Text>();
        var diamond = Find(buy, "m_imgDetailCardDiamond").GetComponent<Image>();
        Assert.That(text.isActiveAndEnabled && !text.canvasRenderer.cull, Is.True, "价格可见");
        Assert.That(diamond.isActiveAndEnabled && !diamond.canvasRenderer.cull && diamond.sprite != null, Is.True, "钻石图可见");
        Assert.That(diamond.sprite.name, Is.EqualTo(DiamondIcon));
        Assert.That(text.text, Is.EqualTo("88888"));
        Assert.That(text.cachedTextGenerator.characterCountVisible, Is.EqualTo(text.text.Length), "完整显示所有价格数字");
        foreach (var part in new Graphic[] { text, diamond })
        {
            var rect = SourceScreenRect(part.gameObject, camera);
            Assert.That(rect.width > 0 && rect.height > 0 && rect.xMin >= bounds.xMin - 0.5f && rect.xMax <= bounds.xMax + 0.5f &&
                rect.yMin >= bounds.yMin - 0.5f && rect.yMax <= bounds.yMax + 0.5f, Is.True,
                $"{part.name} {RectText(rect)} 在按钮 {RectText(bounds)} 内");
        }
        Assert.That(SourceScreenRect(text.gameObject, camera).xMax, Is.LessThan(SourceScreenRect(diamond.gameObject, camera).xMin),
            "价格与钻石图不重叠");
        yield return CaptureSettled("detail-buy-long-price");

        var count = Find(ChainCard(306), "m_btnDetailCardCount");
        Assert.That(count.activeInHierarchy, Is.True, "下行拥有 306");
        GameObject Hit(Vector3 world) =>
            RaycastTop(RectTransformUtility.WorldToScreenPoint(camera, world)).GetComponentInParent<Button>()?.gameObject;
        Assert.That(Hit(count.transform.position), Is.EqualTo(count), "数量角标中心提示 306");
        var button = (RectTransform)buy.transform;
        var edge = button.TransformPoint(new Vector2(button.rect.xMin + button.rect.width / 4f, button.rect.yMin + 4f));
        Assert.That(Hit(edge), Is.EqualTo(buy), "上行购买按钮左下沿购买 302，不触发下行数量提示");
    }
}
