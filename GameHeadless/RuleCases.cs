using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 棋盘规则的固定用例：受控配置，预期逐条按 spec #4「共享玩法」手工推导，不经被测代码计算。
/// 棋子 1→2→3 是一条链（3 为链顶），5 是另一条链的链顶。格子写作「棋子 ID + 状态字母」：
/// E 空格、N 普通、B 气泡、H 半遮罩、D 经营日遮罩（后跟解锁日）、M 普通遮罩、R 奖励遮罩。
/// 开局时间 1000，资源 100/100/100（体力/金币/钻石），未注明时第 n 条指令的序号为 n、逻辑时间为 1000+n。
/// </summary>
internal static class RuleCases
{
    public static FixedCase[] Run() =>
    [
        Drags("drag-move-swap", Rules(3, "1N 0E 2N 3N 3N 0E"),
            [
                "open [1N 0E 2N 3N 3N 0E] 100/100/100 depot[] t1000",
                "None [0E 1N 2N 3N 3N 0E] 100/100/100 depot[] t1001 Move 0>1 1",
                // 不同棋子互换；同为链顶的同 ID 棋子没有下一级，也是互换。
                "None [0E 2N 1N 3N 3N 0E] 100/100/100 depot[] t1002 Swap 1<>2 1/2",
                "None [0E 2N 1N 3N 3N 0E] 100/100/100 depot[] t1003 Swap 3<>4 3/3",
                "EmptySource [0E 2N 1N 3N 3N 0E] 100/100/100 depot[] t1003",
                "SameCell [0E 2N 1N 3N 3N 0E] 100/100/100 depot[] t1003",
                "CellOutOfBounds [0E 2N 1N 3N 3N 0E] 100/100/100 depot[] t1003",
                "CellOutOfBounds [0E 2N 1N 3N 3N 0E] 100/100/100 depot[] t1003"
            ],
            (0, 1), (1, 2), (3, 4), (0, 1), (1, 1), (1, 6), (-1, 1)),
        Drags("drag-merge", Rules(3, "1N 1N 2N"),
            [
                "open [1N 1N 2N] 100/100/100 depot[] t1000",
                "None [0E 2N 2N] 100/100/100 depot[] t1001 Merge 0>1 =2",
                "None [0E 3N 0E] 100/100/100 depot[] t1002 Merge 2>1 =3",
                "EmptySource [0E 3N 0E] 100/100/100 depot[] t1002"
            ],
            (0, 1), (2, 1), (0, 1)),
        // 气泡格可以拖走和换位，不能作为目标，也不参与合成。
        Drags("drag-bubble", Rules(4, "1B 1N 0E 2N"),
            [
                "open [1B 1N 0E 2N] 100/100/100 depot[] t1000",
                "TargetLocked [1B 1N 0E 2N] 100/100/100 depot[] t1000",
                "None [1N 1B 0E 2N] 100/100/100 depot[] t1002 Swap 0<>1 1/1",
                "None [1N 0E 1B 2N] 100/100/100 depot[] t1003 Move 1>2 1"
            ],
            (1, 0), (0, 1), (1, 2)),
        // 只有合成能解开目标格四邻的普通遮罩；经营日遮罩和不相邻的遮罩不动，移动不解遮罩。
        Drags("mask-unlock", Rules(3, "5M 1M 5M 1N 1N 5M 5M 5D3 5M"),
            [
                "open [5M 1M 5M 1N 1N 5M 5M 5D 5M] 100/100/100 depot[] t1000",
                "TargetLocked [5M 1M 5M 1N 1N 5M 5M 5D 5M] 100/100/100 depot[] t1000",
                "SourceLocked [5M 1M 5M 1N 1N 5M 5M 5D 5M] 100/100/100 depot[] t1000",
                "TargetLocked [5M 1M 5M 1N 1N 5M 5M 5D 5M] 100/100/100 depot[] t1000",
                "None [5M 1H 5M 0E 2N 5H 5M 5D 5M] 100/100/100 depot[] t1004 " +
                "Merge 3>4 =2; State 1=HalfMask by 4; State 5=HalfMask by 4",
                "SourceLocked [5M 1H 5M 0E 2N 5H 5M 5D 5M] 100/100/100 depot[] t1004",
                "None [5M 1H 5M 2N 0E 5H 5M 5D 5M] 100/100/100 depot[] t1006 Move 4>3 2"
            ],
            (3, 2), (1, 4), (3, 7), (3, 4), (1, 3), (4, 3)),
        // 奖励遮罩解开时发奖：资源直接入账（体力可超上限 100），棋子进临时奖励仓；拖到奖励遮罩上不发奖。
        Drags("reward-mask", RewardRules(),
            [
                "open [1N 1N 5R 2R 2R 0E] 100/100/100 depot[] t1000",
                "TargetLocked [1N 1N 5R 2R 2R 0E] 100/100/100 depot[] t1000",
                "None [0E 2N 5H 2R 2H 0E] 125/104/100 depot[] t1002 Merge 0>1 =2; State 2=HalfMask by 1; " +
                "Res Stamina+25 from 2; Res Gold+3 from 2; State 4=HalfMask by 1; Res Gold+1 from 4",
                "None [0E 0E 5H 2H 3N 0E] 125/104/104 depot[5,5] t1003 Merge 1>4 =3; State 4=Normal by 4; " +
                "State 3=HalfMask by 4; Depot 5 x2 from 3; Res Diamond+4 from 3"
            ],
            (0, 2), (0, 1), (1, 4)),
        // 半遮罩格只能作为同 ID 合成的目标，合成后转普通格；链顶没有下一级，合不了。
        Drags("half-mask-merge", Rules(5, "1N 1H 2N 5N 5H"),
            [
                "open [1N 1H 2N 5N 5H] 100/100/100 depot[] t1000",
                "CannotMerge [1N 1H 2N 5N 5H] 100/100/100 depot[] t1000",
                "CannotMerge [1N 1H 2N 5N 5H] 100/100/100 depot[] t1000",
                "SourceLocked [1N 1H 2N 5N 5H] 100/100/100 depot[] t1000",
                "CannotMerge [1N 1H 2N 5N 5H] 100/100/100 depot[] t1000",
                "None [0E 2N 2N 5N 5H] 100/100/100 depot[] t1005 Merge 0>1 =2; State 1=Normal by 1",
                "None [0E 5N 2N 2N 5H] 100/100/100 depot[] t1006 Swap 3<>1 5/2"
            ],
            (3, 4), (3, 1), (1, 0), (2, 1), (0, 1), (3, 1)),
        // 开局经营日为 1：解锁日不大于 1 的经营日遮罩直接是半遮罩格。
        Drags("day-mask-opening", Rules(3, "1D1 1D2 1N"),
            [
                "open [1H 1D 1N] 100/100/100 depot[] t1000",
                "None [2N 1D 0E] 100/100/100 depot[] t1001 Merge 2>0 =2; State 0=Normal by 0"
            ],
            (2, 0)),
        LogicalTime(),
        StateRoundTrip(),
        RandomStream(),
        CommandParameterCounts()
    ];

    /// <summary>
    /// 每种指令的参数个数（spec #86 Q5）：按声明个数给参数时 <see cref="MergeCommand.Create"/> 成功，多给一个时被拒绝；
    /// 工厂方法与 <see cref="MergeCommand.Create"/> 得到相等的指令。GmPutPiece、UseStyler、UseButterfly 已用满 A/B/C，没有可多给的位置。
    /// </summary>
    private static FixedCase CommandParameterCounts()
    {
        (MergeCommand Made, MergeCommand Created)[] pairs =
        [
            (MergeCommand.Drag(1, 2), MergeCommand.Create(MergeCommandType.Drag, 1, 2)),
            (MergeCommand.TapEmitter(3), MergeCommand.Create(MergeCommandType.TapEmitter, 3)),
            (MergeCommand.SkipCharge(3), MergeCommand.Create(MergeCommandType.SkipCharge, 3)),
            (MergeCommand.ReleaseBubble(3), MergeCommand.Create(MergeCommandType.ReleaseBubble, 3)),
            (MergeCommand.PopBubble(3), MergeCommand.Create(MergeCommandType.PopBubble, 3)),
            (MergeCommand.CollectResource(3), MergeCommand.Create(MergeCommandType.CollectResource, 3)),
            (MergeCommand.Sell(3), MergeCommand.Create(MergeCommandType.Sell, 3)),
            (MergeCommand.Delete(3), MergeCommand.Create(MergeCommandType.Delete, 3)),
            (MergeCommand.Undo(), MergeCommand.Create(MergeCommandType.Undo)),
            (MergeCommand.StoreToBag(3), MergeCommand.Create(MergeCommandType.StoreToBag, 3)),
            (MergeCommand.TakeFromBag(4), MergeCommand.Create(MergeCommandType.TakeFromBag, 4, -1)),
            (MergeCommand.ExpandBag(), MergeCommand.Create(MergeCommandType.ExpandBag)),
            (MergeCommand.ClaimReward(5), MergeCommand.Create(MergeCommandType.ClaimReward, 5)),
            (MergeCommand.GmPutPiece(1, 5, 1), MergeCommand.Create(MergeCommandType.GmPutPiece, 1, 5, 1)),
            (MergeCommand.GmStoreReward(5), MergeCommand.Create(MergeCommandType.GmStoreReward, 5)),
            (MergeCommand.DeliverOrder(101), MergeCommand.Create(MergeCommandType.DeliverOrder, 101)),
            (MergeCommand.ClaimDayReward(), MergeCommand.Create(MergeCommandType.ClaimDayReward)),
            (MergeCommand.AutoEmit(), MergeCommand.Create(MergeCommandType.AutoEmit)),
            (MergeCommand.BuyStamina(1), MergeCommand.Create(MergeCommandType.BuyStamina, 1)),
            (MergeCommand.SettleShop(), MergeCommand.Create(MergeCommandType.SettleShop)),
            (MergeCommand.BuyShelfPiece(1, 2), MergeCommand.Create(MergeCommandType.BuyShelfPiece, 1, 2)),
            (MergeCommand.RefreshShelf(1), MergeCommand.Create(MergeCommandType.RefreshShelf, 1)),
            (MergeCommand.RecordSchedulePhoto(1, 2), MergeCommand.Create(MergeCommandType.RecordSchedulePhoto, 1, 2)),
            (MergeCommand.UseStyler(1, 2), MergeCommand.Create(MergeCommandType.UseStyler, 1, 2, -1)),
            (MergeCommand.UseMagnet(1, 2), MergeCommand.Create(MergeCommandType.UseMagnet, 1, 2)),
            (MergeCommand.UseButterfly(1, 1, 101), MergeCommand.Create(MergeCommandType.UseButterfly, 1, 1, 101)),
            (MergeCommand.ClaimAssistBox(), MergeCommand.Create(MergeCommandType.ClaimAssistBox)),
            (MergeCommand.GmAddAssistStars(2), MergeCommand.Create(MergeCommandType.GmAddAssistStars, 2))
        ];
        string Try(Func<MergeCommand> create)
        {
            try
            {
                create();
                return "accepted";
            }
            catch (ArgumentException)
            {
                return "rejected";
            }
        }
        // 给前 given 个参数，依次取 1、2、3，其余为 0。
        string CreateWith(MergeCommandType kind, int given) =>
            Try(() => MergeCommand.Create(kind, given > 0 ? 1 : 0, given > 1 ? 2 : 0, given > 2 ? 3 : 0));
        string Line(MergeCommandType kind)
        {
            int count = MergeCommand.ParameterCount(kind);
            string extra = count >= 3 ? "full" : CreateWith(kind, count + 1);
            var pair = pairs.Single(item => item.Made.Kind == kind);
            return $"{kind} {count} declared {CreateWith(kind, count)} extra {extra} factory {pair.Made.Equals(pair.Created)}";
        }

        return new FixedCase("command-parameter-counts",
            [
                "Drag 2 declared accepted extra rejected factory True",
                "TapEmitter 1 declared accepted extra rejected factory True",
                "SkipCharge 1 declared accepted extra rejected factory True",
                "ReleaseBubble 1 declared accepted extra rejected factory True",
                "PopBubble 1 declared accepted extra rejected factory True",
                "CollectResource 1 declared accepted extra rejected factory True",
                "Sell 1 declared accepted extra rejected factory True",
                "Delete 1 declared accepted extra rejected factory True",
                "Undo 0 declared accepted extra rejected factory True",
                "StoreToBag 1 declared accepted extra rejected factory True",
                "TakeFromBag 2 declared accepted extra rejected factory True",
                "ExpandBag 0 declared accepted extra rejected factory True",
                "ClaimReward 1 declared accepted extra rejected factory True",
                "GmPutPiece 3 declared accepted extra full factory True",
                "GmStoreReward 1 declared accepted extra rejected factory True",
                "DeliverOrder 1 declared accepted extra rejected factory True",
                "ClaimDayReward 0 declared accepted extra rejected factory True",
                "AutoEmit 0 declared accepted extra rejected factory True",
                "BuyStamina 1 declared accepted extra rejected factory True",
                "SettleShop 0 declared accepted extra rejected factory True",
                "BuyShelfPiece 2 declared accepted extra rejected factory True",
                "RefreshShelf 1 declared accepted extra rejected factory True",
                "RecordSchedulePhoto 2 declared accepted extra rejected factory True",
                "UseStyler 3 declared accepted extra full factory True",
                "UseMagnet 2 declared accepted extra rejected factory True",
                "ClaimAssistBox 0 declared accepted extra rejected factory True",
                "GmAddAssistStars 1 declared accepted extra rejected factory True",
                "UseButterfly 3 declared accepted extra full factory True",
                "kinds 28", "factories 28", "kind 0 count -1 rejected", "kind 99 count -1 rejected"
            ],
            [
                .. Enum.GetValues<MergeCommandType>().Select(Line),
                $"kinds {Enum.GetValues<MergeCommandType>().Length}",
                $"factories {pairs.Select(pair => pair.Made.Kind).Distinct().Count()}",
                $"kind 0 count {MergeCommand.ParameterCount(0)} {Try(() => MergeCommand.Create(0))}",
                $"kind 99 count {MergeCommand.ParameterCount((MergeCommandType)99)} {Try(() => MergeCommand.Create((MergeCommandType)99))}"
            ]);
    }

    /// <summary>时间倒退被拒绝；被拒绝的指令不推进时间；按时间投影不改状态。</summary>
    private static FixedCase LogicalTime()
    {
        var game = MergeGame.Create(Rules(2, "1N 0E"), OpeningTime);
        var actual = new List<string>();
        foreach (var (time, source, target) in new[] { (1005L, 0, 1), (1004L, 1, 0), (1005L, 1, 0), (2000L, 1, 0) })
            actual.Add(Step(game, game.Submit(MergeCommand.Drag(source, target), actual.Count + 1, time)));
        actual.Add($"project 3000 t{game.Project(3000).LogicalTime} state t{game.State.LogicalTime}");
        actual.Add($"project 900 t{game.Project(900).LogicalTime} state t{game.State.LogicalTime}");
        return new FixedCase("logical-time",
            [
                "None [0E 1N] 100/100/100 depot[] t1005 Move 0>1 1",
                "LogicalTimeRegressed [0E 1N] 100/100/100 depot[] t1005",
                "None [1N 0E] 100/100/100 depot[] t1005 Move 1>0 1",
                "EmptySource [1N 0E] 100/100/100 depot[] t1005",
                "project 3000 t3000 state t1005",
                "project 900 t1005 state t1005"
            ],
            actual.ToArray());
    }

    /// <summary>存档字节能原样恢复全部状态；摘要随确认序号和任一状态字段变化；损坏或与配置不符的存档被拒绝。</summary>
    private static FixedCase StateRoundTrip()
    {
        var rules = RewardRules();
        var game = MergeGame.Create(rules, OpeningTime);
        game.Submit(MergeCommand.Drag(0, 1), 1, 1001);
        game.Submit(MergeCommand.Drag(1, 4), 2, 1002);
        var saved = game.SaveState();
        var restored = MergeGame.Restore(rules, saved);
        var moved = restored.Clone();
        moved.Submit(MergeCommand.Drag(4, 5), 3, 1003);
        var corrupt = (byte[])saved.Clone();
        corrupt[44] = 99; // 第 0 格（空格）的棋子 ID
        return new FixedCase("state-roundtrip",
            [
                "restored [0E 0E 5H 2H 3N 0E] 125/104/104 depot[5,5] t1002",
                "same digest True", "digest by sequence False", "digest by state False",
                "truncated rejected", "corrupt cell rejected", "other board size rejected",
                "day 0 rejected", "day beyond last rejected"
            ],
            [
                "restored " + Step(restored, default),
                $"same digest {restored.ComputeStateDigest(2) == game.ComputeStateDigest(2)}",
                $"digest by sequence {restored.ComputeStateDigest(3) == game.ComputeStateDigest(2)}",
                $"digest by state {moved.ComputeStateDigest(2) == game.ComputeStateDigest(2)}",
                "truncated " + Restored(rules, saved[..^1]),
                "corrupt cell " + Restored(rules, corrupt),
                "other board size " + Restored(Rules(3, "1N 1N 2N"), saved),
                "day 0 " + Restored(rules, Changed(saved, game.State, SavedField.Day, 0)),
                "day beyond last " + Restored(rules, Changed(saved, game.State, SavedField.Day, rules.Days.Count + 1))
            ]);
    }

    /// <summary>随机流是 SplitMix64（前五个数取自公开参考向量，状态 1234567）；每条指令的流只由种子和序号决定。</summary>
    private static FixedCase RandomStream()
    {
        var reference = new MergeRandom(1234567);
        var values = Enumerable.Range(0, 5).Select(_ => reference.NextUInt64().ToString()).ToArray();
        ulong First(int seed, long sequence) => MergeRandom.ForCommand(seed, sequence).NextUInt64();
        var bounded = MergeRandom.ForCommand(7, 1);
        bool inRange = Enumerable.Range(0, 1000).All(_ => bounded.Next(10) is >= 0 and < 10);
        return new FixedCase("random-stream",
            [
                "6457827717110365317", "3203168211198807973", "9817491932198370423", "4593380528125082431",
                "16408922859458223821", "same seed and sequence True", "other sequence False", "other seed False",
                "bounded True"
            ],
            [
                .. values,
                $"same seed and sequence {First(7, 1) == First(7, 1)}",
                $"other sequence {First(7, 1) == First(7, 2)}",
                $"other seed {First(7, 1) == First(8, 1)}",
                $"bounded {inRange}"
            ]);
    }

    private static FixedCase Drags(string name, MergeRules rules, string[] expected, params (int Source, int Target)[] drags)
    {
        var game = MergeGame.Create(rules, OpeningTime);
        var actual = new List<string> { "open " + Step(game, default) };
        for (int i = 0; i < drags.Length; i++)
            actual.Add(Step(game, game.Submit(MergeCommand.Drag(drags[i].Source, drags[i].Target), i + 1, OpeningTime + i + 1)));
        return new FixedCase(name, expected, actual.ToArray());
    }

    private static MergeRules RewardRules() => Rules(3, "1N 1N 5R 2R 2R 0E", new()
    {
        [2] = [new RewardEntry(RewardType.Stamina, 0, 25), new RewardEntry(RewardType.Gold, 0, 3)],
        [3] = [new RewardEntry(RewardType.Piece, 5, 2), new RewardEntry(RewardType.Diamond, 0, 4)],
        [4] = [new RewardEntry(RewardType.Gold, 0, 1)]
    });

    private static MergeRules Rules(int width, string cells, Dictionary<int, RewardEntry[]>? rewards = null)
    {
        var initial = InitialCells(width, cells, rewards);
        MergePiece Piece(int id, int chain, int level, int result) => new(id: id, kind: PieceKind.Product, resourceType: null,
            level: level, chainId: chain, mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0,
            disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "rule-case", "v1", 7)],
            Settings = Settings(),
            Pieces = [Piece(1, 1, 1, 2), Piece(2, 1, 2, 3), Piece(3, 1, 3, 0), Piece(5, 2, 1, 0)],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = Orders(),
            Days = Days(),
            Schedules = [],
            Shop = Shop(),
            Tools = Tools(),
            Assist = Assist()
        });
    }

    private static string Step(MergeGame game, MergeOutcome outcome)
    {
        var state = game.State;
        string board = string.Join(" ", state.Cells.Select((piece, index) => $"{piece}{StateLetters[(int)state.States[index]]}"));
        string text = $"{(outcome.Events == null ? "" : outcome.Rejection + " ")}[{board}] " +
            $"{state.Stamina}/{state.Gold}/{state.Diamond} depot[{string.Join(",", state.RewardDepot)}] t{state.LogicalTime}";
        return outcome.Events is { Length: > 0 } events ? $"{text} {string.Join("; ", events.Select(EventText))}" : text;
    }

    public static string EventText(MergeEvent item) => item.Kind switch
    {
        MergeEventKind.PieceMoved => $"Move {item.Source}>{item.Target} {item.Piece}",
        MergeEventKind.PiecesSwapped => $"Swap {item.Source}<>{item.Target} {item.Piece}/{item.SwappedPiece}",
        MergeEventKind.PiecesMerged => $"Merge {item.Source}>{item.Target} ={item.Piece}",
        MergeEventKind.CellStateChanged => $"State {item.Target}={item.NewState} by {item.Source}",
        MergeEventKind.ResourceChanged => $"Res {item.ResourceType}{item.Amount:+#;-#;0} from {item.Source}",
        MergeEventKind.RewardStored => $"Depot {item.Piece} x{item.Amount} from {item.Source}",
        MergeEventKind.PieceSpawned => $"Spawn {item.Piece} {item.Source}>{item.Target}" +
            (item.IsBubble ? " bubble" : ""),
        MergeEventKind.BubbleReleased => $"Release {item.Target}={item.Piece}",
        MergeEventKind.BubblePopped => $"Pop {item.Target}={item.Piece}",
        MergeEventKind.PieceCollected => $"Collect {item.Piece} from {item.Source}",
        MergeEventKind.RewardClaimed => $"Claim {item.Piece}>{item.Target}",
        MergeEventKind.EmitterDepleted => $"Depleted {item.Target}={item.Piece}",
        MergeEventKind.ChargeSkipped => $"SkipCharge {item.Target}",
        MergeEventKind.PieceDisposed => $"{(item.SoldGold > 0 ? "Sell" : "Delete")} {item.Piece} from {item.Source}",
        MergeEventKind.PieceRestored => $"Restore {item.Piece}>{item.Target}",
        MergeEventKind.PieceStored => $"Store {item.Piece} {item.Source}>bag{item.BagIndex}",
        MergeEventKind.PieceTaken => $"Take {item.Piece} bag{item.BagIndex}>{item.Target}",
        MergeEventKind.BagExpanded => $"BagExpand {item.BagSlots}",
        MergeEventKind.PieceDelivered => $"Deliver {item.Piece} from {(item.Source < 0 ? $"bag{item.BagIndex}" : item.Source.ToString())} to #{item.OrderId}",
        MergeEventKind.OrderDelivered => $"Order #{item.OrderId} done at {item.OrderIndex}",
        MergeEventKind.SchedulePhotoRecorded => $"Photo day{item.Source} choice{item.Value}",
        MergeEventKind.DayRewardReady => $"DayReady {item.Day}",
        MergeEventKind.DayAdvanced => $"Day {item.FinishedDay}>{item.Day}",
        MergeEventKind.AllDaysCompleted => $"AllDays {item.FinishedDay}",
        MergeEventKind.ShelfRefreshed => $"Shelf r{item.ShelfRevision} {(item.PaidRefresh ? "paid" : "settle")}",
        MergeEventKind.ToolUsed => $"Tool {item.ToolEffect} {item.Piece} {item.Source}>{item.Target}",
        MergeEventKind.SecondToolUsed => $"Tool2 {item.Piece} {item.Source}>{item.Target}",
        MergeEventKind.ToolMerged => $"ToolMerge r{item.MergeRound} {item.Source}>{item.Target} ={item.Piece}",
        MergeEventKind.PieceSwept => $"Sweep {item.Piece} from {item.Source}{(item.SweptAway ? "" : " back")}",
        MergeEventKind.ToolProduced => $"Produce {item.ProductIndex} {item.Piece}>{(item.Target < 0 ? "depot" : item.Target.ToString())}",
        MergeEventKind.ButterflyFilled =>
            $"Fill {item.Piece} {item.Source}>{(item.Target < 0 ? "depot" : item.Target.ToString())} #{item.FilledOrderId}",
        MergeEventKind.PartyStarted => $"Party {item.Piece} at {item.Source} x{item.UpgradeCount}",
        MergeEventKind.PartyPieceUpgraded => $"Upgrade {item.Target} {item.UpgradedFrom}>{item.Piece} by {item.Source}",
        MergeEventKind.AssistStarAdded => $"Star {item.AssistStars}/{item.AssistTarget}",
        MergeEventKind.AssistBoxOpened => $"AssistBox {item.AssistBox}",
        MergeEventKind.AssistGiftGiven => $"Gift{item.GiftIndex} {item.Piece}>{(item.Target < 0 ? "depot" : item.Target)}",
        _ => item.Kind.ToString()
    };
}
