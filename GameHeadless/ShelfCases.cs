using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 货架（spec #200「规则」）的固定用例：商城结算与货架生成，买货架棋子与付费刷新。受控配置，解锁经营日用商城配置覆盖，不靠打到第 4 天。
/// 自建棋子表（商城钻石价 0 的不可售）：
/// 链 1：11（价 0）→ 12（4）→ 13（7）→ 14（15）；链 2：21（0）→ 22（5）→ 23（9）；链 4：41（2）→ 42（3）；
/// 兜底棋子 51–56（价 2–7）、58（8）与不可售的 57（0）。兜底池 [57,51,52,53,54,55,56,58,51]：去重后可售 7 个。
/// 订单 101 [13×2, 22×3]、102 [14×1, 41×2, 21×1]、201 [13×2, 22×2, 41×2]、202 [22×2]、301 [13×1]、302 [21×1]。
/// 刷新间隔 21600 秒：开局 1000 在刷新点 0，下一个刷新点 21600。钻石默认 100，付费刷新阶梯价 [10,20,30,50]。
/// 状态行：r 货架版本 pt 所属刷新点 paid 付费刷新次数 [每格 棋子x剩余，打折的再加 @折扣]（完整状态再加 t 逻辑时间）。
/// 生成结果由固定种子决定，逐格内容是实测值；它们满足的性质（第 0 格只差一个、互不相同、都可售、剩余等于限购）另起一行写死。
/// 买和付费刷新的用例多数从同一个货架出发：订单 101、102，棋盘上一个 13、一个 41，开局后第 1 条指令结算，
/// 货架 [14x1 13x2 51x2 41x3 52x3 12x3]（价 15、7、2、2、3、4，没有折扣）。
/// </summary>
internal static class ShelfCases
{
    /// <param name="formal">正式配置，只核对哪些棋子可售。</param>
    public static FixedCase[] Run(MergeRules formal) =>
    [
        LevelOneNotSold(formal),
        LockedBeforeUnlockDay(), GeneratesFromOrderGaps(), SellsLowerLevel(), FallbackWhenNoGap(),
        RefreshesOnceAfterLongOffline(), NothingToSettleRejected(), BadSaveRejected(),
        BuyDiscountFirstOnly(), SoldOutRejected(), StaleRevisionRejected(), BadSlotRejected(), NoDiamondRejected(),
        BuyAndRefreshLockedBeforeUnlockDay(), ExpiredRejected(), NeverGeneratedRejected(), PaidRefreshSteps(), OnSaleQuery()
    ];

    private static readonly MergeCommand Settle = MergeCommand.SettleShop();
    private const int Interval = 21600;
    private const string GapBoard = "13N 41N 0E 0E 0E 0E 0E 0E";
    private static readonly int[][] GapDays = [[101, 102]];

    /// <summary>正式棋子表里 1 级棋子都不可售（spec #553，同策划版货架）：缺 2 级棋子时，“卖低一级”也不会摆出它。列出违反的棋子。</summary>
    private static FixedCase LevelOneNotSold(MergeRules formal) => new("shop-shelf-level-one-not-sold", ["level 1 sellable []"],
        [$"level 1 sellable [{string.Join(",", formal.Pieces.Values.Where(piece => piece.Level == 1 && piece.ShelfSellable).Select(piece => piece.Id).Order())}]"]);

    /// <summary>
    /// 解锁经营日 2：第 1 天结算被拒为货架未解锁、状态不变；交付 301、领日奖励到第 2 天后结算通过（货架还没生成过，算过期）。
    /// 第 2 天的订单 302 只缺不可售的 21，货架取兜底池。
    /// </summary>
    private static FixedCase LockedBeforeUnlockDay()
    {
        var script = new Script(Rules("13N 0E 0E 0E 0E 0E 0E 0E", [[301], [302]], shelfUnlockDay: 2));
        script.Query();
        script.Do(Settle);
        script.Setup(1002, MergeCommand.DeliverOrder(301), 1);
        script.Setup(1003, MergeCommand.ClaimDayReward(), 1);
        script.Query();
        script.Do(1004, Settle);
        script.FromPool();
        return script.Case("shop-shelf-locked-before-unlock-day",
            "query unlocked False expired True next 21600",
            "ShelfLocked r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1000",
            "query unlocked True expired True next 21600",
            "None r1 pt0 paid0 [51x1 58x2 55x2 54x3 52x3 53x3] t1004 Shelf r1 settle",
            "all from pool True");
    }

    /// <summary>
    /// 订单 101、102，棋盘上有一个 13、一个 41。缺口：13 差 1（只差一个）、22 差 3、14 差 1（只差一个）、41 差 1（只差一个）、
    /// 21 差 1 但不可售被去掉。候选 [13, 22, 14, 41]，第 0 格从 {13, 14, 41} 里取；6 格互不相同，都可售，剩余等于限购 [1,2,2,3,3,3]。
    /// 结算后货架不再过期。
    /// 在场上限改为 1 时 102 是候场订单，只剩 101 的缺口 13、22：第 0 格一定是 13，货架上没有 102 要的 14、41。
    /// </summary>
    private static FixedCase GeneratesFromOrderGaps()
    {
        var script = new Script(Rules("13N 41N 0E 0E 0E 0E 0E 0E", [[101, 102]]));
        script.Query();
        script.Do(Settle);
        script.Properties([13, 14, 41]);
        script.Query();
        var limited = new Script(Rules("13N 41N 0E 0E 0E 0E 0E 0E", [[101, 102]], activeOrderLimit: 1));
        limited.Do(Settle);
        limited.Properties([13]);
        limited.Note($"no waiting order piece {!limited.Game.State.ShelfPieces.Any(piece => piece is 14 or 41)}");
        return script.Case("shop-shelf-generates-from-order-gaps", limited,
            "query unlocked True expired True next 21600",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "slot0 last-one True",
            "distinct 6",
            "sellable True",
            "remaining = limits True",
            "query unlocked True expired False next 21600",
            "None r1 pt0 paid0 [13x1 51x2 52x2 53x3 22x3 12x3] t1001 Shelf r1 settle",
            "slot0 last-one True",
            "distinct 6",
            "sellable True",
            "remaining = limits True",
            "no waiting order piece True");
    }

    /// <summary>
    /// 订单 201，棋盘上一个 13、一个 41：候选 13、41（都只差一个，权重 3）与 22（差 2，权重 1）。
    /// 卖低一级的概率 10000 时第 1–5 格每格都改卖低一级：13 的低一级 12 可售，卖 12；41 是链底没有低一级，卖本级 41。
    /// 固定种子下第 1–3 格抽到 41、41、13，第 4、5 格抽到的也是 13 或 41：第 3 格卖 13 的低一级 12，
    /// 其余与前面重复的格按兜底池顺序换成 51、52、53。
    /// 概率 0 时随机数取用次数相同、抽到的候选相同，第 3 格卖 13 本身，与第 0 格重复，也换成兜底池的棋子，货架上没有 12。
    /// 订单 202 只有 22：概率 10000 时 22 的低一级 21 不可售，第 1–5 格都卖本级 22，全部重复换成兜底池，没有 21。
    /// </summary>
    private static FixedCase SellsLowerLevel()
    {
        const string board = "13N 41N 0E 0E 0E 0E 0E 0E";
        var always = new Script(Rules(board, [[201]], shelfLowerLevelChance: 10000));
        always.Do(Settle);
        always.Slots("chance 10000");
        var never = new Script(Rules(board, [[201]], shelfLowerLevelChance: 0));
        never.Do(Settle);
        never.Slots("chance 0");
        var unsellable = new Script(Rules("0E 0E 0E 0E 0E 0E 0E 0E", [[202]], shelfLowerLevelChance: 10000));
        unsellable.Do(Settle);
        unsellable.Slots("unsellable lower");
        return always.Case("shop-shelf-sells-lower-level", [never, unsellable],
            "None r1 pt0 paid0 [13x1 41x2 51x2 12x3 52x3 53x3] t1001 Shelf r1 settle",
            "chance 10000 slot0 13 slots1-5 [41,51,12,52,53]",
            "None r1 pt0 paid0 [13x1 41x2 51x2 52x3 53x3 54x3] t1001 Shelf r1 settle",
            "chance 0 slot0 13 slots1-5 [41,51,52,53,54]",
            "None r1 pt0 paid0 [22x1 51x2 52x2 53x3 54x3 55x3] t1001 Shelf r1 settle",
            "unsellable lower slot0 22 slots1-5 [51,52,53,54,55]");
    }

    /// <summary>
    /// 没有可售的缺口时 6 格都来自兜底池（去掉不可售的 57 与重复的 51 后洗牌取前 6 个）：
    /// 订单 301 的 13 棋盘上已有、302 只缺不可售的 21；当天订单全部完成（只有 301，交付后）同样取兜底池。
    /// </summary>
    private static FixedCase FallbackWhenNoGap()
    {
        var covered = new Script(Rules("13N 0E 0E 0E 0E 0E 0E 0E", [[301, 302]]));
        covered.Do(Settle);
        covered.FromPool();
        var done = new Script(Rules("13N 0E 0E 0E 0E 0E 0E 0E", [[301]]));
        done.Do(MergeCommand.DeliverOrder(301));
        done.Do(Settle);
        done.FromPool();
        return covered.Case("shop-shelf-fallback-when-no-gap", done,
            "None r1 pt0 paid0 [58x1 56x2 51x2 52x3 54x3 53x3] t1001 Shelf r1 settle",
            "all from pool True",
            "None r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1001 Deliver 13 from 0 to #301; Order #301 done at 0; Res Gold+4 from -1; DayReady 1",
            "None r1 pt0 paid0 [54x1 51x2 53x2 58x3 52x3 55x3] t1002 Shelf r1 settle",
            "all from pool True");
    }

    /// <summary>
    /// 第一次结算后把付费刷新次数改成 2（付费刷新是 #204 的指令，这里用存档摆出来），离线跨 3 个刷新点（到 1001 + 3 × 21600 = 65801，
    /// 刷新点 3）再结算：只生成一次，版本 1 → 2，所属刷新点 0 → 3，付费刷新次数归零；同一时刻再结算被拒为无需结算。
    /// </summary>
    private static FixedCase RefreshesOnceAfterLongOffline()
    {
        var script = new Script(Rules("13N 41N 0E 0E 0E 0E 0E 0E", [[101, 102]]));
        script.Setup(1001, Settle, 1);
        script.Reload(SavedField.ShelfPaidRefreshes, 2);
        script.Show();
        long back = 1001 + 3 * Interval;
        script.Project(back);
        script.Query(back);
        script.Do(back, Settle);
        script.Do(back, Settle);
        return script.Case("shop-settle-refreshes-once-after-long-offline",
            "state r1 pt0 paid2 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "project 65801 r1 pt0 paid2 [14x1 13x2 51x2 41x3 52x3 12x3]",
            "query unlocked True expired True next 86400",
            "None r2 pt3 paid0 [13x1 41x2 12x2 51x3 52x3 53x3] t65801 Shelf r2 settle",
            "NothingToSettle r2 pt3 paid0 [13x1 41x2 12x2 51x3 52x3 53x3] t65801");
    }

    /// <summary>
    /// 结算后到下一个刷新点前（21599）再结算被拒为无需结算，状态（含逻辑时间）与摘要都不变；
    /// 正好到 21600（刷新点 1）时过期，结算通过。
    /// </summary>
    private static FixedCase NothingToSettleRejected()
    {
        var script = new Script(Rules("13N 41N 0E 0E 0E 0E 0E 0E", [[101, 102]]));
        script.Do(Settle);
        string before = script.Game.ComputeStateDigest(0);
        script.Do(21599, Settle);
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(0) == before}");
        script.Query();
        script.Do(21600, Settle);
        return script.Case("shop-settle-nothing-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "NothingToSettle r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "digest unchanged True",
            "query unlocked True expired False next 21600",
            "None r2 pt1 paid0 [41x1@4000 13x2 51x2@5000 52x3 14x3 12x3] t21600 Shelf r2 settle");
    }

    /// <summary>
    /// 存档恢复校验：版本 ≥ 0；所属刷新点不晚于存档时间的刷新点（1001 在刷新点 0）；付费刷新次数 0 到 3；
    /// 版本为 0 时 6 格全 0，否则棋子存在且可售、剩余 0 到该格限购、折扣为 0 或配置里的某一档。
    /// </summary>
    private static FixedCase BadSaveRejected()
    {
        var rules = Rules("13N 41N 0E 0E 0E 0E 0E 0E", [[101, 102]]);
        var script = new Script(rules);
        script.Do(Settle);
        var saved = script.Game.SaveState();
        var state = script.Game.State;
        string Restore(SavedField field, long value, int slot = 0) => Restored(rules, Changed(saved, state, field, value, slot));
        script.Note("as saved " + Restored(rules, saved));
        script.Note("unknown piece " + Restore(SavedField.ShelfPiece, 999));
        script.Note("unsellable piece " + Restore(SavedField.ShelfPiece, 11));
        script.Note("remaining at the limit " + Restore(SavedField.ShelfRemaining, 3, 5));
        script.Note("remaining over the limit " + Restore(SavedField.ShelfRemaining, 2, 0));
        script.Note("remaining sold out " + Restore(SavedField.ShelfRemaining, 0, 0));
        script.Note("negative remaining " + Restore(SavedField.ShelfRemaining, -1, 0));
        script.Note("configured discount " + Restore(SavedField.ShelfFirstDiscount, 6000, 1));
        script.Note("unknown discount " + Restore(SavedField.ShelfFirstDiscount, 7000, 1));
        script.Note("negative revision " + Restore(SavedField.ShelfRevision, -1));
        script.Note("revision 0 with slots " + Restore(SavedField.ShelfRevision, 0));
        script.Note("later refresh point " + Restore(SavedField.ShelfRefreshPoint, 1));
        script.Note("earlier refresh point " + Restore(SavedField.ShelfRefreshPoint, -1));
        script.Note("paid refreshes at the last step " + Restore(SavedField.ShelfPaidRefreshes, 3));
        script.Note("paid refreshes past the last step " + Restore(SavedField.ShelfPaidRefreshes, 4));
        script.Note("negative paid refreshes " + Restore(SavedField.ShelfPaidRefreshes, -1));
        var blank = MergeGame.Create(rules, OpeningTime);
        string Blank(SavedField field, long value) =>
            Restored(rules, Changed(blank.SaveState(), blank.State, field, value));
        script.Note("never generated with a piece " + Blank(SavedField.ShelfPiece, 51));
        return script.Case("shop-shelf-bad-save-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "as saved restored",
            "unknown piece rejected",
            "unsellable piece rejected",
            "remaining at the limit restored",
            "remaining over the limit rejected",
            "remaining sold out restored",
            "negative remaining rejected",
            "configured discount restored",
            "unknown discount rejected",
            "negative revision rejected",
            "revision 0 with slots rejected",
            "later refresh point rejected",
            "earlier refresh point restored",
            "paid refreshes at the last step restored",
            "paid refreshes past the last step rejected",
            "negative paid refreshes rejected",
            "never generated with a piece rejected");
    }

    /// <summary>
    /// 结算后用存档给第 1 格（13，价 7）摆上首购折扣 4000、第 2 格（51，价 2）摆上 3000：
    /// 第 1 格首购价 7 × 4000 / 10000 = 2.8 向下取整为 2，第二次恢复原价 7；第 2 格 2 × 3000 / 10000 = 0.6 取整为 0，按最低 1 收。
    /// 每次购买先扣钻（资源变化事件）再入临时奖励仓（来源 -1），剩余减 1，折扣清零。
    /// </summary>
    private static FixedCase BuyDiscountFirstOnly()
    {
        var script = new Script(Rules(GapBoard, GapDays));
        script.Setup(1001, Settle, 1);
        script.Reload(SavedField.ShelfFirstDiscount, 4000, 1);
        script.Reload(SavedField.ShelfFirstDiscount, 3000, 2);
        script.Show();
        script.Prices();
        script.Do(MergeCommand.BuyShelfPiece(1, 1));
        script.Do(MergeCommand.BuyShelfPiece(1, 1));
        script.Do(MergeCommand.BuyShelfPiece(1, 2));
        script.Prices();
        script.Purse();
        return script.Case("shop-shelf-buy-discount-first-only",
            "state r1 pt0 paid0 [14x1 13x2@4000 51x2@3000 41x3 52x3 12x3] t1001",
            "prices [15 7>2 2>1 2 3 4] refresh 10",
            "None r1 pt0 paid0 [14x1 13x1 51x2@3000 41x3 52x3 12x3] t1002 Res Diamond-2 from -1; Depot 13 x1 from -1",
            "None r1 pt0 paid0 [14x1 13x0 51x2@3000 41x3 52x3 12x3] t1003 Res Diamond-7 from -1; Depot 13 x1 from -1",
            "None r1 pt0 paid0 [14x1 13x0 51x1 41x3 52x3 12x3] t1004 Res Diamond-1 from -1; Depot 51 x1 from -1",
            "prices [15 7 2 2 3 4] refresh 10",
            "diamond 90 depot [13,13,51]");
    }

    /// <summary>第 0 格限购 1：买一次后剩余 0，再买被拒为已售罄，状态与摘要不变；同一刻买别的格照常通过。</summary>
    private static FixedCase SoldOutRejected()
    {
        var script = new Script(Rules(GapBoard, GapDays));
        script.Do(Settle);
        script.Do(MergeCommand.BuyShelfPiece(1, 0));
        string before = script.Game.ComputeStateDigest(0);
        script.Do(MergeCommand.BuyShelfPiece(1, 0));
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(0) == before}");
        script.Do(MergeCommand.BuyShelfPiece(1, 3));
        return script.Case("shop-shelf-sold-out-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "None r1 pt0 paid0 [14x0 13x2 51x2 41x3 52x3 12x3] t1002 Res Diamond-15 from -1; Depot 14 x1 from -1",
            "SoldOut r1 pt0 paid0 [14x0 13x2 51x2 41x3 52x3 12x3] t1002",
            "digest unchanged True",
            "None r1 pt0 paid0 [14x0 13x2 51x2 41x2 52x3 12x3] t1004 Res Diamond-2 from -1; Depot 41 x1 from -1");
    }

    /// <summary>
    /// 付费刷新后货架是第 2 版：带旧版本 1 或还不存在的版本 3 买、刷新都被拒为货架已变化，状态与摘要不变；
    /// 旧版本加越界格下标同样先判货架已变化。带当前版本 2 照常通过。
    /// </summary>
    private static FixedCase StaleRevisionRejected()
    {
        var script = new Script(Rules(GapBoard, GapDays));
        script.Do(Settle);
        script.Do(MergeCommand.RefreshShelf(1));
        string before = script.Game.ComputeStateDigest(0);
        script.Do(MergeCommand.BuyShelfPiece(1, 0));
        script.Do(MergeCommand.BuyShelfPiece(3, 0));
        script.Do(MergeCommand.BuyShelfPiece(1, 6));
        script.Do(MergeCommand.RefreshShelf(1));
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(0) == before}");
        script.Do(MergeCommand.BuyShelfPiece(2, 0));
        return script.Case("shop-shelf-stale-revision-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "None r2 pt0 paid1 [13x1 41x2 12x2 51x3 52x3 53x3] t1002 Res Diamond-10 from -1; Shelf r2 paid",
            "ShelfChanged r2 pt0 paid1 [13x1 41x2 12x2 51x3 52x3 53x3] t1002",
            "ShelfChanged r2 pt0 paid1 [13x1 41x2 12x2 51x3 52x3 53x3] t1002",
            "ShelfChanged r2 pt0 paid1 [13x1 41x2 12x2 51x3 52x3 53x3] t1002",
            "ShelfChanged r2 pt0 paid1 [13x1 41x2 12x2 51x3 52x3 53x3] t1002",
            "digest unchanged True",
            "None r2 pt0 paid1 [13x0 41x2 12x2 51x3 52x3 53x3] t1007 Res Diamond-7 from -1; Depot 13 x1 from -1");
    }

    /// <summary>格下标不在 0–5（6、-1）时买被拒为商品不存在，状态不变。</summary>
    private static FixedCase BadSlotRejected()
    {
        var script = new Script(Rules(GapBoard, GapDays));
        script.Do(Settle);
        string before = script.Game.ComputeStateDigest(0);
        script.Do(MergeCommand.BuyShelfPiece(1, 6));
        script.Do(MergeCommand.BuyShelfPiece(1, -1));
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(0) == before}");
        return script.Case("shop-shelf-bad-slot-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "ProductNotFound r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "ProductNotFound r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "digest unchanged True");
    }

    /// <summary>
    /// 钻石 9：买第 0 格（价 15）被拒为钻石不足，付费刷新（第一档 10）同样被拒，状态与摘要不变；
    /// 买第 1 格（价 7）够钱，通过后剩 2 钻。
    /// </summary>
    private static FixedCase NoDiamondRejected()
    {
        var script = new Script(Rules(GapBoard, GapDays, initialDiamond: 9));
        script.Do(Settle);
        string before = script.Game.ComputeStateDigest(0);
        script.Do(MergeCommand.BuyShelfPiece(1, 0));
        script.Do(MergeCommand.RefreshShelf(1));
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(0) == before}");
        script.Do(MergeCommand.BuyShelfPiece(1, 1));
        script.Purse();
        return script.Case("shop-shelf-no-diamond-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "NotEnoughDiamond r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "NotEnoughDiamond r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "digest unchanged True",
            "None r1 pt0 paid0 [14x1 13x1 51x2 41x3 52x3 12x3] t1004 Res Diamond-7 from -1; Depot 13 x1 from -1",
            "diamond 2 depot [13]");
    }

    /// <summary>
    /// 解锁经营日 2，第 1 天：买和付费刷新都被拒为货架未解锁（先于货架已变化：此时货架还没生成过）。
    /// 把解锁经营日 1 下生成的货架存档读进解锁经营日 2 的配置（第 1 天、没过期），买和刷新同样被拒为货架未解锁。
    /// </summary>
    private static FixedCase BuyAndRefreshLockedBeforeUnlockDay()
    {
        var unlocked = new Script(Rules(GapBoard, GapDays));
        unlocked.Do(Settle);
        var script = new Script(Rules(GapBoard, GapDays, shelfUnlockDay: 2));
        script.Do(MergeCommand.BuyShelfPiece(0, 0));
        script.Do(MergeCommand.RefreshShelf(0));
        script.Load(unlocked.Game.SaveState());
        script.Do(MergeCommand.BuyShelfPiece(1, 0));
        script.Do(MergeCommand.RefreshShelf(1));
        return unlocked.Case("shop-shelf-buy-and-refresh-locked-before-unlock-day", script,
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "ShelfLocked r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1000",
            "ShelfLocked r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1000",
            "ShelfLocked r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "ShelfLocked r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001");
    }

    /// <summary>
    /// 刷新点 0 的货架到 21600（刷新点 1）过期：带当前版本买和付费刷新都被拒为货架已变化，状态（含逻辑时间）与摘要不变；
    /// 结算换到第 2 版后照常能买。
    /// </summary>
    private static FixedCase ExpiredRejected()
    {
        var script = new Script(Rules(GapBoard, GapDays));
        script.Do(Settle);
        string before = script.Game.ComputeStateDigest(0);
        script.Do(Interval, MergeCommand.BuyShelfPiece(1, 1));
        script.Do(Interval, MergeCommand.RefreshShelf(1));
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(0) == before}");
        script.Do(Interval, Settle);
        script.Do(Interval, MergeCommand.BuyShelfPiece(2, 1));
        return script.Case("shop-shelf-expired-rejected",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "ShelfChanged r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "ShelfChanged r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001",
            "digest unchanged True",
            "None r2 pt1 paid0 [14x1@4000 41x2 51x2 52x3 53x3 54x3@5000] t21600 Shelf r2 settle",
            "None r2 pt1 paid0 [14x1@4000 41x1 51x2 52x3 53x3 54x3@5000] t21600 Res Diamond-2 from -1; Depot 41 x1 from -1");
    }

    /// <summary>已解锁但货架还没生成过（版本 0）：买、付费刷新都被拒为货架已变化，越界格下标也一样（先判货架）。不会绕过首次结算。</summary>
    private static FixedCase NeverGeneratedRejected()
    {
        var script = new Script(Rules(GapBoard, GapDays));
        script.Do(MergeCommand.BuyShelfPiece(0, 0));
        script.Do(MergeCommand.BuyShelfPiece(0, 9));
        script.Do(MergeCommand.RefreshShelf(0));
        return script.Case("shop-shelf-never-generated-rejected",
            "ShelfChanged r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1000",
            "ShelfChanged r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1000",
            "ShelfChanged r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1000");
    }

    /// <summary>
    /// 钻石 200，同一刷新点内连续付费刷新 5 次：依次扣 10、20、30、50、50（末档封顶），付费刷新次数 1、2、3、3、3，
    /// 每次版本加 1、所属刷新点仍是 0。同一刷新点内结算被拒为无需结算；到 21600 结算后付费刷新次数归零，刷新价回到 10。
    /// </summary>
    private static FixedCase PaidRefreshSteps()
    {
        var script = new Script(Rules(GapBoard, GapDays, initialDiamond: 200));
        script.Do(Settle);
        for (int i = 0; i < 5; i++)
        {
            script.Do(MergeCommand.RefreshShelf(script.Game.State.ShelfRevision));
            script.Prices();
        }
        script.Purse();
        script.Do(Settle);
        script.Do(Interval, Settle);
        script.Prices();
        return script.Case("shop-shelf-paid-refresh-steps",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "None r2 pt0 paid1 [13x1 41x2 12x2 51x3 52x3 53x3] t1002 Res Diamond-10 from -1; Shelf r2 paid",
            "prices [7 2 4 2 3 4] refresh 20",
            "None r3 pt0 paid2 [41x1@4000 13x2 51x2@5000 52x3 14x3 12x3] t1003 Res Diamond-20 from -1; Shelf r3 paid",
            "prices [2>1 7 2>1 3 15 4] refresh 30",
            "None r4 pt0 paid3 [14x1@4000 41x2 51x2 52x3 53x3 54x3@5000] t1004 Res Diamond-30 from -1; Shelf r4 paid",
            "prices [15>6 2 2 3 4 5>2] refresh 50",
            "None r5 pt0 paid3 [13x1 14x2 22x2@3000 51x3@5000 52x3 53x3] t1005 Res Diamond-50 from -1; Shelf r5 paid",
            "prices [7 15 5>1 2>1 3 4] refresh 50",
            "None r6 pt0 paid3 [41x1 22x2 13x2 51x3 52x3 53x3] t1006 Res Diamond-50 from -1; Shelf r6 paid",
            "prices [2 5 7 2 3 4] refresh 50",
            "diamond 40 depot []",
            "NothingToSettle r6 pt0 paid3 [41x1 22x2 13x2 51x3 52x3 53x3] t1006",
            "None r7 pt1 paid0 [14x1 22x2 13x2 41x3 51x3 52x3] t21600 Shelf r7 settle",
            "prices [15 5 7 2 2 3] refresh 10");
    }

    /// <summary>
    /// 在售查询：结算后 13 在第 1 格（价 7，版本 1）；用存档把第 4 格也摆成 13，返回下标最小的第 1 格；
    /// 第 1 格买完后返回第 4 格；货架上没有的 22 不在售；14 唯一的第 0 格售罄后不在售；
    /// 过刷新点（投影到 21600）时都不在售；同一份存档读进解锁经营日 2 的配置（第 1 天）时不在售。
    /// </summary>
    private static FixedCase OnSaleQuery()
    {
        var rules = Rules(GapBoard, GapDays);
        var script = new Script(rules);
        script.Do(Settle);
        script.Sale(13);
        script.Reload(SavedField.ShelfPiece, 13, 4);
        script.Show();
        script.Sale(13);
        script.Sale(22);
        script.Do(MergeCommand.BuyShelfPiece(1, 1));
        script.Do(MergeCommand.BuyShelfPiece(1, 1));
        script.Sale(13);
        script.Do(MergeCommand.BuyShelfPiece(1, 0));
        script.Sale(14);
        script.Sale(41);
        script.Sale(41, Interval);
        var locked = new Script(Rules(GapBoard, GapDays, shelfUnlockDay: 2));
        locked.Load(script.Game.SaveState());
        locked.Sale(41);
        return script.Case("shop-shelf-on-sale-query", locked,
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "sale 13 slot1 price7 r1",
            "state r1 pt0 paid0 [14x1 13x2 51x2 41x3 13x3 12x3] t1001",
            "sale 13 slot1 price7 r1",
            "sale 22 none",
            "None r1 pt0 paid0 [14x1 13x1 51x2 41x3 13x3 12x3] t1002 Res Diamond-7 from -1; Depot 13 x1 from -1",
            "None r1 pt0 paid0 [14x1 13x0 51x2 41x3 13x3 12x3] t1003 Res Diamond-7 from -1; Depot 13 x1 from -1",
            "sale 13 slot4 price7 r1",
            "None r1 pt0 paid0 [14x0 13x0 51x2 41x3 13x3 12x3] t1004 Res Diamond-15 from -1; Depot 14 x1 from -1",
            "sale 14 none",
            "sale 41 slot3 price2 r1",
            "sale 41 at 21600 none",
            "sale 41 none");
    }

    private static readonly int[] Pool = [57, 51, 52, 53, 54, 55, 56, 58, 51];

    private sealed class Script(MergeRules rules) : CaseScript(rules)
    {
        /// <summary>记一行只读查询：是否已解锁、是否过期、下一个刷新点；给时间时查的是结算到那一刻的投影。</summary>
        public void Query(long? time = null)
        {
            var state = time is { } at ? Game.Project(at) : Game.State;
            Note($"query unlocked {MergeGame.IsShelfUnlocked(Game.Rules, state)} expired {MergeGame.IsShelfExpired(Game.Rules, state)} " +
                $"next {MergeGame.NextShelfRefreshTime(Game.Rules.Shop, state.LogicalTime)}");
        }

        /// <summary>生成结果应满足的性质：第 0 格是“只差一个”的棋子、6 格互不相同、都可售（商城钻石价大于 0）、剩余等于限购。</summary>
        public void Properties(int[] lastOnes)
        {
            var shelf = Game.State.ShelfPieces;
            Note($"slot0 last-one {lastOnes.Contains(shelf[0])}");
            Note($"distinct {shelf.Distinct().Count()}");
            Note($"sellable {shelf.All(piece => Game.Rules.Pieces[piece].ShopDiamondPrice > 0)}");
            Note($"remaining = limits {Game.State.ShelfRemaining.SequenceEqual(Game.Rules.Shop.Shelf.PurchaseLimits)}");
        }

        public void Slots(string label) =>
            Note($"{label} slot0 {Game.State.ShelfPieces[0]} slots1-5 [{string.Join(",", Game.State.ShelfPieces.Skip(1))}]");

        public void FromPool() => Note($"all from pool {Game.State.ShelfPieces.All(Pool.Contains)}");

        /// <summary>记一行每格当前价（打折的写成 原价>当前价）与付费刷新价。</summary>
        public void Prices()
        {
            var prices = Enumerable.Range(0, MergeShopSettings.ShelfSlots).Select(slot =>
            {
                var price = MergeGame.ShelfSlotPrice(Game.Rules, Game.State, slot);
                return price.Discounted
                    ? $"{Game.Rules.Pieces[Game.State.ShelfPieces[slot]].ShopDiamondPrice}>{price.Price}"
                    : $"{price.Price}";
            });
            Note($"prices [{string.Join(" ", prices)}] refresh {MergeGame.ShelfRefreshPrice(Game.Rules, Game.State)}");
        }

        public void Purse() => Note($"diamond {Game.State.Diamond} depot [{string.Join(",", Game.State.RewardDepot)}]");

        /// <summary>记一行在售查询；给时间时查的是结算到那一刻的投影。</summary>
        public void Sale(int pieceId, long? time = null)
        {
            var state = time is { } at ? Game.Project(at) : Game.State;
            string when = time is { } t ? $" at {t}" : "";
            Note(MergeGame.TryFindShelfSale(Game.Rules, state, pieceId, out var sale)
                ? $"sale {pieceId}{when} slot{sale.Slot} price{sale.Price} r{sale.Revision}"
                : $"sale {pieceId}{when} none");
        }

        protected override string State(IMergeQuery state, bool full)
        {
            var slots = state.ShelfPieces.Select((piece, slot) => $"{piece}x{state.ShelfRemaining[slot]}" +
                (state.ShelfFirstDiscounts[slot] > 0 ? $"@{state.ShelfFirstDiscounts[slot]}" : ""));
            return $"r{state.ShelfRevision} pt{state.ShelfRefreshPoint} paid{state.ShelfPaidRefreshes} [{string.Join(" ", slots)}]" +
                (full ? $" t{state.LogicalTime}" : "");
        }
    }

    /// <summary>
    /// 4×2 棋盘；<paramref name="days"/> 是每个经营日的订单序列。解锁经营日默认 1、兜底池 <see cref="Pool"/>，其余货架字段取正式值；
    /// 钻石默认 100。
    /// </summary>
    private static MergeRules Rules(string board, int[][] days, int shelfUnlockDay = 1, int shelfLowerLevelChance = 5000,
        int initialDiamond = 100, int activeOrderLimit = 5)
    {
        static MergePiece Piece(int id, int level, int chainId, int mergeResultId, int price) =>
            new(id: id, kind: PieceKind.Product, resourceType: null, level: level, chainId: chainId, mergeResultId: mergeResultId,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: price,
                afterMergeDrops: [], emitter: null);

        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, 4, 2, "shelf-case", "v1", 7)],
            Settings = Settings(initialDiamond: initialDiamond, activeOrderLimit: activeOrderLimit),
            Pieces =
            [
                Piece(11, 1, 1, 12, 0), Piece(12, 2, 1, 13, 4), Piece(13, 3, 1, 14, 7), Piece(14, 4, 1, 0, 15),
                Piece(21, 1, 2, 22, 0), Piece(22, 2, 2, 23, 5), Piece(23, 3, 2, 0, 9),
                Piece(41, 1, 4, 42, 2), Piece(42, 2, 4, 0, 3),
                Piece(51, 1, 51, 0, 2), Piece(52, 1, 52, 0, 3), Piece(53, 1, 53, 0, 4), Piece(54, 1, 54, 0, 5),
                Piece(55, 1, 55, 0, 6), Piece(56, 1, 56, 0, 7), Piece(57, 1, 57, 0, 0), Piece(58, 1, 58, 0, 8)
            ],
            CellStates = CellStates(),
            InitialCells = InitialCells(4, board),
            BackpackExpansions = [],
            Orders =
            [
                new(101, [new PieceCount(13, 2), new PieceCount(22, 3)], []),
                new(102, [new PieceCount(14, 1), new PieceCount(41, 2), new PieceCount(21, 1)], []),
                new(201, [new PieceCount(13, 2), new PieceCount(22, 2), new PieceCount(41, 2)], []),
                new(202, [new PieceCount(22, 2)], []),
                new(301, [new PieceCount(13, 1)], []),
                new(302, [new PieceCount(21, 1)], [])
            ],
            Days = days.Select((orders, index) => new MergeDay(index + 1, [], orders)).ToArray(),
            Schedules = [],
            Shop = Shop(shelfUnlockDay: shelfUnlockDay, shelfFallbackPool: Pool, shelfLowerLevelChance: shelfLowerLevelChance),
            Tools = Tools(),
            Assist = Assist()
        });
    }
}
