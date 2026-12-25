using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 买体力的固定用例：受控配置，预期逐条按 spec #191「规则」手工推导。
/// 商城配置默认取 spec #191 的示例数值（<see cref="CaseFixture.Shop"/>）：商品 1、每次 100、免费 1 次、阶梯价 [10,10,10,20,20,30,30]、
/// 购买后上限 999、日重置偏移 72000 秒。业务日序号 = floor((逻辑时间 − 72000) / 86400)：开局时间 1000 落在第 -1 天，
/// 72000 起是第 0 天，158400 起是第 1 天。
/// 状态行：体力/钻石 free 已用免费次数 tier 阶梯位置 day 阶梯所属业务日（完整状态再加 t 逻辑时间）。
/// 报价行：offer free|paid 当前价 划线原价（-1 为不显示）。
/// </summary>
internal static class ShopCases
{
    public static FixedCase[] Run() =>
    [
        FreeThenSteps(), DailyReset(), CapRejected(), NoDiamondRejected(), NoDiamondBeforeCap(), UnknownProductRejected(),
        BadSaveRejected(), NextBusinessDayStart()
    ];

    private static readonly MergeCommand Buy = MergeCommand.BuyStamina(1);

    /// <summary>首次免费、价格 0、阶梯不动、没有钻石事件；之后按 10、10、10、20、20、30、30 扣钻，末档封顶；当前价到末档后没有划线原价。</summary>
    private static FixedCase FreeThenSteps()
    {
        var script = new Script(Rules(Settings(initialStamina: 0, initialDiamond: 1000)));
        script.Open();
        script.Offer();
        script.Do(Buy);
        script.Offer();
        for (int i = 0; i < 4; i++)
            script.Do(Buy);
        script.Offer();
        for (int i = 0; i < 4; i++)
            script.Do(Buy);
        script.Offer();
        return script.Case("shop-stamina-free-then-steps",
            "open 0/1000 free0 tier0 day-1 t1000",
            "offer free 0 -1",
            "None 100/1000 free1 tier0 day-1 t1001 Res Stamina+100 from -1",
            "offer paid 10 30",
            "None 200/990 free1 tier1 day-1 t1002 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "None 300/980 free1 tier2 day-1 t1003 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "None 400/970 free1 tier3 day-1 t1004 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "None 500/950 free1 tier4 day-1 t1005 Res Diamond-20 from -1; Res Stamina+100 from -1",
            "offer paid 20 30",
            "None 600/930 free1 tier5 day-1 t1006 Res Diamond-20 from -1; Res Stamina+100 from -1",
            "None 700/900 free1 tier6 day-1 t1007 Res Diamond-30 from -1; Res Stamina+100 from -1",
            "None 800/870 free1 tier6 day-1 t1008 Res Diamond-30 from -1; Res Stamina+100 from -1",
            "None 900/840 free1 tier6 day-1 t1009 Res Diamond-30 from -1; Res Stamina+100 from -1",
            "offer paid 30 -1");
    }

    /// <summary>
    /// 开局 1000 在负数区（第 -1 天）：71999 仍是第 -1 天，阶梯不回；到 72000 进入第 0 天，投影和指令都回第一档，免费次数不恢复；
    /// 跨过多天直接到第 2 天同样只回第一档。
    /// </summary>
    private static FixedCase DailyReset()
    {
        var script = new Script(Rules(Settings(initialStamina: 0)));
        script.Do(1001, Buy);
        script.Do(1002, Buy);
        script.Do(1003, Buy);
        script.Do(71999, Buy);
        script.Project(71999);
        script.Project(72000);
        script.Offer(72000);
        script.Do(72000, Buy);
        script.Do(244805, Buy);
        return script.Case("shop-stamina-daily-reset",
            "None 100/100 free1 tier0 day-1 t1001 Res Stamina+100 from -1",
            "None 200/90 free1 tier1 day-1 t1002 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "None 300/80 free1 tier2 day-1 t1003 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "None 400/70 free1 tier3 day-1 t71999 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "project 71999 400/70 free1 tier3 day-1",
            "project 72000 400/70 free1 tier0 day0",
            "offer paid 10 30",
            "None 500/60 free1 tier1 day0 t72000 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "None 600/50 free1 tier1 day2 t244805 Res Diamond-10 from -1; Res Stamina+100 from -1");
    }

    /// <summary>买完正好 999 可以买；再买会到 1099，拒绝体力已达上限，钻石、体力、免费次数和阶梯都不变。</summary>
    private static FixedCase CapRejected()
    {
        var script = new Script(Rules(Settings(initialStamina: 899)));
        script.Do(Buy);
        script.Do(Buy);
        return script.Case("shop-stamina-cap-rejected",
            "None 999/100 free1 tier0 day-1 t1001 Res Stamina+100 from -1",
            "StaminaCapReached 999/100 free1 tier0 day-1 t1001");
    }

    /// <summary>免费那次不需要钻石；之后钻石 0 少于 10，拒绝钻石不足，状态不变。</summary>
    private static FixedCase NoDiamondRejected()
    {
        var script = new Script(Rules(Settings(initialDiamond: 0)));
        script.Do(Buy);
        script.Do(Buy);
        return script.Case("shop-stamina-no-diamond-rejected",
            "None 200/0 free1 tier0 day-1 t1001 Res Stamina+100 from -1",
            "NotEnoughDiamond 200/0 free1 tier0 day-1 t1001");
    }

    /// <summary>没有免费次数、体力 950：钻石 0 时先报钻石不足；钻石够 10 时才报体力已达上限。</summary>
    private static FixedCase NoDiamondBeforeCap()
    {
        var poor = new Script(Rules(Settings(initialStamina: 950, initialDiamond: 0), Shop(staminaFreePurchases: 0)));
        poor.Do(Buy);
        var rich = new Script(Rules(Settings(initialStamina: 950, initialDiamond: 10), Shop(staminaFreePurchases: 0)));
        rich.Do(Buy);
        return poor.Case("shop-stamina-no-diamond-before-cap", rich,
            "NotEnoughDiamond 950/0 free0 tier0 day-1 t1000",
            "StaminaCapReached 950/10 free0 tier0 day-1 t1000");
    }

    /// <summary>商品 ID 不是配置的体力商品时拒绝，不看钻石和体力。</summary>
    private static FixedCase UnknownProductRejected()
    {
        var script = new Script(Rules(Settings()));
        foreach (int product in new[] { 2, 0, -1 })
            script.Do(MergeCommand.BuyStamina(product));
        return script.Case("shop-stamina-unknown-product-rejected",
            "ProductNotFound 100/100 free0 tier0 day-1 t1000",
            "ProductNotFound 100/100 free0 tier0 day-1 t1000",
            "ProductNotFound 100/100 free0 tier0 day-1 t1000");
    }

    /// <summary>
    /// 存档恢复校验：免费次数 0 到 1、阶梯位置 0 到 6、阶梯所属业务日不晚于存档逻辑时间（1002，第 -1 天）的业务日；
    /// 越界的被拒，较早的业务日可以恢复（下一条指令结算时回第一档）。
    /// </summary>
    private static FixedCase BadSaveRejected()
    {
        var rules = Rules(Settings());
        var script = new Script(rules);
        script.Do(Buy);
        script.Do(Buy);
        var saved = script.Game.SaveState();
        var state = script.Game.State;
        string Restore(SavedField field, long value) => Restored(rules, Changed(saved, state, field, value));
        script.Note("as saved " + Restored(rules, saved));
        script.Note("tier at the last step " + Restore(SavedField.StaminaPriceTier, 6));
        script.Note("tier past the last step " + Restore(SavedField.StaminaPriceTier, 7));
        script.Note("negative tier " + Restore(SavedField.StaminaPriceTier, -1));
        script.Note("free used up " + Restore(SavedField.StaminaFreeUsed, 1));
        script.Note("free used beyond the table " + Restore(SavedField.StaminaFreeUsed, 2));
        script.Note("negative free used " + Restore(SavedField.StaminaFreeUsed, -1));
        script.Note("earlier business day " + Restore(SavedField.StaminaPriceDay, -5));
        script.Note("later business day " + Restore(SavedField.StaminaPriceDay, 0));
        return script.Case("shop-stamina-bad-save-rejected",
            "None 200/100 free1 tier0 day-1 t1001 Res Stamina+100 from -1",
            "None 300/90 free1 tier1 day-1 t1002 Res Diamond-10 from -1; Res Stamina+100 from -1",
            "as saved restored",
            "tier at the last step restored",
            "tier past the last step rejected",
            "negative tier rejected",
            "free used up restored",
            "free used beyond the table rejected",
            "negative free used rejected",
            "earlier business day restored",
            "later business day rejected");
    }

    /// <summary>
    /// 下一个业务日起点。偏移 72000：开局 1000 与 71999 都在第 -1 天，下一天从 72000 起；正好 72000 已是第 0 天，下一天从 158400 起；
    /// -14401 在第 -2 天（第 -1 天从 -14400 起），下一天从 -14400 起。偏移 0：0 是第 0 天，下一天从 86400 起；-1 在第 -1 天，下一天从 0 起。
    /// </summary>
    private static FixedCase NextBusinessDayStart()
    {
        var script = new Script(Rules(Settings()));
        foreach (long time in new long[] { 1000, 71999, 72000, -14401 })
            script.Note($"next {time} {MergeGame.NextBusinessDayStart(Shop(), time)}");
        foreach (long time in new long[] { 0, -1 })
            script.Note($"next {time} offset0 {MergeGame.NextBusinessDayStart(Shop(dayResetOffsetSeconds: 0), time)}");
        return script.Case("shop-next-business-day-start",
            "next 1000 72000",
            "next 71999 72000",
            "next 72000 158400",
            "next -14401 -14400",
            "next 0 offset0 86400",
            "next -1 offset0 0");
    }

    private sealed class Script(MergeRules rules) : CaseScript(rules)
    {
        /// <summary>记一行当前报价；给时间时报的是结算到那一刻的投影。</summary>
        public void Offer(long? time = null)
        {
            var offer = MergeGame.StaminaOffer(Game.Rules, time is { } at ? Game.Project(at) : Game.State);
            Note($"offer {(offer.Free ? "free" : "paid")} {offer.Price} {offer.OriginalPrice}");
        }

        protected override string State(IMergeQuery state, bool full) =>
            $"{state.Stamina}/{state.Diamond} free{state.StaminaFreeUsed} tier{state.StaminaPriceTier} day{state.StaminaPriceDay}" +
            (full ? $" t{state.LogicalTime}" : "");
    }

    /// <summary>1×2 棋盘、只有一种棋子：买体力不碰棋盘。</summary>
    private static MergeRules Rules(MergeSettings settings, MergeShopSettings? shop = null)
    {
        var initial = InitialCells(2, "1N 0E");
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, 2, 1, "shop-case", "v1", 7)],
            Settings = settings,
            Pieces =
            [
                new MergePiece(id: 1, kind: PieceKind.Product, resourceType: null, level: 1, chainId: 1, mergeResultId: 0,
                    resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0,
                    afterMergeDrops: [], emitter: null)
            ],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = Orders(),
            Days = Days(),
            Schedules = [],
            Shop = shop ?? Shop(),
            Tools = Tools(),
            Assist = Assist()
        });
    }
}
