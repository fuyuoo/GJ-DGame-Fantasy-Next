using DGame.SharedGameplay;

/// <summary>
/// 生产规则的固定用例（发射器、体力、气泡、资源棋子、临时奖励仓）：受控配置，预期逐条按 spec #4「共享玩法」手工推导。
/// 掉落袋的抽取顺序用独立实现的 SplitMix64 按「种子 7、指令序号」算出，不经被测代码。
/// 格子写法同 <see cref="RuleCases"/>，另加「@到期时间」表示气泡、「~恢复时间」表示发射器各层次数都用完。
/// 开局时间 1000；每条指令的序号按提交顺序从 1 递增（含被拒绝和不打印的铺垫指令）。
/// 受控棋子表：
/// 1→2→3（合成出 2 必掉 60 秒气泡 7，合成出 3 必掉不带气泡的 9）；5 链顶；7→8（气泡释放价 4，合成出 8 的掉落只有「不掉落」）；
/// 13→14；资源棋子 9 金币 3、11 体力 5、12 钻石 2；
/// 发射器 20（袋 [1]，每层 3 次 × 2 层，充能 60 秒，跳过系数 7）、21（袋 [1×2, 5×1]，10 次 × 1 层）、
/// 22（袋 [1]，2 次 × 1 层，耗尽后变成 5）、23（非手动）、24（袋 [1]，10 次 × 1 层）。
/// </summary>
internal static class ProductionCases
{
    private const long OpeningTime = 1000;
    private const string StateLetters = "?ENBHDMR";

    public static FixedCase[] Run() =>
    [
        EmitterTap(), EmitterRejections(), EmitterBag(), EmitterLayers(), EmitterDepleted(), SkipCharge(),
        StaminaRecover(), BubbleDrop(), BubbleReleaseAndPop(), BubbleExpire(), CollectResource(), ClaimReward(),
        OfflineSettle(), ProductionRoundTrip(), GmGenerate()
    ];

    /// <summary>产出落在曼哈顿距离最近的空格，同距离先 X 后 Y；每次扣 1 体力；满盘拒绝且不扣。</summary>
    private static FixedCase EmitterTap()
    {
        var script = new Script(Rules(3, "0E 0E 0E 5N 24N 0E 0E 0E 0E"));
        script.Open();
        for (int i = 1; i <= 8; i++)
            script.Do(OpeningTime + i, MergeCommand.TapEmitter(4));
        return script.Case("emitter-tap",
            "open [0E 0E 0E 5N 24N 0E 0E 0E 0E] 100/100/100 depot[] t1000",
            "None [0E 1N 0E 5N 24N 0E 0E 0E 0E] 99/100/100 depot[] t1001 Res Stamina-1 from 4; Spawn 1 4>1",
            "None [0E 1N 0E 5N 24N 0E 0E 1N 0E] 98/100/100 depot[] t1002 Res Stamina-1 from 4; Spawn 1 4>7",
            "None [0E 1N 0E 5N 24N 1N 0E 1N 0E] 97/100/100 depot[] t1003 Res Stamina-1 from 4; Spawn 1 4>5",
            "None [1N 1N 0E 5N 24N 1N 0E 1N 0E] 96/100/100 depot[] t1004 Res Stamina-1 from 4; Spawn 1 4>0",
            "None [1N 1N 0E 5N 24N 1N 1N 1N 0E] 95/100/100 depot[] t1005 Res Stamina-1 from 4; Spawn 1 4>6",
            "None [1N 1N 1N 5N 24N 1N 1N 1N 0E] 94/100/100 depot[] t1006 Res Stamina-1 from 4; Spawn 1 4>2",
            "None [1N 1N 1N 5N 24N 1N 1N 1N 1N] 93/100/100 depot[] t1007 Res Stamina-1 from 4; Spawn 1 4>8",
            "BoardFull [1N 1N 1N 5N 24N 1N 1N 1N 1N] 93/100/100 depot[] t1007");
    }

    /// <summary>非手动发射器、普通棋子、半遮罩里的发射器、空格、越界都点不了；体力不足拒绝且不扣，耗体力取配置。</summary>
    private static FixedCase EmitterRejections()
    {
        var script = new Script(Rules(4, "23N 5N 20H 0E"));
        script.Open();
        foreach (int cell in new[] { 0, 1, 2, 3, 4, -1 })
            script.Do(1001, MergeCommand.TapEmitter(cell));

        var costly = new Script(Rules(2, "20N 0E 0E 0E", Settings(emitterCost: 3, stamina: 5)));
        costly.Do(1001, MergeCommand.TapEmitter(0));
        costly.Do(1002, MergeCommand.TapEmitter(0));
        return script.Case("emitter-reject", costly,
            "open [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "NotEmitter [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "NotEmitter [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "CellLocked [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "CellLocked [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "CellOutOfBounds [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "CellOutOfBounds [23N 5N 20H 0E] 100/100/100 depot[] t1000",
            "None [20N 0E 1N 0E] 2/100/100 depot[] t1001 Res Stamina-3 from 0; Spawn 1 0>2",
            "NotEnoughStamina [20N 0E 1N 0E] 2/100/100 depot[] t1001");
    }

    /// <summary>掉落袋不放回：每 3 次正好抽出两个 1 和一个 5，抽空后补满再抽。</summary>
    private static FixedCase EmitterBag()
    {
        var script = new Script(Rules(7, "21N 0E 0E 0E 0E 0E 0E"));
        for (int i = 1; i <= 6; i++)
            script.Do(OpeningTime + i, MergeCommand.TapEmitter(0));
        return script.Case("emitter-bag",
            "None [21N 1N 0E 0E 0E 0E 0E] 99/100/100 depot[] t1001 Res Stamina-1 from 0; Spawn 1 0>1",
            "None [21N 1N 5N 0E 0E 0E 0E] 98/100/100 depot[] t1002 Res Stamina-1 from 0; Spawn 5 0>2",
            "None [21N 1N 5N 1N 0E 0E 0E] 97/100/100 depot[] t1003 Res Stamina-1 from 0; Spawn 1 0>3",
            "None [21N 1N 5N 1N 1N 0E 0E] 96/100/100 depot[] t1004 Res Stamina-1 from 0; Spawn 1 0>4",
            "None [21N 1N 5N 1N 1N 5N 0E] 95/100/100 depot[] t1005 Res Stamina-1 from 0; Spawn 5 0>5",
            "None [21N 1N 5N 1N 1N 5N 1N] 94/100/100 depot[] t1006 Res Stamina-1 from 0; Spawn 1 0>6");
    }

    /// <summary>
    /// spec 的例子：2 层、每层 3 次、充能 60 秒。每层从第一次被使用起计时，两层都用完时拒绝，
    /// 第 1 层满 60 秒恢复；长时间离线后各层都恢复，体力也按时间补回。
    /// </summary>
    private static FixedCase EmitterLayers()
    {
        var script = new Script(Rules(5, "20N" + Empties(14)), cells: [0]);
        foreach (long time in new long[] { 1000, 1000, 1000, 1010, 1010, 1010, 1011, 1059, 1060, 1060, 1060 })
            script.Do(time, MergeCommand.TapEmitter(0));
        script.Project(1070);
        script.Do(1069, MergeCommand.TapEmitter(0));
        script.Do(5000, MergeCommand.TapEmitter(0));
        return script.Case("emitter-layers",
            "None [0:20N] 99/100/100 depot[] t1000 Res Stamina-1 from 0; Spawn 1 0>5",
            "None [0:20N] 98/100/100 depot[] t1000 Res Stamina-1 from 0; Spawn 1 0>1",
            "None [0:20N] 97/100/100 depot[] t1000 Res Stamina-1 from 0; Spawn 1 0>10",
            "None [0:20N] 96/100/100 depot[] t1010 Res Stamina-1 from 0; Spawn 1 0>6",
            "None [0:20N] 95/100/100 depot[] t1010 Res Stamina-1 from 0; Spawn 1 0>2",
            "None [0:20N~1060] 94/100/100 depot[] t1010 Res Stamina-1 from 0; Spawn 1 0>11",
            "EmitterCharging [0:20N~1060] 94/100/100 depot[] t1010",
            "EmitterCharging [0:20N~1060] 94/100/100 depot[] t1010",
            "None [0:20N] 93/100/100 depot[] t1060 Res Stamina-1 from 0; Spawn 1 0>7",
            "None [0:20N] 92/100/100 depot[] t1060 Res Stamina-1 from 0; Spawn 1 0>3",
            "None [0:20N~1070] 91/100/100 depot[] t1060 Res Stamina-1 from 0; Spawn 1 0>12",
            "project 1070 [0:20N] 91/100/100",
            "EmitterCharging [0:20N~1070] 91/100/100 depot[] t1060",
            "None [0:20N] 99/100/100 depot[] t5000 Res Stamina-1 from 0; Spawn 1 0>8");
    }

    /// <summary>配置了耗尽物的发射器用完全部次数后变成耗尽物，之后不再是发射器。</summary>
    private static FixedCase EmitterDepleted()
    {
        var script = new Script(Rules(4, "22N 0E 0E 0E"));
        for (int i = 1; i <= 3; i++)
            script.Do(OpeningTime + i, MergeCommand.TapEmitter(0));
        return script.Case("emitter-depleted",
            "None [22N 1N 0E 0E] 99/100/100 depot[] t1001 Res Stamina-1 from 0; Spawn 1 0>1",
            "None [5N 1N 1N 0E] 98/100/100 depot[] t1002 Res Stamina-1 from 0; Spawn 1 0>2; Depleted 0=5",
            "NotEmitter [5N 1N 1N 0E] 98/100/100 depot[] t1002");
    }

    /// <summary>
    /// 跳过充能只补满最快恢复的那一层；价格先取序列 [0, 3]，用完后取 max(最低价 2, ceil(7 × 剩余秒 / 60))；
    /// 没在充能、钻石不足、不是发射器都拒绝。第二局价格序列为空、最低价 5：剩 1 秒时按最低价收。
    /// </summary>
    private static FixedCase SkipCharge()
    {
        var script = new Script(Rules(5, "20N" + Empties(19), Settings(diamond: 10, skipPrices: [0, 3], skipMin: 2)), cells: [0]);
        var tap = MergeCommand.TapEmitter(0);
        var skip = MergeCommand.SkipCharge(0);
        script.Do(1000, skip);
        script.Setup(1000, tap, 3);
        script.Setup(1020, tap, 3);
        script.Show();
        script.Do(1030, skip);
        script.Do(1030, skip);
        script.Setup(1030, tap, 3);
        script.Show();
        script.Do(1040, skip);
        script.Setup(1040, tap, 3);
        script.Show();
        // 第 1 层 1090 恢复，剩 50 秒：ceil(350 / 60) = 6。
        script.Do(1040, skip);
        script.Setup(1085, tap, 3);
        script.Show();
        // 第 2 层 1100 恢复，剩 15 秒：ceil(105 / 60) = 2，钻石只剩 1。
        script.Do(1085, skip);
        script.Do(1085, MergeCommand.SkipCharge(1));

        var minimum = new Script(Rules(5, "20N" + Empties(19), Settings(skipPrices: [], skipMin: 5)), cells: [0]);
        minimum.Setup(1000, tap, 6);
        minimum.Do(1059, skip);
        return script.Case("skip-charge", minimum,
            "NotCharging [0:20N] 100/100/10 depot[] t1000",
            "state [0:20N~1060] 94/100/10 depot[] t1020",
            "None [0:20N] 94/100/10 depot[] t1030 SkipCharge 0",
            "NotCharging [0:20N] 94/100/10 depot[] t1030",
            "state [0:20N~1080] 91/100/10 depot[] t1030",
            "None [0:20N] 91/100/7 depot[] t1040 Res Diamond-3 from 0; SkipCharge 0",
            "state [0:20N~1090] 88/100/7 depot[] t1040",
            "None [0:20N] 88/100/1 depot[] t1040 Res Diamond-6 from 0; SkipCharge 0",
            "state [0:20N~1100] 85/100/1 depot[] t1085",
            "NotEnoughDiamond [0:20N~1100] 85/100/1 depot[] t1085",
            "NotEmitter [0:20N~1100] 85/100/1 depot[] t1085",
            "None [0:20N] 94/100/95 depot[] t1059 Res Diamond-5 from 0; SkipCharge 0");
    }

    /// <summary>
    /// 体力上限 10、每 120 秒恢复 1 点：不满一个间隔不恢复，余数保留，离线跨度只补到上限；
    /// 资源棋子可以把体力加到超过上限，超过期间不恢复；从不低于上限降到上限以下时，从那条指令的时间起算。
    /// 每行末尾的 a 是体力恢复的计时起点。
    /// </summary>
    private static FixedCase StaminaRecover()
    {
        var script = new Script(Rules(5, "24N 11N" + Empties(18), Settings(staminaMax: 10, stamina: 10)), cells: [], anchor: true);
        var tap = MergeCommand.TapEmitter(0);
        script.Do(1000, tap);
        script.Project(1119);
        script.Project(1120);
        script.Setup(1000, tap, 2);
        script.Do(1250, tap);
        script.Do(1359, tap);
        script.Do(1360, tap);
        script.Do(100000, tap);
        script.Do(100010, MergeCommand.CollectResource(1));
        script.Do(100500, tap);
        script.Setup(100500, tap, 3);
        script.Do(100600, tap);
        script.Do(100719, tap);
        script.Do(100720, tap);
        return script.Case("stamina-recover",
            "None 9/100/100 depot[] t1000 a1000 Res Stamina-1 from 0; Spawn 1 0>5",
            "project 1119 9/100/100 a1000",
            "project 1120 10/100/100 a1120",
            "None 8/100/100 depot[] t1250 a1240 Res Stamina-1 from 0; Spawn 1 0>2",
            "None 7/100/100 depot[] t1359 a1240 Res Stamina-1 from 0; Spawn 1 0>15",
            "None 7/100/100 depot[] t1360 a1360 Res Stamina-1 from 0; Spawn 1 0>11",
            "None 9/100/100 depot[] t100000 a100000 Res Stamina-1 from 0; Spawn 1 0>7",
            "None 14/100/100 depot[] t100010 a100000 Collect 11 from 1; Res Stamina+5 from 1",
            "None 13/100/100 depot[] t100500 a100500 Res Stamina-1 from 0; Spawn 1 0>1",
            "None 9/100/100 depot[] t100600 a100600 Res Stamina-1 from 0; Spawn 1 0>8",
            "None 8/100/100 depot[] t100719 a100600 Res Stamina-1 from 0; Spawn 1 0>4",
            "None 8/100/100 depot[] t100720 a100720 Res Stamina-1 from 0; Spawn 1 0>17");
    }

    /// <summary>
    /// 合成后按结果棋子的掉落配置掉在离目标格最近的空格：配了秒数的带气泡，秒数为 0 的是普通棋子。
    /// 气泡可以移动和换位（计时跟着走），不能作为目标；到期后在下一条指令前变成替换棋子 9。
    /// </summary>
    private static FixedCase BubbleDrop()
    {
        var script = new Script(Rules(4, "1N 1N 1N 1N 0E 0E 5N 5N"));
        script.Open();
        script.Do(1001, MergeCommand.Drag(0, 1));
        script.Do(1002, MergeCommand.Drag(2, 3));
        script.Do(1003, MergeCommand.Drag(0, 4));
        script.Do(1004, MergeCommand.Drag(4, 2));
        script.Do(1005, MergeCommand.Drag(1, 3));
        script.Do(1006, MergeCommand.Drag(4, 1));
        script.Do(1061, MergeCommand.Drag(4, 5));
        return script.Case("bubble-drop",
            "open [1N 1N 1N 1N 0E 0E 5N 5N] 100/100/100 depot[] t1000",
            "None [7B@1061 2N 1N 1N 0E 0E 5N 5N] 100/100/100 depot[] t1001 Merge 0>1 =2; Spawn 7 1>0 bubble 60s",
            "None [7B@1061 2N 7B@1062 2N 0E 0E 5N 5N] 100/100/100 depot[] t1002 Merge 2>3 =2; Spawn 7 3>2 bubble 60s",
            "None [0E 2N 7B@1062 2N 7B@1061 0E 5N 5N] 100/100/100 depot[] t1003 Move 0>4 7",
            "TargetLocked [0E 2N 7B@1062 2N 7B@1061 0E 5N 5N] 100/100/100 depot[] t1003",
            "None [0E 9N 7B@1062 3N 7B@1061 0E 5N 5N] 100/100/100 depot[] t1005 Merge 1>3 =3; Spawn 9 3>1",
            "None [0E 7B@1061 7B@1062 3N 9N 0E 5N 5N] 100/100/100 depot[] t1006 Swap 4<>1 7/9",
            "None [0E 9N 7B@1062 3N 0E 9N 5N 5N] 100/100/100 depot[] t1061 BubbleEnd 1=9 expired; Move 4>5 9");
    }

    /// <summary>
    /// 释放气泡保留原棋子并转普通格：价格先取序列 [0]，用完后取棋子的气泡释放价 4；钻石不足拒绝。
    /// 戳破免费，变成替换棋子 9。不是气泡的格子两种操作都拒绝。释放出的 7 可以照常合成，结果 8 的掉落配置只有「不掉落」。
    /// </summary>
    private static FixedCase BubbleReleaseAndPop()
    {
        var script = new Script(Rules(4, "1N 1N 1N 1N 1N 1N 0E 0E", Settings(diamond: 5)));
        script.Open();
        script.Do(1001, MergeCommand.Drag(0, 1));
        script.Do(1002, MergeCommand.Drag(2, 3));
        script.Do(1003, MergeCommand.Drag(4, 5));
        script.Do(1004, MergeCommand.ReleaseBubble(1));
        script.Do(1004, MergeCommand.ReleaseBubble(9));
        script.Do(1004, MergeCommand.PopBubble(1));
        script.Do(1004, MergeCommand.ReleaseBubble(0));
        script.Do(1005, MergeCommand.ReleaseBubble(2));
        script.Do(1006, MergeCommand.ReleaseBubble(4));
        script.Do(1007, MergeCommand.PopBubble(4));
        script.Do(1008, MergeCommand.Drag(0, 2));
        return script.Case("bubble-release-pop",
            "open [1N 1N 1N 1N 1N 1N 0E 0E] 100/100/5 depot[] t1000",
            "None [7B@1061 2N 1N 1N 1N 1N 0E 0E] 100/100/5 depot[] t1001 Merge 0>1 =2; Spawn 7 1>0 bubble 60s",
            "None [7B@1061 2N 7B@1062 2N 1N 1N 0E 0E] 100/100/5 depot[] t1002 Merge 2>3 =2; Spawn 7 3>2 bubble 60s",
            "None [7B@1061 2N 7B@1062 2N 7B@1063 2N 0E 0E] 100/100/5 depot[] t1003 Merge 4>5 =2; Spawn 7 5>4 bubble 60s",
            "NotBubble [7B@1061 2N 7B@1062 2N 7B@1063 2N 0E 0E] 100/100/5 depot[] t1003",
            "CellOutOfBounds [7B@1061 2N 7B@1062 2N 7B@1063 2N 0E 0E] 100/100/5 depot[] t1003",
            "NotBubble [7B@1061 2N 7B@1062 2N 7B@1063 2N 0E 0E] 100/100/5 depot[] t1003",
            "None [7N 2N 7B@1062 2N 7B@1063 2N 0E 0E] 100/100/5 depot[] t1004 Release 0=7",
            "None [7N 2N 7N 2N 7B@1063 2N 0E 0E] 100/100/1 depot[] t1005 Res Diamond-4 from 2; Release 2=7",
            "NotEnoughDiamond [7N 2N 7N 2N 7B@1063 2N 0E 0E] 100/100/1 depot[] t1005",
            "None [7N 2N 7N 2N 9N 2N 0E 0E] 100/100/1 depot[] t1007 BubbleEnd 4=9 popped",
            "None [0E 2N 8N 2N 9N 2N 0E 0E] 100/100/1 depot[] t1008 Merge 0>2 =8");
    }

    /// <summary>
    /// 气泡到期按时间投影可见但不改状态；被拒绝的指令不保留时间结算；
    /// 离线很久后先结算到期，所以戳破被拒（已不是气泡），收取的是替换出的金币棋子。
    /// </summary>
    private static FixedCase BubbleExpire()
    {
        var script = new Script(Rules(4, "1N 1N 0E 0E"));
        script.Do(1001, MergeCommand.Drag(0, 1));
        script.Project(1060);
        script.Project(1061);
        script.Show();
        script.Do(2000, MergeCommand.Drag(2, 3));
        script.Do(90000, MergeCommand.PopBubble(0));
        script.Do(90000, MergeCommand.CollectResource(0));
        return script.Case("bubble-expire",
            "None [7B@1061 2N 0E 0E] 100/100/100 depot[] t1001 Merge 0>1 =2; Spawn 7 1>0 bubble 60s",
            "project 1060 [7B@1061 2N 0E 0E] 100/100/100",
            "project 1061 [9N 2N 0E 0E] 100/100/100",
            "state [7B@1061 2N 0E 0E] 100/100/100 depot[] t1001",
            "EmptySource [7B@1061 2N 0E 0E] 100/100/100 depot[] t1001",
            "NotBubble [7B@1061 2N 0E 0E] 100/100/100 depot[] t1001",
            "None [0E 2N 0E 0E] 100/103/100 depot[] t90000 BubbleEnd 0=9 expired; Collect 9 from 0; Res Gold+3 from 0");
    }

    /// <summary>资源棋子按收取值入账后移除，体力可以超过上限 100；普通棋子、半遮罩里的资源棋子、空格、越界拒绝。</summary>
    private static FixedCase CollectResource()
    {
        var script = new Script(Rules(5, "9N 11N 12N 5N 11H"));
        script.Open();
        int time = 1001;
        foreach (int cell in new[] { 0, 1, 2, 3, 4, 0, 5 })
            script.Do(time++, MergeCommand.CollectResource(cell));
        return script.Case("collect-resource",
            "open [9N 11N 12N 5N 11H] 100/100/100 depot[] t1000",
            "None [0E 11N 12N 5N 11H] 100/103/100 depot[] t1001 Collect 9 from 0; Res Gold+3 from 0",
            "None [0E 0E 12N 5N 11H] 105/103/100 depot[] t1002 Collect 11 from 1; Res Stamina+5 from 1",
            "None [0E 0E 0E 5N 11H] 105/103/102 depot[] t1003 Collect 12 from 2; Res Diamond+2 from 2",
            "NotResource [0E 0E 0E 5N 11H] 105/103/102 depot[] t1003",
            "CellLocked [0E 0E 0E 5N 11H] 105/103/102 depot[] t1003",
            "CellLocked [0E 0E 0E 5N 11H] 105/103/102 depot[] t1003",
            "CellOutOfBounds [0E 0E 0E 5N 11H] 105/103/102 depot[] t1003");
    }

    /// <summary>临时奖励仓按棋子 ID 领取最后入仓的那一个，放到行优先第一个空格；仓里没有、满盘都拒绝。</summary>
    private static FixedCase ClaimReward()
    {
        var script = new Script(Rules(3, "13N 13N 5R 5N 0E 5N", rewards: new()
        {
            [2] = [new RewardEntry(RewardType.Piece, 5, 1), new RewardEntry(RewardType.Piece, 1, 1), new RewardEntry(RewardType.Piece, 5, 1)]
        }));
        script.Open();
        script.Do(1001, MergeCommand.ClaimReward(5));
        script.Do(1002, MergeCommand.Drag(0, 1));
        script.Do(1003, MergeCommand.ClaimReward(5));
        script.Do(1004, MergeCommand.ClaimReward(1));
        script.Do(1005, MergeCommand.ClaimReward(5));
        script.Do(1005, MergeCommand.ClaimReward(1));
        return script.Case("claim-reward",
            "open [13N 13N 5R 5N 0E 5N] 100/100/100 depot[] t1000",
            "NotInDepot [13N 13N 5R 5N 0E 5N] 100/100/100 depot[] t1000",
            "None [0E 14N 5H 5N 0E 5N] 100/100/100 depot[5,1,5] t1002 Merge 0>1 =14; State 2=HalfMask by 1; " +
            "Depot 5 x1 from 2; Depot 1 x1 from 2; Depot 5 x1 from 2",
            "None [5N 14N 5H 5N 0E 5N] 100/100/100 depot[5,1] t1003 Claim 5>0",
            "None [5N 14N 5H 5N 1N 5N] 100/100/100 depot[5] t1004 Claim 1>4",
            "BoardFull [5N 14N 5H 5N 1N 5N] 100/100/100 depot[5] t1004",
            "NotInDepot [5N 14N 5H 5N 1N 5N] 100/100/100 depot[5] t1004");
    }

    /// <summary>
    /// 离线跨度结算：体力（上限 10）、发射器充能、气泡到期一次结算到位；
    /// 中间多结算几次（1100、3000）和直接结算到 6000 得到逐字节相同的状态。
    /// </summary>
    private static FixedCase OfflineSettle()
    {
        var script = OfflineScript();
        script.Project(1059);
        script.Project(1060);
        var split = script.Game.Clone();
        script.Do(6000, MergeCommand.Drag(3, 7));
        split.Submit(MergeCommand.Drag(3, 7), 8, 1100);
        split.Submit(MergeCommand.Drag(7, 3), 9, 3000);
        split.Submit(MergeCommand.Drag(3, 7), 10, 6000);
        script.Note($"split settle equals direct {split.SaveState().SequenceEqual(script.Game.SaveState())}");
        return script.Case("offline-settle",
            "open [20N 1N 1N 0E 0E 0E 0E 0E 0E 0E 0E 0E] 10/100/100 depot[] t1000 a1000",
            "None [20N 7B@1060 2N 0E 0E 0E 0E 0E 0E 0E 0E 0E] 10/100/100 depot[] t1000 a1000 Merge 1>2 =2; Spawn 7 2>1 bubble 60s",
            "state [20N~1060 7B@1060 2N 1N 1N 1N 1N 0E 1N 1N 0E 0E] 4/100/100 depot[] t1000 a1000",
            "project 1059 [20N~1060 7B@1060 2N 1N 1N 1N 1N 0E 1N 1N 0E 0E] 4/100/100 a1000",
            "project 1060 [20N 9N 2N 1N 1N 1N 1N 0E 1N 1N 0E 0E] 4/100/100 a1000",
            "None [20N 9N 2N 0E 1N 1N 1N 1N 1N 1N 0E 0E] 10/100/100 depot[] t6000 a6000 BubbleEnd 1=9 expired; Move 3>7 1",
            "split settle equals direct True");
    }

    /// <summary>合成出一个气泡，再把发射器两层都用完：体力 4，发射器 1060 恢复第 1 层，气泡 1060 到期。</summary>
    private static Script OfflineScript()
    {
        var script = new Script(Rules(4, "20N 1N 1N 0E" + Empties(8), Settings(staminaMax: 10, stamina: 10)), anchor: true);
        script.Open();
        script.Do(1000, MergeCommand.Drag(1, 2));
        script.Setup(1000, MergeCommand.TapEmitter(0), 6);
        script.Show();
        return script;
    }

    /// <summary>发射器状态和气泡计时随存档原样恢复，恢复后继续执行结果相同；次数越界、普通格带气泡计时、截断和多余字节都被拒绝。</summary>
    private static FixedCase ProductionRoundTrip()
    {
        var script = OfflineScript();
        var rules = script.Game.Rules;
        var saved = script.Game.SaveState();
        var restored = MergeGame.Restore(rules, saved);
        script.Note($"same digest {restored.ComputeStateDigest(7) == script.Game.ComputeStateDigest(7)}");
        restored.Submit(MergeCommand.TapEmitter(0), 8, 1060);
        script.Game.Submit(MergeCommand.TapEmitter(0), 8, 1060);
        script.Note($"continues the same {restored.SaveState().SequenceEqual(script.Game.SaveState())}");

        // 存档布局：44 字节头；每格 = 棋子 4 + 状态 1 + 气泡到期 8 + 有无发射器状态 1；
        // 第 0 格的发射器状态 = 层数 4 + 每层（次数 4 + 恢复时间 8）+ 掉落袋项数 4，所以第 1 格从 44 + 46 = 90 开始。
        string Restore(Action<List<byte>> corrupt)
        {
            var bytes = saved.ToList();
            corrupt(bytes);
            try
            {
                MergeGame.Restore(rules, bytes.ToArray());
                return "restored";
            }
            catch (InvalidDataException)
            {
                return "rejected";
            }
        }
        script.Note("emitter uses out of range " + Restore(bytes => bytes[62] = 9));
        script.Note("bubble timer on normal cell " + Restore(bytes => bytes[94] = (byte)CellState.Normal));
        script.Note("truncated " + Restore(bytes => bytes.RemoveAt(bytes.Count - 1)));
        script.Note("trailing byte " + Restore(bytes => bytes.Add(0)));
        return script.Case("production-roundtrip",
            "open [20N 1N 1N 0E 0E 0E 0E 0E 0E 0E 0E 0E] 10/100/100 depot[] t1000 a1000",
            "None [20N 7B@1060 2N 0E 0E 0E 0E 0E 0E 0E 0E 0E] 10/100/100 depot[] t1000 a1000 Merge 1>2 =2; Spawn 7 2>1 bubble 60s",
            "state [20N~1060 7B@1060 2N 1N 1N 1N 1N 0E 1N 1N 0E 0E] 4/100/100 depot[] t1000 a1000",
            "same digest True", "continues the same True", "emitter uses out of range rejected",
            "bubble timer on normal cell rejected", "truncated rejected", "trailing byte rejected");
    }

    /// <summary>
    /// GM 生成：宿主不接受时拒绝；接受时在空格生成棋子或气泡、往临时奖励仓放棋子，
    /// 生成的气泡和棋子与自然产生的一样可以释放、收取、领取、到期。参数不对（格子有棋子、棋子表里没有、秒数为负、越界）拒绝。
    /// 不指定格子时落在行优先第一个空格，没有空格拒绝。
    /// </summary>
    private static FixedCase GmGenerate()
    {
        var script = new Script(Rules(4, "5N 0E 0E 0E"));
        script.Open();
        script.Do(1001, MergeCommand.GmPutPiece(1, 11, 0));
        script.Do(1001, MergeCommand.GmStoreReward(1));
        script.Do(1001, MergeCommand.GmPutPiece(1, 11, 0), gm: true);
        script.Do(1002, MergeCommand.GmPutPiece(2, 11, 60), gm: true);
        script.Do(1003, MergeCommand.GmStoreReward(1), gm: true);
        foreach (var command in new[]
                 {
                     MergeCommand.GmPutPiece(1, 11, 0), MergeCommand.GmPutPiece(3, 99, 0), MergeCommand.GmPutPiece(3, 11, -1),
                     MergeCommand.GmPutPiece(4, 11, 0), MergeCommand.GmPutPiece(-2, 11, 0), MergeCommand.GmStoreReward(99)
                 })
            script.Do(1003, command, gm: true);
        script.Do(1004, MergeCommand.ReleaseBubble(2));
        script.Do(1005, MergeCommand.CollectResource(2));
        script.Do(1006, MergeCommand.ClaimReward(1));
        script.Do(1006, MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, 5, 10), gm: true);
        script.Do(1006, MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, 5, 0), gm: true);
        script.Project(1016);
        return script.Case("gm-generate",
            "open [5N 0E 0E 0E] 100/100/100 depot[] t1000",
            "GmNotAllowed [5N 0E 0E 0E] 100/100/100 depot[] t1000",
            "GmNotAllowed [5N 0E 0E 0E] 100/100/100 depot[] t1000",
            "None [5N 11N 0E 0E] 100/100/100 depot[] t1001 Spawn 11 -1>1",
            "None [5N 11N 11B@1062 0E] 100/100/100 depot[] t1002 Spawn 11 -1>2 bubble 60s",
            "None [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003 Depot 1 x1 from -1",
            "GmInvalid [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003",
            "GmInvalid [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003",
            "GmInvalid [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003",
            "CellOutOfBounds [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003",
            "CellOutOfBounds [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003",
            "GmInvalid [5N 11N 11B@1062 0E] 100/100/100 depot[1] t1003",
            "None [5N 11N 11N 0E] 100/100/100 depot[1] t1004 Release 2=11",
            "None [5N 11N 0E 0E] 105/100/100 depot[1] t1005 Collect 11 from 2; Res Stamina+5 from 2",
            "None [5N 11N 1N 0E] 105/100/100 depot[] t1006 Claim 1>2",
            "None [5N 11N 1N 5B@1016] 105/100/100 depot[] t1006 Spawn 5 -1>3 bubble 10s",
            "BoardFull [5N 11N 1N 5B@1016] 105/100/100 depot[] t1006",
            "project 1016 [5N 11N 1N 9N] 105/100/100");
    }

    /// <summary>一局固定用例：按顺序提交指令并把每一步记成一行。</summary>
    private sealed class Script(MergeRules rules, int[]? cells = null, bool anchor = false)
    {
        private readonly List<string> _lines = [];
        private long _sequence;

        public MergeGame Game { get; } = MergeGame.Create(rules, OpeningTime);

        public void Open() => _lines.Add("open " + State(Game.State, true));

        public void Show() => _lines.Add("state " + State(Game.State, true));

        public void Note(string line) => _lines.Add(line);

        public void Do(long time, MergeCommand command, bool gm = false)
        {
            var outcome = Game.Submit(command, ++_sequence, time, gm);
            string events = outcome.Events.Length == 0 ? "" : " " + string.Join("; ", outcome.Events.Select(RuleCases.EventText));
            _lines.Add($"{outcome.Rejection} {State(Game.State, true)}{events}");
        }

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

        public void Project(long time) => _lines.Add($"project {time} {State(Game.Project(time), false)}");

        public FixedCase Case(string name, params string[] expected) => new(name, expected, _lines.ToArray());

        public FixedCase Case(string name, Script next, params string[] expected) =>
            new(name, expected, _lines.Concat(next._lines).ToArray());

        private string State(IMergeQuery state, bool full)
        {
            string Token(int cell) => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}" +
                (state.BubbleEndTime(cell) == 0 ? "" : $"@{state.BubbleEndTime(cell)}") +
                (state.ChargeEndTime(cell) == 0 ? "" : $"~{state.ChargeEndTime(cell)}");
            string board = cells == null
                ? $"[{string.Join(" ", Enumerable.Range(0, state.Cells.Count).Select(Token))}] "
                : cells.Length == 0 ? "" : $"[{string.Join(" ", cells.Select(cell => $"{cell}:{Token(cell)}"))}] ";
            return $"{board}{state.Stamina}/{state.Gold}/{state.Diamond}" +
                (full ? $" depot[{string.Join(",", state.RewardDepot)}] t{state.LogicalTime}" : "") +
                (anchor ? $" a{state.StaminaAnchor}" : "");
        }
    }

    private static string Empties(int count) => string.Concat(Enumerable.Repeat(" 0E", count));

    private static MergeSettings Settings(int staminaMax = 100, int emitterCost = 1, int stamina = 100, int diamond = 100,
        int[]? skipPrices = null, int skipMin = 1) =>
        new(staminaMax, 120, emitterCost, stamina, 100, diamond, 9, [0], skipPrices ?? [0], skipMin, 1, 1, 10);

    private static MergeRules Rules(int width, string cells, MergeSettings? settings = null,
        Dictionary<int, RewardEntry[]>? rewards = null)
    {
        var tokens = cells.Split(' ');
        var initial = tokens.Select((token, index) =>
        {
            int letter = token.IndexOfAny(StateLetters.ToCharArray());
            return new MergeInitialCell(index + 1, index % width, index / width, int.Parse(token[..letter]),
                (CellState)StateLetters.IndexOf(token[letter]), 0, rewards?.GetValueOrDefault(index) ?? []);
        }).ToArray();
        MergePiece Product(int id, int chain, int level, int result, int releasePrice = 0, params PieceDrop[] drops) =>
            new(id, PieceKind.Product, 0, level, chain, result, 0, releasePrice, PieceDisposal.Delete, 0, drops, [], 0, 0, 0, 0, 0);
        MergePiece Resource(int id, int chain, RewardType type, int value) =>
            new(id, PieceKind.Resource, (int)type, 1, chain, 0, value, 0, PieceDisposal.None, 0, [], [], 0, 0, 0, 0, 0);
        MergePiece Emitter(int id, int chain, int uses, int layers, int depleted = 0, int subType = MergeGame.ManualEmitter,
            params PieceBagEntry[] bag) =>
            new(id, PieceKind.Emitter, subType, 1, chain, 0, 0, 0, PieceDisposal.None, 0, [],
                bag.Length == 0 ? [new PieceBagEntry(1, 1)] : bag, uses, layers, 60, 7, depleted);
        return MergeRules.FromTables(
            [new MergeBoardRow(1, width, tokens.Length / width, "production-case", "v1", 7)],
            settings ?? Settings(),
            [
                Product(1, 1, 1, 2), Product(2, 1, 2, 3, 0, new PieceDrop(7, 1, 60)),
                Product(3, 1, 3, 0, 0, new PieceDrop(9, 1, 0)), Product(5, 2, 1, 0),
                Product(7, 3, 1, 8, 4), Product(8, 3, 2, 0, 0, new PieceDrop(0, 5, 0)),
                Product(13, 7, 1, 14), Product(14, 7, 2, 0),
                Resource(9, 4, RewardType.Gold, 3), Resource(11, 5, RewardType.Stamina, 5),
                Resource(12, 6, RewardType.Diamond, 2),
                Emitter(20, 8, 3, 2),
                Emitter(21, 9, 10, 1, bag: [new PieceBagEntry(1, 2), new PieceBagEntry(5, 1)]),
                Emitter(22, 10, 2, 1, depleted: 5), Emitter(23, 11, 3, 1, subType: 2), Emitter(24, 12, 10, 1)
            ],
            [
                new(CellState.Empty, false, false, true, false, true, false, null),
                new(CellState.Normal, true, true, true, true, true, true, null),
                new(CellState.Bubble, true, false, true, true, false, false, CellState.Normal),
                new(CellState.HalfMask, false, true, true, false, true, false, CellState.Normal),
                new(CellState.DayMask, false, false, true, false, false, false, CellState.HalfMask),
                new(CellState.NormalMask, false, false, true, false, false, false, CellState.HalfMask),
                new(CellState.RewardMask, false, false, true, false, false, false, CellState.HalfMask)
            ],
            initial, []);
    }
}
