using DGame.SharedGameplay;
using GameLogic;

/// <summary>性能记录的纯逻辑（spec #530，票 #534）：分段统计、步骤推进、固定棋盘。时长与门槛用受控值。</summary>
internal static class PerfRecordCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(PerfRecordPercentilesUseTheNearestRank), PerfRecordPercentilesUseTheNearestRank),
        (nameof(PerfRecordSlowFramesAreStrictlyOverTheThreshold), PerfRecordSlowFramesAreStrictlyOverTheThreshold),
        (nameof(PerfRecordMissingMetricStaysEmptyWithoutAffectingOthers), PerfRecordMissingMetricStaysEmptyWithoutAffectingOthers),
        (nameof(PerfRecordSeriesGrowsPastItsCapacityAndClears), PerfRecordSeriesGrowsPastItsCapacityAndClears),
        (nameof(PerfRecordFlowRunsEveryStepInOrder), PerfRecordFlowRunsEveryStepInOrder),
        (nameof(PerfRecordFlowCountsPopupsAndEndsEarly), PerfRecordFlowCountsPopupsAndEndsEarly),
        (nameof(PerfRecordFlowEndsThePopupStepOnTimeout), PerfRecordFlowEndsThePopupStepOnTimeout),
        (nameof(PerfRecordBoardComesFromTheInitialBoardOnly), PerfRecordBoardComesFromTheInitialBoardOnly),
        (nameof(PerfRecordBoardOfTheFormalTablesIsPlayable), PerfRecordBoardOfTheFormalTablesIsPlayable)
    ];

    private static void PerfRecordPercentilesUseTheNearestRank()
    {
        var series = new PerfRecordSeries();
        // 1–200 打乱顺序：95 分位是第 190 个，99 分位是第 198 个。
        for (int i = 0; i < 200; i++)
            series.AddMain(i * 77 % 200 + 1);
        var stats = series.Stats(25);
        Check.Equal<double?>(190, stats.MainP95, "95 分位");
        Check.Equal<double?>(198, stats.MainP99, "99 分位");
        Check.Equal<double?>(200, stats.MainMax, "最大值");

        series.Clear();
        series.AddMain(7);
        stats = series.Stats(25);
        Check.Equal<double?>(7, stats.MainP95, "只有一帧时 95 分位就是它");
        Check.Equal<double?>(7, stats.MainMax, "只有一帧时最大值就是它");
    }

    private static void PerfRecordSlowFramesAreStrictlyOverTheThreshold()
    {
        foreach (double threshold in new[] { 25.0, 40.0 })
        {
            var series = new PerfRecordSeries();
            foreach (double value in new[] { threshold, threshold + 0.1, 16, 300 })
                series.AddInterval(value);
            var stats = series.Stats(threshold);
            Check.Equal<double?>(50, stats.SlowPercent, $"门槛 {threshold}：等于门槛不算慢帧");
            Check.Equal<double?>(300, stats.LongestStall, $"门槛 {threshold}：最长停顿");
        }
    }

    private static void PerfRecordMissingMetricStaysEmptyWithoutAffectingOthers()
    {
        var series = new PerfRecordSeries();
        series.AddInterval(16.6);
        var stats = series.Stats(25);
        Check.Equal<double?>(null, stats.MainP95, "没有主线程样本");
        Check.Equal<double?>(null, stats.MainMax, "没有主线程样本的最大值");
        Check.Equal<double?>(0, stats.SlowPercent, "帧间隔照常统计");
        Check.Equal("N/A", PerfRecordStats.Text(stats.MainP99, " ms", "N/A"), "空值显示不可用，不显示 0");
        Check.Equal("16.6 ms", PerfRecordStats.Text(stats.LongestStall, " ms", "N/A"), "有值带单位");

        series.Clear();
        Check.Equal<double?>(null, series.Stats(25).SlowPercent, "没有帧间隔时占比为空");
    }

    private static void PerfRecordSeriesGrowsPastItsCapacityAndClears()
    {
        var series = new PerfRecordSeries();
        for (int i = 1; i <= 20000; i++)
            series.AddInterval(i);
        Check.Equal<double?>(20000, series.Stats(25).LongestStall, "超出预留帧数后仍完整");
        series.Clear();
        series.AddInterval(5);
        Check.Equal<double?>(5, series.Stats(25).LongestStall, "清空后不带上一段的样本");
    }

    private static PerfRecordTimings Timings() => new()
    {
        Countdown = 2, Closed = 1, Open = 3, Idle = 4, Drag = 5, Operate = 6, Popup = 7, PopupTail = 1, Times = 3
    };

    private static void PerfRecordFlowRunsEveryStepInOrder()
    {
        var flow = new PerfRecordFlow(Timings());
        var log = new List<string>();
        for (int second = 1; !flow.Finished; second++)
        {
            var step = flow.Step;
            var action = flow.Tick(1, false);
            if (action != PerfRecordAction.None)
                log.Add($"{second}:{step}:{action}:{flow.Count}");
            Check.True(second < 1000, "流程没有走完");
        }
        Check.Sequence(new[]
        {
            "2:FirstOpen:CloseBoard:1", "3:FirstOpen:OpenBoard:1", "6:FirstOpen:FinishStep:1",
            "8:Reopen:CloseBoard:2", "9:Reopen:OpenBoard:2", "12:Reopen:PauseRecord:3", "13:Reopen:OpenBoard:3",
            "16:Reopen:FinishStep:3",
            "18:Idle:Record:0", "22:Idle:FinishStep:0", "24:Drag:Record:0", "29:Drag:FinishStep:0",
            "31:Operate:Record:0", "37:Operate:FinishStep:0", "39:Backpack:Record:0", "46:Backpack:FinishStep:0",
            "48:Shop:Record:0", "55:Shop:FinishStep:0"
        }, log, "各步的动作与时刻");
        Check.Equal(PerfRecordAction.None, flow.Tick(1, false), "走完后不再动作");
        Check.Equal(1, Timings().Minutes, "55 秒向上取整为 1 分钟");
    }

    /// <summary>走到背包步骤刚开始记录。</summary>
    private static PerfRecordFlow AtBackpack(bool open = false)
    {
        var flow = new PerfRecordFlow(Timings());
        while (flow.Step != PerfRecordStep.Backpack || flow.CountingDown)
            flow.Tick(1, open);
        return flow;
    }

    private static void PerfRecordFlowCountsPopupsAndEndsEarly()
    {
        var flow = AtBackpack();
        for (int i = 1; i <= 3; i++)
        {
            flow.Tick(0.1, true);
            Check.Equal(i - 1, flow.Count, "打开时还不算完成");
            flow.Tick(0.1, false);
            Check.Equal(i, flow.Count, "关闭后算一次");
        }
        Check.Equal(PerfRecordAction.None, flow.Tick(0.5, false), "次数够了还要记录最后一小段");
        Check.Equal(PerfRecordAction.FinishStep, flow.Tick(0.6, false), "最后一小段到点就结束，不等满时长");

        var carried = AtBackpack(true);
        carried.Tick(0.1, false);
        Check.Equal(0, carried.Count, "开始前就开着的那次关闭不算");
    }

    private static void PerfRecordFlowEndsThePopupStepOnTimeout()
    {
        var flow = AtBackpack();
        flow.Tick(0.1, true);
        flow.Tick(0.1, false);
        Check.Equal(PerfRecordAction.None, flow.Tick(6, false), "没到点");
        Check.Equal(PerfRecordAction.FinishStep, flow.Tick(1, false), "次数不够也按时结束");
        Check.Equal(1, flow.Count, "只完成一次");
    }

    private static MergePiece Piece(int id, PieceKind kind, int mergeResult) => new(id, kind, null, 1, 1, mergeResult, 0, 0,
        PieceDisposal.None, 0, 0, Array.Empty<PieceDrop>(), null);

    private static void PerfRecordBoardComesFromTheInitialBoardOnly()
    {
        var reward = new[] { default(RewardEntry) };
        MergeInitialCell Cell(int x, int piece, CellState state) => new(x + 1, x, 0, piece, state, 5, reward);
        var pieces = new[]
        {
            Piece(1, PieceKind.Product, 2), Piece(2, PieceKind.Product, 0), Piece(3, PieceKind.Product, 1), Piece(9, PieceKind.Emitter, 0)
        };
        var board = PerfRecordBoard.Open(new[]
        {
            Cell(0, 1, CellState.DayMask), Cell(1, 1, CellState.RewardMask), Cell(2, 2, CellState.Normal), Cell(3, 2, CellState.Normal),
            Cell(4, 3, CellState.NormalMask), Cell(5, 9, CellState.DayMask), Cell(6, 0, CellState.Empty)
        }, pieces);
        Check.Sequence(new[] { 1, 1, 0, 0, 0, 9, 0 }, board.Select(cell => cell.PieceId), "成对可合的和发射器留下，链顶与单个的让出格子");
        Check.True(board.All(cell => cell.State == (cell.PieceId == 0 ? CellState.Empty : CellState.Normal)), "没有遮罩");
        Check.True(board.All(cell => cell.Rewards.Count == 0), "没有揭格奖励");
    }

    private static void PerfRecordBoardOfTheFormalTablesIsPlayable()
    {
        var rules = Fixture.FormalRules;
        var board = PerfRecordBoard.Open(rules.InitialBoard, rules.Pieces.Values.ToArray());
        Check.Equal(rules.Width * rules.Height, board.Count, "格子数不变");
        Check.True(board.Any(cell => cell.PieceId != 0 && rules.Pieces[cell.PieceId].Kind == PieceKind.Emitter), "有发射器可点");
        Check.True(board.Any(cell => cell.State == CellState.Empty), "有空格给产物落地");
        Check.True(board.Where(cell => cell.PieceId != 0).GroupBy(cell => cell.PieceId).Any(group => group.Count() > 1), "有可合的一对");
    }
}
