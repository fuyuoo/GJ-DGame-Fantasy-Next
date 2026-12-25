using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// spec #588「规则」的固定用例：攒星、领取应援礼盒、拒绝、GM 加星。受控配置，与正式数值无关。
/// 棋子表：链 1–4 各 4 级产品，ID 是“链 × 10 + 等级”（11–14、21–24、31–34、41–44）；发射器 51 掉 21、22、31（链 2、3），
/// 61 掉 41（链 4）；道具 71、72、73。
/// 应援默认：第 1 天解锁，首盒 2 星、之后 3 星；首盒 2 件；固定道具 71、72，之后三种权重都是 1；后续 3 件、都是 1 级；
/// 每天不限，没有“必须有缺件”。
/// 有多种可能的抽取，预期由用例写明候选清单，用公开的随机流按 spec 的次序抽出来（<see cref="Later"/>），不调用被测规则。
/// </summary>
internal static class AssistCases
{
    private const int Seed = 7;
    private const int Never = 99;

    public static FixedCase[] Run() => [Stars(), FirstBox(), Chains(), LaterBox(), Placement(), Rejected(), Gm()];

    /// <summary>
    /// 第 2 天解锁：第 1 天交的单不加星；第 2 天 1、2 颗，满了不再加；领首盒后目标从 2 变 3，星数清零再从头攒；
    /// 换天保留星数和已领盒数、清零当天已领。存读档往返一致；星数越界、盒数越界、解锁前有星的存档被拒绝。
    /// </summary>
    private static FixedCase Stars()
    {
        var need = new[] { 11 };
        var script = new Script(Rules("11N 11N 11N 11N 11N 11N 61N 0E 0E 0E", [[need], [need, need, need, need], [need], [need]],
            Settings(unlockDay: 2)));
        script.Deliver(101);
        script.Submit(MergeCommand.ClaimDayReward());
        foreach (int order in new[] { 201, 202, 203 })
            script.Deliver(order);
        script.Claim();
        script.Deliver(204);
        script.RoundTrip();
        script.Submit(MergeCommand.ClaimDayReward());
        script.RoundTrip();
        script.Deliver(301);

        var saved = script.Game.SaveState();
        string Bad(SavedField field, int value) => Restored(script.Game.Rules, Changed(saved, script.Game.State, field, value));
        script.Note($"stars 3 {Bad(SavedField.AssistStars, 3)}, 4 {Bad(SavedField.AssistStars, 4)}, -1 {Bad(SavedField.AssistStars, -1)}");
        script.Note($"boxes 2 {Bad(SavedField.AssistBoxes, 2)}, -1 {Bad(SavedField.AssistBoxes, -1)}; " +
            $"today 1 {Bad(SavedField.AssistBoxesToday, 1)}, 2 {Bad(SavedField.AssistBoxesToday, 2)}");
        var early = new Script(Rules("11N", [[need], [need]], Settings(unlockDay: 2))).Game;
        script.Note($"star before unlock {Restored(early.Rules, Changed(early.SaveState(), early.State, SavedField.AssistStars, 1))}");
        return script.Case("assist-stars",
            "None day1 stars 0/2 boxes 0 today 0",
            "None day2 stars 0/2 boxes 0 today 0",
            "None day2 stars 1/2 boxes 0 today 0 Star 1/2",
            "None day2 stars 2/2 boxes 0 today 0 Star 2/2",
            "None day2 stars 2/2 boxes 0 today 0",
            "None day2 stars 0/3 boxes 1 today 1 box 1 gifts[71>0,41>1,41>2] depot[]",
            "None day2 stars 1/3 boxes 1 today 1 Star 1/3",
            "roundtrip same",
            "None day3 stars 1/3 boxes 1 today 0",
            "roundtrip same",
            "None day3 stars 2/3 boxes 1 today 0 Star 2/3",
            "stars 3 restored, 4 rejected, -1 rejected",
            "boxes 2 restored, -1 rejected; today 1 restored, 2 rejected",
            "star before unlock rejected");
    }

    /// <summary>
    /// 首盒只发一级材料，道具固定排最前：
    /// 缺 12、11、22 时，11 本身就是缺件不发，只剩链 2 的 21；换一份固定道具表，首盒跟着换；
    /// 只缺 11 时取不到，改用发射器 61 的链（41）；缺 12、13、22 时候选是 11、11、21，同链的两个缺件各算一份。
    /// </summary>
    private static FixedCase FirstBox()
    {
        var wanted = new Script(Rules("61N 0E 0E 0E", [[[12], [11, 22]]]));
        wanted.Ready(boxes: 0, stars: 2);
        wanted.Claim();
        var otherTool = new Script(Rules("61N 0E 0E 0E", [[[12], [11, 22]]], Settings(fixedTools: [73])));
        otherTool.Ready(boxes: 0, stars: 2);
        otherTool.Claim();
        var emitter = new Script(Rules("61N 0E 0E 0E", [[[11]]]));
        emitter.Ready(boxes: 0, stars: 2);
        emitter.Claim();
        var repeated = new Script(Rules("61N 0E 0E 0E 0E 0E 0E 0E 0E 0E", [[[12], [13, 22]]], Settings(firstCount: 8)));
        repeated.Ready(boxes: 0, stars: 2);
        repeated.Claim();
        var random = MergeRandom.ForCommand(Seed, 1);
        int[] pool = [11, 11, 21];
        var drawn = Enumerable.Range(0, 8).Select(_ => pool[random.Next(3)]).ToArray();
        return wanted.Case("assist-first-box", [otherTool, emitter, repeated],
            "None day1 stars 0/3 boxes 1 today 1 box 1 gifts[71>1,21>2,21>3] depot[]",
            "None day1 stars 0/3 boxes 1 today 1 box 1 gifts[73>1,21>2,21>3] depot[]",
            "None day1 stars 0/3 boxes 1 today 1 box 1 gifts[71>1,41>2,41>3] depot[]",
            $"None day1 stars 0/3 boxes 1 today 1 box 1 gifts[{Gifts([71, .. drawn], 1)}] depot[]");
    }

    /// <summary>
    /// 没有缺件时从发射器取链：两台 51（各给链 2、3，21 和 22 同链只算一次）和一台 61（链 4）的候选是 2、3、2、3、4；
    /// 只有一台 51 时是 2、3、4。气泡里的 61 不算。
    /// </summary>
    private static FixedCase Chains()
    {
        Script Play(string emitters)
        {
            var script = new Script(Rules($"11N {emitters} 0E 0E 0E 0E 0E 0E 0E 0E 0E", [[[11]]], Settings(counts: [new(8, 1)])));
            script.Ready(boxes: 1, stars: 3);
            script.Claim();
            return script;
        }
        string Line(int[] chains) => "None day1 stars 0/3 boxes 2 today 1 box 2 " +
            $"gifts[{Gifts([72, .. Later([new(8, 1)], [new(1, 1)], [], chains)], 5)}] depot[]";
        return Play("51N 51N 61N 61B").Case("assist-chains", Play("51N 0E 61N 61B"),
            Line([2, 3, 2, 3, 4]),
            "None day1 stars 0/3 boxes 2 today 1 box 2 " +
            $"gifts[72>2,{Gifts(Later([new(8, 1)], [new(1, 1)], [], [2, 3, 4]), 5)}] depot[]");
    }

    /// <summary>
    /// 后续礼盒，缺 12（链 1、2 级）和 24（链 2、4 级），棋盘上的 61 不参与：
    /// 件数恒 2、等级恒 2 时两条链都够等级；件数权重 1:2（1 件或 3 件）、等级权重 1:3（1 级或 3 级）时，3 级只能取链 2。
    /// 只缺 12、等级恒 3 时没有够等级的缺件，从全部缺件的链里取，仍发 3 级（13）。
    /// 第二盒道具固定 72；第三盒起按权重：只有 73 有权重时是 73，只有 71 有权重时是 71。
    /// </summary>
    private static FixedCase LaterBox()
    {
        (int Chain, int Level)[] missing = [(1, 2), (2, 4)];
        Script Play(int[][] needs, int boxes, MergeAssistSettings settings)
        {
            var script = new Script(Rules("61N 0E 0E 0E 0E 0E", [needs], settings));
            script.Ready(boxes, stars: 3);
            script.Claim();
            return script;
        }
        int[][] both = [[12], [24]];
        WeightedValue[] twoCounts = [new(2, 1)], twoLevels = [new(2, 1)];
        WeightedValue[] mixedCounts = [new(1, 1), new(3, 2)], mixedLevels = [new(1, 1), new(3, 3)];
        string Line(int box, int tool, int[] gifts) =>
            $"None day1 stars 0/3 boxes {box} today 1 box {box} gifts[{Gifts([tool, .. gifts], 1)}] depot[]";
        return Play(both, 1, Settings(counts: twoCounts, levels: twoLevels)).Case("assist-later-box",
            [
                Play(both, 1, Settings(counts: mixedCounts, levels: mixedLevels)),
                Play([[12]], 1, Settings(counts: twoCounts, levels: [new(3, 1)])),
                Play(both, 2, Settings(counts: twoCounts, levels: twoLevels, toolWeights: [new(71, 0), new(72, 0), new(73, 5)])),
                Play(both, 2, Settings(counts: twoCounts, levels: twoLevels, toolWeights: [new(71, 2), new(72, 0), new(73, 0)]))
            ],
            Line(2, 72, Later(twoCounts, twoLevels, missing, [1, 2])),
            Line(2, 72, Later(mixedCounts, mixedLevels, missing, [1, 2])),
            Line(2, 72, [13, 13]),
            Line(3, 73, Later(twoCounts, twoLevels, missing, [1, 2])),
            Line(3, 71, Later(twoCounts, twoLevels, missing, [1, 2])));
    }

    /// <summary>
    /// 发放次序，缺 12、22、32，仓里原有一件 44，格子行优先放：“必须有缺件”之前道具最先发、入仓按顺序；从那天起道具最后发、
    /// 入仓倒序（仓从末尾取，先发的先取到）；那天起的首盒仍是道具最先、按顺序。各看满盘、剩 2 格、空格充足三种。
    /// </summary>
    private static FixedCase Placement()
    {
        int[][] needs = [[12], [22], [32]];
        Script Play(int empty, int boxes, int needMissingFrom)
        {
            string board = string.Join(" ", Enumerable.Range(0, 8).Select(cell => cell % 2 == 1 && cell / 2 < empty ? "0E" : "44N"));
            var script = new Script(Rules(board, [needs], Settings(needMissingFrom: needMissingFrom, firstCount: 3)));
            script.Store(44);
            script.Ready(boxes, boxes == 0 ? 2 : 3);
            script.Claim();
            return script;
        }
        // 第 2 条指令是领取。后续礼盒先抽件数和逐件等级，首盒只抽棋子。
        int[] later = Later([new(3, 1)], [new(1, 1)], [(1, 2), (2, 2), (3, 2)], [1, 2, 3], sequence: 2);
        var random = MergeRandom.ForCommand(Seed, 2);
        int[] pool = [11, 21, 31];
        int[] first = [71, .. Enumerable.Range(0, 3).Select(_ => pool[random.Next(3)])];
        string Line(int[] gifts, int empty, int box, bool reversed)
        {
            var stored = gifts.Skip(empty);
            var depot = new[] { 44 }.Concat(reversed ? stored.Reverse() : stored);
            var placed = gifts.Select((gift, index) => $"{gift}>{(index < empty ? $"{index * 2 + 1}" : "depot")}");
            return $"None day1 stars 0/3 boxes {box} today 1 box {box} gifts[{string.Join(",", placed)}] depot[{string.Join(",", depot)}]";
        }
        int[] spaces = [0, 2, 4];
        var lines = new List<string>();
        var plays = new List<Script>();
        foreach (var (boxes, from, gifts, reversed) in new[]
                 {
                     (1, Never, (int[])[72, .. later], false), (1, 1, (int[])[.. later, 72], true), (0, 1, first, false)
                 })
        {
            foreach (int empty in spaces)
            {
                plays.Add(Play(empty, boxes, from));
                lines.Add(Line(gifts, empty, boxes + 1, reversed));
            }
        }
        return plays[0].Case("assist-placement", [.. plays.Skip(1)], [.. lines]);
    }

    /// <summary>
    /// 四类拒绝，星数和其余状态都不变，查询 <see cref="MergeAssist.CheckClaim"/> 与指令给出同一个原因：
    /// 未解锁；已全部完成；达到当日上限（星数不够时也先报上限，上限改成 2 就能领）；差一颗星；
    /// 没有可发的内容——首盒的缺件都是一级且没有发射器、发射器的一级也是缺件；后续没有缺件也没有发射器；从“必须有缺件”那天起有发射器也不行。
    /// </summary>
    private static FixedCase Rejected()
    {
        Script Play(string board, int[][] needs, int boxes, int stars, MergeAssistSettings? settings = null, int today = 0)
        {
            var script = new Script(Rules(board, [needs, [[11]]], settings));
            script.Ready(boxes, stars, today);
            script.Claim();
            return script;
        }
        var locked = new Script(Rules("61N 0E", [[[12]], [[12]]], Settings(unlockDay: 2)));
        locked.Claim();
        var completed = new Script(Rules("11N 61N 0E 0E 0E", [[[11]]]));
        completed.Setup(OpeningTime, MergeCommand.DeliverOrder(101), 1);
        completed.Ready(boxes: 1, stars: 3);
        completed.Setup(OpeningTime, MergeCommand.ClaimDayReward(), 1);
        completed.Claim();
        const string open = "61N 0E 0E 0E 0E";
        return locked.Case("assist-rejected",
            [
                completed,
                Play(open, [[12]], boxes: 1, stars: 3, Settings(limits: [new(1, 1)]), today: 1),
                Play(open, [[12]], boxes: 1, stars: 2, Settings(limits: [new(1, 1)]), today: 1),
                Play(open, [[12]], boxes: 1, stars: 3, Settings(limits: [new(1, 2), new(2, 1)]), today: 1),
                Play(open, [[12]], boxes: 0, stars: 1),
                Play(open, [[12]], boxes: 1, stars: 2),
                Play("0E 0E 0E", [[11]], boxes: 0, stars: 2),
                Play(open, [[11, 41]], boxes: 0, stars: 2),
                Play("11N 0E 0E 0E", [[11]], boxes: 1, stars: 3),
                Play("11N 61N 0E 0E", [[11]], boxes: 1, stars: 3, Settings(needMissingFrom: 1))
            ],
            "AssistLocked day1 stars 0/2 boxes 0 today 0 unchanged",
            "AssistLocked day1 stars 3/3 boxes 1 today 0 unchanged",
            "AssistDayLimitReached day1 stars 3/3 boxes 1 today 1 unchanged",
            "AssistDayLimitReached day1 stars 2/3 boxes 1 today 1 unchanged",
            "None day1 stars 0/3 boxes 2 today 2 box 2 gifts[72>1,11>2,11>3,11>4] depot[]",
            "NotEnoughStars day1 stars 1/2 boxes 0 today 0 unchanged",
            "NotEnoughStars day1 stars 2/3 boxes 1 today 0 unchanged",
            "AssistNothingToGive day1 stars 2/2 boxes 0 today 0 unchanged",
            "AssistNothingToGive day1 stars 2/2 boxes 0 today 0 unchanged",
            "AssistNothingToGive day1 stars 3/3 boxes 1 today 0 unchanged",
            "AssistNothingToGive day1 stars 3/3 boxes 1 today 0 unchanged");
    }

    /// <summary>GM 加星：宿主不接受时拒绝；加到目标为止；颗数小于 1、已满、未解锁时拒绝。</summary>
    private static FixedCase Gm()
    {
        var script = new Script(Rules("0E", [[[11]]]));
        script.Submit(MergeCommand.GmAddAssistStars(1));
        foreach (int count in new[] { 0, -1, 1, 5, 1 })
            script.Submit(MergeCommand.GmAddAssistStars(count), gm: true);
        var later = new Script(Rules("0E", [[[11]]]));
        later.Ready(boxes: 1, stars: 0);
        later.Submit(MergeCommand.GmAddAssistStars(int.MaxValue), gm: true);
        var locked = new Script(Rules("0E", [[[11]], [[11]]], Settings(unlockDay: 2)));
        locked.Submit(MergeCommand.GmAddAssistStars(1), gm: true);
        return script.Case("assist-gm", [later, locked],
            "GmNotAllowed day1 stars 0/2 boxes 0 today 0",
            "GmInvalid day1 stars 0/2 boxes 0 today 0",
            "GmInvalid day1 stars 0/2 boxes 0 today 0",
            "None day1 stars 1/2 boxes 0 today 0 Star 1/2",
            "None day1 stars 2/2 boxes 0 today 0 Star 2/2",
            "GmInvalid day1 stars 2/2 boxes 0 today 0",
            "None day1 stars 3/3 boxes 1 today 0 Star 3/3",
            "AssistLocked day1 stars 0/2 boxes 0 today 0");
    }

    /// <summary>
    /// 后续材料的预期：按“件数一次，再逐件抽等级、抽链”的次序从第 <paramref name="sequence"/> 条指令的随机流取数。
    /// <paramref name="missing"/> 是缺件的链和等级，<paramref name="chains"/> 是全部候选链，都由用例写明。
    /// </summary>
    private static int[] Later(WeightedValue[] counts, WeightedValue[] levels, (int Chain, int Level)[] missing, int[] chains,
        long sequence = 1)
    {
        var random = MergeRandom.ForCommand(Seed, sequence);
        // 每个数值按权重重复排开，取第 n 个。
        int Draw(WeightedValue[] values)
        {
            var spread = values.SelectMany(value => Enumerable.Repeat(value.Value, value.Weight)).ToArray();
            return spread[random.Next(spread.Length)];
        }
        var gifts = new int[Draw(counts)];
        for (int i = 0; i < gifts.Length; i++)
        {
            int level = Draw(levels);
            var enough = missing.Where(item => item.Level >= level).Select(item => item.Chain).ToArray();
            var from = enough.Length > 0 ? enough : chains;
            gifts[i] = from[random.Next(from.Length)] * 10 + level;
        }
        return gifts;
    }

    /// <summary>从格 <paramref name="cell"/> 起依次放在连续的空格里。</summary>
    private static string Gifts(int[] gifts, int cell) => string.Join(",", gifts.Select((gift, index) => $"{gift}>{cell + index}"));

    private static MergeAssistSettings Settings(int unlockDay = 1, int firstCount = 2, int[]? fixedTools = null,
        WeightedPiece[]? toolWeights = null, WeightedValue[]? counts = null, WeightedValue[]? levels = null,
        DayLimit[]? limits = null, int needMissingFrom = Never) =>
        Assist(unlockDay: unlockDay, firstTarget: 2, laterTarget: 3, firstMaterialCount: firstCount,
            fixedTools: fixedTools ?? [71, 72], toolWeights: toolWeights ?? [new(71, 1), new(72, 1), new(73, 1)],
            laterCounts: counts ?? [new(3, 1)], laterLevels: levels ?? [new(1, 1)], dayClaimLimits: limits ?? [],
            needMissingFromDay: needMissingFrom);

    /// <param name="cells">一行格子。</param>
    /// <param name="days">每天每张订单要的棋子，每种一件；订单 ID 是“天 × 100 + 第几张”。</param>
    private static MergeRules Rules(string cells, int[][][] days, MergeAssistSettings? assist = null)
    {
        var initial = InitialCells(cells.Split(' ').Length, cells);
        MergePiece Piece(int id, PieceKind kind = PieceKind.Product, int result = 0, int[]? drops = null) =>
            new(id: id, kind: kind, resourceType: null, level: id % 10, chainId: id / 10, mergeResultId: result, resourceValue: 0,
                bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [],
                emitter: drops == null ? null : new MergeEmitterRule(mode: EmitMode.Manual,
                    dropBag: drops.Select(drop => new PieceCount(drop, 1)).ToArray(), usesPerLayer: 1, layers: 1, chargeSeconds: 60,
                    skipChargeFactor: 0, depletedPieceId: 0));
        // 道具自成一链：ID 71、72、73 的链取 ID 本身。
        MergePiece Tool(int id) => new(id: id, kind: PieceKind.Tool, resourceType: null, level: 1, chainId: id, mergeResultId: 0,
            resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0, shopDiamondPrice: 0,
            afterMergeDrops: [], emitter: null);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, initial.Length, 1, "assist-case", "v1", Seed)],
            Settings = CaseFixture.Settings(),
            Pieces =
            [
                .. from chain in Enumerable.Range(1, 4)
                from level in Enumerable.Range(1, 4)
                select Piece(chain * 10 + level, result: level < 4 ? chain * 10 + level + 1 : 0),
                Piece(51, PieceKind.Emitter, drops: [21, 22, 31]), Piece(61, PieceKind.Emitter, drops: [41]),
                Tool(71), Tool(72), Tool(73)
            ],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = days.SelectMany((orders, day) => orders.Select((needs, index) => new MergeOrder((day + 1) * 100 + index + 1,
                needs.Select(piece => new PieceCount(piece, 1)).ToArray(), []))).ToArray(),
            Days = days.Select((orders, day) => new MergeDay(day + 1, [],
                orders.Select((_, index) => (day + 1) * 100 + index + 1).ToArray())).ToArray(),
            Schedules = [],
            Shop = Shop(),
            Tools = Tools(),
            Assist = assist ?? Settings()
        });
    }

    private sealed class Script(MergeRules rules) : CaseScript(rules)
    {
        // 与 CaseScript 的序号同步：只经本类提交。
        private long _submitted;

        /// <summary>改存档摆出攒到 <paramref name="stars"/> 颗星、领过 <paramref name="boxes"/> 盒（今天 <paramref name="today"/> 盒）的局面。</summary>
        public void Ready(int boxes, int stars, int today = 0)
        {
            Reload(SavedField.AssistBoxes, boxes);
            Reload(SavedField.AssistBoxesToday, today);
            Reload(SavedField.AssistStars, stars);
        }

        public void Store(int piece) => Apply(MergeCommand.GmStoreReward(piece), gm: true);

        public void Deliver(int order) => Submit(MergeCommand.DeliverOrder(order));

        /// <summary>提交并记一行：结果、应援状态、加星事件。</summary>
        public void Submit(MergeCommand command, bool gm = false)
        {
            var outcome = Apply(command, gm);
            Note(string.Join(" ", outcome.Events.Where(item => item.Kind == MergeEventKind.AssistStarAdded).Select(RuleCases.EventText)
                .Prepend(Status(outcome))));
        }

        /// <summary>
        /// 领取并记一行：结果、应援状态、礼盒内容和临时奖励仓。被拒时核对状态没变；事件说放到某格的，格子上就是它；
        /// 提交前的查询与结果不同、内容与格子对不上时写进这一行。
        /// </summary>
        public void Claim()
        {
            var checkedFirst = MergeAssist.CheckClaim(Game.Rules, Game.State);
            string before = Game.ComputeStateDigest(0);
            var outcome = Apply(MergeCommand.ClaimAssistBox(), gm: false);
            string line = Status(outcome);
            if (checkedFirst != outcome.Rejection)
                line += $" checked {checkedFirst}";
            if (!outcome.Accepted)
            {
                Note($"{line} {(Game.ComputeStateDigest(0) == before && outcome.Events.Length == 0 ? "unchanged" : "changed")}");
                return;
            }
            var gifts = outcome.Events.Skip(1).ToArray();
            bool matches = outcome.Events[0].Kind == MergeEventKind.AssistBoxOpened &&
                gifts.Select((item, index) => item.Kind == MergeEventKind.AssistGiftGiven && item.GiftIndex == index && (item.Target < 0 ||
                    Game.State.Cells[item.Target] == item.Piece && Game.State.States[item.Target] == CellState.Normal)).All(same => same);
            Note($"{line} box {outcome.Events[0].AssistBox} gifts[" +
                string.Join(",", gifts.Select(item => $"{item.Piece}>{(item.Target < 0 ? "depot" : item.Target)}")) +
                $"] depot[{string.Join(",", Game.State.RewardDepot)}]{(matches ? "" : " mismatch")}");
        }

        /// <summary>存档读回后换成读回的一局：存档字节与状态摘要都不变为 same。</summary>
        public void RoundTrip()
        {
            var saved = Game.SaveState();
            string digest = Game.ComputeStateDigest(0);
            Load(saved);
            Note($"roundtrip {(Game.SaveState().SequenceEqual(saved) && Game.ComputeStateDigest(0) == digest ? "same" : "changed")}");
        }

        private MergeOutcome Apply(MergeCommand command, bool gm) =>
            Game.Submit(command, ++_submitted, OpeningTime + _submitted, gm);

        private string Status(MergeOutcome outcome) => $"{outcome.Rejection} {State(Game.State, true)}";

        protected override string State(IMergeQuery state, bool full) => $"day{state.Day} stars {state.AssistStars}/" +
            $"{MergeAssist.Target(Game.Rules, state)} boxes {state.AssistBoxes} today {state.AssistBoxesToday}";
    }
}
