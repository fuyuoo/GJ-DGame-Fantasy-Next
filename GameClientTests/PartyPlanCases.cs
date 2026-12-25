using DGame.SharedGameplay;
using GameLogic;

/// <summary>
/// 升级派对的排期（spec #595 表现、票 #597）：声波走到最远棋盘角用完配置的时长，棋子按离触发格的远近响应，
/// 声波到达再过换图延迟才计入件数。时长受控构造；与策划版的对照值取自它运行时的 <c>party.list</c>。
/// </summary>
internal static class PartyPlanCases
{
    private const int COLUMNS = 7;
    private const int ROWS = 9;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(PartyPlanMatchesThePlannerArrivals), PartyPlanMatchesThePlannerArrivals),
        (nameof(PartyPlanCountsAPieceOnceItHasSwapped), PartyPlanCountsAPieceOnceItHasSwapped),
        (nameof(PartyPlanFollowsTheConfiguredTimes), PartyPlanFollowsTheConfiguredTimes),
        (nameof(PartyBoardShowsEachStepBeforeTheUpgrades), PartyBoardShowsEachStepBeforeTheUpgrades)
    ];

    private static MergePartyPlan Plan(MergePartyTimes times, int source, params int[] cells) =>
        new(times, COLUMNS, ROWS, source, cells.Select(cell => new MergePartyItem(cell, 1, 2)).ToArray());

    /// <summary>触发格 31、12 件棋子时，策划版记下的到达时刻（浏览器里读出，声波 2.22 秒出发、走 1.70 秒）。</summary>
    private static void PartyPlanMatchesThePlannerArrivals()
    {
        var planner = new Dictionary<int, float>
        {
            [24] = 2.5182f, [32] = 2.5182f, [36] = 2.8868f, [46] = 2.8868f, [15] = 3.0634f, [52] = 3.1146f, [9] = 3.1630f,
            [41] = 3.1630f, [60] = 3.4495f, [13] = 3.4852f, [1] = 3.5536f, [5] = 3.5536f
        };
        var cells = planner.Keys.Order().ToArray();
        var plan = Plan(new MergePartyTimes(0.48f, 6.46f, 2.22f, 1.70f, 0.28f), 31, cells);
        Check.True(Math.Abs(plan.Radius - 843.7298f) < 0.01f, $"声波半径 {plan.Radius}");
        foreach (var response in plan.Responses)
        {
            Check.Equal(cells[response.Index], response.Item.Cell, "下标指回传入的顺序");
            Check.True(Math.Abs(response.Arrival - planner[response.Item.Cell]) < 0.001f,
                $"格 {response.Item.Cell} 到达 {response.Arrival}，策划版 {planner[response.Item.Cell]}");
        }
        Check.True(plan.Responses.Zip(plan.Responses.Skip(1)).All(pair => pair.First.Arrival <= pair.Second.Arrival), "近的先响应");
    }

    private static void PartyPlanCountsAPieceOnceItHasSwapped()
    {
        var plan = Plan(new MergePartyTimes(0, 6, 2, 1, 0.5f), 0, 1, 8);
        float first = plan.Responses[0].Arrival + 0.5f, second = plan.Responses[1].Arrival + 0.5f;
        Check.Equal(0, plan.CountAt(first - 0.01f), "声波到了、还没换图");
        Check.Equal(1, plan.CountAt(first + 0.01f), "换图后计 1 件");
        Check.Equal(1, plan.CountAt(second - 0.01f), "第二件还没换图");
        Check.Equal(2, plan.CountAt(second + 0.01f), "全部换图");
        Check.Equal(0, Plan(new MergePartyTimes(0, 6, 2, 1, 0.5f), 0).CountAt(6), "没有可升级的棋子");
    }

    /// <summary>两组时长：角落触发时，正对的角落在“声波开始 + 声波时长 × 距离比”响应。</summary>
    private static void PartyPlanFollowsTheConfiguredTimes()
    {
        foreach (var (start, wave) in new[] { (1f, 2f), (3f, 0.5f) })
        {
            var plan = Plan(new MergePartyTimes(0, 9, start, wave, 0), 0, COLUMNS * ROWS - 1);
            // 最远的格心离触发格 6 列 8 行，声波要走到再往外半格的棋盘角。
            float ratio = 10f / MathF.Sqrt(6.5f * 6.5f + 8.5f * 8.5f);
            Check.True(Math.Abs(plan.Responses[0].Arrival - (start + wave * ratio)) < 0.001f,
                $"开始 {start}、时长 {wave}：到达 {plan.Responses[0].Arrival}");
        }
    }

    /// <summary>
    /// 合成后解开相邻的 1、又掉落一个 1 到腾空的源格，派对把两个都升级：每条事件落地后，棋盘显示那一步的样子，
    /// 不提前露出掉落，也不提前露出升级结果。
    /// </summary>
    private static void PartyBoardShowsEachStepBeforeTheUpgrades()
    {
        const int source = 0, target = 1, masked = 2, low = 1, before = 64, after = 65, upgraded = 3;
        MergeEvent[] events =
        [
            new(MergeEventKind.PiecesMerged, source, target, after, 0),
            new(MergeEventKind.CellStateChanged, target, masked, low, (int)CellState.Normal),
            new(MergeEventKind.PieceSpawned, target, source, low, 0),
            new(MergeEventKind.PartyStarted, target, -1, after, 2),
            new(MergeEventKind.PartyPieceUpgraded, target, source, upgraded, low),
            new(MergeEventKind.PartyPieceUpgraded, target, masked, upgraded, low)
        ];
        var cells = new Dictionary<int, int> { [source] = before, [target] = before };
        void Land(int index)
        {
            foreach (var cell in MergePartyPlan.BoardAfter(events, index))
                cells[cell.Cell] = cell.Piece;
        }

        Land(0);
        Check.True(cells[source] == 0 && cells[target] == after, "合成落地：源格空着，不露出掉落");
        Check.True(!cells.ContainsKey(masked), "合成落地不动还没解开的格子");
        Land(1);
        Check.True(cells[masked] == low && cells[source] == 0, "解开后显示升级前的棋子");
        Land(2);
        Check.Equal(low, cells[source], "掉落落地后显示升级前的棋子");
    }
}
