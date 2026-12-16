using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 订单与经营日规则的固定用例（交付订单、领取日奖励）：受控配置，预期逐条按 spec #5「共享玩法」手工推导。
/// 格子写法同 <see cref="RuleCases"/>。每行状态为「棋盘 体力/金币/钻石 depot[临时奖励仓] bag[背包] day经营日 orders[当天各单是否完成]」，
/// 日奖励可领取时末尾加 ready。开局时间 1000，第 n 条指令的序号为 n、逻辑时间为 1000+n。
/// 受控棋子表：1→2 一条链，3、5 各是链顶。背包 4 格。受控订单表：
/// 101 要 1×2 给 10 金币；102 要 2×1 和 3×1 给 5 金币和棋子 5；103 要 1×1 给 1 金币；104 要 1×3 给 12 金币；
/// 105 要 3×1 和 2×1 给 2 金币；106 要 1×1 和 1×2 给 6 金币；107 要 1×1 和 1×1 给 4 金币；201 要 3×1 给 7 金币。
/// 每个用例的日奖励表写在用例里。
/// </summary>
internal static class OrderCases
{
    public static FixedCase[] Run() =>
    [
        DeliverFromBoard(), DeliverFromBag(), Short(), LockedCells(), Repeat(), ClaimEarly(), Advance(), LastDay(),
        RoundTrip(), Progress(), Schedule(), Signing()
    ];

    private static MergeDay[] TwoDays(params int[] firstDay) => [new(1, [], firstDay), new(2, [], [201])];

    /// <summary>只用棋盘交付：按 X、再按 Y 扣（先扣第 0 列的两格，不是第 0 行）；需求项按顺序扣；奖励棋子进临时奖励仓；全部完成后可领取。</summary>
    private static FixedCase DeliverFromBoard()
    {
        var script = new Script(Rules(3, "1N 3N 1N 2N 1N 0E", TwoDays(101, 102)));
        script.Open();
        script.Do(MergeCommand.DeliverOrder(101));
        script.Do(MergeCommand.DeliverOrder(102));
        return script.Case("order-deliver-board",
            "open [1N 3N 1N 2N 1N 0E] 100/100/100 depot[] bag[] day1 orders[00]",
            "None [0E 3N 1N 2N 0E 0E] 100/110/100 depot[] bag[] day1 orders[10] " +
            "Deliver 1 from 0 to #101; Deliver 1 from 4 to #101; Order #101 done at 0; Res Gold+10 from -1",
            "None [0E 0E 1N 0E 0E 0E] 100/115/100 depot[5] bag[] day1 orders[11] ready " +
            "Deliver 2 from 3 to #102; Deliver 3 from 1 to #102; Order #102 done at 1; Res Gold+5 from -1; " +
            "Depot 5 x1 from -1; DayReady 1");
    }

    /// <summary>棋盘加背包：先扣棋盘，不足再按背包位置升序扣，其余前移；只剩背包时全从背包扣。事件里的背包位置是指令执行前的。</summary>
    private static FixedCase DeliverFromBag()
    {
        var script = new Script(Rules(3, "1N 3N 1N 2N 1N 0E", TwoDays(104, 102)));
        foreach (int cell in new[] { 0, 1, 2, 3 })
            script.Setup(1001, MergeCommand.StoreToBag(cell), 1);
        script.Show();
        script.Do(MergeCommand.DeliverOrder(104));
        script.Do(MergeCommand.DeliverOrder(102));
        return script.Case("order-deliver-bag",
            "state [0E 0E 0E 0E 1N 0E] 100/100/100 depot[] bag[1,3,1,2] day1 orders[00]",
            "None [0E 0E 0E 0E 0E 0E] 100/112/100 depot[] bag[3,2] day1 orders[10] " +
            "Deliver 1 from 4 to #104; Deliver 1 from bag0 to #104; Deliver 1 from bag2 to #104; " +
            "Order #104 done at 0; Res Gold+12 from -1",
            "None [0E 0E 0E 0E 0E 0E] 100/117/100 depot[5] bag[] day1 orders[11] ready " +
            "Deliver 2 from bag1 to #102; Deliver 3 from bag0 to #102; Order #102 done at 1; Res Gold+5 from -1; " +
            "Depot 5 x1 from -1; DayReady 1");
    }

    /// <summary>棋盘加背包凑不齐时拒绝，不扣任何棋子：数量不够、缺一种、前一项够而后一项缺都一样。</summary>
    private static FixedCase Short()
    {
        var script = new Script(Rules(2, "1N 0E 3N 0E", TwoDays(101, 102, 105)));
        script.Open();
        script.Do(MergeCommand.DeliverOrder(101));
        script.Do(MergeCommand.DeliverOrder(102));
        script.Do(MergeCommand.DeliverOrder(105));
        script.Do(MergeCommand.StoreToBag(0));
        script.Do(MergeCommand.DeliverOrder(101));
        const string board = " [1N 0E 3N 0E] 100/100/100 depot[] bag[] day1 orders[000]";
        return script.Case("order-short",
            "open" + board, "NotEnoughPieces" + board, "NotEnoughPieces" + board, "NotEnoughPieces" + board,
            "None [0E 0E 3N 0E] 100/100/100 depot[] bag[1] day1 orders[000] Store 1 0>bag0",
            "NotEnoughPieces [0E 0E 3N 0E] 100/100/100 depot[] bag[1] day1 orders[000]");
    }

    /// <summary>气泡、半遮罩、经营日遮罩、普通遮罩、奖励遮罩里的棋子不计入也不扣，只有普通格算。</summary>
    private static FixedCase LockedCells()
    {
        var script = new Script(Rules(3, "1B 1H 1D9 1M 1R 1N", TwoDays(101, 103),
            new() { [4] = [new RewardEntry(RewardType.Gold, 0, 1)] }));
        script.Open();
        script.Do(MergeCommand.DeliverOrder(101));
        script.Do(MergeCommand.DeliverOrder(103));
        script.Do(MergeCommand.DeliverOrder(101));
        return script.Case("order-locked-cells",
            "open [1B 1H 1D 1M 1R 1N] 100/100/100 depot[] bag[] day1 orders[00]",
            "NotEnoughPieces [1B 1H 1D 1M 1R 1N] 100/100/100 depot[] bag[] day1 orders[00]",
            "None [1B 1H 1D 1M 1R 0E] 100/101/100 depot[] bag[] day1 orders[01] " +
            "Deliver 1 from 5 to #103; Order #103 done at 1; Res Gold+1 from -1",
            "NotEnoughPieces [1B 1H 1D 1M 1R 0E] 100/101/100 depot[] bag[] day1 orders[01]");
    }

    /// <summary>已完成的订单不能再交付；不在当天序列里的订单（没有这个 ID、别的经营日的）找不到。</summary>
    private static FixedCase Repeat()
    {
        var script = new Script(Rules(2, "1N 1N 1N 1N", TwoDays(103, 101)));
        foreach (int order in new[] { 103, 103, 999, 201, 0 })
            script.Do(MergeCommand.DeliverOrder(order));
        const string after = " [0E 1N 1N 1N] 100/101/100 depot[] bag[] day1 orders[10]";
        return script.Case("order-repeat",
            "None" + after + " Deliver 1 from 0 to #103; Order #103 done at 0; Res Gold+1 from -1",
            "OrderCompleted" + after, "OrderNotFound" + after, "OrderNotFound" + after, "OrderNotFound" + after);
    }

    private static MergeDay[] ThreeDays() =>
    [
        new(1, [new RewardEntry(RewardType.Diamond, 0, 4), new RewardEntry(RewardType.Piece, 3, 2),
            new RewardEntry(RewardType.Stamina, 0, 6)], [103, 101]),
        new(2, [new RewardEntry(RewardType.Gold, 0, 9)], [201]),
        new(3, [], [103])
    ];

    /// <summary>当天订单没有全部完成时领取被拒绝，状态不变。</summary>
    private static FixedCase ClaimEarly()
    {
        var script = new Script(Rules(4, "1N 1N 1N 5D2 5D3 5D2 3N 0E", ThreeDays()));
        script.Open();
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.DeliverOrder(103));
        script.Do(MergeCommand.ClaimDayReward());
        return script.Case("day-claim-early",
            "open [1N 1N 1N 5D 5D 5D 3N 0E] 100/100/100 depot[] bag[] day1 orders[00]",
            "DayRewardNotReady [1N 1N 1N 5D 5D 5D 3N 0E] 100/100/100 depot[] bag[] day1 orders[00]",
            "None [0E 1N 1N 5D 5D 5D 3N 0E] 100/101/100 depot[] bag[] day1 orders[10] " +
            "Deliver 1 from 0 to #103; Order #103 done at 0; Res Gold+1 from -1",
            "DayRewardNotReady [0E 1N 1N 5D 5D 5D 3N 0E] 100/101/100 depot[] bag[] day1 orders[10]");
    }

    /// <summary>
    /// 全部完成后可领取，领取前棋盘照常可用。领取时换天：发刚完成那一天的日奖励（资源入账、体力可超上限、棋子进临时奖励仓），
    /// 解开解锁日不大于新经营日的经营日遮罩，装入新一天的订单；同一天不能领两次，前一天的订单找不到。
    /// </summary>
    private static FixedCase Advance()
    {
        var script = new Script(Rules(4, "1N 1N 1N 5D2 5D3 5D2 3N 0E", ThreeDays()));
        script.Setup(1001, MergeCommand.DeliverOrder(103), 1);
        script.Do(MergeCommand.DeliverOrder(101));
        script.Do(MergeCommand.Drag(6, 7));
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.DeliverOrder(103));
        script.Do(MergeCommand.DeliverOrder(201));
        script.Do(MergeCommand.ClaimDayReward());
        const string secondDay = " [0E 0E 0E 5H 5D 5H 0E 3N] 106/111/104 depot[3,3] bag[] day2 orders[0]";
        return script.Case("day-advance",
            "None [0E 0E 0E 5D 5D 5D 3N 0E] 100/111/100 depot[] bag[] day1 orders[11] ready " +
            "Deliver 1 from 1 to #101; Deliver 1 from 2 to #101; Order #101 done at 1; Res Gold+10 from -1; DayReady 1",
            "None [0E 0E 0E 5D 5D 5D 0E 3N] 100/111/100 depot[] bag[] day1 orders[11] ready Move 6>7 3",
            "None" + secondDay + " Day 1>2; Res Diamond+4 from -1; Depot 3 x2 from -1; Res Stamina+6 from -1; " +
            "State 3=HalfMask by -1; State 5=HalfMask by -1",
            "DayRewardNotReady" + secondDay,
            "OrderNotFound" + secondDay,
            "None [0E 0E 0E 5H 5D 5H 0E 0E] 106/118/104 depot[3,3] bag[] day2 orders[1] ready " +
            "Deliver 3 from 7 to #201; Order #201 done at 0; Res Gold+7 from -1; DayReady 2",
            "None [0E 0E 0E 5H 5H 5H 0E 0E] 106/127/104 depot[3,3] bag[] day3 orders[0] " +
            "Day 2>3; Res Gold+9 from -1; State 4=HalfMask by -1");
    }

    /// <summary>最后一个配置日的订单全部完成后不标记可领取，领取被拒绝；它的日奖励不发放。</summary>
    private static FixedCase LastDay()
    {
        var script = new Script(Rules(2, "1N 1N",
        [
            new(1, [new RewardEntry(RewardType.Gold, 0, 3)], [103]),
            new(2, [new RewardEntry(RewardType.Gold, 0, 50)], [103])
        ]));
        script.Do(MergeCommand.DeliverOrder(103));
        script.Do(MergeCommand.ClaimDayReward());
        script.Do(MergeCommand.DeliverOrder(103));
        script.Do(MergeCommand.ClaimDayReward());
        return script.Case("day-last",
            "None [0E 1N] 100/101/100 depot[] bag[] day1 orders[1] ready " +
            "Deliver 1 from 0 to #103; Order #103 done at 0; Res Gold+1 from -1; DayReady 1",
            "None [0E 1N] 100/104/100 depot[] bag[] day2 orders[0] Day 1>2; Res Gold+3 from -1",
            "None [0E 0E] 100/105/100 depot[] bag[] day2 orders[1] " +
            "Deliver 1 from 1 to #103; Order #103 done at 0; Res Gold+1 from -1",
            "DayRewardNotReady [0E 0E] 100/105/100 depot[] bag[] day2 orders[1]");
    }

    /// <summary>
    /// 经营日、订单完成情况和可领取标记随存档原样恢复（未可领取和可领取时各存一次），恢复后继续执行结果相同。
    /// 可领取标记与完成情况对不上、订单数与当天配置对不上、经营日超出日奖励表、截断都被拒绝。
    /// </summary>
    private static FixedCase RoundTrip()
    {
        var script = new Script(Rules(2, "1N 1N 1N 0E", TwoDays(103, 101)));
        script.Do(MergeCommand.DeliverOrder(103));
        var rules = script.Game.Rules;
        var saved = script.Game.SaveState();
        var savedState = script.Game.State;
        var restored = MergeGame.Restore(rules, saved);
        script.Note($"same digest {restored.ComputeStateDigest(1) == script.Game.ComputeStateDigest(1)}");
        restored.Submit(MergeCommand.DeliverOrder(101), 2, 1002);
        restored.Submit(MergeCommand.ClaimDayReward(), 3, 1003);
        script.Do(MergeCommand.DeliverOrder(101));
        // 可领取为真的存档同样原样恢复，恢复后领取的结果相同。
        var ready = MergeGame.Restore(rules, script.Game.SaveState());
        script.Note($"ready restored {ready.State.DayRewardReady} same digest " +
            $"{ready.ComputeStateDigest(2) == script.Game.ComputeStateDigest(2)}");
        ready.Submit(MergeCommand.ClaimDayReward(), 3, 1003);
        script.Do(MergeCommand.ClaimDayReward());
        script.Note($"continues the same {restored.SaveState().SequenceEqual(script.Game.SaveState())}");
        script.Note($"ready save continues the same {ready.SaveState().SequenceEqual(script.Game.SaveState())}");

        // 存这份档时第 1 单已完成、第 2 单没有。
        string Restore(SavedField field, int value, int index = 0) =>
            Restored(rules, Changed(saved, savedState, field, value, index));
        script.Note("ready without all done " + Restore(SavedField.DayRewardReady, 1));
        script.Note("all done without ready " + Restore(SavedField.OrderDone, 1, index: 1));
        script.Note("order count " + Restore(SavedField.OrderCount, 3));
        script.Note("day beyond the table " + Restore(SavedField.Day, 3));
        script.Note("orders of another day " + Restore(SavedField.Day, 2));
        script.Note("truncated " + Restored(rules, saved[..^1]));
        return script.Case("order-roundtrip",
            "None [0E 1N 1N 0E] 100/101/100 depot[] bag[] day1 orders[10] " +
            "Deliver 1 from 0 to #103; Order #103 done at 0; Res Gold+1 from -1",
            "same digest True",
            "None [0E 0E 0E 0E] 100/111/100 depot[] bag[] day1 orders[11] ready " +
            "Deliver 1 from 2 to #101; Deliver 1 from 1 to #101; Order #101 done at 1; Res Gold+10 from -1; DayReady 1",
            "ready restored True same digest True",
            "None [0E 0E 0E 0E] 100/111/100 depot[] bag[] day2 orders[0] Day 1>2",
            "continues the same True", "ready save continues the same True",
            "ready without all done rejected", "all done without ready rejected", "order count rejected",
            "day beyond the table rejected", "orders of another day rejected", "truncated rejected");
    }

    /// <summary>
    /// 订单进度查询：每个需求项的已有数量是普通格加背包里的这种棋子，气泡和半遮罩里的不算；不在当天序列里的订单也能查。
    /// 两个需求项是同一种棋子时已有数量各自是总数、需要的数量合起来算：2 个棋子 1 够 1+1，不够 1+2。
    /// 查询结果与交付指令一致：查到凑不齐的被拒绝，查到可交付的通过。
    /// </summary>
    private static FixedCase Progress()
    {
        var script = new Script(Rules(3, "1N 3N 1N 1B 1H 0E", TwoDays(106, 107, 101)));
        script.Setup(1001, MergeCommand.StoreToBag(2), 1);
        script.Show();
        foreach (int order in new[] { 101, 104, 102, 106, 107 })
            script.Progress(order);
        script.Do(MergeCommand.DeliverOrder(106));
        script.Do(MergeCommand.DeliverOrder(107));
        script.Progress(101);
        script.Progress(107);
        const string stored = " [1N 3N 0E 1B 1H 0E] 100/100/100 depot[] bag[1] day1 orders[000]";
        return script.Case("order-progress",
            "state" + stored,
            "progress #101 owned[2] deliverable", "progress #104 owned[2] short", "progress #102 owned[0,1] short",
            "progress #106 owned[2,2] short", "progress #107 owned[2,2] deliverable",
            "NotEnoughPieces" + stored,
            "None [0E 3N 0E 1B 1H 0E] 100/104/100 depot[] bag[] day1 orders[010] " +
            "Deliver 1 from 0 to #107; Deliver 1 from bag0 to #107; Order #107 done at 1; Res Gold+4 from -1",
            "progress #101 owned[0] short", "progress #107 owned[0,0] short");
    }

    /// <summary>状态行：棋盘、资源、临时奖励仓、背包、经营日和当天订单。</summary>
    private sealed class Script(MergeRules rules) : CaseScript(rules)
    {
        protected override string State(IMergeQuery state, bool full)
        {
            var cells = Enumerable.Range(0, state.Cells.Count)
                .Select(cell => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}");
            return $"[{string.Join(" ", cells)}] {state.Stamina}/{state.Gold}/{state.Diamond} " +
                $"depot[{string.Join(",", state.RewardDepot)}] bag[{string.Join(",", state.Backpack)}] day{state.Day} " +
                $"orders[{string.Concat(state.OrderDone.Select(done => done ? '1' : '0'))}]" +
                (state.DayRewardReady ? " ready" : "");
        }
    }

    private static FixedCase Signing()
    {
        var rules = Rules(2, "1N 3N", [new(1, [], [103]), new(2, [], [201])],
            schedules: [new MergeSchedule(81, 1, 22, 1, [1], true)]);
        var game = MergeGame.Create(rules, OpeningTime);
        game.Submit(MergeCommand.DeliverOrder(103), 1, OpeningTime);
        var observed = new List<string>();
        void Check(bool ok, string name) => observed.Add(ok ? name : "failed " + name);
        var left = new ScheduleInk.Stroke(0) { Points = { new(0, 0), new(40, 80) } };
        var right = new ScheduleInk.Stroke(1) { Points = { new(100, 80), new(400, 260) } };
        var ink = ScheduleInk.Create([left, right]);
        var wire = ink.Copy();
        var photo = MergeCommand.RecordSchedulePhoto(1, 81, 1, ink);
        var claim = MergeCommand.ClaimScheduleReward(1, 81);
        Check(MergeCommand.TryCreate(photo.Kind, 1, 81, 1, out var decoded, wire) && photo.Equals(decoded), "round trip");
        wire[0] = 7;
        left.Points.Clear();
        Check(ink.Equals(decoded.Ink) && ink.Unpack()[0].Points.Count == 2, "immutable");
        bool Invalid(byte[] bytes) => !MergeCommand.TryCreate(photo.Kind, 1, 81, 1, out _, bytes);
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
        Check(!MergeCommand.TryCreate(claim.Kind, 1, 81, 0, out _, ink.Copy()), "non photo");
        var before = game.SaveState();
        var empty = game.Submit(MergeCommand.RecordSchedulePhoto(1, 81, 1), 2, OpeningTime);
        Check(empty.Rejection == MergeRejection.InvalidPhotoChoice && game.SaveState().SequenceEqual(before), "no blank");
        var preset = game.Clone();
        preset.Submit(MergeCommand.RecordSchedulePhoto(1, 81, 1, ScheduleInk.Flower), 3, OpeningTime);
        game.Submit(decoded, 3, OpeningTime);
        Check(game.State.DayRewardReady && preset.State.Photos.Single().Ink.IsFlower &&
              game.ComputeStateDigest(3) != preset.ComputeStateDigest(3), "different results");
        var saved = game.SaveState();
        game = MergeGame.Restore(rules, saved);
        Check(ink.Equals(game.State.Photos.Single().Ink) &&
              game.Submit(photo, 4, OpeningTime).Rejection == MergeRejection.ScheduleNotReady, "restore and reject duplicate");
        game.Submit(claim, 5, OpeningTime);
        var paid = game.SaveState();
        game = MergeGame.Restore(rules, paid);
        Check(game.State.Day == 2 && ink.Equals(game.State.Photos.Single().Ink) &&
              game.Submit(claim, 6, OpeningTime).Rejection == MergeRejection.DayRewardNotReady &&
              paid.SequenceEqual(game.SaveState()), "claim once");
        return new FixedCase("schedule-signed-photo", ["round trip", "immutable", "version format length",
            "bounds and empty strokes", "non photo", "no blank", "different results",
            "restore and reject duplicate", "claim once"], observed.ToArray());
    }

    private static FixedCase Schedule()
    {
        var rules = Rules(2, "1N 3N", [new(1, [new RewardEntry(RewardType.Diamond, 0, 8)], [103]),
            new(2, [], [201]), new(3, [], [101])], schedules: [new MergeSchedule(81, 1, 22, 4, [5, 7])]);
        var game = MergeGame.Create(rules, OpeningTime);
        long sequence = 0;
        var actual = new List<string>();
        void Apply(MergeCommand command)
        {
            var before = game.SaveState();
            var result = game.Submit(command, ++sequence, OpeningTime);
            if (result.Rejection != MergeRejection.None)
            {
                actual.Add($"{result.Rejection} unchanged={before.SequenceEqual(game.SaveState())}");
                return;
            }
            var restored = MergeGame.Restore(rules, game.SaveState());
            if (restored.ComputeStateDigest(sequence) != game.ComputeStateDigest(sequence))
                throw new InvalidDataException("Schedule restore diverged");
            game = restored;
            var state = game.State;
            actual.Add($"{state.Day}/{state.Diamond}/{state.DayRewardReady}/" +
                string.Join(",", state.Photos.Select(p => $"{p.AlbumId}:{p.Choice}")) + " " +
                string.Join(",", result.Events.Select(e => e.Kind)));
        }
        var photo = MergeCommand.RecordSchedulePhoto(1, 81, 7);
        var claim = MergeCommand.ClaimScheduleReward(1, 81);
        Apply(photo);
        Apply(MergeCommand.DeliverOrder(103));
        Apply(claim);
        Apply(MergeCommand.RecordSchedulePhoto(1, 81, 3));
        Apply(MergeCommand.RecordSchedulePhoto(2, 81, 7));
        Apply(MergeCommand.RecordSchedulePhoto(1, 81, 7, ScheduleInk.Flower));
        Apply(photo);
        Apply(photo);
        Apply(MergeCommand.ClaimDayReward());
        Apply(MergeCommand.ClaimScheduleReward(1, 82));
        Apply(claim);
        Apply(claim);
        Apply(MergeCommand.DeliverOrder(201));
        Apply(MergeCommand.ClaimDayReward());
        return new FixedCase("schedule-photo-and-claim", [
            "ScheduleNotReady unchanged=True", "1/100/False/ PieceDelivered,OrderDelivered,ResourceChanged",
            "DayRewardNotReady unchanged=True", "InvalidPhotoChoice unchanged=True", "ScheduleNotReady unchanged=True",
            "InvalidPhotoChoice unchanged=True",
            "1/100/True/22:7 SchedulePhotoRecorded,DayRewardReady", "ScheduleNotReady unchanged=True",
            "DayRewardNotReady unchanged=True", "DayRewardNotReady unchanged=True",
            "2/108/False/22:7 DayAdvanced,ResourceChanged", "DayRewardNotReady unchanged=True",
            "2/108/True/22:7 PieceDelivered,OrderDelivered,ResourceChanged,DayRewardReady",
            "3/108/False/22:7 DayAdvanced"], actual.ToArray());
    }

    private static MergeRules Rules(int width, string cells, MergeDay[] days, Dictionary<int, RewardEntry[]>? rewards = null,
        MergeSchedule[]? schedules = null)
    {
        var initial = InitialCells(width, cells, rewards);
        MergePiece Piece(int id, int chain, int level, int result) => new(id: id, kind: PieceKind.Product, resourceType: null,
            level: level, chainId: chain, mergeResultId: result, resourceValue: 0, bubbleReleasePrice: 0,
            disposal: PieceDisposal.Delete, sellPrice: 0, shopDiamondPrice: 0, afterMergeDrops: [], emitter: null);
        MergeOrder Order(int id, (int Piece, int Count)[] needs, params RewardEntry[] gives) =>
            new(id, needs.Select(need => new PieceCount(need.Piece, need.Count)).ToArray(), gives);
        RewardEntry Gold(int count) => new(RewardType.Gold, 0, count);
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "order-case", "v1", 7)],
            Settings = Settings(backpackInitialSlots: 4, backpackMaxSlots: 4),
            Pieces = [Piece(1, 1, 1, 2), Piece(2, 1, 2, 0), Piece(3, 2, 1, 0), Piece(5, 3, 1, 0)],
            CellStates = CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders =
            [
                Order(101, [(1, 2)], Gold(10)),
                Order(102, [(2, 1), (3, 1)], Gold(5), new RewardEntry(RewardType.Piece, 5, 1)),
                Order(103, [(1, 1)], Gold(1)),
                Order(104, [(1, 3)], Gold(12)),
                Order(105, [(3, 1), (2, 1)], Gold(2)),
                Order(106, [(1, 1), (1, 2)], Gold(6)),
                Order(107, [(1, 1), (1, 1)], Gold(4)),
                Order(201, [(3, 1)], Gold(7))
            ],
            Days = days,
            Schedules = schedules ?? [],
            Shop = Shop()
        });
    }
}
