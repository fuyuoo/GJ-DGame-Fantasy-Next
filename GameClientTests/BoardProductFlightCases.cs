using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 产物飞入（spec #266 合成和飞行、票 #272）。轨迹与缩放按 <see cref="MergeBoardFlight"/> 逐帧核对（30 帧每秒基准、60 帧每秒取样）：
/// 发射按格距定移动时长、走顶高半格的抛物线、在来向 30 单位处落下再回中；合成额外掉落 0.5 秒直线飞入、余程 25% 起播光晕。
/// 兑现时机按表现队列核对：花费立即显示，每枚产物回中时落地一次，飞行中发射器可连点、落点格锁定，
/// 自动补位每枚回中后才飞下一枚，跳到终态后旧回调不再兑现。画面、光环、回弹与气泡由 PlayMode BoardProductFlight 用例覆盖。
/// </summary>
internal static class BoardProductFlightCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardProductFlightEmitterArcsByCellDistance), BoardProductFlightEmitterArcsByCellDistance),
        (nameof(BoardProductFlightIconScalesOverlapAndRecover), BoardProductFlightIconScalesOverlapAndRecover),
        (nameof(BoardProductFlightDropFliesStraightWithHalo), BoardProductFlightDropFliesStraightWithHalo),
        (nameof(BoardProductFlightLandsEachProductOnce), BoardProductFlightLandsEachProductOnce),
        (nameof(BoardProductFlightAutoEmitLandsOneByOne), BoardProductFlightAutoEmitLandsOneByOne),
        (nameof(BoardProductFlightMergeDropAndOtherSpawns), BoardProductFlightMergeDropAndOtherSpawns)
    ];

    private const float Frame = 1f / 30f;
    private const float Cell = 150f;

    private static void Near(float expected, float actual, float tolerance, string what) =>
        Check.True(Math.Abs(expected - actual) <= tolerance, $"{what}：期望 {expected:0.####}，实际 {actual:0.####}");

    /// <summary>每 1/60 秒取一次姿态，直到飞行结束（含结束时刻）。</summary>
    private static (float Time, MergeFlightPose Pose)[] Frames(MergeBoardFlight flight)
    {
        int count = (int)Math.Ceiling(flight.Seconds * 60f);
        return Enumerable.Range(0, count + 1).Select(i => Math.Min(flight.Seconds, i / 60f))
            .Select(time => (time, flight.Sample(time))).ToArray();
    }

    /// <summary>
    /// 一格、远格、斜向与短屏（非方形格）：移动时长 0.41 + max(0, d − 1) × 0.04 秒；起点就是来源格中心；
    /// 移动段每帧都在起点到偏移点连线的上方，进度一半时正好高出半格；移动结束停在来向偏离中心 30 单位（不超过起点距离）处，
    /// 恢复的 2 帧压缩期间不动，之后 1/6 秒回中，飞行结束正好在中心。
    /// </summary>
    private static void BoardProductFlightEmitterArcsByCellDistance()
    {
        foreach (var (dx, dy, width, height, move, what) in new[]
                 {
                     (Cell, 0f, Cell, Cell, 0.41f, "一格"),
                     (4 * Cell, 0f, Cell, Cell, 0.41f + 3 * 0.04f, "四格远"),
                     (-3 * Cell, 4 * Cell, Cell, Cell, 0.41f + 4 * 0.04f, "斜向五格"),
                     (2 * Cell, 0f, Cell, 120f, 0.41f + 0.04f, "短屏格高 120"),
                     (0f, 120f * 2, Cell, 120f, 0.41f + 0.04f, "短屏竖向两格")
                 })
        {
            var flight = MergeBoardFlight.Emitter(dx, dy, width, height);
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            Near(move, flight.MoveSeconds, 1e-4f, $"{what}：移动时长");
            Near(move + 7 * Frame, flight.Seconds, 1e-4f, $"{what}：总时长含 2 帧压缩与 5 帧恢复");
            Check.Equal(-1f, flight.HaloSeconds, $"{what}：发射没有光晕");
            Near(Math.Min(30f, distance), (float)Math.Sqrt(flight.LandX * flight.LandX + flight.LandY * flight.LandY), 1e-3f,
                $"{what}：落点偏移 30 单位");
            Near(0f, flight.LandX * dy - flight.LandY * dx, 1e-2f, $"{what}：偏移沿来向");
            Check.True(flight.LandX * dx + flight.LandY * dy > 0f, $"{what}：偏移在来源一侧");

            var start = flight.Sample(0f);
            Near(dx, start.X, 1e-3f, $"{what}：从来源格中心起飞 x");
            Near(dy, start.Y, 1e-3f, $"{what}：从来源格中心起飞 y");
            foreach (var (time, pose) in Frames(flight).Where(sample => sample.Time > 0f && sample.Time < flight.MoveSeconds))
            {
                float progress = 1f - (1f - time / flight.MoveSeconds) * (1f - time / flight.MoveSeconds);
                float chordY = dy + (flight.LandY - dy) * progress;
                Near(dx + (flight.LandX - dx) * progress, pose.X, 1e-2f, $"{what}：{time:0.000} 秒按进度曲线前进");
                Near(height * 0.5f * 4f * progress * (1f - progress), pose.Y - chordY, 1e-2f, $"{what}：{time:0.000} 秒拱高");
                Check.True(pose.Y >= chordY, $"{what}：{time:0.000} 秒在连线上方");
            }
            var apex = flight.Sample(flight.MoveSeconds * (1f - (float)Math.Sqrt(0.5)));
            Near(dy + (flight.LandY - dy) * 0.5f + height * 0.5f, apex.Y, 1e-2f, $"{what}：进度一半时高出半格");

            var landed = flight.Sample(flight.MoveSeconds);
            Near(flight.LandX, landed.X, 1e-3f, $"{what}：移动结束在偏移点 x");
            Near(flight.LandY, landed.Y, 1e-3f, $"{what}：移动结束在偏移点 y");
            var pressed = flight.Sample(flight.MoveSeconds + 2 * Frame);
            Near(flight.LandX, pressed.X, 1e-3f, $"{what}：压缩期间不动");
            var centering = flight.Sample(flight.MoveSeconds + 2 * Frame + 2.5f * Frame);
            Near(0.25f, Distance(centering.X, centering.Y) / Distance(flight.LandX, flight.LandY), 1e-3f,
                $"{what}：回中一半时间剩 25%（OutQuad）");
            var end = flight.Sample(flight.Seconds);
            Near(0f, end.X, 1e-4f, $"{what}：结束在中心 x");
            Near(0f, end.Y, 1e-4f, $"{what}：结束在中心 y");
            Near(1f, end.Scale, 1e-4f, $"{what}：结束 1 倍");
        }
    }

    /// <summary>
    /// 图标以 30 帧每秒为基准：10 帧放大到 1.2（开头就到约 1.13，来源曲线从 0.939 起），移动结束前 6 帧起收缩到 0.8，
    /// 一格时收缩（0.21 秒起）先于放大结束（0.333 秒），接着当时的大小收；之后 2 帧压到 0.42，5 帧恢复到 1（中途约 1.035 的过冲）。
    /// 远格时放大先到 1.2 并保持，再收缩。逐帧核对单调段与关键帧。
    /// </summary>
    private static void BoardProductFlightIconScalesOverlapAndRecover()
    {
        foreach (var (flight, what) in new[]
                 {
                     (MergeBoardFlight.Emitter(Cell, 0f, Cell, Cell), "一格"),
                     (MergeBoardFlight.Emitter(6 * Cell, 0f, Cell, Cell), "六格"),
                     (MergeBoardFlight.Drop(Cell, 0f, 1f), "掉落")
                 })
        {
            float move = flight.MoveSeconds, down = move - 6 * Frame;
            Near(1.2f * 0.93896484f, flight.Sample(0f).Scale, 1e-4f, $"{what}：起飞即放到来源曲线起点");
            var frames = Frames(flight);
            float previous = 0f, previousTime = -1f;
            foreach (var (time, pose) in frames)
            {
                // 同一段内相邻两帧比较（跨段的那一帧只看关键帧）。
                if (time < Math.Min(down, 10 * Frame))
                    Check.True(pose.Scale >= previous - 1e-5f, $"{what}：{time:0.000} 秒放大中不缩小");
                else if (previousTime >= down && time <= move)
                    Check.True(pose.Scale <= previous + 1e-5f, $"{what}：{time:0.000} 秒收缩中不放大");
                else if (previousTime >= move && time <= move + 2 * Frame)
                    Check.True(pose.Scale <= previous + 1e-5f, $"{what}：{time:0.000} 秒压缩中");
                previous = pose.Scale;
                previousTime = time;
            }
            if (down < 10 * Frame)
                Check.True(flight.Sample(down).Scale < 1.2f - 1e-3f && flight.Sample(down + Frame).Scale < flight.Sample(down).Scale,
                    $"{what}：收缩在放大结束前插入，接着当时的大小收");
            else
                Near(1.2f, flight.Sample(down).Scale, 1e-4f, $"{what}：收缩前已放到 1.2");
            Near(0.8f, flight.Sample(move).Scale, 1e-4f, $"{what}：移动结束收到 0.8");
            Near(0.42f, flight.Sample(move + 2 * Frame).Scale, 1e-4f, $"{what}：2 帧压到 0.42");
            Near(0.42f + 0.58f * 1.06f, flight.Sample(move + 2 * Frame + 3.5f * Frame).Scale, 1e-3f, $"{what}：恢复中过冲到 1.035");
            Near(1f, flight.Sample(move + 7 * Frame).Scale, 1e-4f, $"{what}：5 帧恢复到 1");
            float peak = frames.Max(sample => sample.Pose.Scale);
            Check.True(peak <= 1.2f + 1e-4f, $"{what}：最大不超过 1.2");
        }
    }

    /// <summary>
    /// 合成额外掉落：移动 0.5 秒，每帧都在起点到偏移点的直线上（没有拱高），偏移按飞行层的 30 单位换算到落点格（这里 1 单位 = 1.25）；
    /// 余程 25% 的时刻（0.25 秒）起播光晕；同样 2 帧压缩、5 帧恢复并回中。
    /// </summary>
    private static void BoardProductFlightDropFliesStraightWithHalo()
    {
        var flight = MergeBoardFlight.Drop(-Cell, Cell, 1.25f);
        Near(0.5f, flight.MoveSeconds, 1e-5f, "移动 0.5 秒");
        Near(0.5f + 7 * Frame, flight.Seconds, 1e-4f, "总时长");
        Near(37.5f, (float)Math.Sqrt(flight.LandX * flight.LandX + flight.LandY * flight.LandY), 1e-3f, "偏移按飞行层 30 单位换算");
        // 直线：(x, y) 与起点、偏移点共线，叉积为 0。
        foreach (var (time, pose) in Frames(flight).Where(sample => sample.Time <= flight.MoveSeconds))
        {
            float cross = (pose.X - -Cell) * (flight.LandY - Cell) - (pose.Y - Cell) * (flight.LandX - -Cell);
            Near(0f, cross, 0.5f, $"{time:0.000} 秒在直线上（叉积）");
        }
        Near(0.25f, flight.HaloSeconds, 1e-5f, "光晕在 0.25 秒起播");
        var start = flight.Sample(0f);
        var halo = flight.Sample(flight.HaloSeconds);
        float total = Distance(start.X - flight.LandX, start.Y - flight.LandY);
        Near(0.25f, Distance(halo.X - flight.LandX, halo.Y - flight.LandY) / total, 1e-4f, "光晕时余程 25%");
        var end = flight.Sample(flight.Seconds);
        Check.True(end.X == 0f && end.Y == 0f && end.Scale == 1f, "结束在中心、1 倍");
    }

    private static float Distance(float x, float y) => (float)Math.Sqrt(x * x + y * y);

    /// <summary>
    /// 手动发射器连点：每次产出立即扣体力并显示，产物格在落地前不显示、锁定（不能拖，也不能作为合成目标），发射器本身不锁、可再点；
    /// 每枚产物落地时显示一次（重复落地不再刷新），播完解锁、可以拖动接管。第二枚飞行中跳到终态：直接显示最新状态、解锁，
    /// 旧的落地和完成不再刷新或兑现。另一盘飞行中报播放出错：产物照样落地一次、解锁，体力不重复扣。
    /// </summary>
    private static void BoardProductFlightLandsEachProductOnce()
    {
        const int emitter = 4, first = 3, second = 5;
        var board = new Board(Build(3, "9N 9N 9N 0E 20N 0E 9N 9N 9N"));
        var data = board.View.Data;
        int stamina = board.Session.State.Stamina;
        board.Logic.Tap(emitter);
        Check.True(board.Logic.Tap(emitter), "第一次产出");
        Check.Equal(stamina - EmitterStaminaCost, data.Stamina, "花费立即显示");
        var flying = board.View.Pending.Single();
        Check.Equal(MergeEventKind.PieceSpawned, flying.Event.Kind, "提交当场开始飞第一枚");
        Check.Equal(emitter, flying.Event.Source, "从发射器飞出");
        Check.Equal(0, data.Cells[first].Piece, "第一枚落地前不显示");
        Check.True(!board.Logic.CanDrag(first) && board.Logic.CanDrag(0), "飞行中只锁落点格");
        Check.True(board.Logic.Tap(emitter), "飞行中发射器可再点");
        Check.Equal(stamina - 2 * EmitterStaminaCost, data.Stamina, "第二次花费立即显示");
        Check.Equal(2, board.View.Pending.Count(), "两枚同时在飞");
        Check.True(!board.Logic.CanDrag(second), "第二枚落点格锁定");

        flying.Land();
        Check.Equal(Produced, data.Cells[first].Piece, "第一枚落地显示");
        int renders = board.View.Renders;
        flying.Land();
        Check.Equal(renders, board.View.Renders, "重复落地不再刷新");
        flying.Complete();
        Check.True(board.Logic.CanDrag(first), "第一枚播完解锁，可以拖动接管");
        Check.True(!board.Logic.CanDrag(second), "第二枚仍在飞");

        var stale = board.View.Pending.Single();
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.True(board.Logic.Idle && board.Logic.CanDrag(second), "跳到终态后解锁");
        board.AssertShows(board.Session.State, "跳到终态后显示最新状态");
        renders = board.View.Renders;
        stale.Land();
        stale.Complete();
        Check.Equal(renders, board.View.Renders, "旧飞行的落地与完成不再刷新");
        Check.Equal(stamina - 2 * EmitterStaminaCost, data.Stamina, "体力不重复扣");
        Check.True(board.Logic.Drag(second, first), "跳到终态后两枚照常合成");

        // 播放出错（飞行没落地就报出错）：产物照样落地一次、解锁，体力不重复扣。
        board = new Board(Build(3, "9N 9N 9N 0E 20N 0E 9N 9N 9N"));
        data = board.View.Data;
        board.Logic.Tap(emitter);
        Check.True(board.Logic.Tap(emitter), "新棋盘产出一枚");
        var faulted = board.View.Pending.Single();
        int target = faulted.Event.Target;
        Check.Equal(0, data.Cells[target].Piece, "出错前产物未落地");
        int spent = data.Stamina;
        faulted.Complete(faulted: true);
        Check.True(board.Logic.Idle && board.Logic.CanDrag(target), "播放出错后解锁");
        Check.Equal(Produced, data.Cells[target].Piece, "播放出错后产物落地");
        Check.Equal(spent, data.Stamina, "播放出错不重复扣体力");
        board.AssertShows(board.Session.State, "播放出错后与逻辑一致");
    }

    /// <summary>
    /// 自动补位八邻格：一条指令的八枚产物按补位顺序一枚一枚飞，前一枚回中（落地并播完）当场开始下一枚，不等别的表现；
    /// 每枚落地才显示，其余邻格仍不显示。
    /// </summary>
    private static void BoardProductFlightAutoEmitLandsOneByOne()
    {
        const int center = 12;
        var cells = Enumerable.Repeat("0E", 25).ToArray();
        for (int i = 0; i < 25; i++)
            if (i % 5 == 0 || i % 5 == 4 || i < 5 || i >= 20)
                cells[i] = "9N";
        var board = new Board(Build(5, string.Join(' ', cells)));
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(center, AutoEmitter, 0), out var put) &&
                   put == MergeRejection.None, "GM 放自动发射器");
        board.View.CompleteAll();
        board.Tick();
        var commit = board.AutoEmits.Single();
        var neighbours = NeighboursOf(5, center);
        for (int i = 0; i < neighbours.Length; i++)
        {
            var play = board.View.Pending.Single();
            Check.Equal(MergeEventKind.PieceSpawned, play.Event.Kind, $"第 {i} 枚在飞");
            Check.Equal(neighbours[i], play.Event.Target, $"第 {i} 枚按补位顺序");
            Check.True(neighbours.Skip(i).All(cell => board.View.Data.Cells[cell].Piece == 0), $"第 {i} 枚落地前它和后面的都不显示");
            play.Land();
            Check.Equal(commit.After.Cells[neighbours[i]], board.View.Data.Cells[neighbours[i]].Piece, $"第 {i} 枚落地显示");
            play.Complete();
        }
        Check.True(board.Logic.Idle, "八枚都回中后空闲");
        board.AssertShows(board.Session.State, "补位全部落地后");
    }

    /// <summary>
    /// 合成额外掉落：从合成目标格飞到最近的空格，带气泡；落地才显示气泡棋子，期间无关格照常操作。
    /// GM 直接生成没有来源格（界面不飞），背包取出立即显示、不排表现。
    /// </summary>
    private static void BoardProductFlightMergeDropAndOtherSpawns()
    {
        var board = new Board(Build(3, "1N 1N 0E 5N 5N 0E 0E 0E 0E"));
        var data = board.View.Data;
        Check.True(board.Logic.Drag(0, 1), "1 + 1 合成出 2");
        var merge = board.View.Pending.Single();
        merge.Land();
        Check.Equal(0, data.Cells[0].Piece, "合成落地时腾空的源格显示为空（掉落还没飞到）");
        Check.Equal(CellState.Empty, data.Cells[0].State, "腾空的源格是空格");
        Check.Equal(Merged, data.Cells[1].Piece, "目标格显示合成结果");
        merge.Complete();
        var drop = board.View.Pending.Single();
        Check.Equal(MergeEventKind.PieceSpawned, drop.Event.Kind, "回弹后播掉落");
        Check.Equal(MergeCommandType.Drag, drop.Command.Kind, "掉落来自合成指令");
        Check.Equal(1, drop.Event.Source, "从合成目标格飞出");
        Check.True(drop.Event.BubbleSeconds > 0, "掉落带气泡");
        int target = drop.Event.Target;
        Check.Equal(0, target, "掉落落在腾空的源格（最近的空格）");
        Check.Equal(0, data.Cells[target].Piece, "掉落前不显示");
        Check.True(board.Logic.CanMerge(3, 4), "掉落中无关格照常合成");
        drop.Land();
        Check.Equal(StaminaResource, data.Cells[target].Piece, "落地显示掉落的棋子");
        Check.Equal(CellState.Bubble, data.Cells[target].State, "落地显示气泡");
        drop.Complete();
        board.View.CompleteAll();

        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, Plain, 0), out var put) &&
                   put == MergeRejection.None, "GM 直接生成");
        var gm = board.View.Pending.Single();
        Check.True(gm.Event.Kind == MergeEventKind.PieceSpawned && gm.Event.Source < 0, "GM 生成没有来源格");
        board.View.CompleteAll();

        int stored = Enumerable.Range(0, 9).First(cell => board.Session.State.Cells[cell] == Plain &&
                                                          board.Session.State.States[cell] == CellState.Normal);
        Check.True(board.Logic.StoreToBag(stored), "入包");
        board.View.CompleteAll();
        int plays = board.View.Plays.Count;
        board.Logic.TakeFromBag(0);
        Check.Equal(plays, board.View.Plays.Count, "背包取出不排表现");
        board.AssertShows(board.Session.State, "背包取出立即显示");
    }
}
