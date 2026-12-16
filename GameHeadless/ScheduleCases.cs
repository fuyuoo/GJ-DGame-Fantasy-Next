using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 明星日程的固定用例：受控配置，预期按 spec #434「规则与存档（共享核心）」推导。
/// 受控表：2×2 棋盘四格都是棋子 1；订单 101 要 1×1、给 1 金币；经营日 1–5 每天一单 101、日奖励 1 钻石。
/// 明星日程表（<see cref="FourDays"/>）同正式表的形状：第 1 天选项 1;2;3，第 2 天 1，第 3 天 1 且签名必填，第 4 天 1;2;3；第 5 天（最后一天）没有日程。
/// 交付按 X、再按 Y 扣，第 1–4 天依次扣格 0、2、1、3。
/// 每行状态为「day经营日 orders[当天各单是否完成] (ready) dia钻石 photos[经营日:选项(~笔迹)] (pending)」，
/// ready 为日奖励可领取，pending 为最后一张照片是当天的（待领取）；笔迹 ~hand 为手写，~flower 为花签。
/// </summary>
internal static class ScheduleCases
{
    private const int Order = 101;
    private static readonly int[] DeliveredCell = [0, 2, 1, 3];

    private static readonly MergeSchedule[] FourDays =
    [
        new(81, 1, [1, 2, 3]), new(82, 2, [1]), new(83, 3, [1], requiresInk: true), new(84, 4, [1, 2, 3])
    ];

    /// <summary>手写笔迹：左右两笔，坐标取到边界 400×260。</summary>
    private static ScheduleInk Hand() => ScheduleInk.Create(
    [
        new ScheduleInk.Stroke(0) { Points = { new(0, 0), new(40, 80) } },
        new ScheduleInk.Stroke(1) { Points = { new(100, 80), new(400, 260) } }
    ]);

    /// <summary>各日程日拍照选的项：第 1 天选中间一项，第 4 天选最后一项，其余选唯一的一项。</summary>
    private static int Choice(int day) => day switch { 1 => 2, 4 => 3, _ => 1 };

    private static ScheduleInk? Ink(int day) => day == 3 ? Hand() : null;

    public static FixedCase[] Run() =>
    [
        Day(1), Day(2), Day(3), Day(4),
        PhotoWrongDay(), PhotoNoSchedule(), PhotoOrdersOpen(), PhotoAlreadyTaken(), PhotoChoiceNotListed(),
        PhotoSigningWithoutInk(), PhotoInkOnPlainDay(),
        RestoreMissingPhoto(), RestoreOutOfOrder(), RestoreChoiceNotListed(), RestoreInkMismatch(),
        RestorePhotoBeforeOrders(), RestoreExtraPhoto(),
        InkFormat()
    ];

    /// <summary>
    /// 第 <paramref name="day"/> 个日程日：前几天按 <see cref="Choice"/> 拍照领取后开始。订单没完成、完成但没拍照时领取都被拒；
    /// 拍照后日奖励可领取，存读档往返一致；领取换天并发日奖励，照片转为收藏，再往返一次。
    /// </summary>
    private static FixedCase Day(int day)
    {
        var script = new Script(Rules(FourDays));
        script.PlayTo(day);
        script.Show();
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.DeliverOrder(Order));
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.RecordSchedulePhoto(day, Choice(day), Ink(day)));
        script.RoundTrip();
        script.Do(MergeCommand.ClaimDayReward());
        script.RoundTrip();

        string Photos(int through) => string.Join(",", Enumerable.Range(1, through)
            .Select(d => $"{d}:{Choice(d)}{(d == 3 ? "~hand" : "")}"));
        string before = Photos(day - 1), after = Photos(day);
        int diamond = 100 + day - 1;
        string open = $"day{day} orders[0] dia{diamond} photos[{before}]";
        string delivered = $"day{day} orders[1] dia{diamond} photos[{before}]";
        string pending = $"day{day} orders[1] ready dia{diamond} photos[{after}] pending";
        string next = $"day{day + 1} orders[0] dia{diamond + 1} photos[{after}]";
        return script.Case($"schedule-day{day}",
            "state " + open,
            "DayRewardNotReady " + open,
            $"None {delivered} Deliver 1 from {DeliveredCell[day - 1]} to #{Order}; Order #{Order} done at 0; Res Gold+1 from -1",
            "DayRewardNotReady " + delivered,
            $"None {pending} Photo day{day} choice{Choice(day)}; DayReady {day}",
            "roundtrip same",
            "state " + pending,
            $"None {next} Day {day}>{day + 1}; Res Diamond+1 from -1",
            "roundtrip same",
            "state " + next);
    }

    private static FixedCase PhotoWrongDay()
    {
        var script = new Script(Rules(FourDays));
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        script.Do(MergeCommand.RecordSchedulePhoto(2, 1));
        return script.Case("schedule-photo-wrong-day", "ScheduleNotReady day1 orders[1] dia100 photos[]");
    }

    /// <summary>只有第 2 天有日程：第 1 天交付完已可领取，拍照被拒。</summary>
    private static FixedCase PhotoNoSchedule()
    {
        var script = new Script(Rules(new MergeSchedule(82, 2, [1])));
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        script.Do(MergeCommand.RecordSchedulePhoto(1, 1));
        return script.Case("schedule-photo-no-schedule", "ScheduleNotReady day1 orders[1] ready dia100 photos[]");
    }

    private static FixedCase PhotoOrdersOpen()
    {
        var script = new Script(Rules(FourDays));
        script.Do(MergeCommand.RecordSchedulePhoto(1, 1));
        return script.Case("schedule-photo-orders-open", "ScheduleNotReady day1 orders[0] dia100 photos[]");
    }

    private static FixedCase PhotoAlreadyTaken()
    {
        var script = new Script(Rules(FourDays));
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        script.Setup(OpeningTime, MergeCommand.RecordSchedulePhoto(1, 1), 1);
        script.Do(MergeCommand.RecordSchedulePhoto(1, 2));
        return script.Case("schedule-photo-already-taken", "ScheduleNotReady day1 orders[1] ready dia100 photos[1:1] pending");
    }

    private static FixedCase PhotoChoiceNotListed()
    {
        var script = new Script(Rules(FourDays));
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        script.Do(MergeCommand.RecordSchedulePhoto(1, 4));
        return script.Case("schedule-photo-choice-not-listed", "InvalidPhotoChoice day1 orders[1] dia100 photos[]");
    }

    private static FixedCase PhotoSigningWithoutInk()
    {
        var script = new Script(Rules(FourDays));
        script.PlayTo(3);
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        script.Do(MergeCommand.RecordSchedulePhoto(3, 1));
        return script.Case("schedule-photo-signing-without-ink", "InvalidPhotoChoice day3 orders[1] dia102 photos[1:2,2:1]");
    }

    private static FixedCase PhotoInkOnPlainDay()
    {
        var script = new Script(Rules(FourDays));
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        script.Do(MergeCommand.RecordSchedulePhoto(1, 1, ScheduleInk.Flower));
        return script.Case("schedule-photo-ink-on-plain-day", "InvalidPhotoChoice day1 orders[1] dia100 photos[]");
    }

    /// <summary>第 2 天：第 1 天的照片被删掉。</summary>
    private static FixedCase RestoreMissingPhoto() => Restore("schedule-restore-missing-photo", 2,
        ("no day-1 photo", []));

    /// <summary>第 3 天：两张照片对调。</summary>
    private static FixedCase RestoreOutOfOrder() => Restore("schedule-restore-out-of-order", 3,
        ("swapped", [(2, 1, null), (1, 2, null)]));

    /// <summary>第 2 天：第 1 天的选项改成表里没有的 4。</summary>
    private static FixedCase RestoreChoiceNotListed() => Restore("schedule-restore-choice-not-listed", 2,
        ("choice 4", [(1, 4, null)]));

    /// <summary>第 4 天：签名日的照片去掉笔迹；非签名日的照片带上花签。</summary>
    private static FixedCase RestoreInkMismatch() => Restore("schedule-restore-ink-mismatch", 4,
        ("signing without ink", [(1, 2, null), (2, 1, null), (3, 1, null)]),
        ("plain with flower", [(1, 2, ScheduleInk.Flower), (2, 1, null), (3, 1, Hand())]));

    /// <summary>第 1 天订单没交付，却有当天的照片。</summary>
    private static FixedCase RestorePhotoBeforeOrders() => Restore("schedule-restore-photo-before-orders", 1,
        ("photo before orders", [(1, 1, null)]));

    /// <summary>第 5 天（没有日程）：前 4 天的照片之后多一张第 5 天的。</summary>
    private static FixedCase RestoreExtraPhoto() => Restore("schedule-restore-extra-photo", 5,
        ("extra day-5 photo", [(1, 2, null), (2, 1, null), (3, 1, Hand()), (4, 3, null), (5, 1, null)]));

    /// <summary>打到第 <paramref name="day"/> 天开局后存档，先原样读回，再逐个换掉照片段读回。</summary>
    private static FixedCase Restore(string name, int day,
        params (string Label, (int Day, int Choice, ScheduleInk? Ink)[] Photos)[] changes)
    {
        var rules = Rules(FourDays);
        var script = new Script(rules);
        script.PlayTo(day);
        var saved = script.Game.SaveState();
        script.Note("as saved " + Restored(rules, saved));
        foreach (var change in changes)
            script.Note($"{change.Label} {Restored(rules, WithPhotos(saved, script.Game.State, change.Photos))}");
        return script.Case(name, ["as saved restored", .. changes.Select(change => change.Label + " rejected")]);
    }

    /// <summary>
    /// 笔迹格式与指令构造：笔迹随指令往返不变、不受原数组改动影响；版本、格式、长度、笔数、点数、坐标越界都构造不出指令，
    /// 非拍照指令不能带笔迹，异常文案写明笔迹无效；一批至多一条非空笔迹、每条不超过 MaxBytes（空数组不算）；签名日手写与花签的状态摘要不同；规则与指令版本为 r14 / p12（main 已到 r13 / p11，按 spec #434 再升一档）。
    /// </summary>
    private static FixedCase InkFormat()
    {
        var observed = new List<string>();
        void Check(bool ok, string name) => observed.Add(ok ? name : "failed " + name);
        var left = new ScheduleInk.Stroke(0) { Points = { new(0, 0), new(40, 80) } };
        var right = new ScheduleInk.Stroke(1) { Points = { new(100, 80), new(400, 260) } };
        var ink = ScheduleInk.Create([left, right]);
        var wire = ink.Copy();
        var photo = MergeCommand.RecordSchedulePhoto(3, 1, ink);
        Check(MergeCommand.TryCreate(photo.Kind, 3, 1, 0, out var decoded, wire) && photo.Equals(decoded), "round trip");
        wire[0] = 7;
        left.Points.Clear();
        Check(ink.Equals(decoded.Ink) && ink.Unpack()[0].Points.Count == 2, "immutable");
        bool Invalid(byte[] bytes) => !MergeCommand.TryCreate(photo.Kind, 3, 1, 0, out _, bytes);
        Check(Invalid(wire) && Invalid([1, 0]) && Invalid([1, 2, 0]) && Invalid([1, 1, 0]) &&
            Invalid(ink.Copy()[..^1]) && Invalid([.. ink.Copy(), 0]) &&
            Invalid(new byte[ScheduleInk.MaxBytes + 1]), "version format length");
        bool Alter(int index, byte value)
        {
            var data = ink.Copy();
            data[index] = value;
            return Invalid(data);
        }
        Check(Alter(2, 33) && Alter(3, 2) && Alter(5, 5) && Alter(7, 2) && Alter(9, 2) &&
              Invalid([1, 2, 1, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "bounds and empty strokes");
        Check(!MergeCommand.TryCreate(MergeCommandType.ClaimDayReward, 0, 0, 0, out _, ink.Copy()), "non photo");
        string Message(Func<MergeCommand> create)
        {
            try
            {
                create();
                return "accepted";
            }
            catch (ArgumentException error)
            {
                return error.Message;
            }
        }
        var full = new byte[ScheduleInk.MaxBytes];
        Check(ScheduleInk.FitsBatch([null, [], ink.Copy(), null]) && ScheduleInk.FitsBatch([full]) &&
              !ScheduleInk.FitsBatch([ink.Copy(), null, ScheduleInk.Flower.Copy()]) &&
              !ScheduleInk.FitsBatch([new byte[ScheduleInk.MaxBytes + 1]]), "one ink per batch");
        observed.Add(Message(() => MergeCommand.Create(MergeCommandType.RecordSchedulePhoto, 3, 1, 0, [1, 2, 1])));
        observed.Add(Message(() => MergeCommand.Create(MergeCommandType.ClaimDayReward, 0, 0, 0, ink.Copy())));

        var script = new Script(Rules(FourDays));
        script.PlayTo(3);
        script.Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
        var flower = script.Game.Clone();
        flower.Submit(MergeCommand.RecordSchedulePhoto(3, 1, ScheduleInk.Flower), 100, OpeningTime);
        script.Game.Submit(photo, 100, OpeningTime);
        Check(flower.State.DayRewardReady && script.Game.State.DayRewardReady &&
              flower.ComputeStateDigest(100) != script.Game.ComputeStateDigest(100), "hand and flower differ");
        observed.Add($"versions {MergeGame.RuleVersion} {MergeGame.CommandVersion}");
        return new FixedCase("schedule-ink-format",
            [
                "round trip", "immutable", "version format length", "bounds and empty strokes", "non photo", "one ink per batch",
                "RecordSchedulePhoto has invalid schedule ink.", "ClaimDayReward has invalid schedule ink.",
                "hand and flower differ", "versions r14 p12"
            ],
            observed.ToArray());
    }

    private static MergeRules Rules(params MergeSchedule[] schedules) => MergeRules.FromTables(new MergeRuleSources
    {
        Boards = [new MergeBoardRow(1, 2, 2, "schedule-case", "v1", 7)],
        Settings = Settings(),
        Pieces =
        [
            new MergePiece(id: 1, kind: PieceKind.Product, resourceType: null, level: 1, chainId: 1, mergeResultId: 0,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0,
                afterMergeDrops: [], emitter: null)
        ],
        CellStates = CellStates(),
        InitialCells = InitialCells(2, "1N 1N 1N 1N"),
        BackpackExpansions = [],
        Orders = [new MergeOrder(Order, [new PieceCount(1, 1)], [new RewardEntry(RewardType.Gold, 0, 1)])],
        Days = Enumerable.Range(1, 5).Select(day => new MergeDay(day, [new RewardEntry(RewardType.Diamond, 0, 1)], [Order]))
            .ToArray(),
        Schedules = schedules,
        Shop = Shop()
    });

    private sealed class Script(MergeRules rules) : CaseScript(rules)
    {
        /// <summary>铺垫到第 <paramref name="day"/> 天开局：之前每天交付、按 <see cref="Choice"/> 拍照（有日程时）、领取。</summary>
        public void PlayTo(int day)
        {
            for (int d = 1; d < day; d++)
            {
                Setup(OpeningTime, MergeCommand.DeliverOrder(Order), 1);
                if (Game.Rules.Schedules.ContainsKey(d))
                    Setup(OpeningTime, MergeCommand.RecordSchedulePhoto(d, Choice(d), Ink(d)), 1);
                Setup(OpeningTime, MergeCommand.ClaimDayReward(), 1);
            }
        }

        /// <summary>存档读回后换成读回的一局：存档字节与状态摘要都不变为 same。</summary>
        public void RoundTrip()
        {
            var saved = Game.SaveState();
            string digest = Game.ComputeStateDigest(0);
            Load(saved);
            Note($"roundtrip {(Game.SaveState().SequenceEqual(saved) && Game.ComputeStateDigest(0) == digest ? "same" : "changed")}");
            Show();
        }

        protected override string State(IMergeQuery state, bool full)
        {
            string photos = string.Join(",", state.Photos.Select(photo =>
                $"{photo.Day}:{photo.Choice}{(photo.Ink == null ? "" : photo.Ink.IsFlower ? "~flower" : "~hand")}"));
            return $"day{state.Day} orders[{string.Concat(state.OrderDone.Select(done => done ? '1' : '0'))}]" +
                $"{(state.DayRewardReady ? " ready" : "")} dia{state.Diamond} photos[{photos}]" +
                (MergeGame.HasPendingPhoto(state) ? " pending" : "");
        }
    }
}
