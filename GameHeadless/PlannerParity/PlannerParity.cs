using System.Text.Json;
using DGame.SharedGameplay;

/// <summary>
/// 策划版规则对照：读 <c>export.mjs</c> 导出的数据，用数据里的配置和局面摆出同一局，执行同一条操作，逐项比对。
/// 用法与数据格式见 README「策划版规则对照」。
/// </summary>
/// <param name="Assist">应援参数；导出应援之前的数据没有，这时应援不解锁、不比对。</param>
internal sealed record PlannerParity(int Width, PlannerSettings Settings, PlannerInitial[] Initial, PlannerPiece[] Pieces,
    PlannerDay[] Days, PlannerRandom[] Random, PlannerScene[] Scenes, PlannerAssist? Assist = null)
{
    /// <summary>随用例提交的数据，直接读源码目录里的文件：改数据不用重新编译。</summary>
    public static PlannerParity Load(string file)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "../../../PlannerParity", file);
        return JsonSerializer.Deserialize<PlannerParity>(File.ReadAllText(path), new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
        })!;
    }

    /// <summary>同一种子和序号下策划版与共享核心的随机数，从第一个不同的数报起。</summary>
    public string RandomDifference(PlannerRandom random)
    {
        var stream = MergeRandom.ForCommand(random.Seed, random.Sequence);
        for (int i = 0; i < random.Values.Length; i++)
        {
            int value = stream.Next(random.Bound);
            if (value != random.Values[i])
                return $"第 {i + 1} 个数 策划版 {random.Values[i]} 工程 {value}";
        }
        return "";
    }

    /// <summary>一个局面里与策划版不同的全部项，格子写成 (列,行)，从 0 起；空为一致。</summary>
    /// <param name="command">把操作换成指令。</param>
    /// <param name="compareEvents">比对这种操作的事件，不同时调用第三个参数；为 null 时不比事件。</param>
    /// <param name="rejection">把策划版的拒绝提示换成拒绝原因；为 null 时只比是否拒绝。</param>
    /// <param name="plan">道具的预览查询，在执行前调用，与执行结果比对；不是道具时为 null。</param>
    public IReadOnlyList<string> Differences(PlannerScene scene, Func<JsonElement, MergeCommand> command,
        Action<JsonElement[], MergeEvent[], Action<string>>? compareEvents = null, Func<string, MergeRejection>? rejection = null,
        Func<MergeGame, MergeCommand, MergeToolPlan>? plan = null)
    {
        var differences = new List<string>();
        MergeGame game;
        try
        {
            game = Open(scene);
        }
        catch (Exception error) when (error is MergeRulesException or InvalidDataException or FormatException or InvalidOperationException)
        {
            return [$"操作前的局面摆不出来：{error.Message}"];
        }

        Compare("操作前", scene.Before, game, differences);
        var submitted = command(scene.Operation);
        var planned = plan?.Invoke(game, submitted);
        var outcome = game.Submit(submitted, scene.Sequence, scene.Time);
        if (planned != null && ToolCases.PlanDifference(game.Rules, planned, outcome) is { Length: > 0 } previewed)
            differences.Add(previewed);
        if (outcome.Accepted != scene.Accepted)
            differences.Add($"结果 策划版 {(scene.Accepted ? "通过" : "拒绝")} 工程 {outcome.Rejection}");
        else if (rejection != null && scene.Reason != null && outcome.Rejection != rejection(scene.Reason))
            differences.Add($"拒绝原因 策划版 {scene.Reason} 工程 {outcome.Rejection}");
        else
            compareEvents?.Invoke(scene.Events, outcome.Events, differences.Add);
        Compare("操作后", scene.After, game, differences);
        return differences;
    }

    /// <summary>格子下标写成 (列,行)；-1 为不在棋盘上。</summary>
    public string Cell(int cell) => cell < 0 ? "盘外" : $"({cell % Width},{cell / Width})";

    private void Compare(string when, PlannerState expected, MergeGame game, List<string> differences)
    {
        var (rules, state) = (game.Rules, game.State);
        void Check(string item, string wanted, string got)
        {
            if (wanted != got)
                differences.Add($"{when} {item} 策划版 {wanted} 工程 {got}");
        }
        string List<T>(IEnumerable<T> items) => $"[{string.Join(",", items)}]";

        var board = expected.Tokens;
        for (int cell = 0; cell < state.Cells.Count; cell++)
            Check($"格 {Cell(cell)}", board[cell], $"{state.Cells[cell]}{CaseFixture.StateLetters[(int)state.States[cell]]}");
        Check("背包", List(expected.Bag), List(state.Backpack));
        Check("临时奖励仓", List(expected.Depot), List(state.RewardDepot));
        Check("经营日", $"{expected.Day}", $"{state.Day}");
        Check("体力", $"{expected.Stamina}", $"{state.Stamina}");
        Check("金币", $"{expected.Gold}", $"{state.Gold}");
        Check("钻石", $"{expected.Diamond}", $"{state.Diamond}");
        Check("已触发派对的等级", List(expected.Extra?.PartyLevels ?? []), List(state.PartyLevels));

        var orderIds = rules.Days[state.Day - 1].OrderIds;
        var active = MergeOrders.Active(rules, state);
        Check("当天订单", List(expected.Orders.Select(order => order.Id)), List(orderIds));
        for (int i = 0; i < Math.Min(orderIds.Count, expected.Orders.Length); i++)
        {
            var order = expected.Orders[i];
            Check($"订单 {order.Id}", $"{order.State}", state.OrderDone[i] ? "done" : active.Contains(i) ? "active" : "waiting");
            Check($"订单 {order.Id} 需求", List(order.Need.Select(need => $"{need[0]}x{need[1]}")),
                List(MergeOrders.Needs(rules, state, orderIds[i]).Select(need => $"{need.PieceId}x{need.Count}")));
            Check($"订单 {order.Id} 金币", $"{order.Gold}", $"{MergeOrders.Gold(rules, state, orderIds[i])}");
        }
        var reserved = MergeOrders.Reserve(rules, state);
        Check("保留的格子", List(expected.Reserve.Cells.Select(Cell)), List(reserved.Cells.Select(Cell)));
        Check("保留的背包格", List(expected.Reserve.Bag), List(reserved.BackpackSlots));
        Check("缺件", List(expected.Reserve.Missing.Select(item => $"{item[0]}#{item[1]}")),
            List(reserved.Missing.Select(item => $"{item.PieceId}#{item.OrderId}")));
        if (expected.Assist is { } assist)
        {
            Check("应援星数", $"{assist.Stars}/{assist.Target}", $"{state.AssistStars}/{MergeAssist.Target(rules, state)}");
            Check("应援已领", $"{assist.Boxes} 盒，今天 {assist.Today}", $"{state.AssistBoxes} 盒，今天 {state.AssistBoxesToday}");
        }
    }

    /// <summary>
    /// 摆出操作前的局面：棋盘作为初始棋盘开局，背包和临时奖励仓用 GM 指令经一个普通格或空格放进去，经营日、订单和应援进度改存档。
    /// </summary>
    private MergeGame Open(PlannerScene scene)
    {
        var before = scene.Before;
        var cells = CaseFixture.InitialCells(Width, string.Join(' ', before.Board));
        // 放背包棋子用的格子先空着，最后再放回它自己的棋子。
        int free = Array.FindIndex(cells, cell => cell.State is CellState.Empty or CellState.Normal);
        var kept = cells[free];
        var rules = Rules(scene, cells.Select((cell, index) => new MergeInitialCell(cell.Id, cell.X, cell.Y,
            index == free ? 0 : cell.PieceId, index == free ? CellState.Empty : cell.State, Initial[index].UnlockDay,
            Rewards(Initial[index].Rewards))).ToArray());
        var game = MergeGame.Create(rules, scene.Time);
        void Put(MergeCommand command)
        {
            var rejection = game.Submit(command, 0, scene.Time, allowGm: true).Rejection;
            if (rejection != MergeRejection.None)
                throw new InvalidOperationException($"{command.Kind} {command.A} {command.B} 被拒绝 {rejection}");
        }
        foreach (int piece in before.Bag)
        {
            Put(MergeCommand.GmPutPiece(free, piece, 0));
            Put(MergeCommand.StoreToBag(free));
        }
        foreach (int piece in before.Depot)
            Put(MergeCommand.GmStoreReward(piece));
        if (kept.PieceId != 0)
            Put(MergeCommand.GmPutPiece(free, kept.PieceId, 0));

        // 可变需求单定下的棋子就是数据里的第一项需求。
        var orders = before.Orders.Select(order =>
            (order.State == PlannerOrderState.done, rules.Orders[order.Id].FirstNeedChoices.Count == 0 ? 0 : order.Need[0][0])).ToArray();
        var saved = game.SaveState();
        if (before.Assist is { } assist)
        {
            foreach (var (field, value) in new[] { (SavedField.AssistStars, assist.Stars), (SavedField.AssistBoxes, assist.Boxes),
                         (SavedField.AssistBoxesToday, assist.Today) })
                saved = CaseFixture.Changed(saved, game.State, field, value);
        }
        saved = CaseFixture.WithOrders(saved, game.State, before.Day, orders);
        return MergeGame.Restore(rules, CaseFixture.WithPartyLevels(saved, game.State, before.Extra?.PartyLevels ?? []));
    }

    private MergeRules Rules(PlannerScene scene, MergeInitialCell[] initial)
    {
        var days = scene.Days ?? Days;
        var before = scene.Before;
        var party = scene.Plan.Party ?? new PlannerParty(CaseFixture.PartyLockedDay, 7, 3);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, Width, initial.Length / Width, "planner-parity", "v1", scene.Seed)],
            Settings = CaseFixture.Settings(staminaMax: Settings.StaminaMax, staminaRecoverSeconds: Settings.StaminaRecoverSeconds,
                emitterStaminaCost: Settings.EmitterStaminaCost, autoEmitterStaminaCost: Settings.AutoEmitterStaminaCost,
                initialStamina: before.Stamina, initialGold: before.Gold, initialDiamond: before.Diamond,
                backpackInitialSlots: Settings.BackpackSlots, backpackMaxSlots: Settings.BackpackSlots,
                activeOrderLimit: scene.Plan.OrderLimit, orderGoldPerLevelOne: scene.Plan.OrderGoldPerLevelOne,
                partyUnlockDay: party.UnlockDay, partyTriggerLevel: party.Trigger, partyTargetLevel: party.Target),
            Pieces = Pieces.Select(piece => new MergePiece(id: piece.Id, kind: piece.Kind, resourceType: piece.Resource?.Type,
                level: piece.Level, chainId: piece.Chain, mergeResultId: piece.Next, resourceValue: piece.Resource?.Value ?? 0,
                bubbleReleasePrice: piece.BubblePrice, disposal: piece.Disposal, sellPrice: piece.SellPrice,
                shopDiamondPrice: piece.ShopPrice,
                afterMergeDrops: piece.Drops.Select(drop => new PieceDrop(drop[0], drop[1], drop[2] == 1)).ToArray(),
                emitter: piece.Emitter is not { } emitter ? null : new MergeEmitterRule(emitter.Mode,
                    Counts(emitter.Bag), emitter.Uses, emitter.Layers, emitter.ChargeSeconds, emitter.SkipFactor, emitter.Spent))).ToArray(),
            CellStates = CaseFixture.CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = days.SelectMany(day => day.Orders).Select(order => new MergeOrder(order.Id, Counts(order.Need),
                Rewards(order.Rewards), order.After, order.FirstNeedChoices)).ToArray(),
            Days = days.Select(day => new MergeDay(day.Day, Rewards(day.Rewards), day.Orders.Select(order => order.Id).ToArray())).ToArray(),
            Schedules = [],
            Shop = CaseFixture.Shop(),
            Tools = scene.Plan.Wind is { } wind ? Tools(wind, scene.Plan.Butterfly) : CaseFixture.Tools(),
            Assist = (scene.Plan.Assist ?? Assist)?.Settings() ?? CaseFixture.Assist()
        });
    }

    /// <summary>
    /// 道具编号是 <c>export.mjs</c> 换成的工程编号。双蝶的件数、参考格和分散，蝶加造型机的评分权重（用 <see cref="CaseFixture.Butterfly"/>
    /// 的默认值），在策划版里都写死在 <c>butterflyPlan</c>，这里照抄。
    /// </summary>
    private static MergeToolSettings Tools(PlannerWind wind, PlannerButterfly? butterfly)
    {
        if (wind.Range[0] != wind.Range[1])
            throw new InvalidDataException($"单风横纵半径不同（{wind.Range[0]}、{wind.Range[1]}），工程的配置只有一个半径");
        return CaseFixture.Tools(stylerPieceId: 1601, magnetPieceId: 1603, windRadius: wind.Range[0],
            twinWindColumns: wind.DualRange[0], twinWindRows: wind.DualRange[1], sweepMaxLevel: wind.MaxLevel,
            valueNumerator: wind.Numerator, valueDenominator: wind.Denominator,
            butterfly: butterfly == null ? null : CaseFixture.Butterfly(pieceId: 1602,
                levelGaps: butterfly.MaxGapByMinLevel.Select(item => new ToolLevelGap(item[0], item[1])).ToArray(),
                twinFills: 3, twinAnchors: [new(1, 3), new(3, 7), new(5, 3)], spreadDistance: 3, spreadWeight: 5));
    }

    private static PieceCount[] Counts(int[][] items) => items.Select(item => new PieceCount(item[0], item[1])).ToArray();

    private static RewardEntry[] Rewards(PlannerReward[] rewards) =>
        rewards.Select(reward => new RewardEntry(reward.Type, reward.Piece, reward.Count)).ToArray();
}

internal sealed record PlannerSettings(int StaminaMax, int StaminaRecoverSeconds, int EmitterStaminaCost, int AutoEmitterStaminaCost,
    int BackpackSlots);

/// <summary>初始棋盘一格的解锁日和奖励遮罩的奖励，按格子下标排列。</summary>
internal sealed record PlannerInitial(int UnlockDay, PlannerReward[] Rewards);

internal sealed record PlannerReward(RewardType Type, int Piece, int Count);

/// <param name="Drops">合成后掉落：棋子、权重、是否气泡。</param>
internal sealed record PlannerPiece(int Id, PieceKind Kind, int Level, int Chain, int Next, PieceDisposal Disposal, int SellPrice,
    int ShopPrice, int BubblePrice, int[][] Drops, PlannerResource? Resource, PlannerEmitter? Emitter);

internal sealed record PlannerResource(RewardType Type, int Value);

/// <param name="Bag">掉落袋：棋子、个数。</param>
internal sealed record PlannerEmitter(EmitMode Mode, int[][] Bag, int Uses, int Layers, int ChargeSeconds, int SkipFactor, int Spent);

internal sealed record PlannerDay(int Day, PlannerReward[] Rewards, PlannerOrder[] Orders);

/// <param name="Need">需求项：棋子、个数。</param>
/// <param name="After">追加单的前置订单，0 为没有。</param>
internal sealed record PlannerOrder(int Id, int[][] Need, int After, int[] FirstNeedChoices, PlannerReward[] Rewards);

/// <summary>应援参数。<paramref name="ToolWeights"/>、件数、等级是“数值、权重”，每日上限是“经营日、上限”。</summary>
/// <param name="NeedMissingFromDay">从哪天起必须有缺件才能领。</param>
internal sealed record PlannerAssist(int UnlockDay, int FirstTarget, int Target, int FirstCount, int[] FirstTools, int[][] ToolWeights,
    int[][] Counts, int[][] Levels, int[][] DayLimits, int NeedMissingFromDay)
{
    public MergeAssistSettings Settings() => new(UnlockDay, FirstTarget, Target, FirstCount, FirstTools,
        ToolWeights.Select(item => new WeightedPiece(item[0], item[1])).ToArray(),
        Counts.Select(item => new WeightedValue(item[0], item[1])).ToArray(),
        Levels.Select(item => new WeightedValue(item[0], item[1])).ToArray(),
        DayLimits.Select(item => new DayLimit(item[0], item[1])).ToArray(), NeedMissingFromDay);
}

internal sealed record PlannerRandom(int Seed, long Sequence, int Bound, int[] Values);

/// <param name="Days">这个局面自己的订单，null 为用数据开头的。</param>
/// <param name="Operation">操作名 type 和它的参数，写法同策划版。</param>
/// <param name="Events">策划版发出的事件，道具已换成工程编号。</param>
/// <param name="Reason">策划版的拒绝提示，通过时没有。</param>
internal sealed record PlannerScene(string Name, int Seed, long Sequence, long Time, PlannerPlan Plan, PlannerState Before,
    JsonElement Operation, bool Accepted, JsonElement[] Events, PlannerState After, PlannerDay[]? Days = null, string? Reason = null);

/// <param name="Assist">这个局面自己的应援参数，null 为用数据开头的。</param>
/// <param name="Wind">造型机的参数，只有用道具的局面才有。</param>
/// <param name="Butterfly">蝴蝶的参数，只有用蝴蝶发夹的局面才有。</param>
/// <param name="Party">null 为这组局面不涉及升级派对，按不开放摆。</param>
internal sealed record PlannerPlan(int OrderLimit, int OrderGoldPerLevelOne, PlannerWind? Wind = null, PlannerButterfly? Butterfly = null,
    PlannerParty? Party = null, PlannerAssist? Assist = null);

/// <param name="MaxGapByMinLevel">目标等级下限、最多跨几级。</param>
internal sealed record PlannerButterfly(int[][] MaxGapByMinLevel);

/// <param name="Range">单风横、纵半径。</param>
/// <param name="DualRange">双风横、纵半径。</param>
internal sealed record PlannerWind(int[] Range, int[] DualRange, int MaxLevel, int Numerator, int Denominator);

internal sealed record PlannerParty(int UnlockDay, int Trigger, int Target);

/// <summary>局面模块的 <c>extra</c> 另外导出的状态。</summary>
internal sealed record PlannerExtra(int[] PartyLevels);

/// <param name="Board">每行一串格子，写法同固定用例：棋子 ID 加状态字母（<see cref="CaseFixture.StateLetters"/>）。</param>
internal sealed record PlannerState(int Day, int Stamina, int Gold, int Diamond, string[] Board, int[] Bag, int[] Depot,
    PlannerOrderView[] Orders, PlannerReserve Reserve, PlannerExtra? Extra = null, PlannerAssistState? Assist = null)
{
    /// <summary>按格子下标排列的格子。</summary>
    public string[] Tokens => string.Join(' ', Board).Split(' ');
}

internal enum PlannerOrderState { done, active, waiting }

internal sealed record PlannerOrderView(int Id, PlannerOrderState State, int[][] Need, int Gold);

/// <param name="Missing">缺件：棋子、订单。</param>
internal sealed record PlannerReserve(int[] Cells, int[] Bag, int[][] Missing);

/// <summary>星数、当前目标、累计已领盒数、当天已领盒数。</summary>
internal sealed record PlannerAssistState(int Stars, int Target, int Boxes, int Today);
