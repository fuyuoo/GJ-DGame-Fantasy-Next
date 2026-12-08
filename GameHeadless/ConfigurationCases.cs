using DGame.SharedGameplay;
using GameProto;
using Hotfix;
using Luban;

/// <summary>规则配置装配的固定用例：受控输入，预期缺项来自 spec 验收 5b。</summary>
internal static class ConfigurationCases
{
    public static ConfigurationCase[] Run(Func<string, ByteBuf> loadTable)
    {
        MergeBoardRow Board(int[] pieces, string stateId = "case", string version = "v1", long firstTick = 1)
            => new(1, 2, 2, pieces, stateId, version, 7, firstTick);

        return
        [
            Case("config-missing-table", ["MissingTable TbMergeRecipeConfig"],
                () => MergeRuleTables.Load(new Tables(file => file == "tbmergerecipeconfig"
                    ? throw new FileNotFoundException(file)
                    : loadTable(file)))),
            Case("config-missing-field",
                [
                    "MissingField TbMergeBoardConfig[1].StateId",
                    "MissingField TbMergeBoardConfig[1].Version",
                    "MissingField TbMergeBoardConfig[1].FirstLogicalTick",
                    "MissingField TbMergeBoardConfig[1].InitialPieces",
                    "MissingField TbMergeRecipeConfig[0].PieceId"
                ],
                () => MergeRules.FromTables([Board([1, 1, 1], stateId: "", version: "", firstTick: 0)],
                    [new MergeRecipeRow(0, 2)])),
            Case("config-bad-reference",
                [
                    "BadReference TbMergeBoardConfig[1].InitialPieces[1]=7",
                    "BadReference TbMergeRecipeConfig[1].ResultPieceId=9"
                ],
                () => MergeRules.FromTables([Board([1, 7, 1, 0])], [new MergeRecipeRow(1, 9)])),
            Case("config-row-count", ["InvalidRowCount TbMergeBoardConfig rows=0", "InvalidRowCount TbMergeRecipeConfig rows=2"],
                () => MergeRules.FromTables([], [new MergeRecipeRow(1, 2), new MergeRecipeRow(2, 1)])),
            Case("config-accepted", ["Accepted B+B=A"],
                () => MergeRules.FromTables([Board([2, 2, 0, 0])], [new MergeRecipeRow(2, 1)]))
        ];
    }

    private static ConfigurationCase Case(string name, string[] expected, Func<MergeRules> assemble)
    {
        string[] actual;
        try
        {
            var configuration = assemble().Configuration;
            actual = [$"Accepted {configuration.Ingredient}+{configuration.Ingredient}={configuration.Result}"];
        }
        catch (MergeRulesException error)
        {
            actual = error.Problems.Select(problem => problem.ToString()).ToArray();
        }

        return new ConfigurationCase(name, expected, actual);
    }
}

sealed record ConfigurationCase(string Name, string[] Expected, string[] Actual);
