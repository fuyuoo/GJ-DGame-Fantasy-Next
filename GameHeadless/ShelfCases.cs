using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 货架（spec #200「规则」）的固定用例：商城结算与货架生成。受控配置，解锁经营日用商城配置覆盖，不靠打到第 4 天。
/// 自建棋子表（商城钻石价 0 或 1 的不可售）：
/// 链 1：11（价 1）→ 12（4）→ 13（7）→ 14（15）；链 2：21（0）→ 22（5）→ 23（9）；链 4：41（2）→ 42（3）；
/// 兜底棋子 51–56（价 2–7）、58（8）与不可售的 57（1）。兜底池 [57,51,52,53,54,55,56,58,51]：去重后可售 7 个。
/// 订单 101 [13×2, 22×3]、102 [14×1, 41×2, 21×1]、201 [13×2, 22×2, 41×3]、301 [13×1]、302 [21×1]。
/// 刷新间隔 21600 秒：开局 1000 在刷新点 0，下一个刷新点 21600。
/// 状态行：r 货架版本 pt 所属刷新点 paid 付费刷新次数 [每格 棋子x剩余，打折的再加 @折扣]（完整状态再加 t 逻辑时间）。
/// 生成结果由固定种子决定，逐格内容是实测值；它们满足的性质（第 0 格只差一个、互不相同、价 ≥ 2、剩余等于限购）另起一行写死。
/// </summary>
internal static class ShelfCases
{
    public static FixedCase[] Run() =>
    [
        LockedBeforeUnlockDay(), GeneratesFromOrderGaps(), SellsLowerLevel(), FallbackWhenNoGap(),
        RefreshesOnceAfterLongOffline(), NothingToSettleRejected(), BadSaveRejected()
    ];

    private static readonly MergeCommand Settle = MergeCommand.SettleShop();
    private const int Interval = 21600;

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
    /// 21 差 1 但不可售被去掉。候选 [13, 22, 14, 41]，第 0 格从 {13, 14, 41} 里取；6 格互不相同，价都 ≥ 2，剩余等于限购 [1,2,2,3,3,3]。
    /// 结算后货架不再过期。
    /// </summary>
    private static FixedCase GeneratesFromOrderGaps()
    {
        var script = new Script(Rules("13N 41N 0E 0E 0E 0E 0E 0E", [[101, 102]]));
        script.Query();
        script.Do(Settle);
        script.Properties([13, 14, 41]);
        script.Query();
        return script.Case("shop-shelf-generates-from-order-gaps",
            "query unlocked True expired True next 21600",
            "None r1 pt0 paid0 [14x1 13x2 51x2 41x3 52x3 12x3] t1001 Shelf r1 settle",
            "slot0 last-one True",
            "distinct 6",
            "price 2+ True",
            "remaining = limits True",
            "query unlocked True expired False next 21600");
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
            "None r0 pt0 paid0 [0x0 0x0 0x0 0x0 0x0 0x0] t1001 Deliver 13 from 0 to #301; Order #301 done at 0; Res Gold+10 from -1",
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

        /// <summary>生成结果应满足的性质：第 0 格是“只差一个”的棋子、6 格互不相同、价都 ≥ 2、剩余等于限购。</summary>
        public void Properties(int[] lastOnes)
        {
            var shelf = Game.State.ShelfPieces;
            Note($"slot0 last-one {lastOnes.Contains(shelf[0])}");
            Note($"distinct {shelf.Distinct().Count()}");
            Note($"price 2+ {shelf.All(piece => Game.Rules.Pieces[piece].ShopDiamondPrice >= 2)}");
            Note($"remaining = limits {Game.State.ShelfRemaining.SequenceEqual(Game.Rules.Shop.ShelfPurchaseLimits)}");
        }

        public void Slots(string label) =>
            Note($"{label} slot0 {Game.State.ShelfPieces[0]} slots1-5 [{string.Join(",", Game.State.ShelfPieces.Skip(1))}]");

        public void FromPool() => Note($"all from pool {Game.State.ShelfPieces.All(Pool.Contains)}");

        protected override string State(IMergeQuery state, bool full)
        {
            var slots = state.ShelfPieces.Select((piece, slot) => $"{piece}x{state.ShelfRemaining[slot]}" +
                (state.ShelfFirstDiscounts[slot] > 0 ? $"@{state.ShelfFirstDiscounts[slot]}" : ""));
            return $"r{state.ShelfRevision} pt{state.ShelfRefreshPoint} paid{state.ShelfPaidRefreshes} [{string.Join(" ", slots)}]" +
                (full ? $" t{state.LogicalTime}" : "");
        }
    }

    /// <summary>4×2 棋盘；<paramref name="days"/> 是每个经营日的订单序列。解锁经营日默认 1、兜底池 <see cref="Pool"/>，其余货架字段取正式值。</summary>
    private static MergeRules Rules(string board, int[][] days, int shelfUnlockDay = 1, int shelfLowerLevelChance = 5000)
    {
        static MergePiece Piece(int id, int level, int chainId, int mergeResultId, int price) =>
            new(id: id, kind: PieceKind.Product, resourceType: null, level: level, chainId: chainId, mergeResultId: mergeResultId,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: price,
                afterMergeDrops: [], emitter: null);
        static RewardEntry[] Gold() => [new RewardEntry(RewardType.Gold, 0, 10)];

        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, 4, 2, "shelf-case", "v1", 7)],
            Settings = Settings(bubbleExpirePieceId: 11),
            Pieces =
            [
                Piece(11, 1, 1, 12, 1), Piece(12, 2, 1, 13, 4), Piece(13, 3, 1, 14, 7), Piece(14, 4, 1, 0, 15),
                Piece(21, 1, 2, 22, 0), Piece(22, 2, 2, 23, 5), Piece(23, 3, 2, 0, 9),
                Piece(41, 1, 4, 42, 2), Piece(42, 2, 4, 0, 3),
                Piece(51, 1, 51, 0, 2), Piece(52, 1, 52, 0, 3), Piece(53, 1, 53, 0, 4), Piece(54, 1, 54, 0, 5),
                Piece(55, 1, 55, 0, 6), Piece(56, 1, 56, 0, 7), Piece(57, 1, 57, 0, 1), Piece(58, 1, 58, 0, 8)
            ],
            CellStates = CellStates(),
            InitialCells = InitialCells(4, board),
            BackpackExpansions = [],
            Orders =
            [
                new(101, [new PieceCount(13, 2), new PieceCount(22, 3)], Gold()),
                new(102, [new PieceCount(14, 1), new PieceCount(41, 2), new PieceCount(21, 1)], Gold()),
                new(201, [new PieceCount(13, 2), new PieceCount(22, 2), new PieceCount(41, 2)], Gold()),
                new(202, [new PieceCount(22, 2)], Gold()),
                new(301, [new PieceCount(13, 1)], Gold()),
                new(302, [new PieceCount(21, 1)], Gold())
            ],
            Days = days.Select((orders, index) => new MergeDay(index + 1, [], orders)).ToArray(),
            Shop = Shop(shelfUnlockDay: shelfUnlockDay, shelfFallbackPool: Pool, shelfLowerLevelChance: shelfLowerLevelChance)
        });
    }
}
