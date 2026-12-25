using DGame.SharedGameplay;
using GameLogic;
using GameProto;

namespace Hotfix;

/// <summary>
/// Luban 生成表 → 共享规则配置：这里只管取表和缺表判断，行级转换在与客户端共用的 <see cref="MergeRuleRows"/>。
/// 服务端与 Headless 编译同一份文件。
/// </summary>
public static class MergeRuleTables
{
    public static MergeRules Load(Tables tables) => MergeRules.FromTables(new MergeRuleSources
    {
        Boards = Table(() => tables.TbMergeBoardConfig.dataList.ConvertAll(MergeRuleRows.Board)),
        Settings = Table(() => MergeRuleRows.Settings(tables.TbGameConfig.Data)),
        Pieces = Table(() => tables.TbMergePieceConfig.dataList.ConvertAll(MergeRuleRows.Piece)),
        CellStates = Table(() => tables.TbMergeCellStateConfig.dataList.ConvertAll(MergeRuleRows.CellStateRule)),
        InitialCells = Table(() => tables.TbMergeInitialBoardConfig.dataList.ConvertAll(MergeRuleRows.InitialCell)),
        BackpackExpansions = Table(() => tables.TbMergeBackpackExpandConfig.dataList.ConvertAll(MergeRuleRows.BackpackExpansion)),
        Orders = Table(() => tables.TbMergeOrderConfig.dataList.ConvertAll(MergeRuleRows.Order)),
        Schedules = Table(() => tables.TbMergeScheduleConfig.dataList.ConvertAll(MergeRuleRows.Schedule)),
        Days = Table(() => tables.TbMergeDayRewardConfig.dataList.ConvertAll(MergeRuleRows.Day)),
        Shop = Table(() => MergeRuleRows.Shop(tables.TbMergeShopConfig.Data)),
        Tools = Table(() => MergeRuleRows.Tools(tables.TbMergeToolConfig.Data)),
        Assist = Table(() => MergeRuleRows.Assist(tables.TbMergeAssistConfig.Data))
    });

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
