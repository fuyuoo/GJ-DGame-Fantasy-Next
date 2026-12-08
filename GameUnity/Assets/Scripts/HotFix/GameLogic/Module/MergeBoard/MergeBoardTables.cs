using System;
using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>Luban 生成表 → 共享规则配置。</summary>
    internal static class MergeBoardTables
    {
        private static readonly Lazy<MergeRules> s_rules = new(() => MergeRules.FromTables(
            Table("tbmergeboardconfig", () => TbMergeBoardConfig.DataList.ConvertAll(row => new MergeBoardRow(row.Id,
                row.Width, row.Height, row.StateId, row.Version, row.Seed, row.FirstLogicalTick))),
            Table("tbgameconfig", () => Settings(TbGameConfig.Instance.Data)),
            Table("tbmergepiececonfig", () => TbMergePieceConfig.DataList.ConvertAll(Piece)),
            Table("tbmergecellstateconfig", () => TbMergeCellStateConfig.DataList.ConvertAll(row =>
                new MergeCellStateRule((CellState)row.State, row.CanMove, row.CanMerge, row.CanTap, row.CanDrag,
                    row.CanTarget, row.CanSubmitOrder, (CellState?)row.NextState))),
            Table("tbmergeinitialboardconfig", () => TbMergeInitialBoardConfig.DataList.ConvertAll(row =>
                new MergeInitialCell(row.Id, row.X, row.Y, row.PieceId, (CellState)row.State, row.UnlockDay,
                    row.Rewards.ConvertAll(reward => new RewardEntry((RewardType)reward.Type, reward.Id, reward.Count))))),
            Table("tbmergebackpackexpandconfig", () => TbMergeBackpackExpandConfig.DataList.ConvertAll(row =>
                new MergeBackpackExpansion(row.Slots, row.DiamondPrice)))));

        public static MergeRules Rules => s_rules.Value;

        private static MergeSettings Settings(GameConfig row) => new(row.StaminaMax, row.StaminaRecoverSeconds,
            row.EmitterStaminaCost, row.InitialStamina, row.InitialGold, row.InitialDiamond, row.BubbleExpirePieceId,
            row.BubbleReleasePrices, row.SkipChargePrices, row.SkipChargeMinPrice, row.BackpackInitialSlots,
            row.BackpackMaxSlots, row.CommandTimeToleranceSeconds);

        private static MergePiece Piece(MergePieceConfig row) => new(row.Id, (PieceKind)row.Kind, row.SubType,
            row.Level, row.ChainId, row.MergeResultId, row.ResourceValue, row.BubbleReleasePrice,
            (PieceDisposal)row.Disposal, row.SellPrice,
            row.AfterMergeDrops.ConvertAll(drop => new PieceDrop(drop.PieceId, drop.Weight, drop.BubbleSeconds)),
            row.DropBag.ConvertAll(entry => new PieceBagEntry(entry.PieceId, entry.Count)),
            row.UsesPerLayer, row.Layers, row.ChargeSeconds, row.SkipChargeFactor, row.DepletedPieceId);

        // 资源包里没有这张表即缺表，传 null 交给共享核心统一报告。
        private static T Table<T>(string location, Func<T> read) where T : class
            => GameModule.ResourceModule.CheckLocationValid(location) ? read() : null;
    }
}
