using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// spec #553「最后一天」的固定用例：受控配置，预期手工推导。状态行同 <see cref="OrderCases"/>，末尾加
/// photos[经营日:选项]，当天照片待领取时加 pending。
/// 只有 1 个经营日，一单 11 要 1×1；日奖励 4 钻石、棋子 2×1。棋子 1→2 一条链；20 是手动发射器（袋 [1]）；40–45 可上货架。
/// 货架第 1 天解锁。棋盘 3×3。
/// </summary>
internal static class FinalDayCases
{
    private const int Order = 11;
    private static readonly int[] ShelfPool = [40, 41, 42, 43, 44, 45];

    public static FixedCase[] Run() => [Claim()];

    /// <summary>
    /// 有日程：订单没完成、没拍照时领取被拒；拍照后领取，经营日不变、奖励到账、照片转为收藏，存读档往返一致；
    /// 再领取、再拍照、再交付被拒，拖动、发射、入包、买体力、商城结算和领取临时奖励仓照常。没有日程：交付完即可领取，其余相同。
    /// 坏存档：全部完成却仍可领取、缺最后一天的照片、订单没完成就标记全部完成都被拒绝。
    /// </summary>
    private static FixedCase Claim()
    {
        var scheduled = new Script(Rules(new MergeSchedule(81, 1, [1, 2])));
        var rules = scheduled.Game.Rules;
        var opening = scheduled.Game;
        string unfinished = Restored(rules, Changed(opening.SaveState(), opening.State, SavedField.AllDaysCompleted, 1));
        scheduled.Do(MergeCommand.ClaimDayReward());
        scheduled.Do(MergeCommand.DeliverOrder(Order));
        scheduled.Do(MergeCommand.ClaimDayReward());
        scheduled.Do(MergeCommand.RecordSchedulePhoto(1, 2));
        scheduled.Do(MergeCommand.ClaimDayReward());
        scheduled.RoundTrip();
        var saved = scheduled.Game.SaveState();
        var state = scheduled.Game.State;
        scheduled.Note($"still claimable {Restored(rules, Changed(saved, state, SavedField.DayRewardReady, 1))}, " +
            $"no photo {Restored(rules, WithPhotos(saved, state, []))}, orders open {unfinished}");
        scheduled.Do(MergeCommand.ClaimDayReward());
        scheduled.Do(MergeCommand.RecordSchedulePhoto(1, 1));
        scheduled.Do(MergeCommand.DeliverOrder(Order));
        scheduled.Do(MergeCommand.Drag(1, 2));
        scheduled.Do(MergeCommand.TapEmitter(3));
        scheduled.Do(MergeCommand.StoreToBag(4));
        scheduled.Do(MergeCommand.BuyStamina(1));
        scheduled.Do(MergeCommand.SettleShop());
        scheduled.Note($"shelf from the fallback pool {scheduled.Game.State.ShelfPieces.Order().SequenceEqual(ShelfPool)}");
        scheduled.Do(MergeCommand.ClaimReward(2));

        var plain = new Script(Rules());
        plain.Do(MergeCommand.ClaimDayReward());
        plain.Do(MergeCommand.DeliverOrder(Order));
        plain.Do(MergeCommand.ClaimDayReward());
        plain.RoundTrip();
        plain.Do(MergeCommand.ClaimDayReward());
        plain.Do(MergeCommand.RecordSchedulePhoto(1, 1));
        plain.Do(MergeCommand.DeliverOrder(Order));
        plain.Do(MergeCommand.Drag(1, 2));

        const string open = "[1N 1N 1N 20N 2N 0E 0E 0E 0E] 100/100/100 depot[] bag[] day1 orders[0] photos[]";
        const string delivered = "[0E 1N 1N 20N 2N 0E 0E 0E 0E] 100/101/100 depot[] bag[] day1 orders[1]";
        const string deliver = "Deliver 1 from 0 to #11; Order #11 done at 0; Res Gold+1 from -1";
        const string claimed = "[0E 1N 1N 20N 2N 0E 0E 0E 0E] 100/101/104 depot[2] bag[] day1 orders[1] completed";
        const string claim = "AllDays 1; Res Diamond+4 from -1; Depot 2 x1 from -1";
        const string merged = "101/104 depot[2] bag[] day1 orders[1] completed";
        const string stored = "101/104 depot[2] bag[2] day1 orders[1] completed photos[1:2]";
        return scheduled.Case("day-final-claim", plain,
            $"DayRewardNotReady {open}",
            $"None {delivered} photos[] {deliver}",
            $"DayRewardNotReady {delivered} photos[]",
            $"None {delivered} ready photos[1:2] pending Photo day1 choice2; DayReady 1",
            $"None {claimed} photos[1:2] {claim}",
            "roundtrip same",
            "still claimable rejected, no photo rejected, orders open rejected",
            $"DayRewardNotReady {claimed} photos[1:2]",
            $"ScheduleNotReady {claimed} photos[1:2]",
            $"OrderCompleted {claimed} photos[1:2]",
            $"None [0E 0E 2N 20N 2N 0E 0E 0E 0E] 100/{merged} photos[1:2] Merge 1>2 =2",
            $"None [1N 0E 2N 20N 2N 0E 0E 0E 0E] 99/{merged} photos[1:2] Res Stamina-1 from 3; Spawn 1 3>0",
            $"None [1N 0E 2N 20N 0E 0E 0E 0E 0E] 99/{stored} Store 2 4>bag0",
            $"None [1N 0E 2N 20N 0E 0E 0E 0E 0E] 199/{stored} Res Stamina+100 from -1",
            $"None [1N 0E 2N 20N 0E 0E 0E 0E 0E] 199/{stored} Shelf r1 settle",
            "shelf from the fallback pool True",
            "None [1N 2N 2N 20N 0E 0E 0E 0E 0E] 199/101/104 depot[] bag[2] day1 orders[1] completed photos[1:2] Claim 2>1",
            $"DayRewardNotReady {open}",
            $"None {delivered} ready photos[] {deliver}; DayReady 1",
            $"None {claimed} photos[] {claim}",
            "roundtrip same",
            $"DayRewardNotReady {claimed} photos[]",
            $"ScheduleNotReady {claimed} photos[]",
            $"OrderCompleted {claimed} photos[]",
            $"None [0E 0E 2N 20N 2N 0E 0E 0E 0E] 100/{merged} photos[] Merge 1>2 =2");
    }

    private sealed class Script(MergeRules rules) : OrderCases.Script(rules)
    {
        protected override string State(IMergeQuery state, bool full) =>
            $"{base.State(state, full)} photos[{string.Join(",", state.Photos.Select(photo => $"{photo.Day}:{photo.Choice}"))}]" +
            (MergeGame.HasPendingPhoto(state) ? " pending" : "");
    }

    private static MergeRules Rules(params MergeSchedule[] schedules)
    {
        MergePiece Product(int id, int chain, int level, int result, int shopPrice = 0) => new(id: id, kind: PieceKind.Product,
            resourceType: null, level: level, chainId: chain, mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0,
            disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: shopPrice, afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, 3, 3, "final-day-case", "v1", 7)],
            Settings = Settings(),
            Pieces =
            [
                Product(1, 1, 1, 2), Product(2, 1, 2, 0),
                new MergePiece(id: 20, kind: PieceKind.Emitter, resourceType: null, level: 1, chainId: 2, mergeResultId: 0,
                    resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0,
                    afterMergeDrops: [],
                    emitter: new MergeEmitterRule(mode: EmitMode.Manual, dropBag: [new PieceCount(1, 1)], usesPerLayer: 3,
                        layers: 1, chargeSeconds: 60, skipChargeFactor: 7, depletedPieceId: 0)),
                .. ShelfPool.Select(id => Product(id, id, 1, 0, shopPrice: 5))
            ],
            CellStates = CellStates(),
            InitialCells = InitialCells(3, "1N 1N 1N 20N 2N 0E 0E 0E 0E"),
            BackpackExpansions = [],
            Orders = [new MergeOrder(Order, [new PieceCount(1, 1)], [])],
            Days = [new MergeDay(1, [new RewardEntry(RewardType.Diamond, 0, 4), new RewardEntry(RewardType.Piece, 2, 1)], [Order])],
            Schedules = schedules,
            Shop = Shop(shelfUnlockDay: 1, shelfFallbackPool: ShelfPool),
            Tools = Tools(),
            Assist = Assist()
        });
    }
}
