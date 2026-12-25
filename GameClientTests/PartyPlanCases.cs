using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 升级派对的排期（spec #595 表现、票 #597）：声波走到最远棋盘角用完配置的时长，棋子按离触发格的远近响应，
/// 声波到达再过换图延迟才计入件数。时长受控构造；与策划版的对照值取自它运行时的 <c>party.list</c>。
/// 另有派对之前那几条事件的播放（<see cref="MergePartyPrelude"/>）和信息栏短句的先后。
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
        (nameof(PartyPreludeOpensMasksTogetherThenDrops), PartyPreludeOpensMasksTogetherThenDrops),
        (nameof(PartyPreludeGivesWayToTheWave), PartyPreludeGivesWayToTheWave),
        (nameof(PartyNoteGivesWayToTheSessionStatus), PartyNoteGivesWayToTheSessionStatus)
    ];

    private static MergePartyPlan Plan(MergePartyTimes times, int source, params int[] cells) =>
        new(times, COLUMNS, ROWS, source, cells);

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
            Check.Equal(cells[response.Index], response.Cell, "下标指回传入的顺序");
            Check.True(Math.Abs(response.Arrival - planner[response.Cell]) < 0.001f,
                $"格 {response.Cell} 到达 {response.Arrival}，策划版 {planner[response.Cell]}");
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
    /// 合成后解开两个普通遮罩、掉落一件：两个遮罩一起起播，都播完才起播掉落。其中一个换成奖励遮罩时，
    /// 奖励照平时插在中间。每一步棋盘都不提前露出掉落和升级结果。
    /// </summary>
    private static void PartyPreludeOpensMasksTogetherThenDrops()
    {
        var party = new Party($"{Other}M");
        party.Finish(MergeEventKind.PiecesMerged);
        Check.Equal(Merged, party.Piece(TARGET), "合成落地");
        Check.Equal(0, party.Piece(SOURCE), "源格空着，不露出掉落");
        Check.Sequence([MergeEventKind.CellStateChanged, MergeEventKind.CellStateChanged], party.Playing, "两个遮罩同时起播");
        party.Finish(MergeEventKind.CellStateChanged);
        Check.Sequence([MergeEventKind.CellStateChanged], party.Playing, "只播完一个，还不起播掉落");
        party.Finish(MergeEventKind.CellStateChanged);
        Check.Sequence([MergeEventKind.PieceSpawned], party.Playing, "两个都播完，起播掉落");
        Check.Equal(0, party.Piece(SOURCE), "飞来的路上源格还空着");
        party.Finish(MergeEventKind.PieceSpawned);
        Check.Equal(Plain, party.Piece(SOURCE), "掉落落地后显示升级前的棋子");
        party.Prelude.Lift(SOURCE);
        Check.Equal(0, party.Piece(SOURCE), "声波到达，棋盘格收起棋子");
        party.LandUpgrade();
        Check.Equal(Upgraded, party.Piece(SOURCE), "落回后显示升级后的棋子");

        var rewarded = new Party($"{Other}R");
        foreach (var kind in new[]
                 {
                     MergeEventKind.PiecesMerged, MergeEventKind.CellStateChanged, MergeEventKind.ResourceChanged,
                     MergeEventKind.CellStateChanged, MergeEventKind.PieceSpawned
                 })
        {
            Check.Sequence([kind], rewarded.Playing, "奖励遮罩、它的奖励、普通遮罩、掉落依次播");
            rewarded.Finish(kind);
        }
        Check.Equal(Plain, rewarded.Piece(SOURCE), "掉落落地后显示升级前的棋子");
    }

    /// <summary>
    /// 掉落还没到、声波先到：在飞的立即停下并落地，还没起飞的不再飞。两种情形棋盘格都一直空着（棋子由派对画面画），
    /// 落回后直接显示升级后的棋子；奖励照常发放。
    /// </summary>
    private static void PartyPreludeGivesWayToTheWave()
    {
        foreach (bool flying in new[] { false, true })
        {
            string what = flying ? "掉落在飞" : "掉落还没起飞";
            var party = new Party($"{Other}R");
            party.Finish(MergeEventKind.PiecesMerged);
            party.Finish(MergeEventKind.CellStateChanged);
            party.Finish(MergeEventKind.ResourceChanged);
            if (flying)
                party.Finish(MergeEventKind.CellStateChanged);
            Check.Equal(flying, party.Playing.Contains(MergeEventKind.PieceSpawned), what);

            party.Prelude.Lift(SOURCE);
            Check.Equal(0, party.Piece(SOURCE), $"{what}：声波到达后棋盘格空着");
            Check.Sequence(flying ? [SOURCE] : [], party.Stopped, $"{what}：停下的飞行");
            if (!flying)
                party.Finish(MergeEventKind.CellStateChanged);
            Check.Sequence([], party.Playing, $"{what}：不再有掉落在飞");
            Check.Equal(0, party.Piece(SOURCE), $"{what}：掉落落地后仍空着，不出现第二件");
            party.LandUpgrade();
            Check.Equal(Upgraded, party.Piece(SOURCE), $"{what}：落回后显示升级后的棋子");
            party.Run.Complete();
            party.Board.AssertShows(party.Board.Session.State, what);
        }
    }

    /// <summary>整段表现播着时断线，信息栏让给会话状态文字；连上后短句恢复。</summary>
    private static void PartyNoteGivesWayToTheSessionStatus()
    {
        const string note = "升级派对";
        var party = new Party($"{Other}M");
        var logic = party.Board.Logic;
        Check.Equal(note, logic.InfoNote(note), "平时显示整段表现的短句");
        Check.Equal(null, logic.InfoNote(null), "没有短句");
        party.Board.Session.Status = EMergeSessionStatus.Disconnected;
        logic.OnBoardChanged(party.Board.Session);
        Check.Equal(null, logic.InfoNote(note), "断线时让位");
        Check.True(party.Board.View.Data.Description.StartsWith('#'), "说明显示断线提示");
        party.Board.Session.Status = EMergeSessionStatus.Ready;
        logic.OnBoardChanged(party.Board.Session);
        Check.Equal(note, logic.InfoNote(note), "连上后恢复");
    }

    // 合成的源格与目标格；6 是 5（Plain）升级后的棋子。
    private const int SOURCE = 0, TARGET = 1, Upgraded = 6;

    /// <summary>
    /// 真实指令触发的一场：两件 1 合成 2，解开目标格右边的 <c>right</c> 和下面的普通遮罩，掉落一件 5 到源格，派对把它升到 6。
    /// 表现由假界面挂起，用例逐条播完；停下掉落时与正式界面一样当场播完。
    /// </summary>
    private sealed class Party
    {
        public Board Board { get; }
        public MergePartyPrelude Prelude { get; private set; }
        public IMergeStageRun Run => m_stage.Run;
        public List<int> Stopped { get; } = [];
        private readonly StageCases.TimelineStage m_stage;

        public Party(string right)
        {
            Board = new Board(Build(3, $"{Produced}N {Produced}N {right} 0E {Other}M 0E",
                settings: Settings(partyUnlockDay: 1, partyTriggerLevel: 2), rewards: new() { [2] = [Gold(3)] },
                mergedDrop: new PieceDrop(Plain, 1, false)));
            Board.View.Stage = m_stage = new StageCases.TimelineStage
            {
                LocksBoard = true,
                Script =
                [
                    (0, run =>
                    {
                        int end = run.Events.TakeWhile(item => item.Kind != MergeEventKind.PartyStarted).Count();
                        Prelude = new MergePartyPrelude(run, end, cell =>
                        {
                            Stopped.Add(cell);
                            Finish(MergeEventKind.PieceSpawned);
                        });
                        Prelude.Play();
                    })
                ]
            };
            Check.True(Board.Session.TrySubmit(MergeCommand.Drag(SOURCE, TARGET), out var rejection) &&
                rejection == MergeRejection.None, "合成被接受");
            Check.Equal(Upgraded, Board.Session.State.Cells[SOURCE], "掉落的棋子被派对升级");
        }

        /// <summary>正在播的事件种类，按起播顺序。</summary>
        public IEnumerable<MergeEventKind> Playing => Board.View.Pending.Select(play => play.Event.Kind);

        /// <summary>播完最早起播的一条这种事件。</summary>
        public void Finish(MergeEventKind kind) => Board.View.Pending.First(play => play.Event.Kind == kind).Complete();

        public int Piece(int cell) => Board.View.Data.Cells[cell].Piece;

        public void LandUpgrade()
        {
            for (int index = 0; index < Run.Events.Count; index++)
                if (Run.Events[index] is { Kind: MergeEventKind.PartyPieceUpgraded, Target: SOURCE })
                    Run.Land(index);
        }
    }
}
