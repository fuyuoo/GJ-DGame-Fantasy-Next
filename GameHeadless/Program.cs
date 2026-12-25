using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using Gameplay;
using GameProto;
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

// 候选快测执行候选目录里的实际产物，不走下面的默认产物回放。
if (args.Contains("--candidate"))
    return CandidateRun.Run(args, openingTime, json, SampleInput);

if (args.Length != 0 && (args.Length != 2 || args[0] is not ("--replay" or "--from-state")))
{
    Console.Error.WriteLine("用法：dotnet run --project GameHeadless -- [--replay 报告.json | --from-state 存档Base64文件 | --candidate 候选目录 ...]");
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
    // --from-state：从宿主给出的开局存档生成同一预设场景，并以固定时间跑脚本试玩，供服务端权威验收逐条比对。
    bool fromState = args.Length != 0 && args[0] == "--from-state";
    var opening = fromState
        ? MergeGame.Restore(rules, Convert.FromBase64String(File.ReadAllText(args[1]).Trim()))
        : MergeGame.Create(rules, openingTime);
    // 回放时按报告记录的开局存档重新执行记录的指令。
    var playthrough = expected?.Playthrough is { } played
        ? OrderPlaythrough.Run(rules, played.Scenario, played.Seed, played.OpeningTime, played.InitialState,
            played.Operations) with { Stalled = played.Stalled }
        : OrderPlaythrough.Play(rules, opening, fixedTime: fromState);
    actual = Run(expected?.Input ?? SampleInput(rules, opening), rules, playthrough) with
    {
        RuleCases = [.. RuleCases.Run(), .. ProductionCases.Run(), .. DisposalCases.Run(rules), .. OrderCases.Run(),
            .. OrderRuleCases.Run(), .. ScheduleCases.Run(), .. FinalDayCases.Run(), .. TeachingCases.Run(),
            .. AutoEmitterCases.Run(rules), .. ShopCases.Run(), .. ShelfCases.Run(rules),
            .. ToolCases.Run(), .. ToolWindCases.Run(), .. ToolMagnetCases.Run(), .. ToolButterflyCases.Run(),
            .. ToolPreviewCases.Run(), .. PartyCases.Run(), .. AssistCases.Run(), .. PlannerParityCases.Run()],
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
// 回放必须保留原始指令以核对摘要，但带手写笔迹的报告不可把载荷、开局或逐步存档回显到日志。
bool HasHandwriting(string state, ReplayOperation[] operations) =>
    operations.Any(op => op.Ink is { Length: > 0 } && op.Ink is not [1, 1]) ||
    MergeGame.Restore(rules, Convert.FromBase64String(state)).State.Photos.Any(p => p.Ink is { IsFlower: false });
if (HasHandwriting(actual.Input.InitialState, actual.Input.Operations) ||
    HasHandwriting(actual.Playthrough.InitialState, actual.Playthrough.Operations))
    Console.WriteLine(JsonSerializer.Serialize(new { actual.Version, actual.Metrics, Passed = difference == null, Redacted = true }, json));
else
    Console.WriteLine(JsonSerializer.Serialize(actual with { FirstDifference = difference }, json));
return difference == null ? 0 : 1;

// 第一对合成提交两次（第二次源格已空），再合成此时棋盘上的下一对，然后把合成结果拖回空格但时间倒退。
// 序号 4 留给服务端权威验收的「时间超前」用例：那条只由服务端宿主拒绝，不进共享规则。
// 之后是生产指令：继续合成直到棋盘上有手动发射器（最多 8 步），点它 3 次，再各提交一条其余生产指令；
// 正式配置下这几条会被拒绝（没在充能、不是资源棋子、不是气泡、仓里没有），用来核对每种指令在各端得到同一结果。
// 然后用 GM 指令摆出自动发射器走一遍自动补位（成功一条、NothingToEmit 一条），
// 再用 GM 指令生成两个气泡和一件临时奖励仓棋子，走通戳破、释放、收取、领取，然后买两次体力（免费一次、付费一次）。
static ReplayInput SampleInput(MergeRules rules, MergeGame opening)
{
    long time = opening.State.LogicalTime;
    var game = opening.Clone();
    var first = ProductionStepPicker.FirstMerge(rules, game.State, mergeOnlyTarget: false) ??
                throw new InvalidOperationException("初始棋盘上没有可合成的普通格棋子");
    game.Submit(MergeCommand.Drag(first.Source, first.Target), 1, time + 1);
    var second = ProductionStepPicker.FirstMerge(rules, game.State, mergeOnlyTarget: false) ?? throw new InvalidOperationException("第一次合成后棋盘上没有第二对可合成的棋子");
    game.Submit(MergeCommand.Drag(second.Source, second.Target), 3, time + 3);
    var operations = new List<ReplayOperation>
    {
        Operation(1, time + 1, MergeCommand.Drag(first.Source, first.Target)),
        Operation(2, time + 2, MergeCommand.Drag(first.Source, first.Target)),
        Operation(3, time + 3, MergeCommand.Drag(second.Source, second.Target)),
        Operation(5, time + 1, MergeCommand.Drag(second.Target, second.Source))
    };
    long sequence = 5;
    MergeOutcome Add(MergeCommand command)
    {
        var outcome = game.Submit(command, ++sequence, time + 3, allowGm: true);
        operations.Add(Operation(sequence, time + 3, command));
        return outcome;
    }

    for (int i = 0; i < 8 && ProductionStepPicker.FirstManualEmitter(rules, game.State) < 0 &&
                    ProductionStepPicker.FirstMerge(rules, game.State, mergeOnlyTarget: true) is { } pair; i++)
        Add(MergeCommand.Drag(pair.Source, pair.Target));
    int emitter = Math.Max(0, ProductionStepPicker.FirstManualEmitter(rules, game.State));
    foreach (var command in new[]
             {
                 MergeCommand.TapEmitter(emitter), MergeCommand.TapEmitter(emitter), MergeCommand.TapEmitter(emitter),
                 MergeCommand.SkipCharge(emitter), MergeCommand.CollectResource(emitter),
                 MergeCommand.ReleaseBubble(emitter), MergeCommand.PopBubble(emitter),
                 MergeCommand.ClaimReward(game.State.Cells[emitter])
             })
        Add(command);

    // 正式数据下气泡、资源棋子和临时奖励仓难以自然到达：用 GM 指令摆出来，再走一遍戳破、释放、收取、领取的成功路径。
    int resource = rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Resource &&
        piece.ResourceType == RewardType.Stamina).Min(piece => piece.Id);
    // 点完发射器棋盘可能是满的，先合成一次腾出空格。
    if (ProductionStepPicker.FirstMerge(rules, game.State, mergeOnlyTarget: true) is { } free)
        Add(MergeCommand.Drag(free.Source, free.Target));
    int empty = game.State.States.ToList().IndexOf(CellState.Empty);

    // 自动补位：正式配置下前几天碰不到自动发射器，用 GM 指令摆出编号最小的那个（804），自动补位补满它的八邻空格，
    // 再提交一次被拒绝 NothingToEmit。它不可处置、不能入包，会一直占格，所以放在一个八邻有空格、
    // 自身和八邻都不是上面那一格的空格：后续 GM、处置、订单步骤照常复用那一格。
    // 棋盘上没有这样的空格时先合成腾格：按格子下标深度优先找最多 3 次合成，源格都在那一格之后，
    // 合成后那一格仍是行优先第一个空格（领取、出包照常落在它上面）。试算与实际提交用同一组序号，随机流相同。
    static int[] Around(IMergeQuery board, int cell) =>
    [
        .. from dx in new[] { -1, 0, 1 }
        from dy in new[] { -1, 0, 1 }
        let x = cell % board.Width + dx
        let y = cell / board.Width + dy
        where (dx, dy) != (0, 0) && x >= 0 && x < board.Width && y >= 0 && y < board.Height
        select y * board.Width + x
    ];
    // 放自动发射器的格子；没有时为 -1。
    int AutoEmitterSite(IMergeQuery board)
    {
        bool IsEmpty(int cell) => board.States[cell] == CellState.Empty;
        if (board.States.ToList().IndexOf(CellState.Empty) != empty)
            return -1;
        return Enumerable.Range(0, board.States.Count).FirstOrDefault(cell => cell != empty && IsEmpty(cell) &&
            !Around(board, cell).Contains(empty) && Around(board, cell).Any(IsEmpty), -1);
    }
    // 腾出这样一格要提交的合成；depth 次内腾不出为 null。
    MergeCommand[]? MergesToFreeSite(MergeGame trial, long last, int depth)
    {
        if (AutoEmitterSite(trial.State) >= 0)
            return [];
        if (depth == 0)
            return null;
        foreach (var (source, target) in ProductionStepPicker.Merges(rules, trial.State, mergeOnlyTarget: true))
        {
            var next = trial.Clone();
            var drag = MergeCommand.Drag(source, target);
            if (source > empty && next.Submit(drag, last + 1, time + 3).Accepted &&
                MergesToFreeSite(next, last + 1, depth - 1) is { } rest)
                return [drag, .. rest];
        }
        return null;
    }
    foreach (var drag in MergesToFreeSite(game, sequence, 3) ??
             throw new InvalidOperationException($"3 次合成内腾不出放自动发射器的空格（八邻有空格，且自身和八邻都不是格 {empty}）"))
        Add(drag);
    int site = AutoEmitterSite(game.State);
    int autoEmitter = rules.Pieces.Values.Where(piece => piece.Emitter?.Mode == EmitMode.Auto).Min(piece => piece.Id);
    var placed = Add(MergeCommand.GmPutPiece(site, autoEmitter, 0));
    var filled = Add(MergeCommand.AutoEmit());
    var drained = Add(MergeCommand.AutoEmit());
    if (!placed.Accepted || !filled.Accepted ||
        !filled.Events.Any(item => item.Kind == MergeEventKind.PieceSpawned && item.Source == site) ||
        drained.Rejection != MergeRejection.NothingToEmit)
        throw new InvalidOperationException($"格 {site} 的自动发射器 {autoEmitter} 补位结果不符：放置 {placed.Rejection}，" +
            $"补位 {filled.Rejection}，再补位 {drained.Rejection}");

    foreach (var command in new[]
             {
                 MergeCommand.GmPutPiece(empty, resource, 1), MergeCommand.PopBubble(empty),
                 MergeCommand.GmPutPiece(empty, resource, 1), MergeCommand.ReleaseBubble(empty),
                 MergeCommand.CollectResource(empty), MergeCommand.GmStoreReward(resource),
                 MergeCommand.ClaimReward(resource)
             })
        Add(command);

    // 买体力：正式配置下第一次用掉免费次数（只有体力事件），第二次按第一档扣钻。
    var buyStamina = MergeCommand.BuyStamina(rules.Shop.StaminaProductId);
    var freeBuy = Add(buyStamina);
    var paidBuy = Add(buyStamina);
    if (!freeBuy.Accepted || !paidBuy.Accepted)
        throw new InvalidOperationException($"买体力结果不符：免费 {freeBuy.Rejection}，付费 {paidBuy.Rejection}");

    // 道具指令的拒绝：源格不是道具；核对指令能编码、回放，各端结果相同。
    foreach (var command in new[] { MergeCommand.UseStyler(empty, empty), MergeCommand.UseMagnet(empty, empty) })
    {
        if (Add(command).Accepted)
            throw new InvalidOperationException($"格 {empty} 没有道具，{command.Kind} 却被接受");
    }

    // 造型机的成功路径：收掉这一格领到的资源棋子，用 GM 指令换成造型机，用在第一个有效、且产物正好填满被扣格子的落点。
    // 这样用完后这一格仍是行优先第一个空格，后面的步骤照常复用。
    Add(MergeCommand.CollectResource(empty));
    Add(MergeCommand.GmPutPiece(empty, rules.Tools.StylerPieceId, 0));
    int landing = Enumerable.Range(0, game.State.Cells.Count).Where(cell =>
        MergeTools.PlanStyler(rules, game.State, empty, cell) is { Effective: true } plan &&
        plan.Wind.Products.Count == plan.Wind.SpentCells.Count).DefaultIfEmpty(-1).First();
    if (!Add(MergeCommand.UseStyler(empty, landing)).Accepted)
        throw new InvalidOperationException($"格 {empty} 的造型机在棋盘上没有合适的落点");

    // 单磁铁的成功路径：同一格换成磁铁，在后面的空格上用 GM 指令给棋盘上一件没留给订单的产品配一件同款，再吸到原来那件上。
    // 用完后两格都空出来，这一格同样仍是第一个空格。
    Add(MergeCommand.GmPutPiece(empty, rules.Tools.MagnetPieceId, 0));
    var reserved = MergeOrders.Reserve(rules, game.State).Cells;
    int attracted = Enumerable.Range(0, game.State.Cells.Count).FirstOrDefault(cell => game.State.States[cell] == CellState.Normal &&
        rules.Pieces[game.State.Cells[cell]] is { Kind: PieceKind.Product, MergeResultId: not 0 } && !reserved.Contains(cell), -1);
    if (attracted < 0)
        throw new InvalidOperationException("棋盘上没有能给磁铁作目标的产品");
    var paired = Add(MergeCommand.GmPutPiece(game.State.States.ToList().IndexOf(CellState.Empty), game.State.Cells[attracted], 0));
    var pulled = Add(MergeCommand.UseMagnet(empty, attracted));
    if (!paired.Accepted || !pulled.Accepted)
        throw new InvalidOperationException($"格 {empty} 的磁铁用在格 {attracted} 结果不符：放置 {paired.Rejection}，使用 {pulled.Rejection}");

    // 处置与背包：在腾出的那一格用 GM 指令摆出可出售、可删除的棋子，
    // 走一遍出售 → 撤销 → 入包 → 出包 → 扩容，以及删除 → 撤销；删除用在出售棋子上被拒绝。
    // 结束时背包里留一个棋子、撤销记录是最后一次删除，供重启后恢复的比对。
    int First(PieceDisposal disposal) => rules.Pieces.Values.Where(piece => piece.Disposal == disposal).Min(piece => piece.Id);
    foreach (var command in new[]
             {
                 MergeCommand.GmPutPiece(empty, First(PieceDisposal.Sell), 0),
                 MergeCommand.Sell(empty), MergeCommand.Undo(), MergeCommand.StoreToBag(empty),
                 MergeCommand.TakeFromBag(0), MergeCommand.ExpandBag(), MergeCommand.Delete(empty),
                 MergeCommand.Sell(empty), MergeCommand.GmPutPiece(empty, First(PieceDisposal.Sell), 0),
                 MergeCommand.StoreToBag(empty), MergeCommand.GmPutPiece(empty, First(PieceDisposal.Delete), 0),
                 MergeCommand.Delete(empty), MergeCommand.Undo(), MergeCommand.Delete(empty)
             })
        Add(command);

    // 订单与换天：用 GM 指令在腾出的那一格摆出第 1 天每单要的棋子（每单最后一个留在棋盘，其余入包），逐单交付后领取日奖励；
    // 换天后再交付第 1 天的订单、再领取一次，两条都被拒绝。结束时是第 2 天。
    var firstDay = rules.Days[MergeGame.FirstDay - 1];
    foreach (int orderId in firstDay.OrderIds)
    {
        var needed = MergeOrders.Needs(rules, game.State, orderId).SelectMany(need => Enumerable.Repeat(need.PieceId, need.Count)).ToArray();
        for (int i = 0; i < needed.Length; i++)
        {
            Add(MergeCommand.GmPutPiece(empty, needed[i], 0));
            if (i < needed.Length - 1)
                Add(MergeCommand.StoreToBag(empty));
        }
        Add(MergeCommand.DeliverOrder(orderId));
    }
    if (rules.Schedules.TryGetValue(firstDay.Day, out var schedule))
        Add(MergeCommand.RecordSchedulePhoto(firstDay.Day, schedule.Choices[0]));
    Add(MergeCommand.ClaimDayReward());
    Add(MergeCommand.DeliverOrder(firstDay.OrderIds[0]));
    Add(MergeCommand.ClaimDayReward());
    return new ReplayInput("merge-once", rules.InitialStateId, time, Convert.ToBase64String(opening.SaveState()),
        operations.ToArray());
}

static ReplayOperation Operation(long sequence, long time, MergeCommand command) =>
    new(sequence, time, command.Kind, command.A, command.B, command.C, command.Ink?.Copy());

static ReplayReport Run(ReplayInput input, MergeRules rules, PlaythroughReport playthrough)
{
    var game = MergeGame.Restore(rules, Convert.FromBase64String(input.InitialState));
    var initial = Snapshot(game, 0);
    var steps = new ReplayStep[input.Operations.Length];
    for (int i = 0; i < steps.Length; i++)
    {
        var operation = input.Operations[i];
        // Headless 和开发环境的服务器一样接受 GM 指令；不接受时的拒绝见固定用例 gm-generate。
        var command = MergeCommand.Create(operation.Kind, operation.A, operation.B, operation.C, operation.Ink);
        var outcome = game.Submit(command, operation.Sequence, operation.LogicalTime, allowGm: true);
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
    return new ReplayReport(version, input, initial, steps, metrics, [], [], playthrough);
}

static ReplayState Snapshot(MergeGame game, long sequence)
{
    var state = game.State;
    return new ReplayState(state.Cells.ToArray(), state.States.ToArray(), state.Stamina, state.Gold, state.Diamond,
        state.Day, state.OrderDone.ToArray(), state.DayRewardReady, state.RewardDepot.ToArray(), state.Backpack.ToArray(),
        state.BackpackCapacity, state.LogicalTime, Convert.ToBase64String(game.SaveState()),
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

    if (OrderPlaythrough.Problem(actual.Playthrough) is { } problem)
        return problem;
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

    var recorded = expected.Playthrough;
    var played = actual.Playthrough;
    if (recorded == null)
        return "报告缺少脚本试玩";
    for (int i = 0; i < Math.Min(recorded.Steps.Length, played.Steps.Length); i++)
    {
        var (recordedStep, playedStep) = (recorded.Steps[i], played.Steps[i]);
        if (recordedStep.Rejection != playedStep.Rejection || recordedStep.Digest != playedStep.Digest ||
            !recordedStep.Events.SequenceEqual(playedStep.Events))
            return $"脚本试玩第 {i + 1} 条指令不一致，预期 {recordedStep.Rejection} {EventsText(recordedStep.Events)}，" +
                $"实际 {playedStep.Rejection} {EventsText(playedStep.Events)}";
    }
    if (recorded.Steps.Length != played.Steps.Length ||
        JsonSerializer.Serialize(recorded.Days) != JsonSerializer.Serialize(played.Days) ||
        JsonSerializer.Serialize(recorded.End) != JsonSerializer.Serialize(played.End))
        return $"脚本试玩的每日指标或结束状态不一致，预期 {PlaythroughText(recorded)}，实际 {PlaythroughText(played)}";
    return null;
}

// 正式配置上的预设场景只核对不随调数变化的约束：通过、空源格拒绝、通过，合成结果取自棋子表。
static string? SampleDifference(ReplayReport actual, MergeRules rules)
{
    var rejections = actual.Steps.Select(step => step.Rejection).ToArray();
    if (!rejections.Take(4).SequenceEqual([MergeRejection.None, MergeRejection.EmptySource, MergeRejection.None,
            MergeRejection.LogicalTimeRegressed]))
        return $"预设场景的结果不一致，实际 {string.Join(", ", rejections)}";

    var before = actual.Initial;
    foreach (int index in new[] { 0, 2 })
    {
        var operation = actual.Input.Operations[index];
        var after = actual.Steps[index].State;
        int result = rules.Pieces[before.Board[operation.A]].MergeResultId;
        if (after.Board[operation.A] != 0 || after.Board[operation.B] != result)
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
    expected.OrderDone.SequenceEqual(actual.OrderDone) &&
    (expected.Stamina, expected.Gold, expected.Diamond, expected.Day, expected.DayRewardReady, expected.LogicalTime) ==
    (actual.Stamina, actual.Gold, actual.Diamond, actual.Day, actual.DayRewardReady, actual.LogicalTime);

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
        Console.Error.WriteLine($"  {i + 1}. 序号 {operation.Sequence}，时间 {operation.LogicalTime}，{operation.Kind} {operation.A}" +
            $"{(operation.Kind == MergeCommandType.Drag ? $"→{operation.B}" : "")}，" +
            $"{result}，{StateText(step.State)}，事件 {EventsText(step.Events)}");
    }

    Console.Error.WriteLine(MetricsText(report.Metrics));
    Console.Error.WriteLine(PlaythroughText(report.Playthrough));
    foreach (var item in report.RuleCases.Concat(report.ConfigurationCases))
        Console.Error.WriteLine($"  固定用例 {item.Name} · {(item.Expected.SequenceEqual(item.Actual) ? "通过" : "失败")} · {item.Actual.Length} 行");
    if (difference != null)
        Console.Error.WriteLine($"首条差异 · {difference}");
}

static string StateText(ReplayState state) =>
    $"棋盘 [{string.Join(", ", state.Board)}] 体力 {state.Stamina} 金币 {state.Gold} 钻石 {state.Diamond} " +
    $"临时仓 [{string.Join(", ", state.RewardDepot)}] 背包 [{string.Join(", ", state.Backpack)}]/{state.BackpackCapacity} " +
    $"第 {state.Day} 天 订单 [{string.Concat(state.OrderDone.Select(done => done ? '1' : '0'))}]" +
    $"{(state.DayRewardReady ? " 可领取" : "")} 时间 {state.LogicalTime}";

static string PlaythroughText(PlaythroughReport report) =>
    $"脚本试玩 {report.Scenario} · 种子 {report.Seed} · 指令 {report.Steps.Length} · 结束于第 {report.End.Day} 天" +
    string.Concat(report.Days.Select(day =>
        $"\n  第 {day.Day} 天：操作 {day.Operations}，拒绝 {day.Rejected}，体力消耗 {day.StaminaSpent}，合成 {day.Merges}，" +
        $"产出 {day.Spawns}，交付 {day.Deliveries}，逻辑时间 {day.Seconds} 秒，解开遮罩格 [{string.Join(", ", day.UnlockedCells)}]，" +
        $"升级派对等级 [{string.Join(", ", day.PartyLevels)}]"));

static string EventsText(ReplayEvent[] events) =>
    $"[{string.Join("; ", events.Select(item => RuleCases.EventText(new MergeEvent(item.Kind, item.Source, item.Target, item.Piece, item.Value))))}]";

static string MetricsText(ReplayMetrics metrics) =>
    $"指令 {metrics.Operations}，通过 {metrics.Accepted}，拒绝 {metrics.Rejected}，合成 {metrics.Merges}，" +
    $"格子状态变化 {metrics.CellStateChanges}，空格 {metrics.EmptyCells}";

/// <param name="Initial">执行指令前的状态，由输入的存档字节恢复。</param>
/// <param name="RuleCases">受控配置的棋盘规则固定用例，每次运行都执行。</param>
/// <param name="Playthrough">正式配置上的 6 天脚本试玩，每次运行都执行；<c>--from-state</c> 时是固定时间变体。</param>
sealed record ReplayReport(ReplayVersion Version, ReplayInput Input, ReplayState Initial, ReplayStep[] Steps,
    ReplayMetrics Metrics, FixedCase[] RuleCases, FixedCase[] ConfigurationCases, PlaythroughReport Playthrough,
    string? FirstDifference = null);

sealed record ReplayVersion(string PlayVersion, string RuleVersion, string ConfigurationVersion, string CommandVersion);

/// <param name="InitialState">开局状态的存档字节（Base64），含种子、资源和全部格子。</param>
sealed record ReplayInput(string Scenario, string InitialStateId, long OpeningTime, string InitialState,
    ReplayOperation[] Operations);

/// <param name="A">指令参数，含义同 <see cref="MergeCommand.A"/>。</param>
readonly record struct ReplayOperation(long Sequence, long LogicalTime, MergeCommandType Kind, int A, int B, int C, byte[]? Ink = null);

sealed record ReplayStep(MergeRejection Rejection, ReplayState State, ReplayEvent[] Events);

/// <param name="Saved">该步之后的存档字节（Base64）。</param>
/// <param name="Digest">以该步序号为确认序号的状态摘要。</param>
sealed record ReplayState(int[] Board, CellState[] States, int Stamina, int Gold, int Diamond, int Day,
    bool[] OrderDone, bool DayRewardReady, int[] RewardDepot, int[] Backpack, int BackpackCapacity, long LogicalTime, string Saved, string Digest);

readonly record struct ReplayEvent(MergeEventKind Kind, int Source, int Target, int Piece, int Value);

sealed record ReplayMetrics(int Operations, int Accepted, int Rejected, int Merges, int CellStateChanges, int EmptyCells);
