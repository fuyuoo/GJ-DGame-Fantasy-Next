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
        (nameof(BoardSnapNearestUnavailableCellIsNotSkipped), BoardSnapNearestUnavailableCellIsNotSkipped),
        (nameof(BoardSnapNearbyCellsGiveTheSameTargetsAsTheFullScan), BoardSnapNearbyCellsGiveTheSameTargetsAsTheFullScan),
        (nameof(BoardSnapJudgesACandidateOnceUntilTheBoardChanges), BoardSnapJudgesACandidateOnceUntilTheBoardChanges)
    ];

    // 正式值（spec #266）：边缘扩展 5、响应比 1、合成额外范围 30；格子 150。普通半宽 80，合成半宽 110。
    private const float Padding = 5, Ratio = 1, Extra = 30, Size = 150;

    /// <summary>行优先 <paramref name="width"/> 列、边长 <paramref name="size"/> 的格子，指针在 (<paramref name="x"/>, <paramref name="y"/>)：第 0 格中心为原点，y 向下。</summary>
    private static PointerOnCells Grid(int width, int count, float x, float y, float size = Size, float height = 0) =>
        new(width, count, x, y, size, height > 0 ? height : size);

    /// <summary>规则排列的格子和指针位置。</summary>
    private sealed record PointerOnCells(int Width, int Count, float X, float Y, float CellWidth, float CellHeight)
    {
        /// <summary>量过几何的格子数。</summary>
        public int Measured { get; private set; }

        public MergeSnapGrid Grid => new(Width, Count, 0, 0, CellWidth, CellHeight, CellWidth, CellHeight);

        public MergeSnapCell? Measure(int cell)
        {
            Measured++;
            return new MergeSnapCell(X - cell % Width * CellWidth, Y - cell / Width * CellHeight, CellWidth, CellHeight);
        }
    }

    private static int Resolve(PointerOnCells cells, Func<int, bool> canMerge, out bool merge,
        float padding = Padding, float ratio = Ratio, float extra = Extra) =>
        MergeBoardSnap.Resolve(cells.Grid, cells.X, cells.Y, padding, ratio, extra, cells.Measure, canMerge, out merge);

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
        int target = Resolve(Grid(4, 12, 3 * Size - 60, Size), cell => board.Logic.CanMerge(0, cell), out bool merge);
        Check.Equal(7, target, "最近的遮罩格就是落点");
        Check.Equal(false, merge, "遮罩格不是合成落点");
        var before = board.Session.State;
        Check.Equal(false, board.Logic.Drag(0, target), "拖到遮罩格被拒");
        Check.Equal(MergeRejection.TargetLocked, board.Session.Submitted[^1].Rejection, "按原规则本地拒绝");
        Check.True(ReferenceEquals(before, board.Session.State), "玩法不变");
        Check.Equal(0, board.Session.Committed.Count, "没有被接受的指令");
    }

    /// <summary>
    /// 逐格扫描的参照（#542 之前的判定，独立于产品代码）：先在合成范围内的全部合法合成格里取最近的，没有时取全盘最近一格，
    /// 它在普通范围内才是落点；同距都取下标小的。
    /// </summary>
    private static (int Target, bool Merge) FullScan(PointerOnCells cells, float padding, float ratio, float extra, Func<int, bool> canMerge)
    {
        (float Distance, int Cell) merge = (float.PositiveInfinity, -1), nearest = (float.PositiveInfinity, -1);
        bool inRange = false;
        for (int cell = 0; cell < cells.Count; cell++)
        {
            var at = cells.Measure(cell)!.Value;
            float nx = at.Dx / at.Width, ny = at.Dy / at.Height, distance = nx * nx + ny * ny;
            float halfX = (at.Width * 0.5f + padding) * ratio, halfY = (at.Height * 0.5f + padding) * ratio;
            if (Math.Abs(at.Dx) <= halfX + extra && Math.Abs(at.Dy) <= halfY + extra && canMerge(cell) && distance < merge.Distance)
                merge = (distance, cell);
            if (distance < nearest.Distance)
            {
                nearest = (distance, cell);
                inRange = Math.Abs(at.Dx) <= halfX && Math.Abs(at.Dy) <= halfY;
            }
        }
        return merge.Cell >= 0 ? (merge.Cell, true) : (inRange ? nearest.Cell : -1, false);
    }

    /// <summary>
    /// 7×9 的棋盘上，三档屏幕（每 UI 单位 1.13、1、0.89 像素）各按像素走遍全盘和盘外一圈：落点与“会合成”和逐格扫描逐点相同，
    /// 每次最多量 4 格。另逐格走格缝、格角与两种范围的边界，并换几组范围配置（范围大到跨几格、小到格间有空隙）。
    /// </summary>
    private static void BoardSnapNearbyCellsGiveTheSameTargetsAsTheFullScan()
    {
        const int width = 7, count = 63, source = 30;
        string[] pattern = ["5N", "0E", "5H", "7N", "5N", "5M", "6N", "5B"];
        var board = new Board(Build(width, string.Join(' ', Enumerable.Range(0, count).Select(i =>
            i == source ? "5N" : pattern[(i * 5 + i / width) % pattern.Length]))));
        var merges = Enumerable.Range(0, count).Select(cell => board.Logic.CanMerge(source, cell)).ToArray();
        int merged = 0, missed = 0;

        void Compare(float x, float y, float padding, float ratio, float extra, string what, int most)
        {
            var near = Grid(width, count, x, y);
            int target = Resolve(near, cell => merges[cell], out bool merge, padding, ratio, extra);
            Check.Equal(FullScan(Grid(width, count, x, y), padding, ratio, extra, cell => merges[cell]), (target, merge), $"{what} ({x}, {y})");
            Check.True(near.Measured <= most, $"{what} ({x}, {y})：量了 {near.Measured} 格");
            merged += merge ? 1 : 0;
            missed += target < 0 ? 1 : 0;
        }

        const float margin = Size * 1.5f;
        foreach (float pixels in new[] { 1.13f, 1f, 0.89f })
        {
            for (int row = 0; row * 11 <= (8 * Size + 2 * margin) * pixels; row++)
            for (int column = 0; column * 7 <= (6 * Size + 2 * margin) * pixels; column++)
                Compare(column * 7 / pixels - margin, row * 11 / pixels - margin, Padding, Ratio, Extra, $"每单位 {pixels} 像素", 4);
        }
        Check.True(merged > 1000 && missed > 1000, $"路径上有合成落点 {merged} 处、没有落点 {missed} 处");

        float[] offsets = [0, 75, 80, 80.01f, 110, 110.01f, -75, -80, -80.01f, -110, -110.01f];
        for (int cell = 0; cell < count; cell++)
        foreach (float dx in offsets)
        foreach (float dy in offsets)
        {
            float x = cell % width * Size + dx, y = cell / width * Size + dy;
            Compare(x, y, Padding, Ratio, Extra, "边界", 4);
            Compare(x, y, 20, 1.2f, 200, "大范围", count);
            Compare(x, y, 0, 0.5f, 0, "小范围", 1);
        }

        // Unity 里第一行在上、局部 y 向上：行距为负，落点相同。
        var up = new MergeSnapGrid(width, count, 0, 0, Size, -Size, Size, Size);
        int upward = MergeBoardSnap.Resolve(up, 2 * Size + 20, -3 * Size - 10, Padding, Ratio, Extra,
            cell => new MergeSnapCell(2 * Size + 20 - cell % width * Size, -3 * Size - 10 + cell / width * Size, Size, Size), None, out _);
        Check.Equal(3 * width + 2, upward, "行距为负");
    }

    /// <summary>
    /// 拖动中同一候选格只判定一次（用逻辑状态的投影次数计）：指针在格内移动、离开再回来都不重复；
    /// 棋盘内容变了、逻辑时间走到新的一秒、换了源格后重新判定，表现锁格与会话可否操作则每次都看当前值。
    /// </summary>
    private static void BoardSnapJudgesACandidateOnceUntilTheBoardChanges()
    {
        // 5 拖向相邻的 5；格 2 空，格 3 是另一枚 5。
        var board = new Board(Build(4, "5N 5N 0E 5N"));
        int Judged(Action act)
        {
            int before = board.Session.Projections;
            act();
            return board.Session.Projections - before;
        }
        int Hover(float x, int source = 0)
        {
            int target = Resolve(Grid(4, 4, x, 0), cell => board.Logic.CanMerge(source, cell), out bool merge);
            return merge ? target : -1;
        }

        Check.Equal(1, Judged(() => Check.Equal(1, Hover(Size), "悬停在格 1 上会合成")), "第一次悬停判定一次");
        Check.Equal(0, Judged(() =>
        {
            for (int x = -30; x <= 30; x++)
                Check.Equal(1, Hover(Size + x), "格 1 内移动仍会合成");
        }), "同一候选格内移动不重复判定");
        Hover(3 * Size);
        Check.Equal(0, Judged(() => Hover(Size)), "离开再回来不重复判定");

        // 内容变了：格 1 的棋子被移走，同一指针下重新判定。
        board.Session.SubmitUnseen(MergeCommand.Drag(1, 2));
        Check.Equal(1, Judged(() => Check.Equal(-1, Hover(Size), "棋子移走后不再会合成")), "棋盘内容变化后重新判定");
        Check.Equal(2, Hover(2 * Size), "移到的那格会合成");

        // 换源格重新判定：格 2 拖向格 3。
        Check.Equal(3, Hover(3 * Size, source: 2), "换源格后按新源格判定");

        // 会话不可操作、格子在播放表现时立即不提示，恢复后照旧。
        board.Session.CanSubmit = false;
        Check.Equal(-1, Hover(3 * Size, source: 2), "不可操作时不提示");
        board.Session.CanSubmit = true;
        Check.Equal(3, Hover(3 * Size, source: 2), "恢复后提示");

        // 逻辑时间走动可能让气泡到期，按新时间重判。
        board.Session.LogicalTime += 1;
        Check.Equal(1, Judged(() => Check.Equal(3, Hover(3 * Size, source: 2), "时间走了一秒仍会合成")), "逻辑时间变了重新判定一次");
    }
}
