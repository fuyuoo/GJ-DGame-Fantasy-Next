using System.Text.Json;
using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 特殊落地的落地反馈（spec #274 BoardLandingFeedback，票 #279）：发射器产物（点击发射器、自动补位）在落点实际落地时各给一条
/// <see cref="MergeFeedbackKind.Land"/>，带起飞时的操作、发射器、产物与落点；落地前没有，同一枚只给一次，此时落点已显示产物。
/// 起飞后发射器被移走、换位或耗尽，仍按原发射器与产物匹配；多枚同时在飞各自落在自己的格子。合成额外掉落、GM 生成、背包取出、
/// 合成都没有；跳到终态、快照恢复、表现出错的兜底落地和迟到的落地回调都不给，也不补。
/// 正式特殊落地配置（77 组）与掉落袋逐条对照在 <see cref="BoardLandingFeedbackPairsMatchTheDropBags"/>；
/// 档位查找、音效、粒子与飘字由 PlayMode 同名用例在真实界面上核对。
/// </summary>
internal static class BoardLandingFeedbackCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardLandingFeedbackOncePerProductOnLanding), BoardLandingFeedbackOncePerProductOnLanding),
        (nameof(BoardLandingFeedbackKeepsTheEmitterOfTheOperation), BoardLandingFeedbackKeepsTheEmitterOfTheOperation),
        (nameof(BoardLandingFeedbackOnlyForEmitterProducts), BoardLandingFeedbackOnlyForEmitterProducts),
        (nameof(BoardLandingFeedbackNeverAfterSkipFaultOrLateCallbacks), BoardLandingFeedbackNeverAfterSkipFaultOrLateCallbacks),
        (nameof(BoardLandingFeedbackPairsMatchTheDropBags), BoardLandingFeedbackPairsMatchTheDropBags)
    ];

    private static MergeFeedback Land(long operation, MergeCommandType command, int emitter, int piece, int cell) =>
        new(MergeFeedbackKind.Land, operation, command, false, emitter, piece, cell, 0);

    /// <summary>
    /// 手动发射器同帧连点两次（两枚同时在飞）：起飞后、落地前没有落地反馈；后起飞的先落地也各落各的格，落地当下落点已显示产物；
    /// 界面回调落地后再播完不重复给。自动补位 8 枚逐枚起飞、逐枚落地，各一条。
    /// </summary>
    private static void BoardLandingFeedbackOncePerProductOnLanding()
    {
        var board = new Board(Build(3, "20N 0E 0E 0E 0E 0E"));
        var landings = board.View.Landings;
        board.Logic.Tap(0);
        board.Logic.Tap(0);
        board.Logic.Tap(0);
        var targets = board.Session.Committed.Select(commit => commit.Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target)
            .ToArray();
        Check.Equal(2, targets.Length, "连点两次产出两枚");
        var flying = board.View.Pending.ToArray();
        Check.Equal(2, flying.Length, "两枚同时在飞");
        Check.Equal(0, landings.Count, "落地前没有落地反馈");

        flying[1].Land();
        Check.Equal(1, landings.Count, "后起飞的先落地");
        Check.Equal(Land(2, MergeCommandType.TapEmitter, Emitter, Produced, targets[1]), landings[0].Feedback, "第二枚的落地反馈");
        Check.Equal(Produced, landings[0].ShownPiece, "落地当下落点已显示产物");
        flying[1].Complete();
        Check.Equal(1, landings.Count, "回调落地后播完不重复");
        flying[0].Complete();
        Check.Equal(2, landings.Count, "界面播完时落地也给");
        Check.Equal(Land(1, MergeCommandType.TapEmitter, Emitter, Produced, targets[0]), landings[1].Feedback, "第一枚落在自己的格子");
        Check.True(targets[0] != targets[1], "两枚落点不同");
        board.View.CompleteAll();
        board.Tick(3);
        Check.Equal(2, landings.Count, "之后不再给");

        const int width = 5, center = 12;
        var auto = new Board(Build(width, string.Join(' ', Enumerable.Range(0, width * width)
            .Select(cell => cell == center ? $"{AutoEmitter}N" : "0E"))));
        auto.Tick();
        var spawned = auto.AutoEmits.Single().Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).ToArray();
        for (int i = 0; i < spawned.Length; i++)
        {
            Check.Equal(i, auto.View.Landings.Count, $"自动补位第 {i + 1} 枚落地前");
            auto.View.Pending.Single().Land();
            Check.Equal(Land(1, MergeCommandType.AutoEmit, AutoEmitter, Plain, spawned[i].Target), auto.View.Landings[^1].Feedback,
                $"自动补位第 {i + 1} 枚的落地反馈");
            auto.View.Pending.Single().Complete();
        }
        Check.Equal(8, auto.View.Landings.Count, "自动补位 8 枚各一条");
    }

    /// <summary>
    /// 产物排在删除表现后面、还没起飞时把发射器移走或换位：落地反馈仍是本次操作的原发射器。
    /// 再从新位置点一次用完次数、耗尽换成普通棋子：落地时格上已是耗尽棋子，落地反馈仍是原发射器。
    /// </summary>
    private static void BoardLandingFeedbackKeepsTheEmitterOfTheOperation()
    {
        foreach (var (moveTo, what) in new[] { (7, "移动"), (2, "换位") })
        {
            var board = new Board(Build(4, "20N 5N 7N 7N 7N 7N 0E 0E", emitterDepleted: Plain));
            var landings = board.View.Landings;
            board.Logic.Tap(1);
            board.Logic.Delete();
            var deleting = board.View.Pending.Single();
            board.Logic.Tap(0);
            board.Logic.Tap(0);
            Check.True(board.Logic.Drag(0, moveTo), $"{what}：起飞前把发射器拖走");
            deleting.Complete();
            board.View.CompleteAll();
            Check.Equal(1, landings.Count, $"{what}：产物落地");
            Check.Equal(Land(2, MergeCommandType.TapEmitter, Emitter, Produced, 1), landings[0].Feedback, $"{what}：仍是原发射器与产物");

            board.Logic.Tap(moveTo);
            board.Logic.Tap(moveTo);
            Check.True(board.Session.Committed.Last().Events.Any(item => item.Kind == MergeEventKind.EmitterDepleted), $"{what}：耗尽");
            board.View.CompleteAll();
            Check.Equal(Plain, board.Session.State.Cells[moveTo], $"{what}：发射器已换成耗尽棋子");
            Check.Equal(2, landings.Count, $"{what}：耗尽这次照常落地");
            Check.Equal((Emitter, Produced), (landings[1].Feedback.EmitterId, landings[1].Feedback.Piece), $"{what}：耗尽这次仍是原发射器");
        }
    }

    /// <summary>合成（含合成出 2 必掉的带气泡体力）、GM 生成、入包、背包取出都没有落地反馈。</summary>
    private static void BoardLandingFeedbackOnlyForEmitterProducts()
    {
        var board = new Board(Build(4, "1N 1N 0E 0E 5N 0E 0E 0E"));
        Check.True(board.Logic.Drag(0, 1), "合成被接受");
        Check.True(board.Session.Committed.Last().Events.Any(item => item.Kind == MergeEventKind.PieceSpawned), "合成出 2 有额外掉落");
        board.View.CompleteAll();
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(2, Emitter, 0), out var put) && put == MergeRejection.None, "GM 生成");
        board.View.CompleteAll();
        Check.True(board.Logic.StoreToBag(4), "入包");
        board.Logic.TakeFromBag(0);
        Check.Equal(MergeCommandType.TakeFromBag, board.Session.Committed.Last().Command.Kind, "背包取出");
        board.View.CompleteAll();
        Check.Equal(0, board.View.Landings.Count, "合成掉落、GM 生成、入包、取出都没有落地反馈");
    }

    /// <summary>
    /// 产物在飞时跳到终态（切后台、关页）或快照恢复：不给落地反馈，迟到的落地回调与之后的刷新、计时、播完也不补。
    /// 表现出错（兜底直接落地）不给。之后再点发射器照常落地一次。
    /// </summary>
    private static void BoardLandingFeedbackNeverAfterSkipFaultOrLateCallbacks()
    {
        foreach (var mode in new[] { "跳到终态", "快照恢复", "表现出错" })
        {
            var board = new Board(Build(3, "20N 0E 0E 0E 0E 0E"));
            var landings = board.View.Landings;
            board.Logic.Tap(0);
            board.Logic.Tap(0);
            var flying = board.View.Pending.Single();
            switch (mode)
            {
                case "跳到终态":
                    board.Logic.SkipToLatest();
                    board.Logic.Refresh();
                    break;
                case "快照恢复":
                    board.Session.Restore(board.Session.Game);
                    break;
                default:
                    flying.Complete(faulted: true);
                    break;
            }
            flying.Land();
            if (!flying.Completed)
                flying.Complete();
            board.View.CompleteAll();
            board.Tick(3);
            board.Logic.Refresh();
            Check.Equal(0, landings.Count, $"{mode}：没有落地反馈，迟到的回调也不补");
            Check.Equal(Produced, board.Session.State.Cells[board.Session.Committed.Last().Events
                .Single(item => item.Kind == MergeEventKind.PieceSpawned).Target], $"{mode}：产物照常在落点");

            // 恢复后选中清空，第一下只选中。
            int before = board.Session.Committed.Count;
            board.Logic.Tap(0);
            if (board.Session.Committed.Count == before)
                board.Logic.Tap(0);
            Check.Equal(before + 1, board.Session.Committed.Count, $"{mode}：再点发射器被接受");
            board.View.CompleteAll();
            Check.Equal(1, landings.Count, $"{mode}：之后再点发射器照常落地一次");
            Check.Equal((Emitter, Produced), (landings[0].Feedback.EmitterId, landings[0].Feedback.Piece), $"{mode}：之后的落地反馈");
        }
    }

    /// <summary>
    /// 正式特殊落地配置（客户端导出 tbboardlandingfeedbackconfig.json）逐条对照正式规则：77 组，档位 1、2、3 各 42、33、2 组；
    /// 每组的发射器是发射器、产物在它的掉落袋里，组合不重复。票里点名的 404→302、804→702（1 档）、405→303（2 档）、
    /// 609→505 与 609→506（3 档）都在；404→301 是 404 掉落袋里的产物但不在配置里（未命中）。
    /// </summary>
    private static void BoardLandingFeedbackPairsMatchTheDropBags()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "../../../../GameUnity/Configs/Json/tbboardlandingfeedbackconfig.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var pairs = json.RootElement.EnumerateArray().Select(row => (Emitter: row.GetProperty("EmitterId").GetInt32(),
            Piece: row.GetProperty("PieceId").GetInt32(), Tier: row.GetProperty("Tier").GetInt32())).ToArray();
        var rules = Fixture.FormalRules;
        Check.Equal(77, pairs.Length, "77 组");
        Check.Sequence([42, 33, 2], new[] { 1, 2, 3 }.Select(tier => pairs.Count(pair => pair.Tier == tier)), "各档组数");
        Check.Equal(pairs.Length, pairs.Select(pair => (pair.Emitter, pair.Piece)).Distinct().Count(), "组合不重复");
        foreach (var (emitter, piece, tier) in pairs)
        {
            Check.True(rules.Pieces.TryGetValue(emitter, out var source) && source.Kind == PieceKind.Emitter, $"{emitter}→{piece}：发射器");
            Check.True(source.Emitter.DropBag.Any(entry => entry.PieceId == piece), $"{emitter}→{piece}（{tier} 档）：产物在掉落袋里");
        }
        int TierOf(int emitter, int piece) => pairs.FirstOrDefault(pair => pair.Emitter == emitter && pair.Piece == piece).Tier;
        Check.Sequence([1, 1, 2, 3, 3], new[] { (404, 302), (804, 702), (405, 303), (609, 505), (609, 506) }
            .Select(pair => TierOf(pair.Item1, pair.Item2)), "点名组合的档位");
        Check.True(rules.Pieces[804].Emitter.Mode == EmitMode.Auto, "804 是自动发射器");
        Check.True(rules.Pieces[404].Emitter.DropBag.Any(entry => entry.PieceId == 301), "301 在 404 的掉落袋里");
        Check.Equal(0, TierOf(404, 301), "404→301 未命中");
    }
}
