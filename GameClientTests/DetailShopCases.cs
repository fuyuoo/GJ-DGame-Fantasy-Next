using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 合成链详情页的在售与商城（spec #208「在售判定」「直购」「前往商城」「货架格的订单关系底框」）：链卡购买按钮与价格、直购、
/// “前往商城”的显示条件与跳转、订单需求项的“商城可购”标记、货架格的订单关系底框。
/// 货架夹具见 <see cref="ShelfShop"/>：没有可售的订单缺口时货架总是兜底池 40–45 洗牌后的 6 个；链 15 是 46→45，46 不可售。
/// 链 16（47→48）只在订单缺口要它时上架（<see cref="GapShelfBoard"/>），用来摆出换批下架与同链另有在售。
/// </summary>
internal static class DetailShopCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ChainCardShowsBuyWhenOnTheShelf), ChainCardShowsBuyWhenOnTheShelf),
        (nameof(BackpackShopTracksEachCardAcrossShelfChanges), BackpackShopTracksEachCardAcrossShelfChanges),
        (nameof(BackpackLastSaleStopsShopNavigationBeforeLanding), BackpackLastSaleStopsShopNavigationBeforeLanding),
        (nameof(BuyingFromTheDetailSubmitsAShelfPurchase), BuyingFromTheDetailSubmitsAShelfPurchase),
        (nameof(DetailRapidPurchasesSettleEachAvailablePiece), DetailRapidPurchasesSettleEachAvailablePiece),
        (nameof(DetailBuyHoldIgnoresShopPurchases), DetailBuyHoldIgnoresShopPurchases),
        (nameof(DetailBuyHoldWaitsForEveryDirectLanding), DetailBuyHoldWaitsForEveryDirectLanding),
        (nameof(DetailBuySettlesAfterClosingOrSwitchingLayers), DetailBuySettlesAfterClosingOrSwitchingLayers),
        (nameof(DetailBuyRecoversWithDelayedLandings), DetailBuyRecoversWithDelayedLandings),
        (nameof(DetailBuyRecoversWithImmediateLandings), DetailBuyRecoversWithImmediateLandings),
        (nameof(DetailShelfOldBatchQuoteIsRejectedLikeTheShelf), DetailShelfOldBatchQuoteIsRejectedLikeTheShelf),
        (nameof(DetailShelfHeldQuoteKeepsItsOwnBatch), DetailShelfHeldQuoteKeepsItsOwnBatch),
        (nameof(DetailShelfHoldsQuotesAcrossTheRefreshPoint), DetailShelfHoldsQuotesAcrossTheRefreshPoint),
        (nameof(DetailShelfBatchChangeHoldsOrRequotes), DetailShelfBatchChangeHoldsOrRequotes),
        (nameof(DetailShelfOtherRejectionsAreNotDirectBuys), DetailShelfOtherRejectionsAreNotDirectBuys),
        (nameof(DetailBuyBlockedBySubmitIsNotDirect), DetailBuyBlockedBySubmitIsNotDirect),
        (nameof(DetailShelfBackpackShopCountsOnlyRealSales), DetailShelfBackpackShopCountsOnlyRealSales),
        (nameof(GoShopVisibility), GoShopVisibility),
        (nameof(OrderRequirementShowsTheShopBadge), OrderRequirementShowsTheShopBadge),
        (nameof(ShelfSlotMarksOrderPieces), ShelfSlotMarksOrderPieces)
    ];

    private const long FirstRefresh = (Fixture.OpeningTime / ShelfRefreshSeconds + 1) * ShelfRefreshSeconds;

    /// <summary>货架第 <paramref name="unlockDay"/> 个经营日解锁；<paramref name="settle"/> 时先过一帧提交商城结算（生成第 1 版）。</summary>
    private static Board ShelfBoard(int unlockDay = 1, MergeSettings? settings = null, bool settle = true, string cells = "70N 65N 0E 0E",
        MergeOrder[]? orders = null, MergeDay[]? days = null)
    {
        var board = new Board(Build(2, cells, settings, shop: ShelfShop(unlockDay), orders: orders, days: days));
        if (settle)
            board.Tick();
        return board;
    }

    private static MergePieceDetailData Open(Board board, int piece, MergeDetailContext context = MergeDetailContext.InfoBar)
    {
        board.Logic.OpenDetail(piece, context);
        return board.View.Data.Detail ?? throw new CheckFailed($"打开 {piece} 的详情页：页面没打开");
    }

    private static MergeDetailCard Card(Board board, int piece, string what) =>
        (board.View.Data.Detail ?? throw new CheckFailed($"{what}：详情页应开着")).Chain.Single(card => card.PieceId == piece);

    private static int SlotOf(Board board, int piece) => Array.FindIndex(board.View.Data.ShelfSlots, slot => slot.Piece == piece);

    private static (int Slot, int Price, int Revision) Quote(MergeShelfSale sale) => (sale.Slot, sale.Price, sale.Revision);

    /// <summary>链卡没有购买按钮：不在售、没有格与价格。</summary>
    private static void ExpectNoBuy(MergeDetailCard card, string what)
    {
        Check.True(!card.OnSale, $"{what}：没有购买按钮");
        Check.Equal((0, 0, 0), Quote(card.Sale), $"{what}：没有在售格");
    }

    /// <summary>点链卡被 <paramref name="rejection"/> 拒绝：未接受、给出原因，恰好提交一条、状态不变，提示 <paramref name="tip"/>。</summary>
    private static void ExpectDetailBuyRejected(Board board, int piece, MergeRejection rejection, string tip, string what) =>
        SubmitEntryCases.ExpectTip(board, what, () =>
        {
            Check.True(!board.Logic.BuyDetailPiece(piece, out var actual), $"{what}：未接受");
            Check.Equal(rejection, actual, $"{what}：给出原因");
        }, rejection, tip);

    /// <summary>
    /// 在售：链卡显示购买按钮，格是下标最小的在售格，价格是当前价（含首购折扣），带货架版本；同链不可售的棋子没有按钮。
    /// 售罄、货架过期（等待结算）、货架未解锁时没有按钮。
    /// </summary>
    private static void ChainCardShowsBuyWhenOnTheShelf()
    {
        var board = ShelfBoard();
        var slots = board.View.Data.ShelfSlots;
        int discounted = Array.FindIndex(slots, slot => slot.Discounted);
        int piece = slots[discounted].Piece;
        Open(board, piece);
        var card = Card(board, piece, "在售");
        Check.True(card.OnSale, "在售：显示购买按钮");
        Check.Equal((discounted, slots[discounted].Price, 1), (card.Sale.Slot, card.Sale.Price, card.Sale.Revision), "在售：格、当前价与货架版本");
        Check.True(card.Sale.Price < ShelfPrices[Array.IndexOf(ShelfPool, piece)], "在售：首购折扣还在时是折后价");

        Open(board, ShelfChainTop);
        Check.True(Card(board, ShelfChainTop, "链 15").OnSale, "链顶 45 在售");
        ExpectNoBuy(Card(board, ShelfChainLow, "链 15"), "同链不可售的 46");
        ExpectNoBuy(Open(board, Plain).Chain[0], "不在货架上的棋子");

        // 售罄：逻辑里第 0 格（限购 1）已买完，重算后没有按钮。
        int soldPiece = slots[0].Piece;
        Open(board, soldPiece);
        board.Session.SubmitUnseen(MergeCommand.BuyShelfPiece(1, 0));
        board.Logic.Refresh();
        ExpectNoBuy(Card(board, soldPiece, "售罄"), "售罄");

        // 货架过期：到刷新点那次重算时不可提交，结算还没提交。
        board = ShelfBoard();
        piece = board.View.Data.ShelfSlots[1].Piece;
        Open(board, piece);
        board.Session.CanSubmit = false;
        board.Session.LogicalTime = FirstRefresh;
        board.Tick(2);
        Check.Equal(1, board.Session.State.ShelfRevision, "还没结算");
        ExpectNoBuy(Card(board, piece, "过期"), "货架过期");

        // 未解锁：货架没生成，兜底池的棋子都没有按钮。
        board = ShelfBoard(unlockDay: 2);
        foreach (int pooled in ShelfPool)
        {
            Open(board, pooled);
            ExpectNoBuy(Card(board, pooled, $"未解锁 {pooled}"), $"未解锁：{pooled}");
        }
    }

    private static void BackpackShopTracksEachCardAcrossShelfChanges()
    {
        const MergeDetailContext bag = MergeDetailContext.Backpack;
        foreach (var unavailable in new[] { ShelfBoard(unlockDay: 2), ShelfBoard(settle: false) })
        {
            var detail = Open(unavailable, ShelfChainLow, bag);
            Check.True(!detail.GoShop, "未解锁或首批未生成：不能转入商城");
            foreach (var card in detail.Chain)
                ExpectNoBuy(card, "未解锁或首批未生成");
        }

        var board = ShelfBoard(cells: "46N 0E 0E 0E", settings: Settings(initialDiamond: 1000));
        Check.True(board.Logic.StoreToBag(0), "背包仅有一格，存入同链下级");
        Check.True(!Open(board, Plain, bag).GoShop, "同链无在售时不跳转");
        Check.True(Open(board, ShelfChainLow, bag).GoShop, "同链上级在售时可跳转");
        ExpectNoBuy(Card(board, ShelfChainLow, "同链下级"), "同链下级不在售");
        Check.True(Card(board, ShelfChainTop, "同链上级").OnSale, "同链上级可买");

        board.Session.SubmitUnseen(MergeCommand.RefreshShelf(1));
        var before = board.Session.State;
        SubmitEntryCases.ExpectTip(board, "旧批次", () =>
            Check.True(!board.Logic.BuyDetailPiece(ShelfChainTop, out _), "换批后旧报价被拒"),
            MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged);
        var data = board.View.Data;
        Check.True(data.Detail is { Context: bag, PieceId: ShelfChainLow, Depth: 1 }, "仍在背包原棋子");
        Check.Equal(before.Diamond, board.Session.State.Diamond, "过期购买不扣钻");
        Check.Sequence(before.ShelfRemaining, board.Session.State.ShelfRemaining, "过期购买不扣库存");
        Check.Sequence(Array.Empty<int>(), board.Session.State.RewardDepot, "过期购买不入仓");
        var sale = Card(board, ShelfChainTop, "新批次").Sale;
        Check.Equal((2, SlotOf(board, ShelfChainTop)), (sale.Revision, sale.Slot), "重算后使用新批次与格位");
        Check.Equal(data.ShelfSlots[sale.Slot].Price, sale.Price, "重算后使用新价");
        board.Logic.GoShop();
        board.Logic.GoShop();
        Check.Equal(1, board.View.ShopOpens, "清栈后重复点击不再开店");
        Check.Equal(null, data.Detail, "背包详情栈已清空");

        var discounted = data.ShelfSlots.First(slot => slot.Discounted && slot.Remaining > 1);
        int piece = discounted.Piece;
        int original = ShelfPrices[Array.IndexOf(ShelfPool, piece)];
        Open(board, piece, bag);
        Check.Equal(Math.Max(1, original * ShelfDiscountRate / 10000), Card(board, piece, "首购").Sale.Price, "折扣价");
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "满包也能直购");
        Check.Equal(original, Card(board, piece, "下一件").Sale.Price, "下一件立即恢复原价");
        board.View.CompleteAll();
        Check.Sequence([ShelfChainLow], board.Session.State.Backpack, "不占存物格");
        Check.Sequence([piece], board.Session.State.RewardDepot, "只入仓一次");
    }

    private static void BackpackLastSaleStopsShopNavigationBeforeLanding()
    {
        var board = ShelfBoard();
        int piece = board.View.Data.ShelfSlots[0].Piece;
        var detail = Open(board, piece, MergeDetailContext.Backpack);
        Check.True(detail.GoShop, "同链仍有货时能前往商城");
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "买走第 0 格唯一一件");
        Check.True(Card(board, piece, "落地前").OnSale, "售罄后保留连点报价");
        Check.True(!detail.GoShop, "同链售罄立即隐藏前往商城");
        board.Logic.GoShop();
        Check.Equal(0, board.View.ShopOpens, "暂留报价不能跳转商城");
        Check.True(board.View.Data.Detail is { Context: MergeDetailContext.Backpack }, "仍在背包详情");
        board.View.CompleteAll();
        ExpectNoBuy(Card(board, piece, "落地后"), "落地后移除暂留报价");
    }

    /// <summary>
    /// 直购按链卡的在售格提交买货架棋子（货架版本、格下标）：扣钻立即显示，链卡报价按显示批次逐卡重算，查不到在售时暂留到直购全部落地；
    /// 不在售的卡不提交。钻石不足、货架已变化被拒时提示、给出原因（界面播不可购买音效）并重算。
    /// </summary>
    private static void BuyingFromTheDetailSubmitsAShelfPurchase()
    {
        var board = ShelfBoard();
        var slot = board.View.Data.ShelfSlots[0];
        int diamond = board.View.Data.Diamond;
        Open(board, slot.Piece, MergeDetailContext.Order);
        var shown = Card(board, slot.Piece, "首购前").Sale;
        Check.True(board.Logic.BuyDetailPiece(slot.Piece, out var rejection), "直购被接受");
        Check.Equal(MergeRejection.None, rejection, "接受时没有拒绝原因");
        var command = board.Session.Submitted[^1].Command;
        Check.Equal((MergeCommandType.BuyShelfPiece, 1, 0), (command.Kind, command.A, command.B), "提交买货架棋子：货架版本 1、格 0");
        Check.Equal((shown.Revision, shown.Slot), (command.A, command.B), "提交的批次与格下标是链卡所示");
        Check.Equal(diamond - slot.Price, board.View.Data.Diamond, "扣钻立即显示");
        Check.True(board.View.Data.ShelfSlots[0].SoldOut, "货架格按最新状态已售罄");
        Check.True(Card(board, slot.Piece, "落地前").OnSale, "入仓落地前链卡的购买按钮保留");
        ExpectDetailBuyRejected(board, slot.Piece, MergeRejection.SoldOut, SubmitEntryCases.TextSoldOut, "最后一件飞行中再次点击");
        Check.Equal(diamond - slot.Price, board.View.Data.Diamond, "连点只扣一次钻石");
        Check.Equal(1, DepotFlights(board).Length, "连点只起飞一次");
        Check.True(Card(board, slot.Piece, "连点后").OnSale, "连点被拒不提前刷新链卡");

        var stored = board.View.Pending.Single(play => play.Event.Kind == MergeEventKind.RewardStored);
        stored.Land();
        ExpectNoBuy(Card(board, slot.Piece, "落地后"), "入仓落地后按最新货架重算：卖完了，按钮消失");
        board.View.CompleteAll();
        int submitted = board.Session.Submitted.Count;
        Check.True(!board.Logic.BuyDetailPiece(slot.Piece, out rejection), "不在售的卡：未接受");
        Check.Equal((submitted, MergeRejection.None), (board.Session.Submitted.Count, rejection), "不在售的卡：不提交");

        // 切后台跳到终态：入仓表现被丢掉，链卡不再保持。
        board = ShelfBoard();
        slot = board.View.Data.ShelfSlots[0];
        Open(board, slot.Piece);
        board.Logic.BuyDetailPiece(slot.Piece, out _);
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        ExpectNoBuy(Card(board, slot.Piece, "切后台"), "跳到终态后按最新货架重算");

        // 钻石不足：提示、给原因、重算；仍在售。
        board = ShelfBoard(settings: Settings(initialDiamond: 0));
        int piece = board.View.Data.ShelfSlots[2].Piece;
        Open(board, piece);
        int renders = board.View.Renders;
        ExpectDetailBuyRejected(board, piece, MergeRejection.NotEnoughDiamond, SubmitEntryCases.TextNoDiamond, "钻石不足时直购");
        Check.True(board.View.Renders > renders, "钻石不足被拒后重算");
        Check.True(Card(board, piece, "钻石不足").OnSale, "钻石不足：仍显示购买按钮");

        // 货架已变化：逻辑里付费刷新换成第 2 版，链卡还是第 1 版 → 被拒提示，重算后链卡带第 2 版。
        board = ShelfBoard();
        piece = board.View.Data.ShelfSlots[3].Piece;
        Open(board, piece);
        board.Session.SubmitUnseen(MergeCommand.RefreshShelf(1));
        ExpectDetailBuyRejected(board, piece, MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged, "货架已变化时直购");
        var refreshed = Card(board, piece, "货架已变化");
        Check.Equal((true, 2, SlotOf(board, piece)), (refreshed.OnSale, refreshed.Sale.Revision, refreshed.Sale.Slot),
            "重算后链卡按第 2 版货架");
    }

    /// <summary>多件在库时连续直购，首件打折，后续按原价扣钻。每件落地分别兑现，最后一件落地才移除按钮。</summary>
    private static void DetailRapidPurchasesSettleEachAvailablePiece()
    {
        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        var data = board.View.Data;
        int index = Array.FindIndex(data.ShelfSlots, item => item.Discounted && item.Remaining > 1);
        Check.True(index >= 0, "受控货架有可多次购买的打折格");
        var slot = data.ShelfSlots[index];
        int piece = slot.Piece;
        int original = ShelfPrices[Array.IndexOf(ShelfPool, piece)];
        int count = slot.Remaining;
        int diamond = data.Diamond;
        Open(board, piece, MergeDetailContext.Shop);
        for (int i = 0; i < count; i++)
        {
            int expectedPrice = i == 0 ? Math.Max(1, original * ShelfDiscountRate / 10000) : original;
            var shown = Card(board, piece, "连购").Sale;
            Check.Equal(expectedPrice, shown.Price, $"第 {i + 1} 次点击前显示当前价");
            Check.True(board.Logic.BuyDetailPiece(piece, out _), $"库存内第 {i + 1} 次购买被接受");
            var command = board.Session.Submitted[^1].Command;
            Check.Equal((shown.Revision, shown.Slot), (command.A, command.B), $"第 {i + 1} 次提交的批次与格下标是链卡所示");
            diamond -= expectedPrice;
            Check.Equal(diamond, data.Diamond, "每件按当前价格立即扣钻");
            Check.Equal(count - i - 1, data.ShelfSlots[index].Remaining, "每次扣一件库存");
        }
        Check.Sequence(Enumerable.Repeat(piece, count), board.Session.State.RewardDepot, "逻辑已入仓");
        Check.Equal(0, data.DepotCount, "飞行中仓角标尚未兑现");
        var flights = board.View.Pending.Where(play => play.Event.Kind == MergeEventKind.RewardStored).ToArray();
        Check.Equal(count, flights.Length, "每笔直购发起一次飞行");
        for (int i = 0; i < count; i++)
        {
            Check.True(Card(board, piece, "飞行中").OnSale, "全部落地前保持链卡");
            Check.Equal(i, data.DepotCount, $"第 {i + 1} 件落地前仓角标不变");
            flights[i].Land();
            Check.Equal(i + 1, data.DepotCount, "每件落地时仓角标加一");
        }
        ExpectNoBuy(Card(board, piece, "全部落地"), "售罄");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "连购结算后");
    }

    /// <summary>入仓飞行（买货架棋子的 <see cref="MergeEventKind.RewardStored"/>），按开始顺序。</summary>
    private static FakePlayback[] DepotFlights(Board board) =>
        board.View.Plays.Where(play => play.Event.Kind == MergeEventKind.RewardStored).ToArray();

    /// <summary>链卡仍有购买按钮，格、价与批次是 <paramref name="quote"/>（上次显示的报价）。</summary>
    private static void ExpectHeld(Board board, int piece, MergeShelfSale quote, string what)
    {
        var card = Card(board, piece, what);
        Check.True(card.OnSale, $"{what}：保留购买按钮");
        Check.Equal(Quote(quote), Quote(card.Sale), $"{what}：保留上次的格、价与批次");
    }

    /// <summary>只从商城买走一格的最后一件：详情页同一棋子的链卡按最新货架立即移除按钮，不等入仓落地。</summary>
    private static void DetailBuyHoldIgnoresShopPurchases()
    {
        var board = ShelfBoard();
        int piece = board.View.Data.ShelfSlots[0].Piece;
        Open(board, piece);
        Check.True(Card(board, piece, "购买前").OnSale, "第 0 格在售");
        Check.True(board.Logic.BuyShelfPiece(0, out _), "商城买走第 0 格唯一一件");
        Check.Equal(1, DepotFlights(board).Count(play => !play.Completed), "普通购买在飞");
        ExpectNoBuy(Card(board, piece, "普通购买飞行中"), "普通购买不产生详情暂留");
        board.View.CompleteAll();
        ExpectNoBuy(Card(board, piece, "普通购买落地后"), "落地后仍按最新货架");
        Check.Sequence([piece], board.Session.State.RewardDepot, "入仓一次");
    }

    /// <summary>
    /// 两笔直购（第 0 格唯一一件、第 1 格最后一件）中间夹一笔商城购买：无关的商城入仓先落地不解除暂留，
    /// 一笔直购落地后另一笔仍在飞时两张链卡都保留，两笔都落地后按最新货架重算。
    /// </summary>
    private static void DetailBuyHoldWaitsForEveryDirectLanding()
    {
        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        var data = board.View.Data;
        int first = data.ShelfSlots[0].Piece, second = data.ShelfSlots[1].Piece;
        Check.Equal((1, 2), (data.ShelfSlots[0].Remaining, data.ShelfSlots[1].Remaining), "受控货架：第 0 格 1 件、第 1 格 2 件");

        Open(board, first, MergeDetailContext.Order);
        var firstQuote = Card(board, first, "第一笔直购前").Sale;
        Check.True(board.Logic.BuyDetailPiece(first, out _), "直购第 0 格");
        Check.True(board.Logic.BuyShelfPiece(1, out _), "商城买第 1 格一件");
        Open(board, second, MergeDetailContext.Order);
        var secondQuote = Card(board, second, "第二笔直购前").Sale;
        Check.Equal((1, 1), (secondQuote.Slot, data.ShelfSlots[1].Remaining), "第 1 格剩最后一件");
        Check.True(board.Logic.BuyDetailPiece(second, out _), "直购第 1 格最后一件");
        Check.True(data.ShelfSlots[0].SoldOut && data.ShelfSlots[1].SoldOut, "两格按最新状态都已售罄");

        var flights = DepotFlights(board);
        Check.Sequence([0, 1, 1], flights.Select(play => play.Command.B), "三笔各一次飞行：直购第 0 格、商城第 1 格、直购第 1 格");
        Check.Equal(0, data.DepotCount, "全部在飞");

        flights[1].Land();
        Check.Equal(1, data.DepotCount, "商城入仓先落地");
        ExpectHeld(board, second, secondQuote, "无关入仓落地后的第 1 格");
        Open(board, first, MergeDetailContext.Order);
        ExpectHeld(board, first, firstQuote, "无关入仓落地后的第 0 格");

        flights[0].Land();
        Check.Equal(2, data.DepotCount, "第一笔直购落地");
        ExpectHeld(board, first, firstQuote, "第二笔仍在飞时的第 0 格");
        Open(board, second, MergeDetailContext.Order);
        ExpectHeld(board, second, secondQuote, "第二笔仍在飞时的第 1 格");

        flights[2].Land();
        Check.Equal(3, data.DepotCount, "第二笔直购落地");
        ExpectNoBuy(Card(board, second, "全部落地"), "两笔都落地后按最新货架：第 1 格");
        Open(board, first, MergeDetailContext.Order);
        ExpectNoBuy(Card(board, first, "全部落地"), "两笔都落地后按最新货架：第 0 格");
        board.View.CompleteAll();
        Check.Sequence([first, second, second], board.Session.State.RewardDepot, "按提交顺序各入仓一次");
        board.AssertShows(board.Session.State, "交错入仓结算后");
    }

    /// <summary>买完链 15 的 45 后点链卡切到 46、再关详情：已接受的入仓仍逐笔落地，重新打开时按最新货架。</summary>
    private static void DetailBuySettlesAfterClosingOrSwitchingLayers()
    {
        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        var data = board.View.Data;
        int slot = SlotOf(board, ShelfChainTop);
        int count = data.ShelfSlots[slot].Remaining;
        Open(board, ShelfChainTop);
        for (int i = 0; i < count; i++)
            Check.True(board.Logic.BuyDetailPiece(ShelfChainTop, out _), $"直购 45 第 {i + 1} 件");
        var quote = Card(board, ShelfChainTop, "买完").Sale;
        Check.True(data.ShelfSlots[slot].SoldOut, "45 已售罄");

        board.Logic.ShowDetailPiece(ShelfChainLow);
        Check.True(data.Detail is { PieceId: ShelfChainLow, Depth: 1 }, "点链卡切到 46，不加层");
        ExpectHeld(board, ShelfChainTop, quote, "切层后");
        board.Logic.CloseDetail();
        Check.Equal(null, data.Detail, "关闭详情");

        var flights = DepotFlights(board);
        Check.Equal(count, flights.Length, "每笔直购一次飞行");
        for (int i = 0; i < count; i++)
        {
            Check.Equal(i, data.DepotCount, $"第 {i + 1} 件落地前");
            flights[i].Land();
            Check.Equal(i + 1, data.DepotCount, $"关详情后第 {i + 1} 件仍落地");
        }
        board.View.CompleteAll();
        Check.Sequence(Enumerable.Repeat(ShelfChainTop, count), board.Session.State.RewardDepot, "每件入仓一次");
        Open(board, ShelfChainTop);
        ExpectNoBuy(Card(board, ShelfChainTop, "全部落地后重开"), "按最新货架");
    }

    /// <summary>入仓表现挂起（由测试决定落地）时的切后台、快照恢复与迟到回调。</summary>
    private static void DetailBuyRecoversWithDelayedLandings() => DetailBuyRecovers(atOnce: false);

    /// <summary>入仓表现同步落地并完成（<see cref="FakeView.CompletesAtOnce"/>）时的切后台、快照恢复与迟到回调。</summary>
    private static void DetailBuyRecoversWithImmediateLandings() => DetailBuyRecovers(atOnce: true);

    /// <summary>
    /// 直购第 0 格唯一一件后：切后台（跳到终态并重算）详情保留、链卡按最新货架；快照恢复关详情并清栈；
    /// 旧落地回调再次到达不加仓角标、不重复入仓。
    /// </summary>
    private static void DetailBuyRecovers(bool atOnce)
    {
        string mode = atOnce ? "同步完成" : "延迟完成";
        var board = ShelfBoard();
        board.View.CompletesAtOnce = atOnce;
        var data = board.View.Data;
        int piece = data.ShelfSlots[0].Piece;
        Open(board, piece);
        var quote = Card(board, piece, $"{mode}：购买前").Sale;
        Check.True(board.Logic.BuyDetailPiece(piece, out _), $"{mode}：直购第 0 格");
        var flight = DepotFlights(board).Single();
        Check.Equal(atOnce ? 1 : 0, data.DepotCount, $"{mode}：提交后仓角标");
        if (atOnce)
            ExpectNoBuy(Card(board, piece, $"{mode}：已落地"), $"{mode}：落地即按最新货架");
        else
            ExpectHeld(board, piece, quote, $"{mode}：飞行中");

        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.True(data.Detail != null && data.Detail.PieceId == piece && data.Detail.Depth == 1, $"{mode}：切后台后详情保留");
        ExpectNoBuy(Card(board, piece, $"{mode}：切后台后"), $"{mode}：切后台后链卡按最新货架");
        Check.Equal(1, data.DepotCount, $"{mode}：切后台后仓角标按最新状态");

        int submitted = board.Session.Submitted.Count;
        flight.Land();
        flight.Complete();
        Check.Equal(1, data.DepotCount, $"{mode}：切后台后旧落地回调不加角标");
        Check.Sequence([piece], board.Session.State.RewardDepot, $"{mode}：切后台后旧落地回调不重复入仓");
        Check.Equal(submitted, board.Session.Submitted.Count, $"{mode}：旧回调不提交");

        // 快照恢复：第 0 格的直购在飞（同步完成时已落地）时按同一份权威状态恢复。
        board = ShelfBoard();
        board.View.CompletesAtOnce = atOnce;
        data = board.View.Data;
        piece = data.ShelfSlots[0].Piece;
        Open(board, piece);
        Check.True(board.Logic.BuyDetailPiece(piece, out _), $"{mode}：恢复前直购第 0 格");
        flight = DepotFlights(board).Single();
        board.Session.Restore(board.Session.Game.Clone());
        Check.Equal(null, data.Detail, $"{mode}：快照恢复关详情");
        Check.Equal(1, data.DepotCount, $"{mode}：恢复后仓角标按恢复的状态");
        flight.Land();
        flight.Complete();
        Check.Equal(1, data.DepotCount, $"{mode}：恢复后旧落地回调不加角标");
        Check.Sequence([piece], board.Session.State.RewardDepot, $"{mode}：恢复后旧落地回调不重复入仓");
        board.Logic.CloseDetail();
        Check.Equal(0, data.Hints.Count, $"{mode}：返回栈已清空，再关没有效果");
        Check.Equal(1, Open(board, piece).Depth, $"{mode}：再打开只有一层");
        ExpectNoBuy(Card(board, piece, $"{mode}：恢复后重开"), $"{mode}：恢复后链卡按最新货架");
    }

    /// <summary>
    /// 唯一的订单要链 16 的 <paramref name="piece"/>×1：缺口让它上货架第 0 格（限购 1），其余格由兜底池按配置顺序补位。
    /// 钻石 1000；棋盘第 2 格空着，留给 <see cref="FillTheGap"/>。
    /// </summary>
    private static Board GapShelfBoard(int piece) => ShelfBoard(settings: Settings(initialDiamond: 1000),
        orders: [new(201, [new(piece, 1)], [Gold(1)])], days: [new(1, [], [201])]);

    /// <summary>不通知界面，在空着的第 2 格放一颗 47：订单缺口填满，之后换批时货架只取兜底池，47 下架。</summary>
    private static void FillTheGap(Board board) => board.Session.SubmitUnseen(MergeCommand.GmPutPiece(2, OrderShelfLow, 0));

    /// <summary>链卡显示这次显示批次里的真实在售格：下标最小的在售格、它的当前价与显示批次。</summary>
    private static void ExpectShownSale(Board board, int piece, string what)
    {
        var data = board.View.Data;
        int slot = SlotOf(board, piece);
        Check.True(slot >= 0 && !data.ShelfSlots[slot].SoldOut, $"{what}：显示批次里在售");
        var card = Card(board, piece, what);
        Check.True(card.OnSale, $"{what}：有购买按钮");
        Check.Equal((slot, data.ShelfSlots[slot].Price, data.ShelfRevision), Quote(card.Sale), $"{what}：显示批次的格、价与批次");
    }

    /// <summary>
    /// 紧接一次普通商城购买：打开第 0 格（限购 1）棋子的详情，从商城买走这唯一一件。它不算直购：飞行中链卡立即没有按钮，落地后仍没有。
    /// 调用时不能有详情直购在飞（在飞期间暂留对全部链卡生效）。
    /// </summary>
    private static void ExpectShopBuyIsNotDirect(Board board, string what)
    {
        int piece = board.View.Data.ShelfSlots[0].Piece;
        Open(board, piece);
        Check.True(Card(board, piece, $"{what}：商城购买前").OnSale, $"{what}：第 0 格在售");
        int flights = DepotFlights(board).Length;
        Check.True(board.Logic.BuyShelfPiece(0, out _), $"{what}：商城买走第 0 格唯一一件");
        Check.Equal(flights + 1, DepotFlights(board).Length, $"{what}：普通购买起飞一次");
        Check.True(board.View.Pending.Any(play => play.Event.Kind == MergeEventKind.RewardStored), $"{what}：普通购买在飞");
        ExpectNoBuy(Card(board, piece, $"{what}：普通购买飞行中"), $"{what}：普通购买不产生暂留");
        board.View.CompleteAll();
        ExpectNoBuy(Card(board, piece, $"{what}：普通购买落地后"), $"{what}：落地后按最新货架");
    }

    /// <summary>
    /// 画面停在第 1 批、逻辑已付费刷新到第 2 批：点仍显示第 1 批报价的链卡，与点同一格的商城格结果一致（对照 ShelfRejectsClicksOnAnOldBatch）：
    /// 提交第 1 批与原格，返回 ShelfChanged 并提示，状态不变、不起飞；随后重算显示第 2 批，链卡按第 2 批给出格与价。
    /// 被拒后紧接的普通商城购买不算直购；按新报价直购提交第 2 批与新格。
    /// </summary>
    private static void DetailShelfOldBatchQuoteIsRejectedLikeTheShelf()
    {
        const int slot = 3;
        (MergeCommandType Kind, int A, int B, int Diamond, int Flights, int ShownBatch, (int, int, int) Quote) ClickOldBatch(Board board,
            bool fromDetail)
        {
            string what = fromDetail ? "点链卡" : "点商城格";
            var data = board.View.Data;
            int piece = data.ShelfSlots[slot].Piece;
            Open(board, piece);
            Check.Equal((slot, data.ShelfSlots[slot].Price, 1), Quote(Card(board, piece, what).Sale), $"{what}：链卡显示第 1 批第 3 格的报价");
            board.Session.SubmitUnseen(MergeCommand.RefreshShelf(1));
            Check.Equal(1, data.ShelfRevision, $"{what}：画面仍停在第 1 批");
            SubmitEntryCases.ExpectTip(board, $"{what}：第 1 批报价", () =>
            {
                MergeRejection rejection;
                bool accepted = fromDetail ? board.Logic.BuyDetailPiece(piece, out rejection) : board.Logic.BuyShelfPiece(slot, out rejection);
                Check.True(!accepted, $"{what}：未接受");
                Check.Equal(MergeRejection.ShelfChanged, rejection, $"{what}：给出原因");
            }, MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged);
            Check.True(data.ShelfSlots[slot].Piece != piece, $"{what}：受控货架第 2 批的第 3 格是别的棋子");
            ExpectShownSale(board, piece, $"{what}：被拒后重算");
            var command = board.Session.Submitted[^1].Command;
            return (command.Kind, command.A, command.B, data.Diamond, DepotFlights(board).Length, data.ShelfRevision,
                Quote(Card(board, piece, what).Sale));
        }

        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        var detail = ClickOldBatch(board, fromDetail: true);
        Check.Equal(ClickOldBatch(ShelfBoard(settings: Settings(initialDiamond: 1000)), fromDetail: false), detail, "点链卡与点商城格结果一致");
        Check.Equal((MergeCommandType.BuyShelfPiece, 1, slot), (detail.Kind, detail.A, detail.B), "提交第 1 批与原格");
        // 钻石只少了不通知界面的付费刷新（第一档）。
        Check.Equal((1000 - ShelfRefreshPrices[0], 0, 2), (detail.Diamond, detail.Flights, detail.ShownBatch), "不扣钻、不起飞，重算后显示第 2 批");

        int piece = board.View.Data.Detail!.PieceId;
        ExpectShopBuyIsNotDirect(board, "换批被拒后");
        Open(board, piece);
        var quote = Card(board, piece, "第 2 批报价").Sale;
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "按第 2 批报价直购被接受");
        var command = board.Session.Submitted[^1].Command;
        Check.Equal((2, quote.Slot), (command.A, command.B), "提交第 2 批与新格");
    }

    /// <summary>
    /// 直购 47（第 0 格唯一一件）在飞时填满订单缺口并付费刷新：47 不在新的显示批次里，链卡暂留第 1 批的格、价与批次。
    /// 点它提交暂留的（第 1 批、第 0 格），返回 ShelfChanged，不扣钻、不起飞，不会买到第 2 批第 0 格的别的棋子；
    /// 同时商城格购买和付费刷新带新的显示批次，照常成功。最后落地后不再暂留。
    /// </summary>
    private static void DetailShelfHeldQuoteKeepsItsOwnBatch()
    {
        var board = GapShelfBoard(OrderShelfLow);
        var data = board.View.Data;
        Check.Equal(OrderShelfLow, data.ShelfSlots[0].Piece, "受控货架：47 因订单缺口在第 0 格");
        Open(board, OrderShelfLow, MergeDetailContext.Order);
        var quote = Card(board, OrderShelfLow, "直购前").Sale;
        Check.True(board.Logic.BuyDetailPiece(OrderShelfLow, out _), "直购 47 唯一一件");

        FillTheGap(board);
        Check.True(board.Logic.RefreshShelf(out _), "在飞时付费刷新被接受");
        Check.Equal(1, board.Session.Submitted[^1].Command.A, "付费刷新带当时的显示批次");
        Check.Equal(2, data.ShelfRevision, "显示第 2 批");
        Check.Equal(-1, SlotOf(board, OrderShelfLow), "缺口已填满：47 不在第 2 批");
        var other = data.ShelfSlots[quote.Slot];
        Check.True(other.Piece != OrderShelfLow && !other.SoldOut, "第 2 批同下标是在售的别的棋子");
        ExpectHeld(board, OrderShelfLow, quote, "换批下架后");

        int diamond = data.Diamond;
        ExpectDetailBuyRejected(board, OrderShelfLow, MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged, "点暂留报价");
        var command = board.Session.Submitted[^1].Command;
        Check.Equal((1, quote.Slot), (command.A, command.B), "提交暂留的批次与格，不是显示批次");
        Check.Equal(diamond, data.Diamond, "不扣钻");
        Check.Equal(1, DepotFlights(board).Length, "不起飞");
        Check.Sequence([OrderShelfLow], board.Session.State.RewardDepot, "没买到第 2 批第 0 格的棋子");
        ExpectHeld(board, OrderShelfLow, quote, "被拒后");

        Check.True(board.Logic.BuyShelfPiece(quote.Slot, out _), "商城格购买被接受");
        command = board.Session.Submitted[^1].Command;
        Check.Equal((2, quote.Slot), (command.A, command.B), "商城格购买带显示批次");
        Check.Sequence([OrderShelfLow, other.Piece], board.Session.State.RewardDepot, "商城买到第 2 批第 0 格的棋子");
        Check.True(board.Logic.RefreshShelf(out _), "付费刷新被接受");
        Check.Equal(2, board.Session.Submitted[^1].Command.A, "付费刷新带显示批次");
        Check.Equal(3, data.ShelfRevision, "显示第 3 批");
        ExpectHeld(board, OrderShelfLow, quote, "直购仍未落地");

        board.View.CompleteAll();
        ExpectNoBuy(Card(board, OrderShelfLow, "全部落地"), "落地后不再暂留");
    }

    /// <summary>
    /// 跨刷新点：买限购 2 的第 1 格第一件且未落地，到刷新点（货架过期，飞行中不结算）后重算：虽仍有余货，链卡也暂留上次的格价，
    /// 再点返回 ShelfChanged，不多扣钻、不起飞。最后一件在刷新点前连点为 SoldOut、之后为 ShelfChanged。
    /// 最后落地后的重算没有按钮，棋盘空闲时才结算新批，链卡随即按新批报价。
    /// </summary>
    private static void DetailShelfHoldsQuotesAcrossTheRefreshPoint()
    {
        static int Settles(Board board) => board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.SettleShop);

        void ClickAfterTheRefreshPoint(Board board, int piece, MergeShelfSale quote, string what)
        {
            var data = board.View.Data;
            int diamond = data.Diamond;
            board.Session.LogicalTime = FirstRefresh;
            board.Tick(2);
            Check.Equal((1, 1), (board.Session.State.ShelfRevision, Settles(board)), $"{what}：飞行中不结算");
            ExpectHeld(board, piece, quote, $"{what}：过期后");
            ExpectDetailBuyRejected(board, piece, MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged, $"{what}：过期后连点");
            Check.Equal(diamond, data.Diamond, $"{what}：不多扣钻");
            Check.Equal(1, DepotFlights(board).Length, $"{what}：不多起飞");
            ExpectHeld(board, piece, quote, $"{what}：被拒后");

            board.View.CompleteAll();
            ExpectNoBuy(Card(board, piece, $"{what}：落地后"), $"{what}：落地后的重算：货架过期，没有按钮");
            Check.Equal(1, Settles(board), $"{what}：落地时不结算");
            board.Tick();
            Check.Equal((2, 2), (board.Session.State.ShelfRevision, Settles(board)), $"{what}：棋盘空闲时结算新批");
            ExpectShownSale(board, piece, $"{what}：新批");
        }

        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        var data = board.View.Data;
        const int slot = 1;
        int piece = data.ShelfSlots[slot].Piece;
        Open(board, piece);
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "买第 1 格（限购 2）第一件");
        var quote = Card(board, piece, "第一件在飞").Sale;
        Check.Equal((slot, data.ShelfSlots[slot].Price, 1), Quote(quote), "有余货：链卡立即显示下一件的格价");
        Check.Equal(1, data.ShelfSlots[slot].Remaining, "格子还有一件");
        ClickAfterTheRefreshPoint(board, piece, quote, "仍有余货");

        board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        piece = board.View.Data.ShelfSlots[0].Piece;
        Open(board, piece);
        quote = Card(board, piece, "最后一件").Sale;
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "买走第 0 格（限购 1）唯一一件");
        ExpectDetailBuyRejected(board, piece, MergeRejection.SoldOut, SubmitEntryCases.TextSoldOut, "刷新点前连点（同批售罄）");
        ClickAfterTheRefreshPoint(board, piece, quote, "最后一件");
    }

    /// <summary>
    /// 直购在飞时换批，每张链卡按显示批次各自判定：47（缺口已填满）下架，暂留第 1 批的格、价与批次；第 3 格的兜底池棋子在新批里仍在售，
    /// 立即换成新格新价，按新报价直购提交第 2 批与新格。全部落地后 47 没有按钮，另一颗按最新货架。
    /// </summary>
    private static void DetailShelfBatchChangeHoldsOrRequotes()
    {
        var board = GapShelfBoard(OrderShelfLow);
        var data = board.View.Data;
        const int slot = 3;
        int stay = data.ShelfSlots[slot].Piece;
        Check.True(data.ShelfSlots[0].Piece == OrderShelfLow && ShelfPool.Contains(stay), "受控货架：47 在第 0 格，第 3 格是兜底池棋子");

        Open(board, OrderShelfLow);
        var gone = Card(board, OrderShelfLow, "直购 47 前").Sale;
        Check.True(board.Logic.BuyDetailPiece(OrderShelfLow, out _), "直购 47 唯一一件");
        Open(board, stay);
        Check.True(board.Logic.BuyDetailPiece(stay, out _), "直购第 3 格一件");
        var held = Card(board, stay, "第 3 格有余货").Sale;

        FillTheGap(board);
        board.Session.SubmitUnseen(MergeCommand.RefreshShelf(1));
        board.Logic.Refresh();
        Check.Equal(2, data.ShelfRevision, "显示第 2 批");
        Check.Equal(2, DepotFlights(board).Count(play => !play.Completed), "两笔直购都在飞");
        ExpectShownSale(board, stay, "在飞时换批、新批仍在售");
        var fresh = Card(board, stay, "新报价").Sale;
        Check.True(fresh.Price != held.Price, "受控货架：第 2 批里它的当前价变了（新批首购折扣）");
        Open(board, OrderShelfLow);
        Check.Equal(-1, SlotOf(board, OrderShelfLow), "47 已下架");
        ExpectHeld(board, OrderShelfLow, gone, "在飞时换批下架");

        Open(board, stay);
        Check.True(board.Logic.BuyDetailPiece(stay, out _), "按新报价直购被接受");
        var command = board.Session.Submitted[^1].Command;
        Check.Equal((2, fresh.Slot), (command.A, command.B), "提交第 2 批与新格");

        board.View.CompleteAll();
        ExpectShownSale(board, stay, "全部落地");
        Open(board, OrderShelfLow);
        ExpectNoBuy(Card(board, OrderShelfLow, "全部落地"), "全部落地后 47 没有按钮");
        Check.Sequence([OrderShelfLow, stay, stay], board.Session.State.RewardDepot, "三笔各入仓一次");
    }

    /// <summary>
    /// 其余拒绝与拦截：货架未解锁、首批未生成时链卡没有按钮，点击不提交；钻石不足时提示，按钮与报价保留，不扣钻、不起飞。
    /// 每种之后紧接一次普通商城购买，它不算直购（<see cref="ExpectShopBuyIsNotDirect"/>）。
    /// </summary>
    private static void DetailShelfOtherRejectionsAreNotDirectBuys()
    {
        static void ExpectNoSubmit(Board board, int piece, string what)
        {
            foreach (var card in Open(board, piece).Chain)
                ExpectNoBuy(card, what);
            int submitted = board.Session.Submitted.Count, tips = board.View.Tips.Count;
            Check.True(!board.Logic.BuyDetailPiece(piece, out var rejection), $"{what}：未接受");
            Check.Equal((submitted, tips, MergeRejection.None), (board.Session.Submitted.Count, board.View.Tips.Count, rejection),
                $"{what}：不提交、不提示、没有原因");
        }

        // 未解锁：第 2 个经营日解锁；交付第 1 天的订单、领进度换到第 2 天后结算出第 1 批。
        var board = ShelfBoard(unlockDay: 2, cells: "3N 0E 0E 0E",
            orders: [new(1, [new(3, 1)], [Gold(10)]), new(2, [new(3, 1)], [Gold(10)])], days: [new(1, [], [1]), new(2, [], [2])]);
        ExpectNoSubmit(board, ShelfPool[0], "未解锁");
        board.Logic.CloseDetail();
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Logic.TapProgressCard();
        board.View.CompleteAll();
        board.Tick();
        Check.Equal((2, 1), (board.Session.State.Day, board.Session.State.ShelfRevision), "换到第 2 天后结算出第 1 批");
        ExpectShopBuyIsNotDirect(board, "未解锁被拦截后");

        // 首批未生成：已解锁，商城结算还没提交。
        board = ShelfBoard(settle: false);
        ExpectNoSubmit(board, ShelfPool[0], "首批未生成");
        board.Tick();
        Check.Equal(1, board.Session.State.ShelfRevision, "空闲时结算出第 1 批");
        ExpectShopBuyIsNotDirect(board, "首批未生成被拦截后");

        // 钻石不足：钻石恰好够买第 0 格，买不起更贵的一格（只改初始钻石，货架不变）。
        var probe = ShelfBoard().View.Data.ShelfSlots;
        int budget = probe[0].Price;
        board = ShelfBoard(settings: Settings(initialDiamond: budget));
        var data = board.View.Data;
        Check.Sequence(probe.Select(slot => slot.Piece), data.ShelfSlots.Select(slot => slot.Piece), "受控货架与只改钻石前相同");
        int dear = Array.FindIndex(data.ShelfSlots, slot => slot.Price > budget);
        Check.True(dear > 0, "受控货架：有一格买不起");
        int piece = data.ShelfSlots[dear].Piece;
        Open(board, piece);
        var quote = Card(board, piece, "钻石不足前").Sale;
        ExpectDetailBuyRejected(board, piece, MergeRejection.NotEnoughDiamond, SubmitEntryCases.TextNoDiamond, "钻石不足时直购");
        Check.Equal((budget, 0), (data.Diamond, DepotFlights(board).Length), "钻石不足：不扣钻、不起飞");
        ExpectHeld(board, piece, quote, "钻石不足被拒后");
        ExpectShopBuyIsNotDirect(board, "钻石不足被拒后");
    }

    /// <summary>
    /// 链卡在售、已经发起提交，但被统一提交入口拦下（气泡确认弹着、会话不可提交）：不提交、不提示、没有原因；
    /// 拦截解除后紧接一次普通商城购买，它不算直购（<see cref="ExpectShopBuyIsNotDirect"/>）。
    /// </summary>
    private static void DetailBuyBlockedBySubmitIsNotDirect()
    {
        static void ExpectBlocked(Board board, int piece, string what)
        {
            Check.True(Card(board, piece, what).OnSale, $"{what}：链卡在售");
            int submitted = board.Session.Submitted.Count, tips = board.View.Tips.Count;
            Check.True(!board.Logic.BuyDetailPiece(piece, out var rejection), $"{what}：未接受");
            Check.Equal((submitted, tips, MergeRejection.None), (board.Session.Submitted.Count, board.View.Tips.Count, rejection),
                $"{what}：不提交、不提示、没有原因");
            Check.Equal(0, DepotFlights(board).Length, $"{what}：不起飞");
        }

        // 气泡确认弹着：详情开着时选中气泡格、请求打破，确认框挡住其余提交。
        var board = ShelfBoard(cells: "11B 0E 0E 0E");
        int piece = board.View.Data.ShelfSlots[0].Piece;
        Open(board, piece);
        board.Logic.Tap(0);
        board.Logic.RequestPopBubble();
        var bubble = board.Logic.PendingBubble ?? throw new CheckFailed("应弹出打破气泡确认");
        ExpectBlocked(board, piece, "气泡确认中");
        bubble.Cancel();
        Check.Equal(null, board.Logic.PendingBubble, "取消气泡确认");
        ExpectShopBuyIsNotDirect(board, "气泡确认拦下后");

        // 会话不可提交。
        board = ShelfBoard();
        piece = board.View.Data.ShelfSlots[0].Piece;
        Open(board, piece);
        board.Session.CanSubmit = false;
        ExpectBlocked(board, piece, "不可提交");
        board.Session.CanSubmit = true;
        ExpectShopBuyIsNotDirect(board, "不可提交拦下后");
    }

    /// <summary>
    /// 背包入口的“前往商城”只认显示批次里的真实在售：背包详情直购同链最后一件、未落地时链卡暂留可连点（SoldOut），转店隐藏、点了不开店；
    /// 同链另有真实在售时可转店，转店清栈。订单入口直购后改从背包打开，暂留照常显示但不计入转店；
    /// 背包直购后改从订单或进度弹窗打开，暂留计入转店（既存行为，见 spec #326 Further Notes）；改从信息栏打开暂留照常、转店恒显示。
    /// 商城入口始终不显示转店。
    /// </summary>
    private static void DetailShelfBackpackShopCountsOnlyRealSales()
    {
        const MergeDetailContext bag = MergeDetailContext.Backpack;

        // 背包详情直购第 0 格（限购 1）唯一一件；兜底池棋子的链上没有别的可售棋子。
        var board = ShelfBoard();
        var data = board.View.Data;
        int piece = data.ShelfSlots[0].Piece;
        Check.True(Open(board, piece, bag).GoShop, "购买前同链在售：背包入口可转店");
        var quote = Card(board, piece, "购买前").Sale;
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "背包详情直购唯一一件");
        ExpectHeld(board, piece, quote, "背包末件在飞");
        ExpectDetailBuyRejected(board, piece, MergeRejection.SoldOut, SubmitEntryCases.TextSoldOut, "背包末件在飞时连点");
        Check.Equal(1, DepotFlights(board).Length, "连点不起飞");
        Check.True(!data.Detail!.GoShop, "暂留不计入背包转店");
        board.Logic.GoShop();
        Check.Equal(0, board.View.ShopOpens, "背包末件在飞：不开店");
        Check.True(data.Detail is { Context: bag } && data.Detail.PieceId == piece, "仍在背包详情");

        // 同链另有真实在售：订单缺口要 48，货架第 0 格是 48（限购 1），同链 47 也在架。
        board = GapShelfBoard(OrderShelfTop);
        data = board.View.Data;
        Check.True(data.ShelfSlots[0].Piece == OrderShelfTop && SlotOf(board, OrderShelfLow) > 0, "受控货架：48 在第 0 格，同链 47 也在架");
        Open(board, OrderShelfTop, bag);
        quote = Card(board, OrderShelfTop, "直购 48 前").Sale;
        Check.True(board.Logic.BuyDetailPiece(OrderShelfTop, out _), "背包详情直购 48 唯一一件");
        ExpectHeld(board, OrderShelfTop, quote, "48 在飞");
        ExpectShownSale(board, OrderShelfLow, "同链 47");
        Check.True(data.Detail!.GoShop, "同链另有真实在售：背包入口可转店");
        board.Logic.GoShop();
        Check.Equal(1, board.View.ShopOpens, "转店：打开商城");
        Check.Equal(null, data.Detail, "转店：详情栈已清空");
        board.Logic.GoShop();
        Check.Equal(1, board.View.ShopOpens, "清栈后重复点击不再开店");

        // 订单入口直购后改从背包打开同一棋子：暂留照常显示，不计入转店；商城入口不显示转店。
        board = ShelfBoard();
        data = board.View.Data;
        piece = data.ShelfSlots[0].Piece;
        Open(board, piece, MergeDetailContext.Order);
        quote = Card(board, piece, "订单入口购买前").Sale;
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "订单入口直购唯一一件");
        Check.True(data.Detail!.GoShop, "订单入口：暂留计入转店");
        Check.True(!Open(board, piece, bag).GoShop, "改从背包打开：暂留不计入转店");
        ExpectHeld(board, piece, quote, "改从背包打开");
        board.Logic.GoShop();
        Check.Equal(0, board.View.ShopOpens, "改从背包打开：不开店");
        Check.True(!Open(board, piece, MergeDetailContext.Shop).GoShop, "改从商城打开：不显示转店");
        ExpectHeld(board, piece, quote, "改从商城打开");

        // 既存行为：背包直购后改从订单或进度弹窗打开，暂留计入转店，点了开店。
        board = ShelfBoard();
        data = board.View.Data;
        piece = data.ShelfSlots[0].Piece;
        Open(board, piece, bag);
        quote = Card(board, piece, "背包入口购买前").Sale;
        Check.True(board.Logic.BuyDetailPiece(piece, out _), "背包入口直购唯一一件");
        Check.True(!data.Detail!.GoShop, "背包入口：暂留不计入转店");
        foreach (var context in new[] { MergeDetailContext.Order, MergeDetailContext.DayReward })
        {
            Check.True(Open(board, piece, context).GoShop, $"改从 {context} 打开：暂留计入转店");
            ExpectHeld(board, piece, quote, $"改从 {context} 打开");
        }
        Check.True(Open(board, piece, MergeDetailContext.InfoBar).GoShop, "改从信息栏打开：恒显示转店");
        ExpectHeld(board, piece, quote, "改从信息栏打开");
        Check.True(!Open(board, piece, MergeDetailContext.Shop).GoShop, "背包直购后改从商城打开：不显示转店");
        Open(board, piece, MergeDetailContext.Order);
        board.Logic.GoShop();
        Check.Equal(1, board.View.ShopOpens, "订单入口按暂留转店：打开商城");
        Check.Equal(null, data.Detail, "订单入口转店：详情栈已清空");
        board.View.CompleteAll();
        Check.True(!Open(board, piece, MergeDetailContext.Order).GoShop, "落地后订单入口没有在售：不显示转店");
    }

    /// <summary>
    /// “前往商城”：货架已解锁、普通产品、入口不是商城，且入口是信息栏或链上至少有一颗在售；
    /// 发射器、前置物、资源棋子不显示。点击后关闭全部详情层（不发关闭后的提示）并打开商城。
    /// </summary>
    private static void GoShopVisibility()
    {
        var board = ShelfBoard();
        foreach (var (piece, context, shown, what) in new[]
                 {
                     (Plain, MergeDetailContext.InfoBar, true, "信息栏：普通产品总显示"),
                     (Plain, MergeDetailContext.Order, false, "订单：链上没有在售"),
                     (Plain, MergeDetailContext.DayReward, false, "经营日奖励：链上没有在售"),
                     (ShelfChainLow, MergeDetailContext.Order, true, "订单：当前棋子不在售，但链上 45 在售"),
                     (ShelfChainLow, MergeDetailContext.DayReward, true, "经营日奖励：链上 45 在售"),
                     (ShelfPool[0], MergeDetailContext.Order, true, "订单：当前棋子在售"),
                     (ShelfPool[0], MergeDetailContext.Shop, false, "商城入口不显示"),
                     (ShelfChainLow, MergeDetailContext.Shop, false, "商城入口：链上在售也不显示"),
                     (Emitter, MergeDetailContext.InfoBar, false, "发射器不显示"),
                     (PrerequisiteLow, MergeDetailContext.InfoBar, false, "前置物不显示"),
                     (GoldResource, MergeDetailContext.InfoBar, false, "资源棋子不显示")
                 })
            Check.Equal(shown, Open(board, piece, context).GoShop, what);

        board = ShelfBoard(unlockDay: 2);
        Check.True(!Open(board, Plain).GoShop, "货架未解锁：信息栏也不显示");
        board = ShelfBoard(settle: false);
        Check.True(Open(board, Plain).GoShop, "已解锁、货架还没生成：信息栏显示");
        Check.True(!Open(board, ShelfChainLow, MergeDetailContext.Order).GoShop, "货架还没生成：订单入口没有在售，不显示");

        // 点击：发射器页不响应；信息栏打开 70 后点，关闭全部层、不提示来源发射器 65，请求打开商城一次。
        board = ShelfBoard();
        Open(board, ProducingEmitter);
        board.Logic.GoShop();
        Check.Equal(0, board.View.ShopOpens, "不显示时点击没有效果");
        Check.True(board.View.Data.Detail != null, "不显示时详情页不关");
        Open(board, StageProduct);
        board.Logic.GoShop();
        Check.Equal(null, board.View.Data.Detail, "前往商城：详情页关闭");
        Check.Equal(0, board.View.Data.Hints.Count, "前往商城：不发关闭后的提示");
        Check.Equal(1, board.View.ShopOpens, "前往商城：打开商城");
        board.Logic.CloseDetail();
        Check.Equal(0, board.View.Data.Hints.Count, "返回栈已清空：再关没有效果");
    }

    /// <summary>订单 A 要 40×1、5×1（棋盘上都有，整单已齐），订单 B 要 41×1；货架有 40 与 41。</summary>
    private static Board OrderShelfBoard(int unlockDay = 1) => ShelfBoard(unlockDay, cells: "40N 5N 0E 0E",
        orders: [new(101, [new(40, 1), new(Plain, 1)], [Gold(1)]), new(102, [new(41, 1)], [Gold(1)])],
        days: [new(1, [], [101, 102])]);

    private static bool[] Badges(Board board, int orderId) =>
        board.View.Data.Orders.Single(order => order.OrderId == orderId).ShopBadges;

    /// <summary>需求项的“商城可购”标记只看该棋子在售（界面只在还缺且整单未齐时显示购物车）；不在售、售罄、货架未解锁时为假。</summary>
    private static void OrderRequirementShowsTheShopBadge()
    {
        var board = OrderShelfBoard();
        Check.True(board.View.Data.Orders.Single(order => order.OrderId == 101).Ready, "订单 A 整单已齐");
        Check.Sequence([true, false], Badges(board, 101), "A：40 在售（标记只看在售，与是否已够无关），5 不可售");
        Check.Sequence([true], Badges(board, 102), "B：41 在售");

        int slot = SlotOf(board, 41);
        for (int bought = 0; bought < ShelfLimits[slot]; bought++)
            Check.True(board.Logic.BuyShelfPiece(slot, out _), $"买 41 第 {bought + 1} 次");
        Check.Sequence([false], Badges(board, 102), "41 售罄：角标消失（按最新货架，不等落地）");
        Check.Sequence([true, false], Badges(board, 101), "A 不受影响");

        board = OrderShelfBoard(unlockDay: 2);
        Check.Sequence([false, false], Badges(board, 101), "货架未解锁：A 没有角标");
        Check.Sequence([false], Badges(board, 102), "货架未解锁：B 没有角标");
    }

    /// <summary>货架格的订单关系底框：棋子是订单栏里未完成订单的需求棋子；订单交付、完成动画播完离栏后按当前订单现算。</summary>
    private static void ShelfSlotMarksOrderPieces()
    {
        var board = OrderShelfBoard();
        bool Frame(int piece) => board.View.Data.ShelfSlots[SlotOf(board, piece)].OrderFrame;
        Check.Sequence([40, 41, 42, 43, 44, 45], board.View.Data.ShelfSlots.Select(slot => slot.Piece).Order(), "货架 6 格");
        Check.True(Frame(40) && Frame(41), "40、41 是订单需求：显示底框");
        Check.True(new[] { 42, 43, 44, 45 }.All(piece => !Frame(piece)), "其余格不显示底框");

        board.Logic.DeliverOrder(0);
        Check.True(Frame(40), "A 的完成动画还在播、仍在订单栏：40 仍显示底框");
        board.View.CompleteAll();
        Check.True(!Frame(40), "A 离栏后：40 不再显示底框");
        Check.True(Frame(41), "B 未完成：41 仍显示底框");
    }
}
