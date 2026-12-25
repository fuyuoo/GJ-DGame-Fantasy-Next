using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>
    /// 一行 Luban 生成表 → 一行共享规则配置。客户端、服务端 Hotfix 和 Headless 编译同一份文件，
    /// 所以这里只用生成的行类型和共享核心，不引用 Unity、Fantasy 或 GameLogic 的其他类型；取表与缺表判断留在各端。
    /// </summary>
    internal static class MergeRuleRows
    {
        public static MergeSchedule Schedule(MergeScheduleConfig row)
            => new(row.Id, row.Day, row.Choices, row.RequiresInk);

        public static MergeBoardRow Board(MergeBoardConfig row)
            => new(row.Id, row.Width, row.Height, row.StateId, row.Version, row.Seed);

        public static MergeSettings Settings(GameConfig row) => new(
            staminaMax: row.StaminaMax,
            staminaRecoverSeconds: row.StaminaRecoverSeconds,
            emitterStaminaCost: row.EmitterStaminaCost,
            autoEmitterStaminaCost: row.AutoEmitterStaminaCost,
            initialStamina: row.InitialStamina,
            initialGold: row.InitialGold,
            initialDiamond: row.InitialDiamond,
            skipChargePrices: row.SkipChargePrices,
            skipChargeMinPrice: row.SkipChargeMinPrice,
            backpackInitialSlots: row.BackpackInitialSlots,
            backpackMaxSlots: row.BackpackMaxSlots,
            commandTimeToleranceSeconds: row.CommandTimeToleranceSeconds,
            activeOrderLimit: row.ActiveOrderLimit,
            orderGoldPerLevelOne: row.OrderGoldPerLevelOne,
            bubblePopGold: row.BubblePopGold,
            openingMerges: row.OpeningMerges.ConvertAll(merge =>
                new OpeningMerge(merge.SourceX, merge.SourceY, merge.TargetX, merge.TargetY, merge.PieceId)),
            firstEmission: new FirstEmission(row.FirstEmission.Day, row.FirstEmission.EmitterId, row.FirstEmission.PieceId),
            partyUnlockDay: row.PartyUnlockDay,
            partyTriggerLevel: row.PartyTriggerLevel,
            partyTargetLevel: row.PartyTargetLevel);

        public static MergePiece Piece(MergePieceConfig row) => new(
            id: row.Id,
            kind: (PieceKind)row.Kind,
            resourceType: (RewardType?)row.ResourceType,
            level: row.Level,
            chainId: row.ChainId,
            mergeResultId: row.MergeResultId,
            resourceValue: row.ResourceValue,
            bubbleReleasePrice: row.BubbleReleasePrice,
            disposal: (PieceDisposal)row.Disposal,
            sellPrice: row.SellPrice,
            shopDiamondPrice: row.ShopDiamondPrice,
            afterMergeDrops: row.AfterMergeDrops.ConvertAll(drop => new PieceDrop(drop.PieceId, drop.Weight, drop.IsBubble)),
            // 非发射器行误填了发射器字段时也带上，交给共享核心照常校验并计入配置版本。
            emitter: (PieceKind)row.Kind == PieceKind.Emitter || row.EmitMode != null || row.DropBag.Count > 0 ||
                     row.UsesPerLayer != 0 || row.Layers != 0 || row.ChargeSeconds != 0 || row.SkipChargeFactor != 0 ||
                     row.DepletedPieceId != 0
                ? new MergeEmitterRule(
                    mode: (EmitMode?)row.EmitMode,
                    dropBag: row.DropBag.ConvertAll(entry => new PieceCount(entry.PieceId, entry.Count)),
                    usesPerLayer: row.UsesPerLayer,
                    layers: row.Layers,
                    chargeSeconds: row.ChargeSeconds,
                    skipChargeFactor: row.SkipChargeFactor,
                    depletedPieceId: row.DepletedPieceId)
                : null);

        public static MergeCellStateRule CellStateRule(MergeCellStateConfig row) => new((CellState)row.State, row.CanMove,
            row.CanMerge, row.CanActivate, row.CanDispose, row.CanStore, row.CanDrag, row.CanTarget, row.CanSubmitOrder,
            (CellState?)row.NextState);

        public static MergeInitialCell InitialCell(MergeInitialBoardConfig row) => new(row.Id, row.X, row.Y, row.PieceId,
            (CellState)row.State, row.UnlockDay, row.Rewards.ConvertAll(Reward));

        public static MergeBackpackExpansion BackpackExpansion(MergeBackpackExpandConfig row)
            => new(row.Slots, row.DiamondPrice);

        public static MergeOrder Order(MergeOrderConfig row) => new(row.Id,
            row.Requirements.ConvertAll(need => new PieceCount(need.PieceId, need.Count)), row.Rewards.ConvertAll(Reward),
            row.AfterOrderId, row.FirstNeedChoices);

        public static MergeShopSettings Shop(MergeShopConfig row) => new(
            staminaProductId: row.StaminaProductId,
            staminaPerPurchase: row.StaminaPerPurchase,
            staminaFreePurchases: row.StaminaFreePurchases,
            staminaPrices: row.StaminaPrices,
            staminaCapAfterPurchase: row.StaminaCapAfterPurchase,
            dayResetOffsetSeconds: row.DayResetOffsetSeconds,
            shelf: new MergeShelfSettings(
                unlockDay: row.ShelfUnlockDay,
                refreshSeconds: row.ShelfRefreshSeconds,
                refreshPrices: row.ShelfRefreshPrices,
                purchaseLimits: row.ShelfPurchaseLimits,
                fallbackPool: row.ShelfFallbackPool,
                lastOneWeight: row.ShelfLastOneWeight,
                lowerLevelChance: row.ShelfLowerLevelChance,
                discountSlotWeights: row.ShelfDiscountSlotWeights,
                discounts: row.ShelfDiscounts.ConvertAll(discount => new ShelfDiscount(discount.Discount, discount.Weight))));

        public static MergeToolSettings Tools(MergeToolConfig row) => new(
            stylerPieceId: row.StylerPieceId,
            magnetPieceId: row.MagnetPieceId,
            windRadius: row.WindRadius,
            twinWindColumns: row.TwinWindColumns,
            twinWindRows: row.TwinWindRows,
            sweepMaxLevel: row.SweepMaxLevel,
            valueNumerator: row.ValueNumerator,
            valueDenominator: row.ValueDenominator,
            butterfly: new MergeButterflySettings(
                pieceId: row.ButterflyPieceId,
                levelGaps: row.ButterflyLevelGaps.ConvertAll(gap => new ToolLevelGap(gap.MinLevel, gap.MaxGap)),
                twinFills: row.ButterflyTwinFills,
                twinAnchors: row.ButterflyTwinAnchors.ConvertAll(point => new BoardPoint(point.X, point.Y)),
                spreadDistance: row.ButterflySpreadDistance,
                spreadWeight: row.ButterflySpreadWeight,
                windFillWeight: row.ButterflyWindFillWeight,
                windSweptWeight: row.ButterflyWindSweptWeight,
                windValueWeight: row.ButterflyWindValueWeight));

        public static MergeAssistSettings Assist(MergeAssistConfig row) => new(
            unlockDay: row.UnlockDay,
            firstTarget: row.FirstTarget,
            laterTarget: row.LaterTarget,
            firstMaterialCount: row.FirstMaterialCount,
            fixedTools: row.FixedTools,
            toolWeights: row.ToolWeights.ConvertAll(tool => new WeightedPiece(tool.PieceId, tool.Weight)),
            laterCounts: row.LaterCounts.ConvertAll(count => new WeightedValue(count.Value, count.Weight)),
            laterLevels: row.LaterLevels.ConvertAll(level => new WeightedValue(level.Value, level.Weight)),
            dayClaimLimits: row.DayClaimLimits.ConvertAll(limit => new DayLimit(limit.Day, limit.Limit)),
            needMissingFromDay: row.NeedMissingFromDay);

        public static MergeDay Day(MergeDayRewardConfig row) => new(row.Day, row.Rewards.ConvertAll(Reward), row.OrderIds);

        private static RewardEntry Reward(MergeReward reward) => new((RewardType)reward.Type, reward.Id, reward.Count);
    }
}
