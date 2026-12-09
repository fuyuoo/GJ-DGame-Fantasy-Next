using DGame.SharedGameplay;
using GameProto;

namespace Hotfix;

/// <summary>Luban 生成表 → 共享规则配置。服务端与 Headless 编译同一份文件。</summary>
public static class MergeRuleTables
{
    public static MergeRules Load(Tables tables) => MergeRules.FromTables(
        Table(() => tables.TbMergeBoardConfig.dataList.ConvertAll(row => new MergeBoardRow(row.Id, row.Width,
            row.Height, row.StateId, row.Version, row.Seed))),
        Table(() => Settings(tables.TbGameConfig.Data)),
        Table(() => tables.TbMergePieceConfig.dataList.ConvertAll(Piece)),
        Table(() => tables.TbMergeCellStateConfig.dataList.ConvertAll(row => new MergeCellStateRule(
            (CellState)row.State, row.CanMove, row.CanMerge, row.CanTap, row.CanDrag, row.CanTarget,
            row.CanSubmitOrder, (CellState?)row.NextState))),
        Table(() => tables.TbMergeInitialBoardConfig.dataList.ConvertAll(row => new MergeInitialCell(row.Id, row.X,
            row.Y, row.PieceId, (CellState)row.State, row.UnlockDay,
            row.Rewards.ConvertAll(reward => new RewardEntry((RewardType)reward.Type, reward.Id, reward.Count))))),
        Table(() => tables.TbMergeBackpackExpandConfig.dataList.ConvertAll(row =>
            new MergeBackpackExpansion(row.Slots, row.DiamondPrice))));

    private static MergeSettings Settings(GameConfig row) => new(row.StaminaMax, row.StaminaRecoverSeconds,
        row.EmitterStaminaCost, row.InitialStamina, row.InitialGold, row.InitialDiamond, row.BubbleExpirePieceId,
        row.BubbleReleasePrices, row.SkipChargePrices, row.SkipChargeMinPrice, row.BackpackInitialSlots,
        row.BackpackMaxSlots, row.CommandTimeToleranceSeconds);

    private static MergePiece Piece(MergePieceConfig row) => new(row.Id, (PieceKind)row.Kind, row.SubType, row.Level,
        row.ChainId, row.MergeResultId, row.ResourceValue, row.BubbleReleasePrice, (PieceDisposal)row.Disposal,
        row.SellPrice,
        row.AfterMergeDrops.ConvertAll(drop => new PieceDrop(drop.PieceId, drop.Weight, drop.BubbleSeconds)),
        row.DropBag.ConvertAll(entry => new PieceBagEntry(entry.PieceId, entry.Count)),
        row.UsesPerLayer, row.Layers, row.ChargeSeconds, row.SkipChargeFactor, row.DepletedPieceId);

    // bin 产物不存在即缺表，传 null 交给共享核心统一报告。
    private static T? Table<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
