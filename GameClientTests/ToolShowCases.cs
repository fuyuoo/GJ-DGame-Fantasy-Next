using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;
using MergeToolPair = GameLogic.MergeToolPair;

/// <summary>
/// 道具表现的排期（#583、#585）：同一局面下与策划版逐项比对。预期值是策划版 <c>wind.items</c>、<c>magnet.waves</c> 与 <c>magnet.events</c>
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
        (nameof(ToolShowSingleMagnetPlaysOnePairPerRound), ToolShowSingleMagnetPlaysOnePairPerRound)
    ];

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
        var plan = MergeToolWindPlan.Create(7, 9, 0, false, 1, 1, 1f, [new MergeToolPiece(1, 301), new MergeToolPiece(7, 302)],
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
