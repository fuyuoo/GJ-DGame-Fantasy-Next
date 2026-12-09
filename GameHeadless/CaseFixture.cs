using DGame.SharedGameplay;

/// <summary>
/// 固定用例共用的夹具：开局时间、格子写法、标准格子状态表、存档读回和逐步记录的一局。
/// 各用例文件只留自己的棋子表、状态打印字段和预期行。
/// </summary>
internal static class CaseFixture
{
    public const long OpeningTime = 1000;
    public const string StateLetters = "?ENBHDMR";

    /// <summary>7 种格子状态的标准规则行；半遮罩和气泡的下一状态可以改，用来摆出坏配置。</summary>
    public static MergeCellStateRule[] CellStates(CellState halfMaskNext = CellState.Normal,
        CellState? bubbleNext = CellState.Normal) =>
    [
        new(CellState.Empty, false, false, true, false, true, false, null),
        new(CellState.Normal, true, true, true, true, true, true, null),
        new(CellState.Bubble, true, false, true, true, false, false, bubbleNext),
        new(CellState.HalfMask, false, true, true, false, true, false, halfMaskNext),
        new(CellState.DayMask, false, false, true, false, false, false, CellState.HalfMask),
        new(CellState.NormalMask, false, false, true, false, false, false, CellState.HalfMask),
        new(CellState.RewardMask, false, false, true, false, false, false, CellState.HalfMask)
    ];

    /// <summary>把「棋子 ID + 状态字母（+ 解锁日）」的格子串按行优先摆成初始棋盘，奖励按格子下标给。</summary>
    public static MergeInitialCell[] InitialCells(int width, string cells, Dictionary<int, RewardEntry[]>? rewards = null) =>
        cells.Split(' ').Select((token, index) =>
        {
            int letter = token.IndexOfAny(StateLetters.ToCharArray());
            string day = token[(letter + 1)..];
            return new MergeInitialCell(index + 1, index % width, index / width, int.Parse(token[..letter]),
                (CellState)StateLetters.IndexOf(token[letter]), day.Length == 0 ? 0 : int.Parse(day),
                rewards?.GetValueOrDefault(index) ?? []);
        }).ToArray();

    /// <summary>不关心订单的用例共用的最小订单表和日奖励表：第 1 天只有一单，要 1 个棋子 1。</summary>
    public static MergeOrder[] Orders() => [new(1, [new PieceCount(1, 1)], [new RewardEntry(RewardType.Gold, 0, 10)])];

    public static MergeDay[] Days() => [new(1, [], [1])];

    public static string Restored(MergeRules rules, byte[] saved)
    {
        try
        {
            MergeGame.Restore(rules, saved);
            return "restored";
        }
        catch (InvalidDataException)
        {
            return "rejected";
        }
    }
}

/// <summary>一局固定用例：按顺序提交指令并把每一步记成一行。状态打印哪些字段由各用例文件决定。</summary>
internal abstract class CaseScript(MergeRules rules)
{
    private readonly List<string> _lines = [];
    private long _sequence;

    public MergeGame Game { get; private set; } = MergeGame.Create(rules, CaseFixture.OpeningTime);

    public void Open() => _lines.Add("open " + State(Game.State, true));

    public void Show() => _lines.Add("state " + State(Game.State, true));

    public void Note(string line) => _lines.Add(line);

    public void Price() => _lines.Add($"price {MergeGame.BackpackExpandPrice(rules, Game.State)}");

    public void Progress(int orderId)
    {
        var progress = MergeGame.OrderProgress(rules, Game.State, orderId);
        _lines.Add($"progress #{orderId} owned[{string.Join(",", progress.Owned)}] {(progress.Deliverable ? "deliverable" : "short")}");
    }

    public void Project(long time) => _lines.Add($"project {time} {State(Game.Project(time), false)}");

    public void Do(long time, MergeCommand command, bool gm = false)
    {
        var outcome = Game.Submit(command, ++_sequence, time, gm);
        string events = outcome.Events.Length == 0 ? "" : " " + string.Join("; ", outcome.Events.Select(RuleCases.EventText));
        _lines.Add($"{outcome.Rejection} {State(Game.State, true)}{events}");
    }

    /// <summary>不给时间时，第 n 条指令的逻辑时间为开局时间 + n。</summary>
    public void Do(MergeCommand command, bool gm = false) => Do(CaseFixture.OpeningTime + _sequence + 1, command, gm);

    /// <summary>铺垫指令：不打印，但必须通过。</summary>
    public void Setup(long time, MergeCommand command, int times)
    {
        for (int i = 0; i < times; i++)
        {
            var rejection = Game.Submit(command, ++_sequence, time).Rejection;
            if (rejection != MergeRejection.None)
                _lines.Add($"setup rejected {rejection}");
        }
    }

    /// <summary>存档改几个字节后再读回来，用来摆出指令到不了的局面。</summary>
    public void Reload(Action<byte[]> change)
    {
        var saved = Game.SaveState();
        change(saved);
        Game = MergeGame.Restore(rules, saved);
    }

    public FixedCase Case(string name, params string[] expected) => new(name, expected, _lines.ToArray());

    public FixedCase Case(string name, CaseScript next, params string[] expected) =>
        new(name, expected, _lines.Concat(next._lines).ToArray());

    /// <param name="full">指令执行后的完整状态为 true；按时间投影的只读结果为 false。</param>
    protected abstract string State(IMergeQuery state, bool full);
}
