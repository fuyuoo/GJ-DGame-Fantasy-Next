using DGame.SharedGameplay;
using static CaseFixture;

/// <summary>
/// 自动发射器的固定用例（spec #100 Q3–Q9、Q12）：自动补位、点击与跳过充能、发射器耗尽保留格子状态。受控配置，预期逐条按 spec 手工推导。
/// 掉落袋混装的抽取顺序用独立实现的 SplitMix64 按「种子 7、指令序号」算出，不经被测代码。
/// 格子写法同 <see cref="RuleCases"/>，另加「~恢复时间」表示发射器各层次数都用完；八邻格按 X、再按 Y 从小到大，
/// 3×3 棋盘中间格 4 的邻格顺序是 0、3、6、1、7、2、5、8。
/// 开局时间 1000；每条指令的序号按提交顺序从 1 递增（含被拒绝和不打印的铺垫指令）。
/// 受控棋子表：1→2、5、13 是普通产品（可删除）；发射器都不可处置、1 层、充能 600 秒、跳过系数 2：
/// 手动 20（袋 [1]，3 次）、21（袋 [1]，2 次，耗尽变 5）；自动 30（袋 [1]，16 次）、31（袋 [1]，8 次）、
/// 32（袋 [1×2, 5×1]，16 次）、33（袋 [13]，16 次）、34→35（袋 [1]，各 2 次，35 链顶）。
/// </summary>
internal static class AutoEmitterCases
{
    private static readonly MergeCommand s_autoEmit = MergeCommand.AutoEmit();
    private const string Filled = "[1N 1N 1N 1N 30N 1N 1N 1N 1N]";
    private const string AroundCenter =
        "Spawn 1 4>0; Spawn 1 4>3; Spawn 1 4>6; Spawn 1 4>1; Spawn 1 4>7; Spawn 1 4>2; Spawn 1 4>5; Spawn 1 4>8";

    /// <param name="formal">正式配置，格子准入分支取它的格子状态表。</param>
    public static FixedCase[] Run(MergeRules formal) =>
        [Fill(), Charge(), Order(), CellAccess(formal), Query(formal), Manual(), SkipCharge(), DepletedKeepsState(formal)];

    /// <summary>
    /// 中间格的自动发射器一轮补满 8 个邻空格，体力不变、没有资源事件；邻格全满拒绝 NothingToEmit，状态与摘要不变、不进临时奖励仓。
    /// 删掉一个邻格的棋子后补位占住该格，随后撤销拒绝 CellOccupied、撤销记录保留。
    /// 第二局：邻格有棋子、气泡、普通遮罩、半遮罩时只补空格。第三局：8 次的发射器补满一轮后正在充能，恢复时间 = 首件时间 1001 + 600。
    /// 第四局：每件扣 2 体力、体力 5，产出两件后体力 1 不够第三件，整轮停止；之后再提交拒绝。
    /// </summary>
    private static FixedCase Fill()
    {
        var script = new Script(Rules(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E"), undo: true);
        script.Open();
        script.Do(1001, s_autoEmit);
        string digest = script.Game.ComputeStateDigest(1);
        script.Do(1002, s_autoEmit);
        script.Note($"digest unchanged {script.Game.ComputeStateDigest(1) == digest}");
        script.Do(1003, MergeCommand.Delete(1));
        script.Do(1004, s_autoEmit);
        script.Do(1005, MergeCommand.Undo());

        var partial = new Script(Rules(3, "5N 0E 5B 0E 30N 5M 0E 5H 0E"));
        partial.Do(1001, s_autoEmit);

        var counted = new Script(Rules(3, "0E 0E 0E 0E 31N 0E 0E 0E 0E"));
        counted.Do(1001, s_autoEmit);

        var costly = new Script(Rules(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E", Settings(autoCost: 2, stamina: 5)));
        costly.Do(1001, s_autoEmit);
        costly.Do(1002, s_autoEmit);
        const string afterDelete = " 100/100/100 depot[] t1003 undo[1@1]";
        return script.Case("auto-emitter-fill", [partial, counted, costly],
            "open [0E 0E 0E 0E 30N 0E 0E 0E 0E] 100/100/100 depot[] t1000",
            $"None {Filled} 100/100/100 depot[] t1001 {AroundCenter}",
            $"NothingToEmit {Filled} 100/100/100 depot[] t1001",
            "digest unchanged True",
            "None [1N 0E 1N 1N 30N 1N 1N 1N 1N]" + afterDelete + " Delete 1 from 1",
            $"None {Filled} 100/100/100 depot[] t1004 undo[1@1] Spawn 1 4>1",
            $"CellOccupied {Filled} 100/100/100 depot[] t1004 undo[1@1]",
            "None [5N 1N 5B 1N 30N 5M 1N 5H 1N] 100/100/100 depot[] t1001 Spawn 1 4>3; Spawn 1 4>6; Spawn 1 4>1; Spawn 1 4>8",
            $"None [1N 1N 1N 1N 31N~1601 1N 1N 1N 1N] 100/100/100 depot[] t1001 {AroundCenter}",
            "None [1N 0E 0E 1N 30N 0E 0E 0E 0E] 1/100/100 depot[] t1001 Res Stamina-2 from 4; Spawn 1 4>0; Res Stamina-2 from 4; Spawn 1 4>3",
            "NothingToEmit [1N 0E 0E 1N 30N 0E 0E 0E 0E] 1/100/100 depot[] t1001");
    }

    /// <summary>
    /// 5×5 棋盘中间格 12 的 16 次发射器（邻格顺序 6、11、16、7、17、8、13、18）：两轮补满后次数用尽，恢复时间 = 首件时间 1001 + 600，
    /// 邻格腾空后第三轮拒绝 NothingToEmit，1600 仍拒绝；1601 先回满再补。再用完一轮（1603 恢复到 2201）后离线到 100000，
    /// 跨过多个充能周期，一条指令也只补满八邻格，其余 16 个空格不动。
    /// </summary>
    private static FixedCase Charge()
    {
        var script = new Script(Rules(5, "0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 0E 30N" + Empties(12)));
        script.Do(1001, s_autoEmit);
        Clear(script, 1002, 6, 7, 8, 11, 13, 16, 17, 18);
        script.Do(1003, s_autoEmit);
        Clear(script, 1004, 6, 7, 8, 11, 13, 16, 17, 18);
        script.Do(1005, s_autoEmit);
        script.Do(1600, s_autoEmit);
        script.Do(1601, s_autoEmit);
        Clear(script, 1602, 6, 7, 8, 11, 13, 16, 17, 18);
        script.Do(1603, s_autoEmit);
        Clear(script, 1604, 6, 7, 8, 11, 13, 16, 17, 18);
        script.Do(100000, s_autoEmit);
        string Board(string emitter, string around) =>
            $"[0E 0E 0E 0E 0E 0E {around} {around} {around} 0E 0E {around} {emitter} {around} 0E 0E {around} {around} {around} 0E 0E 0E 0E 0E 0E]";
        const string events = "Spawn 1 12>6; Spawn 1 12>11; Spawn 1 12>16; Spawn 1 12>7; Spawn 1 12>17; Spawn 1 12>8; Spawn 1 12>13; Spawn 1 12>18";
        return script.Case("auto-emitter-charge",
            $"None {Board("30N", "1N")} 100/100/100 depot[] t1001 {events}",
            $"None {Board("30N~1601", "1N")} 100/100/100 depot[] t1003 {events}",
            $"NothingToEmit {Board("30N~1601", "0E")} 100/100/100 depot[] t1004",
            $"NothingToEmit {Board("30N~1601", "0E")} 100/100/100 depot[] t1004",
            $"None {Board("30N", "1N")} 100/100/100 depot[] t1601 {events}",
            $"None {Board("30N~2201", "1N")} 100/100/100 depot[] t1603 {events}",
            $"None {Board("30N", "1N")} 100/100/100 depot[] t100000 {events}");
    }

    /// <summary>
    /// 4×3 棋盘格 5、6 两个邻格重叠的自动发射器：下标小的格 5 先补自己的 7 个空邻格（0、4、8、1、9、2、10），
    /// 格 6 只补剩下的 3、7、11；两个发射器共用这条指令的随机流（种子 7、序号 1：32 抽出 1 1 5 5 1 1 1，33 只有 13）。
    /// 同种子同序号重放得到逐字节相同的状态。镜像局面（两个发射器互换位置）先后随下标反过来：33 先抽 7 次，32 用第 8–10 个数抽出 1 1 5。
    /// </summary>
    private static FixedCase Order()
    {
        var rules = Rules(4, "0E 0E 0E 0E 0E 32N 33N 0E 0E 0E 0E 0E");
        var script = new Script(rules);
        script.Do(1001, s_autoEmit);
        var replay = MergeGame.Create(rules, OpeningTime);
        replay.Submit(s_autoEmit, 1, 1001);
        script.Note($"replay same {replay.SaveState().SequenceEqual(script.Game.SaveState())}");

        var mirror = new Script(Rules(4, "0E 0E 0E 0E 0E 33N 32N 0E 0E 0E 0E 0E"));
        mirror.Do(1001, s_autoEmit);
        return script.Case("auto-emitter-order", mirror,
            "None [1N 5N 1N 13N 1N 32N 33N 13N 5N 1N 1N 13N] 100/100/100 depot[] t1001 " +
            "Spawn 1 5>0; Spawn 1 5>4; Spawn 5 5>8; Spawn 5 5>1; Spawn 1 5>9; Spawn 1 5>2; Spawn 1 5>10; " +
            "Spawn 13 6>3; Spawn 13 6>7; Spawn 13 6>11",
            "replay same True",
            "None [13N 13N 13N 1N 13N 33N 32N 1N 13N 13N 13N 5N] 100/100/100 depot[] t1001 " +
            "Spawn 13 5>0; Spawn 13 5>4; Spawn 13 5>8; Spawn 13 5>1; Spawn 13 5>9; Spawn 13 5>2; Spawn 13 5>10; " +
            "Spawn 1 6>3; Spawn 1 6>7; Spawn 5 6>11");
    }

    /// <summary>
    /// 自动补位按格子状态表的“激活”开关放行。正式表下半遮罩、气泡、普通遮罩上的自动发射器都不补位，只有它们时拒绝 NothingToEmit；
    /// 受控表（半遮罩可激活）下半遮罩格 0 上的发射器补自己的邻空格 3、1、4，气泡和遮罩上的仍不补。
    /// </summary>
    private static FixedCase CellAccess(MergeRules formalRules)
    {
        const string board = "30H 0E 30B 0E 0E 0E 30M 0E 0E";
        var formal = new Script(Rules(3, board, cellStates: [.. formalRules.CellStates.Values]));
        formal.Open();
        formal.Do(1001, s_autoEmit);

        var activate = new Script(Rules(3, board, cellStates: HalfMaskActivates()));
        activate.Do(1001, s_autoEmit);
        const string opening = " [30H 0E 30B 0E 0E 0E 30M 0E 0E] 100/100/100 depot[] t1000";
        return formal.Case("auto-emitter-cell-access", activate,
            "open" + opening,
            "NothingToEmit" + opening,
            "None [30H 1N 30B 1N 1N 0E 30M 0E 0E] 100/100/100 depot[] t1001 Spawn 1 0>3; Spawn 1 0>1; Spawn 1 0>4");
    }

    /// <summary>
    /// 每一步先对「结算到这条指令时间」的结果问“有可补位的自动发射器”，再提交自动补位：查询为真 ⇔ 被接受。
    /// 第一局（8 次发射器）：补满 → 邻格满 → 腾空但在充能 → 1600 仍在充能 → 投影到 1601 充能结束，查询为真并补位。
    /// 第二局：每件 2 体力、体力 2，第一件后体力 0。第三局：半遮罩上的发射器，正式表为假、受控表为真。第四局：只有手动发射器。
    /// 第五、六局：邻格是棋子、气泡、遮罩、半遮罩时为假，留一个空格时为真。第七局：两个邻格重叠的发射器（同 auto-emitter-order），补满后为假。
    /// </summary>
    private static FixedCase Query(MergeRules formalRules)
    {
        var script = new Script(Rules(3, "0E 0E 0E 0E 31N 0E 0E 0E 0E"));
        script.TryAutoEmit(1001);
        script.TryAutoEmit(1002);
        Clear(script, 1003, 0, 1, 2, 3, 5, 6, 7, 8);
        script.TryAutoEmit(1004);
        script.TryAutoEmit(1600);
        script.TryAutoEmit(1601);

        var costly = new Script(Rules(3, "0E 0E 0E 0E 30N 0E 0E 0E 0E", Settings(autoCost: 2, stamina: 2)));
        costly.TryAutoEmit(1001);
        costly.TryAutoEmit(1002);

        var formal = new Script(Rules(2, "30H 0E 0E 0E", cellStates: [.. formalRules.CellStates.Values]));
        formal.TryAutoEmit(1001);
        var activate = new Script(Rules(2, "30H 0E 0E 0E", cellStates: HalfMaskActivates()));
        activate.TryAutoEmit(1001);

        var manual = new Script(Rules(2, "20N 0E"));
        manual.TryAutoEmit(1001);

        var blocked = new Script(Rules(3, "5N 5N 5B 5N 30N 5M 5N 5H 5N"));
        blocked.TryAutoEmit(1001);
        var oneGap = new Script(Rules(3, "5N 0E 5B 5N 30N 5M 5N 5H 5N"));
        oneGap.TryAutoEmit(1001);
        var overlap = new Script(Rules(4, "0E 0E 0E 0E 0E 32N 33N 0E 0E 0E 0E 0E"));
        overlap.TryAutoEmit(1001);
        overlap.TryAutoEmit(1002);
        const string overlapFilled = " [1N 5N 1N 13N 1N 32N 33N 13N 5N 1N 1N 13N] 100/100/100 depot[] t1001";
        const string emptied = " [0E 0E 0E 0E 31N~1601 0E 0E 0E 0E] 100/100/100 depot[] t1003";
        return script.Case("auto-emitter-query", [costly, formal, activate, manual, blocked, oneGap, overlap],
            "query 1001 True",
            $"None [1N 1N 1N 1N 31N~1601 1N 1N 1N 1N] 100/100/100 depot[] t1001 {AroundCenter}",
            "query 1002 False",
            "NothingToEmit [1N 1N 1N 1N 31N~1601 1N 1N 1N 1N] 100/100/100 depot[] t1001",
            "query 1004 False", "NothingToEmit" + emptied,
            "query 1600 False", "NothingToEmit" + emptied,
            "query 1601 True",
            $"None [1N 1N 1N 1N 31N~2201 1N 1N 1N 1N] 100/100/100 depot[] t1601 {AroundCenter}",
            "query 1001 True",
            "None [1N 0E 0E 0E 30N 0E 0E 0E 0E] 0/100/100 depot[] t1001 Res Stamina-2 from 4; Spawn 1 4>0",
            "query 1002 False",
            "NothingToEmit [1N 0E 0E 0E 30N 0E 0E 0E 0E] 0/100/100 depot[] t1001",
            "query 1001 False",
            "NothingToEmit [30H 0E 0E 0E] 100/100/100 depot[] t1000",
            "query 1001 True",
            "None [30H 1N 1N 1N] 100/100/100 depot[] t1001 Spawn 1 0>2; Spawn 1 0>1; Spawn 1 0>3",
            "query 1001 False",
            "NothingToEmit [20N 0E] 100/100/100 depot[] t1000",
            "query 1001 False",
            "NothingToEmit [5N 5N 5B 5N 30N 5M 5N 5H 5N] 100/100/100 depot[] t1000",
            "query 1001 True",
            "None [5N 1N 5B 5N 30N 5M 5N 5H 5N] 100/100/100 depot[] t1001 Spawn 1 4>1",
            "query 1001 True",
            "None" + overlapFilled + " " +
            "Spawn 1 5>0; Spawn 1 5>4; Spawn 5 5>8; Spawn 5 5>1; Spawn 1 5>9; Spawn 1 5>2; Spawn 1 5>10; " +
            "Spawn 13 6>3; Spawn 13 6>7; Spawn 13 6>11",
            "query 1002 False",
            "NothingToEmit" + overlapFilled);
    }

    /// <summary>
    /// 点击自动发射器（spec Q6–Q8）：每次一件，落全盘最近空格（5×1 棋盘格 0 的八邻只有格 1，产物落到格 2、3）。
    /// 第一局体力 0：成功、没有资源事件；2 次用完后恢复时间 = 首件 1001 + 600，再点拒绝 EmitterCharging。第二局满盘 BoardFull。
    /// 第三局受控杂项 AutoEmitterStaminaCost=2（手动发射器仍是 1）、体力 3：点一次扣 2，剩 1 拒绝 NotEnoughStamina。
    /// 第四局：入包 CannotStore，出售、删除 CannotDispose；点两次用完后与同级的合成，得到的 35 次数全满（再点两次才进入充能）。
    /// </summary>
    private static FixedCase Manual()
    {
        var tap = MergeCommand.TapEmitter(0);
        var script = new Script(Rules(5, "34N 1N 0E 0E 0E", Settings(stamina: 0)));
        script.Open();
        script.Do(1001, tap);
        script.Do(1002, tap);
        script.Do(1003, tap);

        var full = new Script(Rules(2, "34N 1N"));
        full.Do(1001, tap);

        var costly = new Script(Rules(5, "34N 0E 0E 0E 0E", Settings(autoCost: 2, stamina: 3)));
        costly.Do(1001, tap);
        costly.Do(1002, tap);

        var pieces = new Script(Rules(5, "34N 34N 0E 0E 0E"));
        pieces.Do(1001, MergeCommand.StoreToBag(0));
        pieces.Do(1001, MergeCommand.Sell(0));
        pieces.Do(1001, MergeCommand.Delete(0));
        pieces.Do(1001, tap);
        pieces.Do(1002, tap);
        pieces.Do(1003, MergeCommand.Drag(0, 1));
        pieces.Do(1004, MergeCommand.TapEmitter(1));
        pieces.Do(1005, MergeCommand.TapEmitter(1));
        const string opening = " [34N 34N 0E 0E 0E] 100/100/100 depot[] t1000";
        return script.Case("auto-emitter-manual", [full, costly, pieces],
            "open [34N 1N 0E 0E 0E] 0/100/100 depot[] t1000",
            "None [34N 1N 1N 0E 0E] 0/100/100 depot[] t1001 Spawn 1 0>2",
            "None [34N~1601 1N 1N 1N 0E] 0/100/100 depot[] t1002 Spawn 1 0>3",
            "EmitterCharging [34N~1601 1N 1N 1N 0E] 0/100/100 depot[] t1002",
            "BoardFull [34N 1N] 100/100/100 depot[] t1000",
            "None [34N 1N 0E 0E 0E] 1/100/100 depot[] t1001 Res Stamina-2 from 0; Spawn 1 0>1",
            "NotEnoughStamina [34N 1N 0E 0E 0E] 1/100/100 depot[] t1001",
            "CannotStore" + opening,
            "CannotDispose" + opening,
            "CannotDispose" + opening,
            "None [34N 34N 1N 0E 0E] 100/100/100 depot[] t1001 Spawn 1 0>2",
            "None [34N~1601 34N 1N 1N 0E] 100/100/100 depot[] t1002 Spawn 1 0>3",
            "None [0E 35N 1N 1N 0E] 100/100/100 depot[] t1003 Merge 0>1 =35",
            "None [1N 35N 1N 1N 0E] 100/100/100 depot[] t1004 Spawn 1 1>0",
            "None [1N 35N~1604 1N 1N 1N] 100/100/100 depot[] t1005 Spawn 1 1>4");
    }

    /// <summary>
    /// 跳过充能（spec Q7）：价格序列为空、最低价 1，按 max(1, ceil(系数 2 × 剩余秒 / 600)) 收钻石。
    /// 3×3 中间格的 8 次自动发射器未充能时拒绝 NotCharging；补满一轮后（恢复 1601）腾出格 0、8，1150 时仍在充能、自动补位拒绝；
    /// 剩 451 秒跳过收 ceil(902 / 600) = 2，之后自动补位立即补上 0、8。
    /// 第二局：手动发射器（系数、充能秒数相同）同样在 1001 用完、1150 跳过，也收 2。第三局钻石 1 不够：NotEnoughDiamond。
    /// </summary>
    private static FixedCase SkipCharge()
    {
        var skip = MergeCommand.SkipCharge(4);
        var script = new Script(Rules(3, "0E 0E 0E 0E 31N 0E 0E 0E 0E", Settings(skipPrices: [])));
        script.Do(1001, skip);
        script.Do(1001, s_autoEmit);
        Clear(script, 1100, 0, 8);
        script.Do(1150, s_autoEmit);
        script.Do(1150, skip);
        script.Do(1150, s_autoEmit);

        var manual = new Script(Rules(3, "0E 0E 0E 0E 20N 0E 0E 0E 0E", Settings(skipPrices: [])));
        manual.Setup(1001, MergeCommand.TapEmitter(4), 3);
        manual.Do(1150, skip);

        var poor = new Script(Rules(3, "0E 0E 0E 0E 31N 0E 0E 0E 0E", Settings(diamond: 1, skipPrices: [])));
        poor.Do(1001, s_autoEmit);
        poor.Do(1150, skip);
        const string emptied = "[0E 1N 1N 1N 31N~1601 1N 1N 1N 0E]";
        return script.Case("auto-emitter-skip-charge", [manual, poor],
            "NotCharging [0E 0E 0E 0E 31N 0E 0E 0E 0E] 100/100/100 depot[] t1000",
            $"None [1N 1N 1N 1N 31N~1601 1N 1N 1N 1N] 100/100/100 depot[] t1001 {AroundCenter}",
            $"NothingToEmit {emptied} 100/100/100 depot[] t1100",
            "None [0E 1N 1N 1N 31N 1N 1N 1N 0E] 100/100/98 depot[] t1150 Res Diamond-2 from 4; SkipCharge 4",
            "None [1N 1N 1N 1N 31N 1N 1N 1N 1N] 100/100/98 depot[] t1150 Spawn 1 4>0; Spawn 1 4>8",
            "None [0E 1N 0E 1N 20N 0E 0E 1N 0E] 98/100/98 depot[] t1150 Res Diamond-2 from 4; SkipCharge 4",
            $"None [1N 1N 1N 1N 31N~1601 1N 1N 1N 1N] 100/100/1 depot[] t1001 {AroundCenter}",
            "NotEnoughDiamond [1N 1N 1N 1N 31N~1601 1N 1N 1N 1N] 100/100/1 depot[] t1001");
    }

    /// <summary>
    /// #94（spec Q12）：发射器耗尽换成耗尽棋子时格子保持原状态。受控表（半遮罩可激活）：半遮罩格 0 上 2 次、耗尽变 5 的手动发射器
    /// 点两次后换成 5，格子仍是半遮罩、没有 CellStateChanged。正式表同一局面点击拒绝 CellLocked。
    /// </summary>
    private static FixedCase DepletedKeepsState(MergeRules formalRules)
    {
        var tap = MergeCommand.TapEmitter(0);
        var script = new Script(Rules(4, "21H 0E 0E 0E", cellStates: HalfMaskActivates()));
        script.Do(1001, tap);
        script.Do(1002, tap);

        var formal = new Script(Rules(4, "21H 0E 0E 0E", cellStates: [.. formalRules.CellStates.Values]));
        formal.Do(1001, tap);
        return script.Case("emitter-depleted-keeps-state", formal,
            "None [21H 1N 0E 0E] 99/100/100 depot[] t1001 Res Stamina-1 from 0; Spawn 1 0>1",
            "None [5H 1N 1N 0E] 98/100/100 depot[] t1002 Res Stamina-1 from 0; Spawn 1 0>2; Depleted 0=5",
            "CellLocked [21H 0E 0E 0E] 100/100/100 depot[] t1000");
    }

    /// <summary>铺垫：在 <paramref name="time"/> 依次删除这些格子上的棋子，不打印。</summary>
    private static void Clear(Script script, long time, params int[] cells)
    {
        foreach (int cell in cells)
            script.Setup(time, MergeCommand.Delete(cell), 1);
    }

    /// <summary>标准格子状态表，半遮罩行改为可激活。</summary>
    private static MergeCellStateRule[] HalfMaskActivates() =>
    [
        .. CellStates().Select(rule => rule.State == CellState.HalfMask
            ? new MergeCellStateRule(CellState.HalfMask, false, true, true, false, false, false, true, false, CellState.Normal)
            : rule)
    ];

    /// <summary>状态行：棋盘（带发射器恢复时间）、资源、临时奖励仓、时间，可加撤销记录。</summary>
    private sealed class Script(MergeRules rules, bool undo = false) : CaseScript(rules)
    {
        /// <summary>先打印对结算到 <paramref name="time"/> 的结果的查询，再在这个时间提交自动补位。</summary>
        public void TryAutoEmit(long time)
        {
            Note($"query {time} {MergeCellAccess.CanAutoEmit(Game.Rules, Game.Project(time))}");
            Do(time, s_autoEmit);
        }

        protected override string State(IMergeQuery state, bool full)
        {
            string Token(int cell) => $"{state.Cells[cell]}{StateLetters[(int)state.States[cell]]}" +
                (state.ChargeEndTime(cell) == 0 ? "" : $"~{state.ChargeEndTime(cell)}");
            return $"[{string.Join(" ", Enumerable.Range(0, state.Cells.Count).Select(Token))}] " +
                $"{state.Stamina}/{state.Gold}/{state.Diamond} depot[{string.Join(",", state.RewardDepot)}] t{state.LogicalTime}" +
                (undo && state.UndoPiece != 0 ? $" undo[{state.UndoPiece}@{state.UndoCell}]" : "");
        }
    }

    private static string Empties(int count) => string.Concat(Enumerable.Repeat(" 0E", count));

    /// <param name="skipPrices">跳过充能的价格序列，默认 [0]；空序列时直接按公式算。</param>
    private static MergeSettings Settings(int autoCost = 0, int stamina = 100, int diamond = 100, int[]? skipPrices = null) =>
        new(staminaMax: 100, staminaRecoverSeconds: 120, emitterStaminaCost: 1, autoEmitterStaminaCost: autoCost,
            initialStamina: stamina, initialGold: 100, initialDiamond: diamond, bubbleExpirePieceId: 5,
            bubbleReleasePrices: [0], skipChargePrices: skipPrices ?? [0], skipChargeMinPrice: 1,
            backpackInitialSlots: 1, backpackMaxSlots: 1, commandTimeToleranceSeconds: 10);

    private static MergeRules Rules(int width, string cells, MergeSettings? settings = null,
        MergeCellStateRule[]? cellStates = null)
    {
        var initial = InitialCells(width, cells);
        MergePiece Product(int id, int chain, int level, int result) =>
            new(id: id, kind: PieceKind.Product, resourceType: null, level: level, chainId: chain, mergeResultId: result,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.Delete, sellPrice: 0,
                afterMergeDrops: [], emitter: null);
        MergePiece Emitter(int id, int chain, EmitMode mode, int uses, PieceCount[] bag, int level = 1, int result = 0,
            int depleted = 0) =>
            new(id: id, kind: PieceKind.Emitter, resourceType: null, level: level, chainId: chain, mergeResultId: result,
                resourceValue: 0, bubbleReleasePrice: 0, disposal: PieceDisposal.None, sellPrice: 0,
                afterMergeDrops: [],
                emitter: new MergeEmitterRule(mode: mode, dropBag: bag, usesPerLayer: uses, layers: 1, chargeSeconds: 600,
                    skipChargeFactor: 2, depletedPieceId: depleted));
        return MergeRules.FromTables(new MergeRuleSources
        {
            Boards = [new MergeBoardRow(1, width, initial.Length / width, "auto-emitter-case", "v1", 7)],
            Settings = settings ?? Settings(),
            Pieces =
            [
                Product(1, 1, 1, 2), Product(2, 1, 2, 0), Product(5, 2, 1, 0), Product(13, 3, 1, 0),
                Emitter(20, 4, EmitMode.Manual, 3, [new PieceCount(1, 1)]),
                Emitter(21, 9, EmitMode.Manual, 2, [new PieceCount(1, 1)], depleted: 5),
                Emitter(30, 5, EmitMode.Auto, 16, [new PieceCount(1, 1)]),
                Emitter(31, 6, EmitMode.Auto, 8, [new PieceCount(1, 1)]),
                Emitter(32, 7, EmitMode.Auto, 16, [new PieceCount(1, 2), new PieceCount(5, 1)]),
                Emitter(33, 8, EmitMode.Auto, 16, [new PieceCount(13, 1)]),
                Emitter(34, 10, EmitMode.Auto, 2, [new PieceCount(1, 1)], result: 35),
                Emitter(35, 10, EmitMode.Auto, 2, [new PieceCount(1, 1)], level: 2)
            ],
            CellStates = cellStates ?? CellStates(),
            InitialCells = initial,
            BackpackExpansions = [],
            Orders = Orders(),
            Days = Days()
        });
    }
}
