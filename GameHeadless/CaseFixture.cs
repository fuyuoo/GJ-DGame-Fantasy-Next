using System.Buffers.Binary;
using DGame.SharedGameplay;

/// <summary>
/// 固定用例共用的夹具：开局时间、格子写法、标准格子状态表、存档读回和逐步记录的一局。
/// 各用例文件只留自己的棋子表、状态打印字段和预期行。
/// </summary>
internal static class CaseFixture
{
    public const long OpeningTime = 1000;
    public const string StateLetters = "?ENBHDMR";

    /// <summary>
    /// 受控的杂项表。默认值：体力上限、开局体力、金币、钻石各 100，体力 120 秒恢复 1 点；手动发射器每件耗 1 体力，自动发射器不耗；
    /// 跳过充能的价格序列是 [0]，最低 1 钻石；背包初始 1 格、上限 1 格；指令时间容差 10 秒；
    /// 同时在场 5 单，订单金币单价和戳破气泡金币都是 1，没有教学合成和首件固定；升级派对不开放。
    /// 用例只写与默认值不同的项。
    /// </summary>
    public static MergeSettings Settings(int staminaMax = 100, int staminaRecoverSeconds = 120, int emitterStaminaCost = 1,
        int autoEmitterStaminaCost = 0, int initialStamina = 100, int initialGold = 100, int initialDiamond = 100,
        int[]? skipChargePrices = null, int skipChargeMinPrice = 1, int backpackInitialSlots = 1, int backpackMaxSlots = 1,
        int commandTimeToleranceSeconds = 10, int activeOrderLimit = 5, int orderGoldPerLevelOne = 1, int bubblePopGold = 1,
        OpeningMerge[]? openingMerges = null, FirstEmission? firstEmission = null, int partyUnlockDay = PartyLockedDay,
        int partyTriggerLevel = 7, int partyTargetLevel = 3) =>
        new(staminaMax: staminaMax, staminaRecoverSeconds: staminaRecoverSeconds, emitterStaminaCost: emitterStaminaCost,
            autoEmitterStaminaCost: autoEmitterStaminaCost, initialStamina: initialStamina, initialGold: initialGold,
            initialDiamond: initialDiamond, skipChargePrices: skipChargePrices ?? [0],
            skipChargeMinPrice: skipChargeMinPrice, backpackInitialSlots: backpackInitialSlots,
            backpackMaxSlots: backpackMaxSlots, commandTimeToleranceSeconds: commandTimeToleranceSeconds,
            activeOrderLimit: activeOrderLimit, orderGoldPerLevelOne: orderGoldPerLevelOne, bubblePopGold: bubblePopGold,
            openingMerges: openingMerges ?? [], firstEmission: firstEmission,
            partyUnlockDay: partyUnlockDay, partyTriggerLevel: partyTriggerLevel, partyTargetLevel: partyTargetLevel);

    /// <summary>默认升级派对开放日：大于任何自建夹具的经营日数，派对不触发。</summary>
    public const int PartyLockedDay = 99;

    /// <summary>默认货架解锁经营日：大于任何自建夹具的经营日数，货架走不到，兜底池可以留空。</summary>
    public const int ShelfLockedDay = 99;

    /// <summary>
    /// 受控的商城配置表，默认值取 spec #191 的示例数值：体力商品 1，每次 100 体力，免费 1 次，阶梯价 [10,10,10,20,20,30,30]，
    /// 购买后体力上限 999，日重置偏移 72000 秒（UTC+8 凌晨 4 点）。货架字段取 spec #200 的正式值（间隔 21600 秒、
    /// 刷新价 [10,20,30,50]、限购 [1,2,2,3,3,3]、“只差一个”权重 3、卖低一级 5000、打折格数权重 [50,35,15]、
    /// 折扣档 3000–6000），只有解锁经营日为 <see cref="ShelfLockedDay"/>、兜底池为空：自建棋子表凑不出 6 个可售棋子。
    /// 用例只写与默认值不同的项。
    /// </summary>
    public static MergeShopSettings Shop(int staminaProductId = 1, int staminaPerPurchase = 100, int staminaFreePurchases = 1,
        int[]? staminaPrices = null, int staminaCapAfterPurchase = 999, int dayResetOffsetSeconds = 72000,
        int shelfUnlockDay = ShelfLockedDay, int shelfRefreshSeconds = 21600, int[]? shelfRefreshPrices = null,
        int[]? shelfPurchaseLimits = null, int[]? shelfFallbackPool = null, int shelfLastOneWeight = 3,
        int shelfLowerLevelChance = 5000, int[]? shelfDiscountSlotWeights = null, ShelfDiscount[]? shelfDiscounts = null) =>
        new(staminaProductId: staminaProductId, staminaPerPurchase: staminaPerPurchase,
            staminaFreePurchases: staminaFreePurchases, staminaPrices: staminaPrices ?? [10, 10, 10, 20, 20, 30, 30],
            staminaCapAfterPurchase: staminaCapAfterPurchase, dayResetOffsetSeconds: dayResetOffsetSeconds,
            shelf: new MergeShelfSettings(unlockDay: shelfUnlockDay, refreshSeconds: shelfRefreshSeconds,
                refreshPrices: shelfRefreshPrices ?? [10, 20, 30, 50],
                purchaseLimits: shelfPurchaseLimits ?? [1, 2, 2, 3, 3, 3], fallbackPool: shelfFallbackPool ?? [],
                lastOneWeight: shelfLastOneWeight, lowerLevelChance: shelfLowerLevelChance,
                discountSlotWeights: shelfDiscountSlotWeights ?? [50, 35, 15],
                discounts: shelfDiscounts ?? [new(3000, 10), new(4000, 20), new(5000, 30), new(6000, 40)]));

    /// <summary>道具棋子配置表，默认值取 spec #579 的数值；几种道具默认都没有（0），用到时由用例给出自己棋子表里的道具棋子。</summary>
    public static MergeToolSettings Tools(int stylerPieceId = 0, int magnetPieceId = 0, int windRadius = 1,
        int twinWindColumns = 3, int twinWindRows = 4, int sweepMaxLevel = 5, int valueNumerator = 3, int valueDenominator = 2,
        MergeButterflySettings? butterfly = null) =>
        new(stylerPieceId, magnetPieceId, windRadius, twinWindColumns, twinWindRows, sweepMaxLevel, valueNumerator,
            valueDenominator, butterfly ?? Butterfly());

    /// <summary>道具棋子配置表的蝴蝶字段，默认值取 spec #607 的数值；只有参考格默认都是左上角，多小的棋盘都放得下。</summary>
    public static MergeButterflySettings Butterfly(int pieceId = 0, ToolLevelGap[]? levelGaps = null, int twinFills = 3,
        BoardPoint[]? twinAnchors = null, int spreadDistance = 3, int spreadWeight = 5, int windFillWeight = 10000,
        int windSweptWeight = 100, int windValueWeight = 1) =>
        new(pieceId, levelGaps ?? [new(8, 1), new(6, 2), new(1, 3)], twinFills, twinAnchors ?? [new(0, 0), new(0, 0), new(0, 0)],
            spreadDistance, spreadWeight, windFillWeight, windSweptWeight, windValueWeight);

    /// <summary>默认应援解锁经营日：大于任何自建夹具的经营日数，攒不到星，道具可以留空、产品链不必凑齐等级。</summary>
    public const int AssistLockedDay = 99;

    /// <summary>
    /// 受控的应援配置表，默认值取 spec #588 的正式值，只有解锁经营日为 <see cref="AssistLockedDay"/>、道具为空：
    /// 自建棋子表没有道具棋子。用例只写与默认值不同的项。
    /// </summary>
    public static MergeAssistSettings Assist(int unlockDay = AssistLockedDay, int firstTarget = 2, int laterTarget = 4,
        int firstMaterialCount = 5, int[]? fixedTools = null, WeightedPiece[]? toolWeights = null,
        WeightedValue[]? laterCounts = null, WeightedValue[]? laterLevels = null, DayLimit[]? dayClaimLimits = null,
        int needMissingFromDay = 5) =>
        new(unlockDay: unlockDay, firstTarget: firstTarget, laterTarget: laterTarget, firstMaterialCount: firstMaterialCount,
            fixedTools: fixedTools ?? [], toolWeights: toolWeights ?? [],
            laterCounts: laterCounts ?? [new(4, 1), new(5, 1), new(6, 1), new(7, 1)],
            laterLevels: laterLevels ?? [new(1, 1), new(2, 6), new(3, 4), new(4, 2)],
            dayClaimLimits: dayClaimLimits ?? [new(5, 1)], needMissingFromDay: needMissingFromDay);

    /// <summary>
    /// 7 种格子状态的标准规则行，开关与正式格子状态表相同；半遮罩和气泡的下一状态可以改，用来摆出坏配置；
    /// <paramref name="halfMaskActivates"/> 为 true 时半遮罩上的发射器可以激活（点击、领取资源、自动补位）。
    /// 列序：移动、合成、激活、处置、入包、拖起、作为目标、交付。
    /// </summary>
    public static MergeCellStateRule[] CellStates(CellState halfMaskNext = CellState.Normal,
        CellState? bubbleNext = CellState.Normal, bool halfMaskActivates = false) =>
    [
        new(CellState.Empty, false, false, false, false, false, false, true, false, null),
        new(CellState.Normal, true, true, true, true, true, true, true, true, null),
        new(CellState.Bubble, true, false, false, false, false, true, false, false, bubbleNext),
        new(CellState.HalfMask, false, true, halfMaskActivates, false, false, false, true, false, halfMaskNext),
        new(CellState.DayMask, false, false, false, false, false, false, false, false, CellState.HalfMask),
        new(CellState.NormalMask, false, false, false, false, false, false, false, false, CellState.HalfMask),
        new(CellState.RewardMask, false, false, false, false, false, false, false, false, CellState.HalfMask)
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
    public static MergeOrder[] Orders() => [new(1, [new PieceCount(1, 1)], [new RewardEntry(RewardType.Diamond, 0, 10)])];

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

    /// <summary>
    /// 存档的副本，其中一个字段改成 <paramref name="value"/>，用来摆出坏存档或指令到不了的局面。
    /// <paramref name="state"/> 是存这份档时的状态，用来算末尾各字段的位置；背包棋子和订单用 <paramref name="index"/> 选第几个。
    /// 存档布局（<c>MergeState.Write</c>）只在这里出现。开头：宽 4 + 高 4 + 种子 4 + 逻辑时间 8 + 经营日 4 + 体力 4 + 金币 4。
    /// 末尾往回：当天已领应援礼盒数 4、累计已领盒数 4、应援星数 4、升级派对已触发的各等级 4、等级数 4、货架 6 格各 12（棋子 4、剩余可买数 4、首购折扣 4）、付费刷新次数 4、所属刷新点 8、货架版本 4、
    /// 体力阶梯所属业务日 8、体力阶梯位置 4、体力已用免费次数 4、首件固定已用 1、全部完成 1、可领取 1、各单各 5（是否完成 1、可变需求棋子 4）、订单数 4、扣回金币 4、
    /// 撤销原格 4、撤销棋子 4、背包棋子各 4、背包棋子数 4、已解锁格数 4。业务日与刷新点是 8 字节整数，其余整数 4 字节。
    /// 货架格用 <paramref name="index"/> 选第几格。
    /// </summary>
    public static byte[] Changed(byte[] saved, IMergeQuery state, SavedField field, long value, int index = 0)
    {
        int at = Offset(saved, state, field, index);
        var bytes = (byte[])saved.Clone();
        if (field is SavedField.OrderDone or SavedField.DayRewardReady or SavedField.AllDaysCompleted or SavedField.FirstEmissionUsed)
            bytes[at] = (byte)value;
        else if (field is SavedField.StaminaPriceDay or SavedField.ShelfRefreshPoint)
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), value);
        else
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), checked((int)value));
        return bytes;
    }

    /// <summary>
    /// 存档的副本，照片段换成 <paramref name="photos"/>（经营日、选项、笔迹），用来摆出指令到不了的照片记录。
    /// 照片段在临时奖励仓之前：照片数 4，每张经营日 4、选项 4、笔迹长度 4 加笔迹字节；
    /// 之后依次是奖励仓棋子数 4、各棋子 4、跳过充能次数 4、已解锁格数（见 <see cref="Changed"/>）。
    /// </summary>
    public static byte[] WithPhotos(byte[] saved, IMergeQuery state, IEnumerable<(int Day, int Choice, ScheduleInk? Ink)> photos)
    {
        int end = Offset(saved, state, SavedField.BackpackCapacity) - 8 - 4 * state.RewardDepot.Count;
        int start = end - 4 - state.Photos.Sum(photo => 12 + (photo.Ink?.Copy().Length ?? 0));
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer))
        {
            writer.Write(saved, 0, start);
            var list = photos.ToArray();
            writer.Write(list.Length);
            foreach (var photo in list)
            {
                byte[] ink = photo.Ink?.Copy() ?? [];
                writer.Write(photo.Day);
                writer.Write(photo.Choice);
                writer.Write(ink.Length);
                writer.Write(ink);
            }
            writer.Write(saved, end, saved.Length - end);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// 存档的副本，换成经营日 <paramref name="day"/> 的订单（是否完成、可变需求棋子），用来直接摆出某一天的局面；
    /// 全部完成时标记为可领取，所以只用于当天没有日程的配置。其余字段不变。
    /// </summary>
    public static byte[] WithOrders(byte[] saved, IMergeQuery state, int day, IReadOnlyCollection<(bool Done, int FirstNeed)> orders)
    {
        int start = Offset(saved, state, SavedField.OrderCount);
        int end = Offset(saved, state, SavedField.DayRewardReady);
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer))
        {
            writer.Write(saved, 0, start);
            writer.Write(orders.Count);
            foreach (var (done, firstNeed) in orders)
            {
                writer.Write(done);
                writer.Write(firstNeed);
            }
            writer.Write(orders.All(order => order.Done));
            writer.Write(saved, end + 1, saved.Length - end - 1);
        }
        byte[] bytes = buffer.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(Offset(saved, state, SavedField.Day)), day);
        return bytes;
    }

    /// <summary>存档的副本，升级派对已触发的等级换成 <paramref name="levels"/>。</summary>
    public static byte[] WithPartyLevels(byte[] saved, IMergeQuery state, IReadOnlyCollection<int> levels) =>
    [
        .. saved[..^(4 + 4 * state.PartyLevels.Count + AssistBytes)], .. BitConverter.GetBytes(levels.Count),
        .. levels.SelectMany(BitConverter.GetBytes), .. saved[^AssistBytes..]
    ];

    /// <summary>存档最末尾应援三个字段（星数、累计盒数、当天盒数）的字节数。</summary>
    private const int AssistBytes = 12;

    private static int Offset(byte[] saved, IMergeQuery state, SavedField field, int index = 0)
    {
        int assist = saved.Length - AssistBytes;
        int partyLevels = assist - 4 * state.PartyLevels.Count;
        int shelfSlots = partyLevels - 4 - 12 * MergeShopSettings.ShelfSlots;
        int paidRefreshes = shelfSlots - 4;
        int refreshPoint = paidRefreshes - 8;
        int revision = refreshPoint - 4;
        int priceDay = revision - 8;
        int freeUsed = priceDay - 8;
        int ready = freeUsed - 3;
        int orderCount = ready - 5 * state.OrderDone.Count - 4;
        int undoPiece = orderCount - 12;
        int backpack = undoPiece - 4 * state.Backpack.Count;
        return field switch
        {
            SavedField.Day => 20,
            SavedField.Gold => 28,
            SavedField.BackpackCapacity => backpack - 8,
            SavedField.BackpackPiece => backpack + 4 * index,
            SavedField.UndoPiece => undoPiece,
            SavedField.UndoCell => undoPiece + 4,
            SavedField.UndoGold => undoPiece + 8,
            SavedField.OrderCount => orderCount,
            SavedField.OrderDone => orderCount + 4 + 5 * index,
            SavedField.OrderFirstNeed => orderCount + 4 + 5 * index + 1,
            SavedField.DayRewardReady => ready,
            SavedField.AllDaysCompleted => ready + 1,
            SavedField.FirstEmissionUsed => ready + 2,
            SavedField.StaminaFreeUsed => freeUsed,
            SavedField.StaminaPriceTier => freeUsed + 4,
            SavedField.StaminaPriceDay => priceDay,
            SavedField.ShelfRevision => revision,
            SavedField.ShelfRefreshPoint => refreshPoint,
            SavedField.ShelfPaidRefreshes => paidRefreshes,
            SavedField.ShelfPiece => shelfSlots + 12 * index,
            SavedField.ShelfRemaining => shelfSlots + 12 * index + 4,
            SavedField.ShelfFirstDiscount => shelfSlots + 12 * index + 8,
            SavedField.PartyLevel => partyLevels + 4 * index,
            SavedField.AssistStars => assist,
            SavedField.AssistBoxes => assist + 4,
            SavedField.AssistBoxesToday => assist + 8,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }
}

/// <summary>
/// 固定用例会改的存档字段。完成情况、可领取、全部完成和首件固定标记是 1 字节的真假值（传 0 或 1），体力阶梯所属业务日与货架所属刷新点是 8 字节整数，
/// 其余是 4 字节整数。
/// </summary>
internal enum SavedField
{
    Day, Gold, BackpackCapacity, BackpackPiece, UndoPiece, UndoCell, UndoGold, OrderCount, OrderDone, OrderFirstNeed, DayRewardReady,
    AllDaysCompleted, FirstEmissionUsed, StaminaFreeUsed, StaminaPriceTier, StaminaPriceDay, ShelfRevision, ShelfRefreshPoint, ShelfPaidRefreshes, ShelfPiece,
    ShelfRemaining, ShelfFirstDiscount, PartyLevel, AssistStars, AssistBoxes, AssistBoxesToday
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

    /// <summary>换成另一局的存档，用来在不同的规则配置下摆出同一局面。</summary>
    public void Load(byte[] saved) => Game = MergeGame.Restore(rules, saved);

    /// <summary>存档改一个字段后再读回来，用来摆出指令到不了的局面；<paramref name="index"/> 同 <see cref="CaseFixture.Changed"/>。</summary>
    public void Reload(SavedField field, int value, int index = 0) =>
        Game = MergeGame.Restore(rules, CaseFixture.Changed(Game.SaveState(), Game.State, field, value, index));

    public FixedCase Case(string name, params string[] expected) => new(name, expected, _lines.ToArray());

    public FixedCase Case(string name, CaseScript next, params string[] expected) =>
        new(name, expected, _lines.Concat(next._lines).ToArray());

    public FixedCase Case(string name, CaseScript[] next, params string[] expected) =>
        new(name, expected, _lines.Concat(next.SelectMany(script => script._lines)).ToArray());

    /// <param name="full">指令执行后的完整状态为 true；按时间投影的只读结果为 false。</param>
    protected abstract string State(IMergeQuery state, bool full);
}
