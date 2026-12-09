using System.Text.Json.Serialization;
using DGame.SharedGameplay;

/// <summary>
/// 脚本试玩 <c>orders-3days</c>：正式配置、棋盘表的固定种子，不用 GM 指令，连续完成前 3 个经营日的订单并领取日奖励。
/// 脚本每一步按固定优先级选一条指令（见 <see cref="Next"/>），没有可做的事时把逻辑时间推进到下一次充能或体力恢复。
/// 固定时间变体 <c>orders-3days-fixed</c> 全部指令取开局逻辑时间，需要等待时停下并报告原因：
/// 服务器拒绝晚于“收到时间 + 容差”的逻辑时间，原脚本每步推进 1 秒，3 天的指令无法在容差内提交给服务端权威验收。
/// 报告逐步记录拒绝原因、事件和状态摘要，并按经营日汇总操作数与体力消耗；回放时重新执行记录的指令逐项比较。
/// </summary>
internal static class OrderPlaythrough
{
    public const string Scenario = "orders-3days";
    public const string FixedTimeScenario = "orders-3days-fixed";
    private const int DaysToPlay = 3;
    // 防止脚本在调数后空转：指令加等待超过这个轮数视为没有完成。
    private const int MaxOperations = 5000;

    /// <summary>从开局状态生成指令序列并执行；<paramref name="fixedTime"/> 时全部指令取开局逻辑时间。</summary>
    public static PlaythroughReport Play(MergeRules rules, MergeGame opening, bool fixedTime)
    {
        var game = opening.Clone();
        var operations = new List<ReplayOperation>();
        long openingTime = opening.State.LogicalTime;
        long now = openingTime;
        string? stalled = null;
        for (int turn = 0; turn < MaxOperations && game.State.Day <= DaysToPlay; turn++)
        {
            if (!fixedTime)
                now++;
            var command = Next(rules, game.Project(now));
            if (command == null)
            {
                long? wake = NextWake(rules, game.Project(now));
                if (fixedTime)
                {
                    stalled = $"固定时间脚本在第 {operations.Count + 1} 条指令前（第 {game.State.Day} 天）没有可做的事，" +
                        (wake == null ? "也没有可等待的充能或体力恢复" : $"需要等到逻辑时间 {wake}，固定时间变体不推进时间");
                    break;
                }
                if (wake == null)
                    break;
                now = wake.Value - 1;
                continue;
            }

            long sequence = operations.Count + 1;
            game.Submit(command.Value, sequence, now);
            operations.Add(new ReplayOperation(sequence, now, command.Value.Kind, command.Value.A, command.Value.B,
                command.Value.C));
        }

        return Run(rules, fixedTime ? FixedTimeScenario : Scenario, opening.State.Seed, openingTime,
            Convert.ToBase64String(opening.SaveState()), operations.ToArray()) with { Stalled = stalled };
    }

    /// <summary>按记录的开局存档和指令重新执行。</summary>
    public static PlaythroughReport Run(MergeRules rules, string scenario, int seed, long openingTime, string initialState,
        ReplayOperation[] operations)
    {
        var game = MergeGame.Restore(rules, Convert.FromBase64String(initialState));
        var steps = new PlaythroughStep[operations.Length];
        var days = new List<PlaythroughDay>();
        int dayStart = 0;
        long dayStartTime = openingTime;
        for (int i = 0; i < steps.Length; i++)
        {
            var operation = operations[i];
            int day = game.State.Day;
            var outcome = game.Submit(MergeCommand.Create(operation.Kind, operation.A, operation.B, operation.C),
                operation.Sequence, operation.LogicalTime);
            steps[i] = new PlaythroughStep(day, outcome.Rejection,
                outcome.Events.Select(item => new ReplayEvent(item.Kind, item.Source, item.Target, item.Piece, item.Value)).ToArray(),
                game.ComputeStateDigest(operation.Sequence));
            if (game.State.Day == day)
                continue;

            var played = steps[dayStart..(i + 1)];
            var events = played.SelectMany(step => step.Events)
                .Select(item => new MergeEvent(item.Kind, item.Source, item.Target, item.Piece, item.Value)).ToArray();
            int Count(MergeEventKind kind) => events.Count(item => item.Kind == kind);
            days.Add(new PlaythroughDay(day, played.Length, played.Count(step => step.Rejection != MergeRejection.None),
                -events.Where(item => item.Kind == MergeEventKind.ResourceChanged &&
                    item.ResourceType == RewardType.Stamina && item.Amount < 0).Sum(item => item.Amount),
                Count(MergeEventKind.PiecesMerged), Count(MergeEventKind.PieceSpawned), Count(MergeEventKind.OrderDelivered),
                operation.LogicalTime - dayStartTime,
                steps[i].Events.Where(item => item.Kind == MergeEventKind.CellStateChanged).Select(item => item.Target).ToArray()));
            dayStart = i + 1;
            dayStartTime = operation.LogicalTime;
        }

        var state = game.State;
        return new PlaythroughReport(scenario, seed, openingTime, initialState, operations, steps, days.ToArray(),
            new PlaythroughEnd(state.Day, state.Stamina, state.Gold, state.Diamond, state.RewardDepot.ToArray(),
                state.Backpack.ToArray(), state.Cells.Count(piece => piece == 0)));
    }

    /// <summary>需要等待、指令里有 GM 类型、固定时间变体有指令不在开局时间、没有完成前 3 天或出现拒绝时返回差异说明。</summary>
    public static string? Problem(PlaythroughReport report)
    {
        if (report.Stalled != null)
            return report.Stalled;
        int gm = Array.FindIndex(report.Operations,
            item => MergeCommand.Create(item.Kind, item.A, item.B, item.C).IsGm);
        if (gm >= 0)
            return $"脚本试玩第 {gm + 1} 条指令是 GM 类型 {report.Operations[gm].Kind}";
        int moved = Array.FindIndex(report.Operations, item => item.LogicalTime != report.OpeningTime);
        if (report.Scenario == FixedTimeScenario && moved >= 0)
            return $"固定时间脚本第 {moved + 1} 条指令的逻辑时间 {report.Operations[moved].LogicalTime} 不是开局时间 {report.OpeningTime}";
        int rejected = Array.FindIndex(report.Steps, step => step.Rejection != MergeRejection.None);
        if (rejected >= 0)
            return $"脚本试玩第 {rejected + 1} 条指令被拒绝：{report.Steps[rejected].Rejection}";
        return report.Days.Length == DaysToPlay && report.End.Day == DaysToPlay + 1
            ? null
            : $"脚本试玩没有完成前 {DaysToPlay} 天：停在第 {report.End.Day} 天，共 {report.Steps.Length} 条指令";
    }

    /// <summary>
    /// 固定优先级：领取日奖励 → 交付凑得齐的订单 → 合成（按格子下标取第一对，目标可以是半遮罩）→ 领取临时奖励仓 →
    /// 收取资源棋子 → 点发射器（优先能掉出订单所需棋子链的）→ 满盘时处置一个订单用不上的棋子。都做不了返回 null。
    /// </summary>
    private static MergeCommand? Next(MergeRules rules, IMergeQuery state)
    {
        if (state.DayRewardReady)
            return MergeCommand.ClaimDayReward();

        var orderIds = rules.Days[state.Day - 1].OrderIds;
        var wantedChains = new HashSet<int>();
        for (int i = 0; i < orderIds.Count; i++)
        {
            if (state.OrderDone[i])
                continue;
            var order = rules.Orders[orderIds[i]];
            if (MergeGame.OrderProgress(rules, state, order.Id).Deliverable)
                return MergeCommand.DeliverOrder(order.Id);
            foreach (var need in order.Requirements)
                wantedChains.Add(rules.Pieces[need.PieceId].ChainId);
        }

        var normal = Enumerable.Range(0, state.Cells.Count).Where(cell => state.States[cell] == CellState.Normal).ToArray();
        foreach (int source in normal)
        {
            if (rules.Pieces[state.Cells[source]].MergeResultId == 0)
                continue;
            for (int target = 0; target < state.Cells.Count; target++)
            {
                if (target != source && state.Cells[target] == state.Cells[source] &&
                    state.States[target] is CellState.Normal or CellState.HalfMask)
                    return MergeCommand.Drag(source, target);
            }
        }

        bool hasEmpty = state.States.Contains(CellState.Empty);
        if (hasEmpty && state.RewardDepot.Count > 0)
            return MergeCommand.ClaimReward(state.RewardDepot[^1]);
        foreach (int cell in normal)
        {
            if (rules.Pieces[state.Cells[cell]].Kind == PieceKind.Resource)
                return MergeCommand.CollectResource(cell);
        }

        var emitters = normal.Where(cell => rules.Pieces[state.Cells[cell]].Emitter?.Mode == EmitMode.Manual &&
            state.ChargeEndTime(cell) == 0).ToArray();
        if (emitters.Length == 0 || state.Stamina < rules.Settings.EmitterStaminaCost)
            return null;
        if (hasEmpty)
        {
            bool Useful(int cell) => rules.Pieces[state.Cells[cell]].Emitter.DropBag
                .Any(entry => wantedChains.Contains(rules.Pieces[entry.PieceId].ChainId));
            return MergeCommand.TapEmitter(emitters.Where(Useful).DefaultIfEmpty(emitters[0]).First());
        }

        // 满盘：处置一个订单用不上的最低级棋子，腾出产出位置。
        int spare = normal.Where(cell => rules.Pieces[state.Cells[cell]] is { Kind: not PieceKind.Emitter, Disposal: not PieceDisposal.None } piece &&
                !wantedChains.Contains(piece.ChainId))
            .OrderBy(cell => rules.Pieces[state.Cells[cell]].Level).ThenBy(cell => cell).DefaultIfEmpty(-1).First();
        if (spare < 0)
            return null;
        return rules.Pieces[state.Cells[spare]].Disposal == PieceDisposal.Sell
            ? MergeCommand.Sell(spare)
            : MergeCommand.Delete(spare);
    }

    /// <summary>下一次有发射器充能完成或体力恢复一点的逻辑时间；都没有返回 null。</summary>
    private static long? NextWake(MergeRules rules, IMergeQuery state)
    {
        var wakes = Enumerable.Range(0, state.Cells.Count).Select(state.ChargeEndTime).Where(end => end > 0).ToList();
        if (state.Stamina < rules.Settings.StaminaMax)
            wakes.Add(state.StaminaAnchor + rules.Settings.StaminaRecoverSeconds);
        return wakes.Count == 0 ? null : wakes.Min();
    }
}

/// <param name="Scenario"><see cref="OrderPlaythrough.Scenario"/> 或固定时间变体 <see cref="OrderPlaythrough.FixedTimeScenario"/>。</param>
/// <param name="InitialState">开局状态的存档字节（Base64）。</param>
/// <param name="Days">每个完成并领取的经营日一行。</param>
/// <param name="Stalled">固定时间变体需要等待而停下时的原因；跑完时不写入报告。</param>
sealed record PlaythroughReport(string Scenario, int Seed, long OpeningTime, string InitialState,
    ReplayOperation[] Operations, PlaythroughStep[] Steps, PlaythroughDay[] Days, PlaythroughEnd End,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Stalled = null);

/// <param name="Day">提交这条指令时的经营日。</param>
/// <param name="Digest">以这条指令的序号为确认序号的状态摘要。</param>
sealed record PlaythroughStep(int Day, MergeRejection Rejection, ReplayEvent[] Events, string Digest);

/// <param name="Operations">这一天提交的指令数，含交付和领取日奖励。</param>
/// <param name="Spawns">发射器产出和合成后掉落的棋子数。</param>
/// <param name="Seconds">这一天经过的逻辑时间，含等待充能和体力恢复。</param>
/// <param name="UnlockedCells">领取日奖励时解开的经营日遮罩格。</param>
sealed record PlaythroughDay(int Day, int Operations, int Rejected, int StaminaSpent, int Merges, int Spawns,
    int Deliveries, long Seconds, int[] UnlockedCells);

sealed record PlaythroughEnd(int Day, int Stamina, int Gold, int Diamond, int[] RewardDepot, int[] Backpack, int EmptyCells);
