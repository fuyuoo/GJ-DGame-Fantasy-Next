using DGame.SharedGameplay;
using GameLogic;

/// <summary>
/// 开局入场计划（spec #481 入场计划）：哪些格子入场、先后顺序、起始延迟与总时长上限。
/// 格子显示参数全部受控构造；时长上限与第一个延迟取 spec 的验收值，错峰按棋子数从上限推导。
/// </summary>
internal static class BoardIntroPlanCases
{
    private const float FIRST_DELAY = 0.15f;
    private const float STAGGER = 0.03f;
    private const float PIECE_SECONDS = 0.25f;
    private const float TOTAL_LIMIT = 0.8f;
    private const int SOME_PIECE = 101;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardIntroPlanOnlyEntersPiecesNotCoveredByMasks), BoardIntroPlanOnlyEntersPiecesNotCoveredByMasks),
        (nameof(BoardIntroPlanFollowsCellOrderWithRisingDelays), BoardIntroPlanFollowsCellOrderWithRisingDelays),
        (nameof(BoardIntroPlanNeverRunsPastTheTotalLimit), BoardIntroPlanNeverRunsPastTheTotalLimit),
        (nameof(BoardIntroPlanIsEmptyWithoutPieces), BoardIntroPlanIsEmptyWithoutPieces),
        (nameof(BoardIntroPlanRootEntryEndsWithinTheTotalLimit), BoardIntroPlanRootEntryEndsWithinTheTotalLimit)
    ];

    /// <summary>棋盘根节点的穿透入场：起点放大且压暗（遮罩不透明度在 0 到 1 之间），时长不超过入场总上限，收尾由入场的补间统一复位。</summary>
    private static void BoardIntroPlanRootEntryEndsWithinTheTotalLimit()
    {
        Check.True(MergeBoardIntroPlan.ENTRY_SCALE > 1f, $"棋盘根起点放大：{MergeBoardIntroPlan.ENTRY_SCALE}");
        Check.True(MergeBoardIntroPlan.ENTRY_DIM > 0f && MergeBoardIntroPlan.ENTRY_DIM < 1f, $"遮罩半透明：{MergeBoardIntroPlan.ENTRY_DIM}");
        Check.True(MergeBoardIntroPlan.ENTRY_SECONDS > 0f && MergeBoardIntroPlan.ENTRY_SECONDS <= TOTAL_LIMIT,
            $"根节点入场时长 {MergeBoardIntroPlan.ENTRY_SECONDS} 不超过 {TOTAL_LIMIT}");
    }

    private static MergeCellView Cell(CellState state, int piece = SOME_PIECE) =>
        new(piece, state, 0, 0, MergeMaxLevelMark.None, MergeEmitterBadge.None);

    /// <summary>每种格子状态各一格：只有 Normal、Bubble、HalfMask 且有棋子的入场；没棋子的 Normal 也不入场。</summary>
    private static void BoardIntroPlanOnlyEntersPiecesNotCoveredByMasks()
    {
        var cells = new[]
        {
            Cell(CellState.Empty, 0),
            Cell(CellState.Normal),
            Cell(CellState.Bubble),
            Cell(CellState.HalfMask),
            Cell(CellState.DayMask),
            Cell(CellState.NormalMask),
            Cell(CellState.RewardMask),
            Cell(CellState.Normal, 0),
            Cell(CellState.Empty)
        };
        Check.Sequence(new[] { 1, 2, 3 }, MergeBoardIntroPlan.Build(cells).Select(step => step.Cell), "入场的格子");
    }

    /// <summary>入场按格子序号升序，延迟严格递增；第一个延迟 0.15 秒，棋子少时相邻错峰 0.03 秒。夹杂不入场的格子不占位。</summary>
    private static void BoardIntroPlanFollowsCellOrderWithRisingDelays()
    {
        var cells = new MergeCellView[40];
        int[] pieceCells = [3, 7, 8, 12, 19, 20, 21, 35];
        Array.Fill(cells, Cell(CellState.Empty, 0));
        foreach (int index in pieceCells)
            cells[index] = Cell(CellState.Normal);
        cells[5] = Cell(CellState.DayMask);

        var plan = MergeBoardIntroPlan.Build(cells);
        Check.Sequence(pieceCells, plan.Select(step => step.Cell), "按格子序号升序");
        Check.Equal(FIRST_DELAY, plan[0].Delay, "第一个延迟");
        for (int i = 1; i < plan.Count; i++)
            Check.True(plan[i].Delay > plan[i - 1].Delay, $"第 {i} 个延迟严格大于前一个（{plan[i - 1].Delay} → {plan[i].Delay}）");
        // 8 颗棋子：错峰没触到总时长上限，每一颗都是第一个延迟加序号乘错峰。
        for (int i = 0; i < plan.Count; i++)
            Check.True(Math.Abs(plan[i].Delay - (FIRST_DELAY + i * STAGGER)) < 1e-4f,
                $"第 {i} 个延迟 {plan[i].Delay} 等于 {FIRST_DELAY} + {i} × {STAGGER}");
    }

    /// <summary>棋子 1、14、60 个与棋盘宽度 5、7 的组合：最后一个入场结束都不超过 0.8 秒，且入场顺序与延迟规则仍成立。</summary>
    private static void BoardIntroPlanNeverRunsPastTheTotalLimit()
    {
        foreach (int width in new[] { 5, 7 })
        {
            foreach (int pieces in new[] { 1, 14, 60 })
            {
                // 每行最后一格是遮罩，其余格从头放满 pieces 颗，余下为 Empty。
                int open = width - 1;
                int rows = (pieces + open - 1) / open + 1;
                var cells = new MergeCellView[rows * width];
                int placed = 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    bool covered = i % width == width - 1;
                    cells[i] = covered ? Cell(CellState.NormalMask) : placed < pieces ? Cell(CellState.Normal) : Cell(CellState.Empty, 0);
                    if (!covered && placed < pieces)
                        placed++;
                }
                Check.Equal(pieces, placed, $"宽 {width} 棋子 {pieces}：盘面放得下");

                var plan = MergeBoardIntroPlan.Build(cells);
                string what = $"宽 {width} 棋子 {pieces}";
                Check.Equal(pieces, plan.Count, $"{what}：入场数");
                Check.Equal(FIRST_DELAY, plan[0].Delay, $"{what}：第一个延迟");
                float end = plan[^1].Delay + PIECE_SECONDS;
                Check.True(end <= TOTAL_LIMIT, $"{what}：最后一个入场结束 {end} 不超过 {TOTAL_LIMIT}");
                for (int i = 1; i < plan.Count; i++)
                    Check.True(plan[i].Delay > plan[i - 1].Delay, $"{what}：第 {i} 个延迟严格递增");
            }
        }
    }

    /// <summary>没有棋子（空盘、只有遮罩与空格）时计划为空。</summary>
    private static void BoardIntroPlanIsEmptyWithoutPieces()
    {
        Check.Equal(0, MergeBoardIntroPlan.Build(Array.Empty<MergeCellView>()).Count, "没有格子");
        var cells = new[] { Cell(CellState.Empty, 0), Cell(CellState.DayMask), Cell(CellState.NormalMask), Cell(CellState.RewardMask), Cell(CellState.Normal, 0) };
        Check.Equal(0, MergeBoardIntroPlan.Build(cells).Count, "只有空格与遮罩");
    }
}
