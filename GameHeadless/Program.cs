using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;

var json = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    WriteIndented = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true,
    Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
};

if (args.Length != 0 && (args.Length != 2 || args[0] != "--replay"))
{
    Console.Error.WriteLine("用法：dotnet run --project GameHeadless -- [--replay 报告.json]");
    return 2;
}

ReplayReport? expected;
ReplayReport actual;
MergeSample sample;
try
{
    sample = MergeTableJson.Load();
    expected = args.Length == 0 ? null :
        JsonSerializer.Deserialize<ReplayReport>(File.ReadAllText(args[1]), json) ??
        throw new JsonException("报告为空");
    actual = Run(expected?.Input ?? SampleInput(sample), sample.Configuration);
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
{
    Console.Error.WriteLine($"无法回放：{error.Message}");
    return 2;
}

var difference = FindDifference(expected ?? SampleExpectation(actual, sample), actual);
PrintSummary(actual, difference);
Console.WriteLine(JsonSerializer.Serialize(actual with { FirstDifference = difference }, json));
return difference == null ? 0 : 1;

static ReplayInput SampleInput(MergeSample sample)
{
    return new ReplayInput(
        "merge-once", sample.InitialStateId, sample.Width, sample.Height,
        sample.InitialCells.ToArray(), sample.Seed,
        [
            new ReplayOperation(sample.FirstLogicalTick, 0, 1),
            new ReplayOperation(sample.FirstLogicalTick + 1, 0, 1)
        ]);
}

static ReplayReport SampleExpectation(ReplayReport actual, MergeSample sample)
{
    var board = sample.InitialCells.ToArray();
    board[0] = MergeItem.Empty;
    board[1] = sample.Configuration.Result;
    return actual with
    {
        Steps =
        [
            new ReplayStep(MergeRejection.None, board,
                [new ReplayEvent(sample.FirstLogicalTick, 0, 1, sample.Configuration.Result)]),
            new ReplayStep(MergeRejection.EmptySource, board, [])
        ],
        Metrics = new ReplayMetrics(2, 1, 1, 1, board.Count(item => item == MergeItem.Empty))
    };
}

static ReplayReport Run(ReplayInput input, MergeConfiguration configuration)
{
    var game = new MergeGame(configuration, input.Width, input.Height, input.InitialBoard, input.Seed);
    IMergeBoardQuery board = game.Board;
    var events = new List<ReplayEvent>();
    game.ItemMerged += merged => events.Add(new ReplayEvent(
        merged.LogicalTick, merged.Command.Source, merged.Command.Target, merged.Item));

    var steps = new ReplayStep[input.Operations.Length];
    for (int i = 0; i < steps.Length; i++)
    {
        var operation = input.Operations[i];
        events.Clear();
        var rejection = game.Submit(new MergeCommand(operation.Source, operation.Target), operation.LogicalTick);
        steps[i] = new ReplayStep(rejection, board.Cells.ToArray(), events.ToArray());
    }

    var accepted = steps.Count(step => step.Rejection == MergeRejection.None);
    var metrics = new ReplayMetrics(steps.Length, accepted, steps.Length - accepted,
        steps.Sum(step => step.Events.Length), board.Cells.Count(item => item == MergeItem.Empty));
    var version = new ReplayVersion(game.PlayVersion, MergeGame.RuleVersion, configuration.Version,
        MergeGame.CommandVersion, configuration.Ingredient, configuration.Result);
    return new ReplayReport(version, input, steps, metrics);
}

static string? FindDifference(ReplayReport expected, ReplayReport actual)
{
    if (expected.Version != actual.Version)
        return $"版本或配方不一致，预期 {expected.Version}，实际 {actual.Version}";

    int sharedSteps = Math.Min(expected.Steps.Length, actual.Steps.Length);
    for (int i = 0; i < sharedSteps; i++)
    {
        var expectedStep = expected.Steps[i];
        var actualStep = actual.Steps[i];
        if (expectedStep == null)
            return $"第 {i + 1} 条指令缺少预期结果";
        if (expectedStep.Rejection != actualStep.Rejection)
            return $"第 {i + 1} 条指令的结果不一致，预期 {expectedStep.Rejection}，实际 {actualStep.Rejection}";
        if (!expectedStep.Board.SequenceEqual(actualStep.Board))
            return $"第 {i + 1} 条指令的棋盘不一致，预期 {BoardText(expectedStep.Board)}，实际 {BoardText(actualStep.Board)}";
        if (!expectedStep.Events.SequenceEqual(actualStep.Events))
            return $"第 {i + 1} 条指令的事件不一致，预期 {EventsText(expectedStep.Events)}，实际 {EventsText(actualStep.Events)}";
    }

    if (expected.Steps.Length != actual.Steps.Length)
        return $"第 {sharedSteps + 1} 条指令的轨迹缺失，预期 {expected.Steps.Length} 条，实际 {actual.Steps.Length} 条";
    if (expected.Metrics != actual.Metrics)
        return $"场景指标不一致，预期 {MetricsText(expected.Metrics)}，实际 {MetricsText(actual.Metrics)}";
    return null;
}

static void PrintSummary(ReplayReport report, string? difference)
{
    var input = report.Input;
    var version = report.Version;
    Console.Error.WriteLine($"{(difference == null ? "通过" : "失败")} {input.Scenario} · {version.PlayVersion}" +
        $"（规则 {version.RuleVersion}，配置 {version.ConfigurationVersion}，指令协议 {version.CommandVersion}）");
    Console.Error.WriteLine($"初始棋盘 {input.InitialStateId} · {input.Width}×{input.Height} {BoardText(input.InitialBoard)} · 种子 {input.Seed}");

    for (int i = 0; i < report.Steps.Length; i++)
    {
        var operation = input.Operations[i];
        var step = report.Steps[i];
        var result = step.Rejection == MergeRejection.None ? "通过" : $"拒绝 {step.Rejection}";
        Console.Error.WriteLine($"  {i + 1}. 时间 {operation.LogicalTick}，格 {operation.Source}→{operation.Target}，" +
            $"{result}，棋盘 {BoardText(step.Board)}，事件 {EventsText(step.Events)}");
    }

    Console.Error.WriteLine(MetricsText(report.Metrics));
    if (difference != null)
        Console.Error.WriteLine($"首条差异 · {difference}");
}

static string BoardText(MergeItem[] cells) => $"[{string.Join(", ", cells)}]";

static string EventsText(ReplayEvent[] events)
{
    return $"[{string.Join(", ", events.Select(item => $"合成 {item.Source}→{item.Target}={item.Item}（时间 {item.LogicalTick}）"))}]";
}

static string MetricsText(ReplayMetrics metrics)
{
    return $"指令 {metrics.Operations}，通过 {metrics.Accepted}，拒绝 {metrics.Rejected}，合成 {metrics.Merges}，空格 {metrics.EmptyCells}";
}

sealed record ReplayReport(ReplayVersion Version, ReplayInput Input, ReplayStep[] Steps, ReplayMetrics Metrics,
    string? FirstDifference = null);

sealed record ReplayVersion(string PlayVersion, string RuleVersion, string ConfigurationVersion, string CommandVersion,
    MergeItem Ingredient, MergeItem Result);

sealed record ReplayInput(string Scenario, string InitialStateId, int Width, int Height, MergeItem[] InitialBoard,
    int Seed, ReplayOperation[] Operations);

readonly record struct ReplayOperation(long LogicalTick, int Source, int Target);

sealed record ReplayStep(MergeRejection Rejection, MergeItem[] Board, ReplayEvent[] Events);

readonly record struct ReplayEvent(long LogicalTick, int Source, int Target, MergeItem Item);

sealed record ReplayMetrics(int Operations, int Accepted, int Rejected, int Merges, int EmptyCells);
