using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 拖动落点（spec #266 输入与显示、票 #270）：普通范围是半宽、半高加边缘扩展再乘响应比，合法合成范围每侧再加合成额外范围，含边界；
/// 按各轴偏差除以格子宽高的平方和比较，同距保留显示顺序；先选范围内最近的合法合成格，否则只看最近一格，不跳过它选别格。
/// 合成提示与松手提交用界面逻辑的同一个 <see cref="MergeBoardViewLogic.CanMerge"/>。几何是受控输入；
/// Unity 里原始指针、相机和格子矩形的换算由 PlayMode BoardSnap 用例覆盖。
/// </summary>
internal static class BoardSnapCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardSnapNormalAndMergeRangesIncludeTheirEdges), BoardSnapNormalAndMergeRangesIncludeTheirEdges),
        (nameof(BoardSnapSeamAndEqualDistanceKeepDisplayOrder), BoardSnapSeamAndEqualDistanceKeepDisplayOrder),
        (nameof(BoardSnapPrefersAFartherLegalMergeWithinRange), BoardSnapPrefersAFartherLegalMergeWithinRange),
        (nameof(BoardSnapConfigAndCellSizeDecideTheTarget), BoardSnapConfigAndCellSizeDecideTheTarget),
        (nameof(BoardSnapPreviewIsOnlyForLegalMergesAndMatchesTheCommit), BoardSnapPreviewIsOnlyForLegalMergesAndMatchesTheCommit),
        (nameof(BoardSnapNearestUnavailableCellIsNotSkipped), BoardSnapNearestUnavailableCellIsNotSkipped)
    ];

    // 正式值（spec #266）：边缘扩展 5、响应比 1、合成额外范围 30；格子 150。普通半宽 80，合成半宽 110。
    private const float Padding = 5, Ratio = 1, Extra = 30, Size = 150;

    /// <summary>行优先 <paramref name="width"/> 列、边长 <paramref name="size"/> 的格子，指针在 (<paramref name="x"/>, <paramref name="y"/>)：第 0 格中心为原点，y 向下。</summary>
    private static MergeSnapCell?[] Grid(int width, int count, float x, float y, float size = Size, float height = 0)
    {
        float h = height > 0 ? height : size;
        return Enumerable.Range(0, count)
            .Select(i => (MergeSnapCell?)new MergeSnapCell(x - i % width * size, y - i / width * h, size, h)).ToArray();
    }

    private static int Resolve(MergeSnapCell?[] cells, Func<int, bool> canMerge, out bool merge,
        float padding = Padding, float ratio = Ratio, float extra = Extra) =>
        MergeBoardSnap.Resolve(cells, padding, ratio, extra, canMerge, out merge);

    private static readonly Func<int, bool> None = _ => false;

    /// <summary>单格：普通范围 ±80 含边界，再外一点没有落点；能合成时范围扩到 ±110 含边界。两轴各自判定，非方格按各自半高。</summary>
    private static void BoardSnapNormalAndMergeRangesIncludeTheirEdges()
    {
        Check.Equal(0, Resolve(Grid(1, 1, 80, 0), None, out bool merge), "普通范围右边界");
        Check.Equal(false, merge, "普通落点不是合成");
        Check.Equal(0, Resolve(Grid(1, 1, -80, 80), None, out _), "普通范围左上角");
        Check.Equal(-1, Resolve(Grid(1, 1, 80.01f, 0), None, out _), "普通范围外");
        Check.Equal(0, Resolve(Grid(1, 1, 110, -110), _ => true, out merge), "合成范围角点");
        Check.True(merge, "合法合成格是合成落点");
        Check.Equal(-1, Resolve(Grid(1, 1, 110.01f, 0), _ => true, out merge), "合成范围外");
        Check.Equal(false, merge, "范围外不是合成");
        // 宽 150、高 120：普通半高 65。
        Check.Equal(0, Resolve(Grid(1, 1, 0, 65, height: 120), None, out _), "非方格的普通半高边界");
        Check.Equal(-1, Resolve(Grid(1, 1, 0, 65.01f, height: 120), None, out _), "非方格的普通半高外");
    }

    /// <summary>格缝正中两格同距：保留显示顺序（下标小的）；只有一格能合成时选能合成的那格。</summary>
    private static void BoardSnapSeamAndEqualDistanceKeepDisplayOrder()
    {
        var seam = Grid(2, 2, 75, 0);
        Check.Equal(0, Resolve(seam, None, out _), "格缝同距取显示顺序靠前的");
        Check.Equal(0, Resolve(seam, _ => true, out bool merge), "两格都能合成时同距取靠前的");
        Check.True(merge, "格缝合成");
        Check.Equal(1, Resolve(seam, cell => cell == 1, out merge), "只有后一格能合成");
        Check.True(merge, "后一格是合成落点");
        // 竖向格缝同理：第 0 格与下一行第 0 格。
        Check.Equal(0, Resolve(Grid(1, 2, 0, 75), None, out _), "竖向格缝同距取靠前的");
    }

    /// <summary>指针离普通格更近，但另一格在合成范围内能合成：选合成格；它超出合成范围时回到最近的普通格。</summary>
    private static void BoardSnapPrefersAFartherLegalMergeWithinRange()
    {
        // 两格中心相距 150；指针离第 0 格 45、离第 1 格 105（合成范围 110 内）。
        Check.Equal(1, Resolve(Grid(2, 2, 45, 0), cell => cell == 1, out bool merge), "更远的合法合成格优先");
        Check.True(merge, "选中的是合成格");
        // 指针离第 0 格 35、离第 1 格 115：超出合成范围。
        Check.Equal(0, Resolve(Grid(2, 2, 35, 0), cell => cell == 1, out merge), "合成格超出范围时选最近的普通格");
        Check.Equal(false, merge, "最近的普通格不是合成");
    }

    /// <summary>换配置与短屏：同一原始偏移在不同配置和格子尺寸下给出不同落点。</summary>
    private static void BoardSnapConfigAndCellSizeDecideTheTarget()
    {
        // 响应比 0.5、无扩展：普通半宽 37.5。
        Check.Equal(-1, Resolve(Grid(1, 1, 40, 0), None, out _, padding: 0, ratio: 0.5f), "响应比 0.5 时 40 已在范围外");
        Check.Equal(0, Resolve(Grid(1, 1, 37.5f, 0), None, out _, padding: 0, ratio: 0.5f), "响应比 0.5 的边界");
        // 合成额外范围 0：合成范围与普通范围相同。
        Check.Equal(-1, Resolve(Grid(1, 1, 90, 0), _ => true, out _, extra: 0), "合成额外范围为 0 时 90 在范围外");
        // 扩展 20、响应比 1.2：普通半宽 (75 + 20) × 1.2 = 114。
        Check.Equal(0, Resolve(Grid(1, 1, 114, 0), None, out _, padding: 20, ratio: 1.2f), "扩展 20、响应比 1.2 的边界");
        // 短屏：格子局部尺寸 100，普通半宽 55；同一偏移 60 在 150 的格子里在范围内。
        Check.Equal(-1, Resolve(Grid(1, 1, 60, 0, size: 100), None, out _), "短屏格子 100 时偏移 60 在范围外");
        Check.Equal(0, Resolve(Grid(1, 1, 60, 0), None, out _), "格子 150 时偏移 60 在范围内");
    }

    /// <summary>
    /// 4 列：第 0 行 5N 5N 5N 5H，第 1 行 6N 6N 5B 5M（6 是链顶），第 2 行 7N 0E 0E 0E。
    /// 从第 0 格拖：同级普通格和半遮罩格提示合成，链顶、气泡目标、遮罩、异链、空格和自身都不提示；
    /// 每一格的提示与真实提交是否合成逐一对应。在播放表现的锁格不提示，播完后提示。
    /// </summary>
    private static void BoardSnapPreviewIsOnlyForLegalMergesAndMatchesTheCommit()
    {
        const string cells = "5N 5N 5N 5H 6N 6N 5B 5M 7N 0E 0E 0E";
        var board = new Board(Build(4, cells));
        var expected = new Dictionary<int, bool>
        {
            [0] = false, [1] = true, [3] = true, [6] = false, [7] = false, [8] = false, [9] = false
        };
        foreach (var (target, merges) in expected)
            Check.Equal(merges, board.Logic.CanMerge(0, target), $"从 0 拖到 {target} 的合成提示");
        Check.Equal(false, board.Logic.CanMerge(4, 5), "链顶同级不提示合成");

        foreach (var (source, target) in expected.Keys.Select(target => (0, target)).Append((4, 5)))
        {
            var fresh = new Board(Build(4, cells));
            bool preview = fresh.Logic.CanMerge(source, target);
            bool accepted = fresh.Logic.Drag(source, target);
            bool merged = accepted && fresh.Session.Committed[^1].Events.Any(item => item.Kind == MergeEventKind.PiecesMerged);
            Check.Equal(preview, merged, $"{source} → {target}：提示与提交是否合成一致");
        }

        // 合成到半遮罩格 3：它翻成普通格，下方的普通遮罩 7 翻成半遮罩；翻开在播放时 7 锁着不提示，播完后可合成。
        Check.True(board.Logic.Drag(2, 3), "合成到半遮罩格被接受");
        Check.True(MergeCellAccess.CanMerge(board.Session.Rules, board.Session.Project(), 0, 7), "逻辑上 7 已可合成");
        Check.Equal(false, board.Logic.CanMerge(0, 7), "播放中的锁格不提示");
        board.View.CompleteAll();
        Check.True(board.Logic.CanMerge(0, 7), "播完后提示");
    }

    /// <summary>指针最近的是普通遮罩格（不是合成格）：落点就是它，提交被拒、玩法不变，不改选旁边能移动的空格。</summary>
    private static void BoardSnapNearestUnavailableCellIsNotSkipped()
    {
        var board = new Board(Build(4, "5N 0E 0E 0E 0E 0E 0E 7M 0E 0E 0E 0E"));
        // 指针在第 7 格中心偏左 60：仍在它的普通范围内，左边空格 6 离得更远。
        int target = MergeBoardSnap.Resolve(Grid(4, 12, 3 * Size - 60, Size), Padding, Ratio, Extra,
            cell => board.Logic.CanMerge(0, cell), out bool merge);
        Check.Equal(7, target, "最近的遮罩格就是落点");
        Check.Equal(false, merge, "遮罩格不是合成落点");
        var before = board.Session.State;
        Check.Equal(false, board.Logic.Drag(0, target), "拖到遮罩格被拒");
        Check.Equal(MergeRejection.TargetLocked, board.Session.Submitted[^1].Rejection, "按原规则本地拒绝");
        Check.True(ReferenceEquals(before, board.Session.State), "玩法不变");
        Check.Equal(0, board.Session.Committed.Count, "没有被接受的指令");
    }
}
