using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;
using MergeToolPair = GameLogic.MergeToolPair;

/// <summary>
/// 道具表现的排期（#583、#585、#586）：同一局面下与策划版逐项比对。预期值是策划版 <c>wind.items</c>、<c>magnet.waves</c> 与 <c>magnet.events</c>
/// 在样片局面（<see cref="MergeToolSampleData"/>）上的取样，不是由本工程算出来的。
/// </summary>
internal static class ToolShowCases
{
    private const float TOLERANCE = 0.002f;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ToolShowTwinWindFollowsThePlannerSchedule), ToolShowTwinWindFollowsThePlannerSchedule),
        (nameof(ToolShowSingleWindFollowsThePlannerSchedule), ToolShowSingleWindFollowsThePlannerSchedule),
        (nameof(ToolShowSweepTellsProductsOriginalsAndDepotApart), ToolShowSweepTellsProductsOriginalsAndDepotApart),
        (nameof(ToolShowSingleWindClipsAtTheBoardEdge), ToolShowSingleWindClipsAtTheBoardEdge),
        (nameof(ToolShowTwinMagnetFollowsThePlannerSchedule), ToolShowTwinMagnetFollowsThePlannerSchedule),
        (nameof(ToolShowSingleMagnetPlaysOnePairPerRound), ToolShowSingleMagnetPlaysOnePairPerRound),
        (nameof(ToolShowSingleMagnetFollowsThePlannerSchedule), ToolShowSingleMagnetFollowsThePlannerSchedule),
        (nameof(ToolShowStormFollowsThePlannerSchedule), ToolShowStormFollowsThePlannerSchedule),
        (nameof(ToolShowStormWithoutMergesStartsAfterTheIntro), ToolShowStormWithoutMergesStartsAfterTheIntro),
        (nameof(ToolShowRoundsComeFromTheEvents), ToolShowRoundsComeFromTheEvents),
        (nameof(ToolShowTwinButterflyFollowsThePlannerSchedule), ToolShowTwinButterflyFollowsThePlannerSchedule),
        (nameof(ToolShowButterflyMagnetFollowsThePlannerSchedule), ToolShowButterflyMagnetFollowsThePlannerSchedule),
        (nameof(ToolShowSingleButterflyFollowsThePlannerSchedule), ToolShowSingleButterflyFollowsThePlannerSchedule),
        (nameof(ToolShowButterflyCaptionsStayApart), ToolShowButterflyCaptionsStayApart),
        (nameof(ToolShowButterflyWindFillingOneFollowsThePlannerSchedule), ToolShowButterflyWindFillingOneFollowsThePlannerSchedule),
        (nameof(ToolShowButterflyWindFillingThreeFollowsThePlannerSchedule), ToolShowButterflyWindFillingThreeFollowsThePlannerSchedule),
        (nameof(ToolShowButterflyWindIntoTheDepotFollowsThePlannerSchedule), ToolShowButterflyWindIntoTheDepotFollowsThePlannerSchedule),
        (nameof(ToolShowButterflyWindKeepsOnlyTheLatestAtTheDepot), ToolShowButterflyWindKeepsOnlyTheLatestAtTheDepot),
        (nameof(ToolShowButterflyWindSpendingEverythingFollowsThePlannerSchedule), ToolShowButterflyWindSpendingEverythingFollowsThePlannerSchedule),
        (nameof(ToolShowRevealsTheNearestTargetOrder), ToolShowRevealsTheNearestTargetOrder),
        (nameof(OrderReorderFollowsThePlanner), OrderReorderFollowsThePlanner)
    ];

    /// <summary>
    /// 凑齐的订单换到最前：时长随移动最远的卡位数，最多算 4 个；被越过的卡离前移的卡 0.2 个卡位以内完全透明，0.96 个以外不透明，
    /// 几张一起前移时按最近的一张。预期是策划版 <c>board.js</c> 算式的取样。
    /// </summary>
    private static void OrderReorderFollowsThePlanner()
    {
        Near([0, 0.35f, 0.38f, 0.44f, 0.56f, 0.56f], new[] { 0, 0.5f, 1, 2, 4, 7 }.Select(MergeOrderReorder.Seconds), "时长");
        Near([0, 0.156f, 0.5f, 0.844f, 1], new[] { 0, 0.25f, 0.5f, 0.75f, 1 }.Select(MergeOrderReorder.Ease), "位置缓动");
        Near([0, 0, 0.156f, 0.5f, 1, 1], new[] { 2, 2.2f, 2.39f, 2.58f, 2.96f, 4 }.Select(slot => MergeOrderReorder.Opacity(slot, [2])),
            "在前移的卡右边");
        Near([0, 0.5f, 1], new[] { 1.9f, 1.42f, 1 }.Select(slot => MergeOrderReorder.Opacity(slot, [2])), "在左边一样");
        Near(0.5f, MergeOrderReorder.Opacity(1, [3, 1.58f]), "按最近的一张");
        Near(1, MergeOrderReorder.Opacity(1, []), "没有卡前移");
    }

    /// <summary>
    /// 视口 1080、卡宽 341、间距 19、第一张在 200，共 8 张：目标都没完整露出时滑到最近的一张，刚好露出；
    /// 已有一张完整露出就不滑，不管别的目标在哪；滑到头为止。
    /// </summary>
    private static void ToolShowRevealsTheNearestTargetOrder()
    {
        const float first = 200, pitch = 360, viewport = 1080, card = 341, margin = 9.5f, width = first + 8 * pitch;
        float? Target(float content, params int[] cards) =>
            MergeOrderReveal.Target(cards.Select(index => first + index * pitch), content, width, viewport, card, margin);

        Check.Equal(null, Target(0, 0), "第 1 张完整露出");
        Check.Equal(null, Target(0, 1, 7), "有一张完整露出，另一张在屏幕外");
        Check.Equal(null, Target(0), "目标不在栏里");
        // 第 3 张左边在 920，右边露到 1261：左移到右边距。
        Near(viewport - card - margin - 920, Target(0, 2)!.Value, "右边只露一截");
        Near(viewport - card - margin - 920, Target(0, 2, 5)!.Value, "两张都没露全，滑到近的");
        // 第 1 张左边在 -200：右移到左边距。
        Near(margin - first, Target(-400, 0)!.Value, "左边只露一截");
        Near(margin - first, Target(-400, 0, 7)!.Value, "左边的更近");
        // 已滑过 1000：左右各有一张差 300。
        float[] both = [1000 + margin - 300, 1000 + viewport - card - margin + 300];
        Near(-700, MergeOrderReveal.Target(both, -1000, 9000, viewport, card, margin)!.Value, "一样近取前一张");
        Near(viewport - 3000, MergeOrderReveal.Target([first + 7 * pitch], 0, 3000, viewport, card, margin)!.Value, "最后一张滑到头");
        Check.Equal(null, MergeOrderReveal.Target([0], 0, viewport, viewport, card, margin), "已经在头上，滑不动");
    }

    /// <summary>双蝶补三件：每只错开起飞、停靠和命中，各补各的材料；预期是策划版 <c>butterfly.flights</c>、<c>prod</c> 的取样。</summary>
    private static void ToolShowTwinButterflyFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(MergeToolSampleData.TwinButterflyEvents);
        Near(0.72f, plan.Launch, "起飞");
        Near([0.72f, 0.776f, 0.832f], plan.Flights.Select(flight => flight.Begin), "离开合体处");
        Near([1.36f, 1.445f, 1.53f], plan.Flights.Select(flight => flight.Scan), "停在订单前");
        Near([2.12f, 2.345f, 2.57f], plan.Flights.Select(flight => flight.End), "落到材料上");
        Near([2.12f, 2.345f, 2.57f], plan.Fills.Select(fill => fill.When), "命中");
        Check.Sequence(MergeToolSampleData.TwinButterflyFills, plan.Fills.Select(fill => (fill.Cell, fill.From, fill.Piece, fill.OrderId)), "补的件");
        Near([0.43f, 2.12f, 2.345f, 2.57f], plan.Impacts.Select(impact => impact.Time), "撞击");
        Near([0.91f, 1.04f, 1.16f, 1.28f], plan.Impacts.Select(impact => impact.Power), "力度");
        Near([1.5f, 1.5f, 2.5f, 6.5f, 4.5f, 1.5f], plan.Fills.SelectMany(fill => new[] { fill.CaptionX, fill.CaptionY }), "飘字位置");
        Near([0, 0.43f, 0.62f, 1.24f, 1.325f, 1.41f, 1.51f, 1.595f, 1.68f, 2, 2.12f, 2.225f, 2.345f, 2.45f, 2.57f, 3.13f],
            plan.Cues.Select(cue => cue.Time), "声音时刻");
        Check.Sequence([0, 1, 2], plan.Cues.Where(cue => cue.Sound == MergeToolSound.ButterflyFill).Select(cue => cue.Index), "每件一条补件声");
        Near(3.13f, plan.Finish, "收尾");
        Near(3.8f, plan.Seconds, "整段秒数");
        Check.True(float.IsPositiveInfinity(plan.PullStart), "没有吸合");
        Notes(plan, (0, MergeToolButterflyPlan.Step.Start), (1.22f, MergeToolButterflyPlan.Step.Locked), (3.13f, MergeToolButterflyPlan.Step.Filled));
    }

    // 信息栏分步说明的预期取自 spec #607 的时刻表。
    private static void Notes(MergeToolButterflyPlan plan, params (float Time, MergeToolButterflyPlan.Step Step)[] expected)
    {
        Check.Sequence(expected.Select(note => note.Step), plan.Notes.Select(note => note.Step), "分步说明");
        Near(expected.Select(note => note.Time).ToArray(), plan.Notes.Select(note => note.Time), "分步说明的时刻");
    }

    /// <summary>蝶加磁铁：四合二、二合一，再由蝴蝶升一级；只有一只蝴蝶，停在第一件材料上方。</summary>
    private static void ToolShowButterflyMagnetFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(MergeToolSampleData.ButterflyMagnetEvents);
        Near(2.12f, plan.PullStart, "开始吸合");
        Near([2.2f, 2.34f, 2.98f], plan.Pulls.Select(pull => pull.Begin), "吸合起飞");
        Near([2.69f, 2.83f, 3.47f], plan.Pulls.Select(pull => pull.End), "吸合命中");
        Check.Sequence([(8, 46, 302, 303), (35, 26, 302, 303), (26, 46, 303, 304)],
            plan.Pulls.Select(pull => (pull.Pair.Source, pull.Pair.Target, pull.Pair.Piece, pull.Pair.Result)), "吸合的各对");
        Check.Sequence([(46, 304, 305, 30053)], plan.Fills.Select(fill => (fill.Cell, fill.From, fill.Piece, fill.OrderId)), "补的件");
        Near([1.36f, 2.12f], [plan.Flights[0].Scan, plan.Flights[0].End], "停靠和到达");
        Near(4.04f, plan.Fills[0].When, "补件命中");
        Near([0, 0.43f, 0.62f, 1.24f, 1.51f, 2.31f, 2.45f, 2.69f, 2.83f, 3.09f, 3.47f, 3.59f, 4.04f, 4.6f], plan.Cues.Select(cue => cue.Time), "声音时刻");
        Near(5.27f, plan.Seconds, "整段秒数");
        Notes(plan, (0, MergeToolButterflyPlan.Step.Start), (1.22f, MergeToolButterflyPlan.Step.Locked), (2.12f, MergeToolButterflyPlan.Step.Pulled),
            (3.59f, MergeToolButterflyPlan.Step.Dive), (4.6f, MergeToolButterflyPlan.Step.Filled));
    }

    /// <summary>单蝶没有合体，比叠放早 0.28 秒起飞；时刻取自 spec #607 的时长表。</summary>
    private static void ToolShowSingleButterflyFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(
        [
            new MergeEvent(MergeEventKind.ToolUsed, 31, 31, MergeToolSampleData.Butterfly, (int)MergeToolEffect.Butterfly),
            new MergeEvent(MergeEventKind.ButterflyFilled, 8, 8, 305, 30053)
        ]);
        Check.Equal(false, plan.Joined, "没有合体");
        Near(0.44f, plan.Launch, "起飞");
        Near(1.84f, plan.Fills[0].When, "补上第一件");
        Near(3.07f, plan.Seconds, "整段秒数");
        Near([0, 0.34f, 0.96f, 1.23f, 1.72f, 1.84f, 2.4f], plan.Cues.Select(cue => cue.Time), "声音时刻");
        Notes(plan, (0, MergeToolButterflyPlan.Step.Start), (0.94f, MergeToolButterflyPlan.Step.Locked), (2.4f, MergeToolButterflyPlan.Step.Filled));
    }

    /// <summary>飘字挤在一起时换到棋子下方，仍放不下就不飘；最上面一行写在下方。</summary>
    private static void ToolShowButterflyCaptionsStayApart()
    {
        MergeEvent Fill(int cell) => new(MergeEventKind.ButterflyFilled, cell, cell, 305, 30053);
        var plan = MergeToolSampleData.ButterflyPlan(
        [
            new MergeEvent(MergeEventKind.ToolUsed, 32, 31, MergeToolSampleData.Butterfly, (int)MergeToolEffect.TwinButterfly),
            new MergeEvent(MergeEventKind.SecondToolUsed, 31, 31, MergeToolSampleData.Butterfly, 0), Fill(15), Fill(16), Fill(14), Fill(1)
        ]);
        Check.Sequence([true, true, false, true], plan.Fills.Select(fill => fill.Captioned), "飘不飘");
        Near([2.5f, 4.32f], plan.Fills.Take(2).Select(fill => fill.CaptionY), "上方、下方");
        Near(2.32f, plan.Fills[3].CaptionY, "第一行写在下方");

        // 同一格补两件，第二句只能写在下方：第 3 行在五行的棋盘上放得下，在四行的棋盘上会飘出下边。
        foreach (var (rows, captioned) in new[] { (5, true), (4, false) })
        {
            plan = MergeToolButterflyPlan.Of(7, rows,
            [
                new MergeEvent(MergeEventKind.ToolUsed, 0, 1, MergeToolSampleData.Butterfly, (int)MergeToolEffect.TwinButterfly),
                new MergeEvent(MergeEventKind.SecondToolUsed, 1, 1, MergeToolSampleData.Butterfly, 0), Fill(16), Fill(16)
            ], _ => 302, piece => piece - 1, 1);
            Check.Equal(captioned, plan.Fills[1].Captioned, $"{rows} 行的棋盘");
        }
    }

    /// <summary>
    /// 蝶加造型机补一件：扣四件，五件飞回原格。预期是策划版 <c>butterfly</c>、<c>drawWind</c> 各时刻的取样，
    /// 按 <c>toolAge</c> 换成起播后的真实秒数（旋风出现后 1.2 倍速）；下面三条相同。
    /// </summary>
    private static void ToolShowButterflyWindFillingOneFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(MergeToolSampleData.ButterflyWindOneEvents);
        var wind = plan.Wind;
        Near(0.72f, plan.Launch, "起飞");
        Check.Sequence([18], plan.Flights.Select(flight => flight.Cell), "只有一只蝴蝶，飞到风心");
        Near([0.72f, 1.36f, 2.12f], [plan.Flights[0].Begin, plan.Flights[0].Scan, plan.Flights[0].End], "起飞、停靠、到达");
        Near([2.12f, 2.4117f], [wind.Begin, wind.Grown], "旋风出现、长到最大");
        Near([1.71f, 2.1367f, 2.8283f, 3.12f], [wind.FrameBegin, wind.FrameShown, wind.FrameFade, wind.FrameEnd], "范围框");
        Near([2.9617f, 3.1117f], [wind.FoldBegin, wind.FoldEnd], "旋风收掉");
        Near([3.1033f, 3.4783f], [wind.BackBegin, wind.BackEnd], "飞回原格");
        Near([2.12f, 2.1425f, 2.165f, 2.1875f, 2.21f, 2.2325f, 2.255f, 2.2775f, 2.3f], wind.Items.Select(item => item.TakeBegin), "离格");
        Near([2.77f, 2.7925f, 2.815f, 2.8375f, 2.86f, 2.8825f, 2.905f, 2.9275f, 2.95f], wind.Items.Select(item => item.TakeEnd), "卷到风心");
        Check.Sequence([(10, 903, true), (11, 502, true), (12, 303, true), (17, 1001, true), (18, 303, false), (19, 1002, false),
            (24, 301, false), (25, 903, false), (26, 302, false)], wind.Items.Select(item => (item.Cell, item.Piece, item.Spent)), "卷入的件");
        Near([3.045f, 3.4283f], [wind.Products[0].Send, wind.Products[0].Land], "产物起飞、落地");
        Check.Sequence([(10, 0, 305, 30053)], plan.Fills.Select(fill => (fill.Cell, fill.From, fill.Piece, fill.OrderId)), "补的件");
        Near([3.4283f, 3.495f, 3.8617f], [plan.Fills[0].When, plan.Fills[0].ReceiptBegin, plan.Fills[0].ReceiptEnd], "命中、星光飞出、到达");
        Near([3.5f, 1.5f], [plan.Fills[0].CaptionX, plan.Fills[0].CaptionY], "飘字位置");
        Near([0.43f, 3.0283f, 3.4283f], plan.Impacts.Select(impact => impact.Time), "撞击");
        Near([0.91f, 1.47f, 1.04f], plan.Impacts.Select(impact => impact.Power), "力度");
        Check.Sequence([(31, -1), (18, -1), (10, 0)], plan.Impacts.Select(impact => (impact.Cell, impact.Fill)), "撞在哪");
        Near([0, 0.43f, 0.62f, 1.24f, 1.51f, 2.12f, 3.0283f, 3.4283f, 3.895f], plan.Cues.Select(cue => cue.Time), "声音时刻");
        Check.Sequence([MergeToolSound.ButterflyStart, MergeToolSound.Hit, MergeToolSound.ButterflyTakeOff, MergeToolSound.ButterflyAim,
            MergeToolSound.Swish, MergeToolSound.ButterflyWind, MergeToolSound.ButterflyWindBlast, MergeToolSound.ButterflyWindFill,
            MergeToolSound.Chime], plan.Cues.Select(cue => cue.Sound), "声音");
        Near(3.895f, plan.Finish, "收尾");
        Near(4.4533f, plan.Seconds, "整段秒数");
        Notes(plan, (0, MergeToolButterflyPlan.Step.Start), (1.22f, MergeToolButterflyPlan.Step.Locked), (2.12f, MergeToolButterflyPlan.Step.Swept),
            (3.895f, MergeToolButterflyPlan.Step.Filled));
    }

    /// <summary>补三件：逐件隔 0.142 秒，中间一件的飘字让到下方；两件飞回原格。</summary>
    private static void ToolShowButterflyWindFillingThreeFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(MergeToolSampleData.ButterflyWindThreeEvents);
        Check.Equal(1, plan.Flights.Count, "蝴蝶只数");
        Check.Sequence([24, 26], plan.Wind.Items.Where(item => !item.Spent).Select(item => item.Cell), "飞回的格子");
        Near([3.045f, 3.1867f, 3.3283f], plan.Wind.Products.Select(product => product.Send), "产物起飞");
        Near([3.4283f, 3.57f, 3.7117f], plan.Fills.Select(fill => fill.When), "命中");
        Near([3.8617f, 4.0033f, 4.145f], plan.Fills.Select(fill => fill.ReceiptEnd), "星光到达");
        Check.Sequence(MergeToolSampleData.ButterflyWindThreeFills, plan.Fills.Select(fill => (fill.Cell, fill.Piece, fill.OrderId)), "补的件");
        Near([3.5f, 1.5f, 4.5f, 3.32f, 5.5f, 1.5f], plan.Fills.SelectMany(fill => new[] { fill.CaptionX, fill.CaptionY }), "飘字位置");
        Near([0.91f, 1.47f, 1.04f, 1.16f, 1.28f], plan.Impacts.Select(impact => impact.Power), "力度");
        Near([0, 0.43f, 0.62f, 1.24f, 1.51f, 2.12f, 3.0283f, 3.4283f, 3.57f, 3.7117f, 4.1783f], plan.Cues.Select(cue => cue.Time), "声音时刻");
        Near(4.7367f, plan.Seconds, "整段秒数");
    }

    /// <summary>
    /// 满盘扣一件换四件：最后一件进临时奖励仓，照样起飞、落地、出声，不占格子、不飘字。
    /// 策划版没有处理入仓，会在棋盘角上飘字，这里按票的要求不飘。
    /// </summary>
    private static void ToolShowButterflyWindIntoTheDepotFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(MergeToolSampleData.ButterflyWindDepotEvents);
        Check.Sequence([24], plan.Wind.Items.Where(item => item.Spent).Select(item => item.Cell), "被扣的格子");
        Check.Sequence([24, 31, 32, -1], plan.Fills.Select(fill => fill.Cell), "落点");
        Near([3.47f, 3.8533f], [plan.Wind.Products[3].Send, plan.Wind.Products[3].Land], "入仓的起飞、落地");
        Near([3.92f, 4.2867f], [plan.Fills[3].ReceiptBegin, plan.Fills[3].ReceiptEnd], "入仓的星光");
        Check.Sequence([true, true, true, false], plan.Fills.Select(fill => fill.Captioned), "飘不飘");
        Near([3.5f, 3.5f, 3.5f, 4.5f, 4.5f, 6.32f], plan.Fills.Take(3).SelectMany(fill => new[] { fill.CaptionX, fill.CaptionY }), "飘字位置");
        Check.Sequence([0, 1, 2, 2], plan.Cues.Where(cue => cue.Sound == MergeToolSound.ButterflyWindFill).Select(cue => cue.Index), "第四件用第三条声音");
        Near(4.32f, plan.Finish, "收尾");
        Near(4.8783f, plan.Seconds, "整段秒数");
        Check.True(!plan.Replaced(3, plan.Seconds), "只有一件入仓，留到结束");
    }

    /// <summary>两件先后落到临时奖励仓的入口：后一件命中那一刻起只画后一件，落在格子里的不受影响。</summary>
    private static void ToolShowButterflyWindKeepsOnlyTheLatestAtTheDepot()
    {
        MergeEvent Fill(int cell) => new(MergeEventKind.ButterflyFilled, 24, cell, 305, 30053);
        var plan = MergeToolSampleData.ButterflyPlan(
        [
            new MergeEvent(MergeEventKind.ToolUsed, 0, 1, MergeToolSampleData.Butterfly, (int)MergeToolEffect.ButterflyWind),
            new MergeEvent(MergeEventKind.SecondToolUsed, 1, 1, MergeToolSampleData.Butterfly, 0), Fill(24), Fill(-1), Fill(-1)
        ]);
        float second = plan.Fills[2].When;
        Check.Sequence([false, false, false], Enumerable.Range(0, 3).Select(i => plan.Replaced(i, second - 0.01f)), "后一件命中前");
        Check.Sequence([false, true, false], Enumerable.Range(0, 3).Select(i => plan.Replaced(i, second)), "后一件命中起");
    }

    /// <summary>补四件：九件全扣，没有飞回的。</summary>
    private static void ToolShowButterflyWindSpendingEverythingFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.ButterflyPlan(MergeToolSampleData.ButterflyWindFourEvents);
        Check.True(plan.Wind.Items.All(item => item.Spent), "全部被扣");
        Near([3.4283f, 3.57f, 3.7117f, 3.8533f], plan.Fills.Select(fill => fill.When), "命中");
        Near([3.5f, 1.5f, 4.5f, 3.32f, 5.5f, 1.5f, 3.5f, 4.32f], plan.Fills.SelectMany(fill => new[] { fill.CaptionX, fill.CaptionY }), "飘字位置");
        Near(4.8783f, plan.Seconds, "整段秒数");
    }

    private static void ToolShowTwinWindFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.TwinWind();
        Check.Equal(52, plan.Items.Count, "卷入件数");
        Near(8.56f / 1.728f, plan.Seconds, "整段秒数");
        // 格、原件、飞回的棋子、离格、消失、第几股、方向、起飞、落地。
        (int Cell, int From, int To, float Take, float Vanish, int Lane, float Angle, float Send, float Land)[] expected =
        [
            (0, 301, 301, 2.7255f, 3.7228f, 0, -2.4085f, 5.5151f, 6.2646f),
            (6, 503, 503, 4.0236f, 4.9603f, 0, -1.0782f, 5.6278f, 6.3773f),
            (11, 505, 305, 1.2326f, 2.2146f, -1, -2.0375f, 5.47f, 6.1719f),
            (22, 905, 306, 0.8071f, 1.8406f, 1, 2.0777f, 5.4925f, 6.1705f),
            (24, 301, 301, 2.4878f, 3.4134f, 0, -1.6483f, 5.9435f, 6.5894f),
            (33, 902, 902, 1.6581f, 2.37f, 1, -1.4398f, 6.0788f, 6.7506f),
            (40, 301, 301, 0.8071f, 1.736f, -1, -1.0639f, 6.1916f, 6.8695f),
            (55, 301, 301, 3.6214f, 4.6484f, 0, 0.4028f, 6.4622f, 7.192f),
            (62, 504, 504, 3.5848f, 4.5179f, 0, 0.6269f, 6.62f, 7.3695f)
        ];
        foreach (var want in expected)
        {
            var item = plan.Items.Single(item => item.Cell == want.Cell);
            string what = $"第 {want.Cell} 格";
            Check.Equal((want.From, want.To, want.Lane), (item.From, item.To, item.Lane), $"{what}的原件、新棋子与风");
            Near(want.Take, item.Take, $"{what}离格");
            Near(want.Vanish, item.Vanish, $"{what}消失");
            Near(want.Angle, item.Angle, $"{what}方向");
            Near(want.Send, item.Send, $"{what}起飞");
            Near(want.Land, item.Land, $"{what}落地");
        }
    }

    /// <summary>3×3 单风：两件产物落在被扣的格子，另三件被扣没有产物，两件原件飞回。</summary>
    private static void ToolShowSingleWindFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.SingleWind();
        Near(6.16f / 1.2f, plan.Seconds, "整段秒数");
        const float never = float.PositiveInfinity;
        (int Cell, int From, int To, float Take, float Vanish, float Angle, float Send, float Land)[] expected =
        [
            (17, 1001, 305, 1.6183f, 2.5987f, -0.8628f, 3.07f, 3.7159f),
            (18, 303, 305, 1.76f, 2.7843f, -0.3107f, 3.4533f, 4.11f),
            (23, 1002, 1002, 1.165f, 2.1273f, -2.4409f, 3.8367f, 4.4826f),
            (24, 301, 301, 0.08f, 1.0056f, 2.5255f, 4.22f, 4.84f),
            (25, 903, 0, 0.2583f, 1.226f, 0.0468f, never, never),
            (30, 504, 0, 0.91f, 1.9052f, 2.7535f, never, never),
            (31, 903, 0, 0.655f, 1.621f, 2.2716f, never, never)
        ];
        Check.Sequence(expected.Select(want => (want.Cell, want.From, want.To, 0)),
            plan.Items.Select(item => (item.Cell, item.From, item.To, item.Lane)), "卷入的格子、原件、飞回的棋子");
        for (int i = 0; i < expected.Length; i++)
        {
            var (want, item) = (expected[i], plan.Items[i]);
            string what = $"第 {want.Cell} 格";
            Near(want.Take, item.Take, $"{what}离格");
            Near(want.Vanish, item.Vanish, $"{what}消失");
            Near(want.Angle, item.Angle, $"{what}方向");
            Check.Equal(want.To == 0, float.IsPositiveInfinity(item.Send) && float.IsPositiveInfinity(item.Land), $"{what}不飞回");
            if (want.To == 0)
                continue;
            Near(want.Send, item.Send, $"{what}起飞");
            Near(want.Land, item.Land, $"{what}落地");
        }
    }

    /// <summary>
    /// 满盘卷入一件 3 级（价值 4）和两件 1 级，预算 9 够换三件缺的 2 级，只扣那件 3 级：第一件落在被扣的格子，
    /// 第二件落在造型机腾出的格子，第三件进临时奖励仓，不在飞回里；两件 1 级飞回原格，排在产物后面。
    /// </summary>
    private static void ToolShowSweepTellsProductsOriginalsAndDepotApart()
    {
        var board = new Board(Build(2, $"{Styler}N 3N 1N 1N",orders: [new MergeOrder(1, [new PieceCount(2, 3)], [])]));
        board.Session.TrySubmit(MergeCommand.UseStyler(0, 1), out _);
        var events = board.Session.Committed.Single().Events;
        var sweep = MergeToolSweep.Of(events);
        Check.Sequence([(1, 3), (2, 1), (3, 1)], sweep.Taken.Select(piece => (piece.Cell, piece.Piece)), "卷入");
        Check.Sequence([(1, 2), (0, 2), (2, 1), (3, 1)], sweep.Arrivals.Select(piece => (piece.Cell, piece.Piece)), "飞回");
        Check.Equal(2, events[sweep.Stored.Single()].Piece, "入仓的产物");
        Check.Sequence([2], board.Session.State.RewardDepot, "逻辑上也进了临时奖励仓");
    }

    /// <summary>角上的单风只剩 2×2；入仓的产物没有落点，不在飞回里；被扣而没有产物的格子不飞回。</summary>
    private static void ToolShowSingleWindClipsAtTheBoardEdge()
    {
        var plan = MergeToolWindPlan.Create(7, new MergeToolArea(7, 9, 0, 1, 1), 0, false, 1f, [new MergeToolPiece(1, 301), new MergeToolPiece(7, 302)],
            [new MergeToolPiece(1, 303)]);
        Check.Equal((0f, 0f, 296f, 296f), (plan.Left, plan.Top, plan.Width, plan.Height), "范围");
        Near(6.16f, plan.Seconds, "单风的秒数");
        Check.Equal(0, plan.Items.Single(item => item.Cell == 7).To, "没有飞回的格子");
        Check.True(float.IsPositiveInfinity(plan.Items.Single(item => item.Cell == 7).Land), "没有飞回就没有落地时刻");
        Check.True(plan.Items.All(item => item.Lane == 0 && item.Take < item.Vanish), "单风只有主风眼，先离格再消失");
    }

    private static void ToolShowTwinMagnetFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.TwinMagnet();
        Check.Equal(36, plan.Moves.Count, "合成次数");
        Near([0.79f, 1.625f, 2.428f, 3.119f], plan.Rounds.Select(round => round.Begin), "各轮开始");
        Near([1.475f, 2.278f, 2.969f, 3.394f], plan.Rounds.Select(round => round.End), "各轮结束");
        Near(3.544f, plan.Finish, "收尾");
        Near(4.264f, plan.Seconds, "整段秒数");
        Near([0, 0.39f, 0.79f, 1.155f, 1.235f, 1.315f, 1.379f, 1.459f, 1.625f, 1.958f, 2.038f, 2.118f, 2.198f, 2.278f, 2.428f, 2.729f,
            2.849f, 2.969f, 3.119f, 3.394f, 3.544f], plan.Cues.Select(cue => cue.Time), "声音时刻");
        Check.Equal(MergeToolSound.Charge, plan.Cues[0].Sound, "起手声");
        Check.Equal(MergeToolSound.Chime, plan.Cues[^1].Sound, "收尾声");
    }

    private static void ToolShowSingleMagnetPlaysOnePairPerRound()
    {
        var plan = MergeToolMagnetPlan.Create(3, false, [[new MergeToolPair(5, 3, 301, 302)], [new MergeToolPair(9, 3, 302, 303)]]);
        Near([0.49f, 1.048f], plan.Rounds.Select(round => round.Begin), "各轮开始");
        Near([0.898f, 1.456f], plan.Rounds.Select(round => round.End), "各轮结束");
        Near(1.606f + 0.72f, plan.Seconds, "整段秒数");
        Check.Sequence([0, 1], plan.Cues.Where(cue => cue.Sound == MergeToolSound.Hit).Select(cue => cue.Index), "命中音逐轮升高");
    }

    /// <summary>单磁铁多对同轮：每轮从近到远依次起飞，间隔不超过 0.06 秒。</summary>
    private static void ToolShowSingleMagnetFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.SingleMagnet();
        Near([0.49f, 0.537f, 0.583f, 0.63f, 1.188f, 1.248f, 1.806f], plan.Moves.Select(move => move.Begin), "起飞");
        Near([0.898f, 0.945f, 0.991f, 1.038f, 1.596f, 1.656f, 2.214f], plan.Moves.Select(move => move.End), "命中");
        Near(3.084f, plan.Seconds, "整段秒数");
        Near([0, 0.49f, 0.898f, 0.991f, 1.188f, 1.596f, 1.806f, 2.214f, 2.364f], plan.Cues.Select(cue => cue.Time), "声音时刻");
        Check.True(float.IsPositiveInfinity(plan.StormBegin), "没有龙卷");
    }

    /// <summary>龙卷起风后按 1.2 倍速：排期时刻与策划版逐项相同，真实秒数按倍速缩短。</summary>
    private static void ToolShowStormFollowsThePlannerSchedule()
    {
        var plan = MergeToolSampleData.Storm();
        Near(1.745f, plan.StormBegin, "起风");
        Near(4.2812f, plan.Finish, "收尾");
        Near(1.745f + (5.0012f - 1.745f) / 1.2f, plan.Seconds, "整段秒数");
        Near(1.2f, plan.At(1.2f), "起风前不加速");
        Near(5.0012f, plan.At(plan.Seconds), "播完时的排期时刻");
        Near([0, 0.39f, 0.79f, 1.155f, 1.235f, 1.315f, 1.379f, 1.459f, 1.745f, 2.025f, 2.0664f, 2.1078f, 2.1491f, 2.1905f, 2.2319f, 2.2733f,
            2.3147f, 2.356f, 2.3974f, 2.985f, 3.415f, 3.4935f, 3.5719f, 3.6504f, 3.7288f, 3.8073f, 3.8858f, 3.9642f, 4.0427f, 4.2812f],
            plan.Cues.Select(cue => cue.Time), "声音时刻");
        Near(3.415f, plan.LandAt(0), "第一件落地");
        Near(3.415f + 26 * 0.02615f, plan.LandAt(26), "最后一件落地");
    }

    /// <summary>没有可吸合的龙卷：起手后直接起风；没有卷入和飞回时也能算出时长。</summary>
    private static void ToolShowStormWithoutMergesStartsAfterTheIntro()
    {
        var plan = MergeToolMagnetPlan.Create(31, true, [], new MergeToolSweep([], [], 0), 1.2f);
        Near(0.79f, plan.IntroEnd, "起手结束");
        Near(0.79f, plan.StormBegin, "起风");
        Near(2.62f, plan.Finish, "收尾");
    }

    /// <summary>事件按轮次分组，原件由合成结果反查。</summary>
    private static void ToolShowRoundsComeFromTheEvents()
    {
        var board = new Board(Build(5, $"{Magnet}N 1N 1N 1N 1N"));
        board.Session.TrySubmit(MergeCommand.UseMagnet(0, 1), out _);
        var rounds = MergeToolMagnetPlan.RoundsOf(board.Session.Committed.Single().Events, board.Session.Rules.LowerLevelOf);
        Check.Sequence([(4, 1, 1, 2), (3, 2, 1, 2)], rounds[0].Select(pair => (pair.Source, pair.Target, pair.Piece, pair.Result)), "第一轮");
        Check.Sequence([(2, 1, 2, 3)], rounds[1].Select(pair => (pair.Source, pair.Target, pair.Piece, pair.Result)), "第二轮");
        Check.Equal(2, rounds.Count, "轮数");
    }

    private static void Near(float expected, float actual, string what) =>
        Check.True(Math.Abs(expected - actual) <= TOLERANCE, $"{what}：期望 {expected}，实际 {actual}");

    private static void Near(float[] expected, IEnumerable<float> actual, string what)
    {
        var got = actual.ToArray();
        Check.Equal(expected.Length, got.Length, $"{what}的个数");
        for (int i = 0; i < got.Length; i++)
            Near(expected[i], got[i], $"{what}第 {i} 个");
    }
}
