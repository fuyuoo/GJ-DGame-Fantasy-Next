using System.Text.Json;
using DGame.SharedGameplay;

internal static class MergeTableJson
{
    public static MergeSample Load()
    {
        var board = ReadSingle<BoardRow>("tbmergeboardconfig.json");
        var recipe = ReadSingle<RecipeRow>("tbmergerecipeconfig.json");
        return new MergeSample(board.StateId, board.Version, board.Width, board.Height, board.Seed,
            board.FirstLogicalTick, board.InitialPieces, recipe.PieceId, recipe.ResultPieceId);
    }

    private static T ReadSingle<T>(string name)
        => (JsonSerializer.Deserialize<T[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name)))
            ?? throw new JsonException($"配置为空：{name}")).Single();

    private sealed record BoardRow(string StateId, string Version, int Width, int Height, int Seed,
        long FirstLogicalTick, int[] InitialPieces);

    private sealed record RecipeRow(int PieceId, int ResultPieceId);
}
