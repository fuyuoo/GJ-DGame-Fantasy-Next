using System.Text.Json.Serialization;
using DGame.SharedGameplay;

/// <summary>
/// 脚本试玩 <c>orders-6days</c>：正式配置、棋盘表的固定种子，不用 GM 指令，完成全部 6 个经营日的订单并领取日奖励，最后一天领取后全部完成。
/// 脚本每一步按固定优先级选一条指令（见 <see cref="ProductionStepPicker.Next"/>，与 PlayMode 联机纯生产用例共用），没有可做的事时把逻辑时间推进到下一次充能或体力恢复。
/// 固定时间变体 <c>orders-3days-fixed</c> 只打前 3 天，全部指令取开局逻辑时间，需要等待时停下并报告原因：
/// 服务器拒绝晚于“收到时间 + 容差”的逻辑时间，原脚本每步推进 1 秒，指令无法在容差内提交给服务端权威验收。
/// 固定时间变体打完 3 天后再接商城结算、买货架棋子和领取应援礼盒三条。
/// 报告逐步记录拒绝原因、事件和状态摘要，并按经营日汇总操作数与体力消耗；回放时重新执行记录的指令逐项比较。
/// </summary>
internal static class OrderPlaythrough
{
    public const string Scenario = "orders-6days";
    public const string FixedTimeScenario = "orders-3days-fixed";
    private const int DaysToPlay = 6;
    private const int FixedTimeDays = 3;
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
        for (int turn = 0; turn < MaxOperations && !game.State.AllDaysCompleted &&
                           game.State.Day <= (fixedTime ? FixedTimeDays : DaysToPlay); turn++)
        {
            if (!fixedTime)
                now++;
            var command = ProductionStepPicker.Next(rules, game.Project(now));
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

            Add(command.Value);
        }

        // 固定时间变体打完 3 天正好到货架解锁的第 4 个经营日：接一条商城结算和一条买货架棋子（当前价最低、下标最小的一格），
        // 服务端权威验收用纯生产回放确认这两条指令的摘要一致，不依赖联机 PlayMode 推进经营日时用的 GM 辅助。
        if (fixedTime && stalled == null && game.State.Day > FixedTimeDays)
        {
            Add(MergeCommand.SettleShop());
            var shelf = game.State;
            int cheapest = Enumerable.Range(0, MergeShopSettings.ShelfSlots)
                .MinBy(slot => MergeGame.ShelfSlotPrice(rules, shelf, slot).Price);
            Add(MergeCommand.BuyShelfPiece(shelf.ShelfRevision, cheapest));
            // 第 3 天交单攒满了首盒的星，领取也走一遍服务端权威验收；领不了时后面会报出被拒绝的这一条。
            Add(MergeCommand.ClaimAssistBox());
        }

        void Add(MergeCommand command)
        {
            long sequence = operations.Count + 1;
            game.Submit(command, sequence, now);
            operations.Add(new ReplayOperation(sequence, now, command.Kind, command.A, command.B, command.C, command.Ink?.Copy()));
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
            var outcome = game.Submit(MergeCommand.Create(operation.Kind, operation.A, operation.B, operation.C, operation.Ink),
                operation.Sequence, operation.LogicalTime);
            steps[i] = new PlaythroughStep(day, outcome.Rejection,
                outcome.Events.Select(item => new ReplayEvent(item.Kind, item.Source, item.Target, item.Piece, item.Value)).ToArray(),
                game.ComputeStateDigest(operation.Sequence));
            // 最后一天领取后经营日不变，以全部完成事件收尾。
            if (!outcome.Events.Any(item => item.Kind is MergeEventKind.DayAdvanced or MergeEventKind.AllDaysCompleted))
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
                steps[i].Events.Where(item => item.Kind == MergeEventKind.CellStateChanged).Select(item => item.Target).ToArray(),
                events.Where(item => item.Kind == MergeEventKind.PartyStarted).Select(item => rules.Pieces[item.Piece].Level).ToArray()));
            dayStart = i + 1;
            dayStartTime = operation.LogicalTime;
        }

        var state = game.State;
        return new PlaythroughReport(scenario, seed, openingTime, initialState, operations, steps, days.ToArray(),
            new PlaythroughEnd(state.Day, state.Stamina, state.Gold, state.Diamond, state.RewardDepot.ToArray(),
                state.Backpack.ToArray(), state.Cells.Count(piece => piece == 0)));
    }

    /// <summary>需要等待、指令里有 GM 类型、固定时间变体有指令不在开局时间、没有完成应打的天数或出现拒绝时返回差异说明。</summary>
    public static string? Problem(PlaythroughReport report)
    {
        if (report.Stalled != null)
            return report.Stalled;
        int gm = Array.FindIndex(report.Operations,
            item => MergeCommand.Create(item.Kind, item.A, item.B, item.C, item.Ink).IsGm);
        if (gm >= 0)
            return $"脚本试玩第 {gm + 1} 条指令是 GM 类型 {report.Operations[gm].Kind}";
        int moved = Array.FindIndex(report.Operations, item => item.LogicalTime != report.OpeningTime);
        if (report.Scenario == FixedTimeScenario && moved >= 0)
            return $"固定时间脚本第 {moved + 1} 条指令的逻辑时间 {report.Operations[moved].LogicalTime} 不是开局时间 {report.OpeningTime}";
        int rejected = Array.FindIndex(report.Steps, step => step.Rejection != MergeRejection.None);
        if (rejected >= 0)
            return $"脚本试玩第 {rejected + 1} 条指令被拒绝：{report.Steps[rejected].Rejection}";
        bool fixedTime = report.Scenario == FixedTimeScenario;
        int days = fixedTime ? FixedTimeDays : DaysToPlay;
        bool ended = fixedTime
            ? report.End.Day == days + 1
            : report.Steps.LastOrDefault()?.Events.Any(item => item.Kind == MergeEventKind.AllDaysCompleted) == true;
        return report.Days.Length == days && ended
            ? null
            : $"脚本试玩没有完成 {days} 天：停在第 {report.End.Day} 天，共 {report.Steps.Length} 条指令";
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
/// <param name="PartyLevels">这一天触发升级派对的等级，按先后。</param>
sealed record PlaythroughDay(int Day, int Operations, int Rejected, int StaminaSpent, int Merges, int Spawns,
    int Deliveries, long Seconds, int[] UnlockedCells, int[] PartyLevels);

sealed record PlaythroughEnd(int Day, int Stamina, int Gold, int Diamond, int[] RewardDepot, int[] Backpack, int EmptyCells);
