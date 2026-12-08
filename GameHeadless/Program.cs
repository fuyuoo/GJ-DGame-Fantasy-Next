using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using GameProto;
using Hotfix;
using Luban;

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
MergeRules sample;
ConfigurationCase[] configurationCases;
try
{
    // 与服务端读取同一份 bin 产物。
    var tableDirectory = Path.Combine(AppContext.BaseDirectory, "../../../../GameServer/Configs/Binary");
    ByteBuf LoadTable(string file) => new(File.ReadAllBytes(Path.Combine(tableDirectory, file + ".bytes")));
    sample = MergeRuleTables.Load(new Tables(LoadTable));
    configurationCases = ConfigurationCases.Run(LoadTable);
    expected = args.Length == 0 ? null :
        JsonSerializer.Deserialize<ReplayReport>(File.ReadAllText(args[1]), json) ??
        throw new JsonException("报告为空");
    actual = Run(expected?.Input ?? SampleInput(sample), sample.Configuration) with
    {
        MergeResults = new(sample.Pieces.ToDictionary(piece => piece.Key, piece => piece.Value.MergeResultId)),
        ConfigurationCases = configurationCases
    };
}
catch (MergeRulesException error)
{
    Console.Error.WriteLine("规则配置缺项，停止装配：");
    foreach (var problem in error.Problems)
        Console.Error.WriteLine($"  {problem}");
    return 2;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or SerializationException)
{
    Console.Error.WriteLine($"无法回放：{error.Message}");
    return 2;
}

var difference = FindDifference(expected ?? SampleExpectation(actual, sample), actual);
PrintSummary(actual, difference);
Console.WriteLine(JsonSerializer.Serialize(actual with { FirstDifference = difference }, json));
return difference == null ? 0 : 1;

// 正式初始棋盘上按下标顺序取前两对互不重叠、可合成的同 ID 棋子；格子状态规则由后续票接入。
static (int Source, int Target)[] SamplePairs(MergeRules sample)
{
    var cells = sample.InitialCells;
    var used = new HashSet<int>();
    var pairs = new List<(int, int)>();
    for (int source = 0; source < cells.Count && pairs.Count < 2; source++)
    {
        if (used.Contains(source) || cells[source] == 0 || sample.Pieces[cells[source]].MergeResultId == 0)
            continue;
        int target = Enumerable.Range(source + 1, cells.Count - source - 1)
            .FirstOrDefault(index => !used.Contains(index) && cells[index] == cells[source], -1);
        if (target < 0)
            continue;
        used.Add(source);
        used.Add(target);
        pairs.Add((source, target));
    }

    return pairs.Count == 2 ? pairs.ToArray() : throw new InvalidOperationException("初始棋盘上没有两对可合成的棋子");
}

static ReplayInput SampleInput(MergeRules sample)
{
    var pairs = SamplePairs(sample);
    return new ReplayInput(
        "merge-once", sample.InitialStateId, sample.Width, sample.Height,
        sample.InitialCells.ToArray(), sample.Seed,
        [
            new ReplayOperation(sample.FirstLogicalTick, pairs[0].Source, pairs[0].Target),
            new ReplayOperation(sample.FirstLogicalTick + 1, pairs[0].Source, pairs[0].Target),
            new ReplayOperation(sample.FirstLogicalTick + 2, pairs[1].Source, pairs[1].Target)
        ]);
}

static ReplayReport SampleExpectation(ReplayReport actual, MergeRules sample)
{
    var pairs = SamplePairs(sample);
    var board = sample.InitialCells.ToArray();
    ReplayStep Merge(int index)
    {
        var (source, target) = pairs[index];
        int result = sample.Pieces[board[source]].MergeResultId;
        board[source] = 0;
        board[target] = result;
        return new ReplayStep(MergeRejection.None, board.ToArray(),
            [new ReplayEvent(sample.FirstLogicalTick + index * 2, source, target, result)]);
    }

    var first = Merge(0);
    return actual with
    {
        Steps = [first, new ReplayStep(MergeRejection.EmptySource, first.Board, []), Merge(1)],
        Metrics = new ReplayMetrics(3, 2, 1, 2, board.Count(item => item == 0))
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
        steps.Sum(step => step.Events.Length), board.Cells.Count(item => item == 0));
    var version = new ReplayVersion(game.PlayVersion, MergeGame.RuleVersion, configuration.Version,
        MergeGame.CommandVersion);
    return new ReplayReport(version, input, steps, metrics, [], []);
}

static string? FindDifference(ReplayReport expected, ReplayReport actual)
{
    foreach (var item in actual.ConfigurationCases)
    {
        if (!item.Expected.SequenceEqual(item.Actual))
            return $"配置用例 {item.Name} 不一致，预期 [{string.Join(", ", item.Expected)}]，实际 [{string.Join(", ", item.Actual)}]";
    }

    if (expected.Version != actual.Version)
        return $"版本不一致，预期 {expected.Version}，实际 {actual.Version}";
    if (!expected.MergeResults.SequenceEqual(actual.MergeResults))
        return "棋子合成结果与报告记录的不一致";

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
    foreach (var item in report.ConfigurationCases)
        Console.Error.WriteLine($"  配置用例 {item.Name} · [{string.Join(", ", item.Actual)}]");
    if (difference != null)
        Console.Error.WriteLine($"首条差异 · {difference}");
}

static string BoardText(int[] cells) => $"[{string.Join(", ", cells)}]";

static string EventsText(ReplayEvent[] events)
{
    return $"[{string.Join(", ", events.Select(item => $"合成 {item.Source}→{item.Target}={item.Item}（时间 {item.LogicalTick}）"))}]";
}

static string MetricsText(ReplayMetrics metrics)
{
    return $"指令 {metrics.Operations}，通过 {metrics.Accepted}，拒绝 {metrics.Rejected}，合成 {metrics.Merges}，空格 {metrics.EmptyCells}";
}

/// <param name="MergeResults">棋子 ID → 两个同 ID 棋子的合成结果，0 为链顶。</param>
sealed record ReplayReport(ReplayVersion Version, ReplayInput Input, ReplayStep[] Steps, ReplayMetrics Metrics,
    SortedDictionary<int, int> MergeResults, ConfigurationCase[] ConfigurationCases, string? FirstDifference = null);

sealed record ReplayVersion(string PlayVersion, string RuleVersion, string ConfigurationVersion, string CommandVersion);

sealed record ReplayInput(string Scenario, string InitialStateId, int Width, int Height, int[] InitialBoard,
    int Seed, ReplayOperation[] Operations);

readonly record struct ReplayOperation(long LogicalTick, int Source, int Target);

sealed record ReplayStep(MergeRejection Rejection, int[] Board, ReplayEvent[] Events);

readonly record struct ReplayEvent(long LogicalTick, int Source, int Target, int Item);

sealed record ReplayMetrics(int Operations, int Accepted, int Rejected, int Merges, int EmptyCells);
