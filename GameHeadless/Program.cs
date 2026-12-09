using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using GameProto;
using Hotfix;
using Luban;

// 固定场景的开局逻辑时间（Unix 秒）。只是测试输入，不是玩法配置。
const long openingTime = 1_700_000_000;

var json = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    WriteIndented = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true,
    Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
};

if (args.Length != 0 && (args.Length != 2 || args[0] is not ("--replay" or "--from-state")))
{
    Console.Error.WriteLine("用法：dotnet run --project GameHeadless -- [--replay 报告.json | --from-state 存档Base64文件]");
    return 2;
}

ReplayReport? expected;
ReplayReport actual;
MergeRules rules;
try
{
    // 与服务端读取同一份 bin 产物。
    var tableDirectory = Path.Combine(AppContext.BaseDirectory, "../../../../GameServer/Configs/Binary");
    ByteBuf LoadTable(string file) => new(File.ReadAllBytes(Path.Combine(tableDirectory, file + ".bytes")));
    rules = MergeRuleTables.Load(new Tables(LoadTable));
    expected = args.Length == 0 || args[0] != "--replay" ? null :
        JsonSerializer.Deserialize<ReplayReport>(File.ReadAllText(args[1]), json) ??
        throw new JsonException("报告为空");
    // --from-state：从宿主给出的开局存档生成同一预设场景，供服务端权威验收逐条比对。
    var opening = args.Length == 0 || args[0] != "--from-state"
        ? MergeGame.Create(rules, openingTime)
        : MergeGame.Restore(rules, Convert.FromBase64String(File.ReadAllText(args[1]).Trim()));
    actual = Run(expected?.Input ?? SampleInput(rules, opening), rules) with
    {
        RuleCases = RuleCases.Run(),
        ConfigurationCases = ConfigurationCases.Run(LoadTable)
    };
}
catch (MergeRulesException error)
{
    Console.Error.WriteLine("规则配置缺项，停止装配：");
    foreach (var problem in error.Problems)
        Console.Error.WriteLine($"  {problem}");
    return 2;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or FormatException or SerializationException)
{
    Console.Error.WriteLine($"无法回放：{error.Message}");
    return 2;
}

var difference = FindDifference(expected, actual, rules);
PrintSummary(actual, difference);
Console.WriteLine(JsonSerializer.Serialize(actual with { FirstDifference = difference }, json));
return difference == null ? 0 : 1;

// 正式初始棋盘上按下标顺序找第一对可以合成的普通格棋子。
static (int Source, int Target)? FirstMergeablePair(MergeRules rules, IMergeQuery state)
{
    for (int source = 0; source < state.Cells.Count; source++)
    {
        if (state.States[source] != CellState.Normal || rules.Pieces[state.Cells[source]].MergeResultId == 0)
            continue;
        for (int target = source + 1; target < state.Cells.Count; target++)
        {
            if (state.States[target] == CellState.Normal && state.Cells[target] == state.Cells[source])
                return (source, target);
        }
    }

    return null;
}

// 第一对合成提交两次（第二次源格已空），再合成此时棋盘上的下一对，最后把合成结果拖回空格但时间倒退。
// 序号 4 留给服务端权威验收的「时间超前」用例：那条只由服务端宿主拒绝，不进共享规则。
static ReplayInput SampleInput(MergeRules rules, MergeGame opening)
{
    long time = opening.State.LogicalTime;
    var game = opening.Clone();
    var first = FirstMergeablePair(rules, game.State) ?? throw new InvalidOperationException("初始棋盘上没有可合成的普通格棋子");
    game.Submit(MergeCommand.Drag(first.Source, first.Target), 1, time + 1);
    var second = FirstMergeablePair(rules, game.State) ?? throw new InvalidOperationException("第一次合成后棋盘上没有第二对可合成的棋子");
    return new ReplayInput("merge-once", rules.InitialStateId, time, Convert.ToBase64String(opening.SaveState()),
        [
            new ReplayOperation(1, time + 1, first.Source, first.Target),
            new ReplayOperation(2, time + 2, first.Source, first.Target),
            new ReplayOperation(3, time + 3, second.Source, second.Target),
            new ReplayOperation(5, time + 1, second.Target, second.Source)
        ]);
}

static ReplayReport Run(ReplayInput input, MergeRules rules)
{
    var game = MergeGame.Restore(rules, Convert.FromBase64String(input.InitialState));
    var initial = Snapshot(game, 0);
    var steps = new ReplayStep[input.Operations.Length];
    for (int i = 0; i < steps.Length; i++)
    {
        var operation = input.Operations[i];
        var outcome = game.Submit(MergeCommand.Drag(operation.Source, operation.Target), operation.Sequence, operation.LogicalTime);
        steps[i] = new ReplayStep(outcome.Rejection, Snapshot(game, operation.Sequence),
            outcome.Events.Select(item => new ReplayEvent(item.Kind, item.Source, item.Target, item.Piece, item.Value)).ToArray());
    }

    var accepted = steps.Count(step => step.Rejection == MergeRejection.None);
    var events = steps.SelectMany(step => step.Events).ToArray();
    var metrics = new ReplayMetrics(steps.Length, accepted, steps.Length - accepted,
        events.Count(item => item.Kind == MergeEventKind.PiecesMerged),
        events.Count(item => item.Kind == MergeEventKind.CellStateChanged),
        game.State.Cells.Count(piece => piece == 0));
    var version = new ReplayVersion(game.PlayVersion, MergeGame.RuleVersion, rules.ConfigurationVersion,
        MergeGame.CommandVersion);
    return new ReplayReport(version, input, initial, steps, metrics, [], []);
}

static ReplayState Snapshot(MergeGame game, long sequence)
{
    var state = game.State;
    return new ReplayState(state.Cells.ToArray(), state.States.ToArray(), state.Stamina, state.Gold, state.Diamond,
        state.Day, state.RewardDepot.ToArray(), state.LogicalTime, Convert.ToBase64String(game.SaveState()),
        game.ComputeStateDigest(sequence));
}

static string? FindDifference(ReplayReport? expected, ReplayReport actual, MergeRules rules)
{
    foreach (var item in actual.RuleCases.Concat(actual.ConfigurationCases))
    {
        for (int i = 0; i < Math.Max(item.Expected.Length, item.Actual.Length); i++)
        {
            string? wanted = item.Expected.ElementAtOrDefault(i);
            string? got = item.Actual.ElementAtOrDefault(i);
            if (wanted != got)
                return $"固定用例 {item.Name} 第 {i + 1} 行不一致，预期 {wanted ?? "（无）"}，实际 {got ?? "（无）"}";
        }
    }

    if (expected == null)
        return SampleDifference(actual, rules);
    if (expected.Version != actual.Version)
        return $"版本不一致，预期 {expected.Version}，实际 {actual.Version}";
    if (!SameState(expected.Initial, actual.Initial))
        return "初始状态与报告记录的不一致";

    int sharedSteps = Math.Min(expected.Steps.Length, actual.Steps.Length);
    for (int i = 0; i < sharedSteps; i++)
    {
        var expectedStep = expected.Steps[i];
        var actualStep = actual.Steps[i];
        if (expectedStep == null)
            return $"第 {i + 1} 条指令缺少预期结果";
        if (expectedStep.Rejection != actualStep.Rejection)
            return $"第 {i + 1} 条指令的结果不一致，预期 {expectedStep.Rejection}，实际 {actualStep.Rejection}";
        if (!SameState(expectedStep.State, actualStep.State))
            return $"第 {i + 1} 条指令后的状态不一致，预期 {StateText(expectedStep.State)}，实际 {StateText(actualStep.State)}";
        if (!expectedStep.Events.SequenceEqual(actualStep.Events))
            return $"第 {i + 1} 条指令的事件不一致，预期 {EventsText(expectedStep.Events)}，实际 {EventsText(actualStep.Events)}";
    }

    if (expected.Steps.Length != actual.Steps.Length)
        return $"第 {sharedSteps + 1} 条指令的轨迹缺失，预期 {expected.Steps.Length} 条，实际 {actual.Steps.Length} 条";
    if (expected.Metrics != actual.Metrics)
        return $"场景指标不一致，预期 {MetricsText(expected.Metrics)}，实际 {MetricsText(actual.Metrics)}";
    return null;
}

// 正式配置上的预设场景只核对不随调数变化的约束：通过、空源格拒绝、通过，合成结果取自棋子表。
static string? SampleDifference(ReplayReport actual, MergeRules rules)
{
    var rejections = actual.Steps.Select(step => step.Rejection).ToArray();
    if (!rejections.SequenceEqual([MergeRejection.None, MergeRejection.EmptySource, MergeRejection.None,
            MergeRejection.LogicalTimeRegressed]))
        return $"预设场景的结果不一致，实际 {string.Join(", ", rejections)}";

    var before = actual.Initial;
    foreach (int index in new[] { 0, 2 })
    {
        var operation = actual.Input.Operations[index];
        var after = actual.Steps[index].State;
        int result = rules.Pieces[before.Board[operation.Source]].MergeResultId;
        if (after.Board[operation.Source] != 0 || after.Board[operation.Target] != result)
            return $"第 {index + 1} 条指令的合成结果不一致，预期目标格为 {result}，实际 {StateText(after)}";
        before = after;
    }

    if (actual.Steps[3].State.Saved != actual.Steps[2].State.Saved)
        return "时间倒退的指令改变了状态";
    return null;
}

static bool SameState(ReplayState expected, ReplayState actual) =>
    expected.Digest == actual.Digest && expected.Saved == actual.Saved && expected.Board.SequenceEqual(actual.Board) &&
    expected.States.SequenceEqual(actual.States) && expected.RewardDepot.SequenceEqual(actual.RewardDepot) &&
    (expected.Stamina, expected.Gold, expected.Diamond, expected.Day, expected.LogicalTime) ==
    (actual.Stamina, actual.Gold, actual.Diamond, actual.Day, actual.LogicalTime);

static void PrintSummary(ReplayReport report, string? difference)
{
    var input = report.Input;
    var version = report.Version;
    Console.Error.WriteLine($"{(difference == null ? "通过" : "失败")} {input.Scenario} · {version.PlayVersion}" +
        $"（规则 {version.RuleVersion}，配置 {version.ConfigurationVersion}，指令协议 {version.CommandVersion}）");
    Console.Error.WriteLine($"初始状态 {input.InitialStateId} · 开局时间 {input.OpeningTime} · {StateText(report.Initial)}");

    for (int i = 0; i < report.Steps.Length; i++)
    {
        var operation = input.Operations[i];
        var step = report.Steps[i];
        var result = step.Rejection == MergeRejection.None ? "通过" : $"拒绝 {step.Rejection}";
        Console.Error.WriteLine($"  {i + 1}. 序号 {operation.Sequence}，时间 {operation.LogicalTime}，拖拽 {operation.Source}→{operation.Target}，" +
            $"{result}，{StateText(step.State)}，事件 {EventsText(step.Events)}");
    }

    Console.Error.WriteLine(MetricsText(report.Metrics));
    foreach (var item in report.RuleCases.Concat(report.ConfigurationCases))
        Console.Error.WriteLine($"  固定用例 {item.Name} · {(item.Expected.SequenceEqual(item.Actual) ? "通过" : "失败")} · {item.Actual.Length} 行");
    if (difference != null)
        Console.Error.WriteLine($"首条差异 · {difference}");
}

static string StateText(ReplayState state) =>
    $"棋盘 [{string.Join(", ", state.Board)}] 体力 {state.Stamina} 金币 {state.Gold} 钻石 {state.Diamond} " +
    $"临时仓 [{string.Join(", ", state.RewardDepot)}] 时间 {state.LogicalTime}";

static string EventsText(ReplayEvent[] events) =>
    $"[{string.Join("; ", events.Select(item => RuleCases.EventText(new MergeEvent(item.Kind, item.Source, item.Target, item.Piece, item.Value))))}]";

static string MetricsText(ReplayMetrics metrics) =>
    $"指令 {metrics.Operations}，通过 {metrics.Accepted}，拒绝 {metrics.Rejected}，合成 {metrics.Merges}，" +
    $"格子状态变化 {metrics.CellStateChanges}，空格 {metrics.EmptyCells}";

/// <param name="Initial">执行指令前的状态，由输入的存档字节恢复。</param>
/// <param name="RuleCases">受控配置的棋盘规则固定用例，每次运行都执行。</param>
sealed record ReplayReport(ReplayVersion Version, ReplayInput Input, ReplayState Initial, ReplayStep[] Steps,
    ReplayMetrics Metrics, FixedCase[] RuleCases, FixedCase[] ConfigurationCases, string? FirstDifference = null);

sealed record ReplayVersion(string PlayVersion, string RuleVersion, string ConfigurationVersion, string CommandVersion);

/// <param name="InitialState">开局状态的存档字节（Base64），含种子、资源和全部格子。</param>
sealed record ReplayInput(string Scenario, string InitialStateId, long OpeningTime, string InitialState,
    ReplayOperation[] Operations);

readonly record struct ReplayOperation(long Sequence, long LogicalTime, int Source, int Target);

sealed record ReplayStep(MergeRejection Rejection, ReplayState State, ReplayEvent[] Events);

/// <param name="Saved">该步之后的存档字节（Base64）。</param>
/// <param name="Digest">以该步序号为确认序号的状态摘要。</param>
sealed record ReplayState(int[] Board, CellState[] States, int Stamina, int Gold, int Diamond, int Day,
    int[] RewardDepot, long LogicalTime, string Saved, string Digest);

readonly record struct ReplayEvent(MergeEventKind Kind, int Source, int Target, int Piece, int Value);

sealed record ReplayMetrics(int Operations, int Accepted, int Rejected, int Merges, int CellStateChanges, int EmptyCells);
