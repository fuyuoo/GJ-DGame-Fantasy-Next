using DGame.SharedGameplay;
using static ControlledRules;

/// <summary>
/// 买体力的界面逻辑（spec #191）：体力不足请求打开弹窗、体力商品的显示参数、购买被拒的提示、扣钻与兑现时机、跨业务日的价格刷新。
/// 受控商城配置：免费 1 次，阶梯价 [10,10,10,20,20,30,30]，每次 100 体力，购买后上限 999，日重置偏移 72000 秒。
/// </summary>
internal static class ShopCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(StaminaShortageOpensThePopup), StaminaShortageOpensThePopup),
        (nameof(ShopShowsTheStaminaProduct), ShopShowsTheStaminaProduct),
        (nameof(ShopRejectionsShowTips), ShopRejectionsShowTips),
        (nameof(StaminaPurchaseChecksDiamondsBeforeInclusiveCap), StaminaPurchaseChecksDiamondsBeforeInclusiveCap),
        (nameof(ShopPurchaseSpendsNowAndLandsLater), ShopPurchaseSpendsNowAndLandsLater),
        (nameof(ShopPriceResetsAtTheBusinessDayStart), ShopPriceResetsAtTheBusinessDayStart)
    ];

    private const string TextStaminaCap = "#51000045";
    private const int DayResetOffset = 72000;

    /// <summary>经入口买一次体力并让表现播完，断言被接受。</summary>
    private static void Buy(Board board, string what)
    {
        Check.True(board.Logic.BuyStamina(out _), $"{what}：被接受");
        board.View.CompleteAll();
    }

    /// <summary>经入口买一次体力，断言未被接受且给出拒绝原因（弹窗按原因决定是否播不可购买音效）。</summary>
    private static void ExpectRejected(Board board, MergeRejection expected, string what)
    {
        Check.True(!board.Logic.BuyStamina(out var rejection), $"{what}：未接受");
        Check.Equal(expected, rejection, $"{what}：拒绝原因");
    }

    /// <summary>显示参数里的体力商品：免费标记、当前价、划线原价。</summary>
    private static void ExpectOffer(Board board, bool free, int price, int originalPrice, string what)
    {
        var data = board.View.Data;
        Check.Equal(free, data.StaminaFree, $"{what}：免费");
        Check.Equal(price, data.StaminaPrice, $"{what}：当前价");
        Check.Equal(originalPrice, data.StaminaOriginalPrice, $"{what}：划线原价");
    }

    /// <summary>点击发射器体力不足：假界面收到打开弹窗、没有文字提示；自动补位因体力不足不能补位时不提交、不打开。</summary>
    private static void StaminaShortageOpensThePopup()
    {
        var board = new Board(Build(2, "20N 0E", Settings(initialStamina: 0)));
        board.Logic.Tap(0);
        SubmitEntryCases.ExpectTip(board, "体力不足时点击发射器", () => board.Logic.Tap(0), MergeRejection.NotEnoughStamina, null);
        Check.Equal(1, board.View.StaminaPopups, "点击发射器体力不足：打开弹窗");

        // 自动发射器每件耗 1 体力，体力为 0：页面不提交自动补位，也不打开弹窗。
        board = new Board(Build(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E", Settings(initialStamina: 0, autoEmitterStaminaCost: 1)));
        board.Tick(3);
        Check.Equal(0, board.Session.Submitted.Count, "体力不足时不提交自动补位");
        Check.Equal(0, board.View.StaminaPopups, "自动补位不打开弹窗");
        Check.Equal(0, board.View.Tips.Count, "自动补位不提示");
    }

    /// <summary>免费、有价、末档三种状态：免费时价格 0、没有划线原价；有价时划线原价为末档价；到末档后没有划线原价。</summary>
    private static void ShopShowsTheStaminaProduct()
    {
        var board = new Board(Build(2, "5N 0E"));
        var data = board.View.Data;
        Check.Equal(100, data.StaminaPerPurchase, "每次购买的体力");
        Check.Equal("#51000046(2)", data.StaminaRecovery, "说明文字的分钟数取体力恢复间隔（120 秒）");
        ExpectOffer(board, free: true, price: 0, originalPrice: -1, "免费");

        Buy(board, "免费购买");
        ExpectOffer(board, free: false, price: 10, originalPrice: 30, "第一档");
        for (int tier = 1; tier <= 3; tier++)
            Buy(board, $"第 {tier} 次付费");
        ExpectOffer(board, free: false, price: 20, originalPrice: 30, "第四档");
        Buy(board, "第 4 次付费");
        Buy(board, "第 5 次付费");
        ExpectOffer(board, free: false, price: 30, originalPrice: -1, "末档");
    }

    /// <summary>钻石不足、买完超过购买后体力上限各给一条提示，入口返回未接受。</summary>
    private static void ShopRejectionsShowTips()
    {
        var board = new Board(Build(2, "5N 0E", Settings(initialDiamond: 5)));
        Buy(board, "免费购买");
        SubmitEntryCases.ExpectTip(board, "钻石不足时买体力", () => ExpectRejected(board, MergeRejection.NotEnoughDiamond, "钻石不足"),
            MergeRejection.NotEnoughDiamond, SubmitEntryCases.TextNoDiamond);

        board = new Board(Build(2, "5N 0E", Settings(initialStamina: 900)));
        SubmitEntryCases.ExpectTip(board, "买完超过上限", () => ExpectRejected(board, MergeRejection.StaminaCapReached, "超过上限"),
            MergeRejection.StaminaCapReached, TextStaminaCap);
        Check.Equal(0, board.View.StaminaPopups, "购买被拒不打开弹窗");
    }

    private static void StaminaPurchaseChecksDiamondsBeforeInclusiveCap()
    {
        var shop = new MergeShopSettings(StaminaProduct, 100, 0, [10, 20], 999, DayResetOffset, Shop().Shelf);
        var exact = new Board(Build(2, "5N 0E", Settings(initialStamina: 899, initialDiamond: 10), shop: shop));
        Buy(exact, "恰好达到购买后上限");
        Check.Equal(999, exact.View.Data.Stamina, "到账一份");
        Check.Equal(0, exact.View.Data.Diamond, "扣除第一档价格");
        ExpectOffer(exact, false, 20, -1, "已到末档");

        foreach (int diamond in new[] { 9, 10 })
        {
            var over = new Board(Build(2, "5N 0E", Settings(initialStamina: 900, initialDiamond: diamond), shop: shop));
            var reason = diamond == 9 ? MergeRejection.NotEnoughDiamond : MergeRejection.StaminaCapReached;
            ExpectRejected(over, reason, "超过上限时优先检查钻石");
            Check.Equal(900, over.View.Data.Stamina, "拒绝不加体力");
            Check.Equal(diamond, over.View.Data.Diamond, "拒绝不扣钻");
            ExpectOffer(over, false, 10, 20, "拒绝不推进阶梯");
            Check.True(!over.View.Pending.Any(), "拒绝不飞");
        }
    }

    /// <summary>付费购买：钻石在提交时立即扣减显示，体力在体力收益的表现落地后才增加。</summary>
    private static void ShopPurchaseSpendsNowAndLandsLater()
    {
        var board = new Board(Build(2, "5N 0E"));
        int stamina = board.View.Data.Stamina;
        Check.True(board.Logic.BuyStamina(out _), "免费购买被接受");
        Check.Equal(stamina, board.View.Data.Stamina, "免费购买：落地前体力不变");
        board.View.CompleteAll();
        Check.Equal(stamina + 100, board.View.Data.Stamina, "免费购买：落地后体力增加");

        stamina = board.View.Data.Stamina;
        int diamond = board.View.Data.Diamond;
        Check.True(board.Logic.BuyStamina(out _), "付费购买被接受");
        Check.Equal(diamond - 10, board.View.Data.Diamond, "扣钻立即显示");
        Check.Equal(stamina, board.View.Data.Stamina, "落地前体力不变");
        var gain = board.View.Pending.Single(play => play.Event.Kind == MergeEventKind.ResourceChanged &&
                                                     play.Event.ResourceType == RewardType.Stamina);
        gain.Land();
        Check.Equal(stamina + 100, board.View.Data.Stamina, "落地后体力增加");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "表现播完");
    }

    /// <summary>商城开着跨过业务日起点（UTC 20:00）：起点前一秒价格不变，到起点时整体重算，价格回第一档。</summary>
    private static void ShopPriceResetsAtTheBusinessDayStart()
    {
        var board = new Board(Build(2, "5N 0E"));
        Buy(board, "免费购买");
        for (int tier = 1; tier <= 3; tier++)
            Buy(board, $"第 {tier} 次付费");
        ExpectOffer(board, free: false, price: 20, originalPrice: 30, "第四档");

        long start = ((Fixture.OpeningTime - DayResetOffset) / 86400 + 1) * 86400 + DayResetOffset;
        board.Session.LogicalTime = start - 1;
        board.Tick();
        ExpectOffer(board, free: false, price: 20, originalPrice: 30, "业务日起点前一秒");
        board.Session.LogicalTime = start;
        board.Tick();
        ExpectOffer(board, free: false, price: 10, originalPrice: 30, "到业务日起点");
    }
}
