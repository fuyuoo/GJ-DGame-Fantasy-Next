using DGame.SharedGameplay;
using GameLogic;
using GameProto;

namespace Gameplay;

/// <summary>
/// Luban 生成表 → 共享规则配置：这里只管取表和缺表判断，行级转换在与客户端共用的 <see cref="MergeRuleRows"/>。
/// 玩法模块、Headless、测试和部署工具编译同一份文件。
/// </summary>
public static class MergeRuleTables
{
    /// <summary>读指定的 Binary 目录，不经进程内的 ConfigSystem 单例，同一进程可以装配多份配置。读不出的表报出文件名。</summary>
    public static MergeRules Load(string configRoot)
    {
        var load = ConfigSystem.CreateLoader(configRoot);
        var reading = string.Empty;
        try
        {
            return Load(new Tables(file => load(reading = file)));
        }
        catch (Exception error) when (error is not MergeRulesException)
        {
            throw new InvalidDataException($"读取 {reading}.bytes 失败（{error.GetType().Name}），不是本版表结构的导出", error);
        }
    }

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
