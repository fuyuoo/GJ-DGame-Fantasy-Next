using System.Text.Json;
using DGame.SharedGameplay;

/// <summary>
/// 与策划版逐项比对的固定用例（spec #553「策划版规则对照工具」）。预期来自策划版 <c>src/model.js</c> 导出的数据，不是本工程算出来的。
/// 每个局面一行，不一致时列出全部不同的项和位置。
/// </summary>
internal static class PlannerParityCases
{
    public static FixedCase[] Run()
    {
        var order = PlannerParity.Load("order.json");
        return [Stream(order), Orders(order), CellChanges(order), Assist(PlannerParity.Load("assist.json"))];
    }

    /// <summary>
    /// 领取应援礼盒（spec #588）：首盒、第二盒、第三盒起，各天的缺件、发射器、空格和随机都不同，每件的棋子、落点和先后与策划版一致；
    /// 拒绝的局面原因也一致。另有几个局面交付订单加星。
    /// </summary>
    private static FixedCase Assist(PlannerParity data) => Case("assist-planner-parity", data.Scenes.Select(scene =>
        (scene.Name, string.Join("；", scene.Operation.GetProperty("type").GetString() == "assist"
            ? data.Differences(scene, _ => MergeCommand.ClaimAssistBox(), (planned, events, report) =>
            {
                // 逐件：第几件、棋子、落点；进临时奖励仓的落点是盘外。
                string wanted = string.Join(",", planned.SelectMany(item => item.GetProperty("gifts").EnumerateArray())
                    .Select((gift, index) => $"{index}:{gift.GetProperty("id").GetInt32()}{data.Cell(gift.GetProperty("i").GetInt32())}"));
                string got = string.Join(",", events.Where(item => item.Kind == MergeEventKind.AssistGiftGiven)
                    .Select(item => $"{item.GiftIndex}:{item.Piece}{data.Cell(item.Target)}"));
                if (wanted != got)
                    report($"礼盒 策划版 {wanted} 工程 {got}");
            }, AssistReason)
            : OrderDifferences(data, scene)))));

    /// <summary>策划版的拒绝提示对应的拒绝原因。</summary>
    private static MergeRejection AssistReason(string reason) => reason switch
    {
        _ when reason.EndsWith("天解锁粉丝应援") => MergeRejection.AssistLocked,
        "今日礼盒已领，星星保留到明天" => MergeRejection.AssistDayLimitReached,
        "助力未满" => MergeRejection.NotEnoughStars,
        "暂无可赠送的一级材料，领取进度保留" or "当前委托均已备齐，礼盒留到下一批" or "先在棋盘上放置一台可用发射器" =>
            MergeRejection.AssistNothingToGive,
        _ => throw new JsonException($"对照数据里有未知的拒绝原因 {reason}")
    };

    /// <summary>同一种子和序号下，工具换进策划版的随机流与共享核心的数列一致；含负种子和超过 32 位的序号。</summary>
    private static FixedCase Stream(PlannerParity data) => Case("planner-random-stream", data.Random.Select(random =>
        ($"种子 {random.Seed} 序号 {random.Sequence} 共 {random.Values.Length} 个数", data.RandomDifference(random))));

    /// <summary>在场订单、可变需求、订单金币和交付结果；另有几个局面点发射器，证明换掉的随机流在策划版规则里生效。</summary>
    private static FixedCase Orders(PlannerParity data) => Case("order-planner-parity", data.Scenes.Select(scene =>
        (scene.Name, string.Join("；", OrderDifferences(data, scene)))));

    /// <summary>
    /// 比对本身的检查：改掉数据里的任一格都要报出不一致，并且指出这一格。操作前的格子会影响结果，逐格改、逐格重跑；
    /// 操作后的格子只拿来比较，一次全部改掉，每一格都要被指出来。
    /// </summary>
    private static FixedCase CellChanges(PlannerParity data) => Case("planner-parity-finds-cell", data.Scenes.Select(scene =>
    {
        var cells = Enumerable.Range(0, data.Initial.Length).ToArray();
        bool Found(IReadOnlyList<string> differences, int cell) =>
            differences.Any(item => item.StartsWith($"操作后 格 {data.Cell(cell)} "));
        var after = OrderDifferences(data, scene with { After = Changed(scene.After, cells, data.Width) });
        var silent = cells.Where(cell => !Found(after, cell)).Select(cell => $"操作后 {data.Cell(cell)}").Concat(cells
            .Where(cell => !Found(OrderDifferences(data, scene with { Before = Changed(scene.Before, [cell], data.Width) }), cell))
            .Select(cell => $"操作前 {data.Cell(cell)}"));
        return (scene.Name, string.Join("；", silent.Select(cell => $"改动没有被指出：{cell}")));
    }));

    /// <summary>空格放上 101，其余换成 102，状态不变。订单和发射器都不用这两种棋子。</summary>
    private static PlannerState Changed(PlannerState state, int[] cells, int width)
    {
        var tokens = state.Tokens;
        foreach (int cell in cells)
            tokens[cell] = tokens[cell] == "0E" ? "101N" : $"102{tokens[cell][^1]}";
        return state with { Board = tokens.Chunk(width).Select(row => string.Join(' ', row)).ToArray() };
    }

    private static IReadOnlyList<string> OrderDifferences(PlannerParity data, PlannerScene scene) => data.Differences(scene,
        operation => operation.GetProperty("type").GetString() switch
        {
            "order" => MergeCommand.DeliverOrder(operation.GetProperty("id").GetInt32()),
            "claim" => MergeCommand.ClaimDayReward(),
            "emit" => MergeCommand.TapEmitter(operation.GetProperty("i").GetInt32()),
            var type => throw new JsonException($"对照数据里有未知的操作 {type}")
        },
        (planned, events, report) =>
        {
            // 交付扣了哪些格子，-1 为背包，按先后。
            string From(IEnumerable<(int Cell, int Piece)> items) =>
                string.Join(",", items.Select(item => $"{item.Piece}{(item.Cell < 0 ? "背包" : data.Cell(item.Cell))}"));
            string wanted = From(planned.Where(item => item.GetProperty("type").GetString() == "order")
                .SelectMany(item => item.GetProperty("from").EnumerateArray())
                .Select(item => (item.GetProperty("i").GetInt32(), item.GetProperty("id").GetInt32())));
            string got = From(events.Where(item => item.Kind == MergeEventKind.PieceDelivered).Select(item => (item.Source, item.Piece)));
            if (wanted != got)
                report($"交付扣除 策划版 {wanted} 工程 {got}");
            bool smile = planned.Any(item => item.TryGetProperty("smile", out var added) && added.GetBoolean());
            bool star = events.Any(item => item.Kind == MergeEventKind.AssistStarAdded);
            if (data.Assist != null && smile != star)
                report($"加星 策划版 {smile} 工程 {star}");
        });

    /// <summary>每个局面一行：没有差异为“一致”。</summary>
    private static FixedCase Case(string name, IEnumerable<(string Name, string Difference)> results)
    {
        var lines = results.ToArray();
        return new FixedCase(name, lines.Select(line => $"{line.Name} 一致").ToArray(),
            lines.Select(line => $"{line.Name} {(line.Difference == "" ? "一致" : line.Difference)}").ToArray());
    }
}
