using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 只跟着引导走前几天（spec #570 验收 V9，票 #576）：正式规则和初始棋盘，每一步用触屏做现在这句指出的操作，
/// 引导没有显示时只等。前面的天数用 GM 快进；手指提示的等待用短值，其余照正式配置。
/// 三天各一条：合在一条里超过 20 秒。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>第 1 天：从开局走到交付首单；GM 补齐其余订单后，提示去拍照。</summary>
    [UnityTest]
    public IEnumerator BoardGuideLeadsThroughTheFirstDaysToTheFirstOrder() => Run(OnPointerBoard(FollowFirstDay, KeepSchedules));

    /// <summary>第 2 天：走到双层衣箱产出首个包袋，引导介绍它。</summary>
    [UnityTest]
    public IEnumerator BoardGuideLeadsThroughTheFirstDaysToTheFirstBag() => Run(OnPointerBoard(FollowSecondDay, KeepSchedules));

    /// <summary>第 4 天：从看化妆品订单走到化妆包首次生产。</summary>
    [UnityTest]
    public IEnumerator BoardGuideLeadsThroughTheFirstDaysToTheMakeupPouch() => Run(OnPointerBoard(FollowMakeupDay, KeepSchedules));

    private static void KeepSchedules(MergeRules production, MergeRuleSources tables) =>
        tables.Schedules = production.Schedules.Values.ToArray();

    /// <summary>
    /// 做完开局三步再快进到第 <paramref name="day"/> 天：玩家第 1 天必须先做完它们，单靠快进会留下没合的衣架，占着本该空出的格子。
    /// </summary>
    private static IEnumerator OpenAfterOpening(IMergeBoardSession session, int day)
    {
        foreach (var (from, to) in new[] { (TEACH_FIRST, TEACH_SECOND), (TEACH_SECOND, TEACH_THIRD), (TEACH_THIRD, TEACH_MASKED) })
            Submit(session, MergeCommand.Drag(from, to), $"开局：格 {from} 合到格 {to}");
        yield return OpenOnDay(session, day);
    }

    private static IEnumerator FollowFirstDay(IMergeBoardSession session)
    {
        using var scope = ShortHands();
        yield return OpenOnDay(session, 1);
        GuideOn();
        yield return FollowGuide(session, () => session.State.OrderDone.Any(done => done), "第 1 天首单交付");
        FastForwardTo(session, 1, ForwardStop.AllOrders);
        yield return WaitSays(SAY_PHOTO, "集满后提示拍照");
    }

    private static IEnumerator FollowSecondDay(IMergeBoardSession session)
    {
        using var scope = ShortHands();
        yield return OpenAfterOpening(session, 2);
        GuideOn();
        Assert.That(session.State.Cells, Has.None.EqualTo(GUIDE_BAG_ID), "一开始没有包袋");
        yield return FollowGuide(session, () => session.State.Cells.Contains(GUIDE_BAG_ID), "第 2 天首个包袋");
        yield return WaitSays(SAY_NEW_BAG, "介绍新包袋");
    }

    private static IEnumerator FollowMakeupDay(IMergeBoardSession session)
    {
        using var scope = ShortHands();
        yield return OpenAfterOpening(session, 4);
        GuideOn();
        int produced = 0;
        void OnCommitted(IMergeBoardSession _, MergeCommitted commit)
        {
            if (commit.Command.Kind == MergeCommandType.TapEmitter && commit.After.Cells[commit.Command.A] == GUIDE_POUCH_ID)
                produced += commit.Events.Count(item => item.Kind == MergeEventKind.PieceSpawned);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            yield return FollowGuide(session, () => produced > 0, "第 4 天化妆包首次生产");
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        }
    }

    /// <summary>两种手指提示很快出现，开放日照正式配置。</summary>
    private static IDisposable ShortHands() =>
        HandSeconds(BoardGuideConfigMgr.Instance.Config.HandLastDay, 0.5f, new[] { 0.5f });

    /// <summary>
    /// 一直照现在这句操作，直到 <paramref name="done"/>。引导没有显示、或这句没有要做的事时只等；
    /// 等太久或步数太多就失败，写明停在哪一句、走过的步骤和棋盘状态。
    /// </summary>
    private static IEnumerator FollowGuide(IMergeBoardSession session, Func<bool> done, string goal)
    {
        const int maxSteps = 60;
        const float maxWait = 10f;
        var board = IntroBoard();
        var steps = new List<string>();
        string Stuck(string why) => $"{goal}：{why}\n现在这句：{Describe(board.Guide?.Line)}（{(GuideShown() ? "显示着" : "没有显示")}）\n" +
            $"走过 {steps.Count} 步：\n{string.Join("\n", steps)}\n{DescribeBoard(session.State)}";

        using var touch = new VirtualTouch();
        while (true)
        {
            for (float end = Time.realtimeSinceStartup + maxWait; !done() && !CanFollow(board);)
            {
                if (Time.realtimeSinceStartup > end)
                    Assert.Fail(Stuck($"等了 {maxWait} 秒没有可照做的引导"));
                yield return null;
            }
            if (done())
                break;
            if (steps.Count == maxSteps)
                Assert.Fail(Stuck($"{maxSteps} 步还没走到"));

            var line = board.Guide.Line;
            steps.Add(Describe(line));
            yield return Obey(session, touch, line);
        }
        yield return WaitForIdle();
        Debug.Log($"[BoardGuide] {goal}，共 {steps.Count} 步\n{string.Join("\n", steps)}");
    }

    /// <summary>引导画着，表现已播完，并且这句有要做的事；交完首单那句只是报喜。</summary>
    private static bool CanFollow(MergeBoardUI board) =>
        GuideShown() && board.Idle && !Settling() && board.Guide.Line is { } line &&
        (line.Hand ?? line.Focus[0]).Kind != MergeGuideTargetKind.ProgressCard;

    /// <summary>做这句指出的操作：两格的从第一格拖到第二格，其余点手指或高亮指着的目标；点开的详情看过就关掉。</summary>
    private static IEnumerator Obey(IMergeBoardSession session, VirtualTouch touch, MergeGuideLine line)
    {
        var target = line.Hand ?? line.Focus[0];
        if (line.Arrow)
        {
            Vector2 from = ScreenCenter(GuideNode(session, line.Focus[0])), to = ScreenCenter(GuideNode(session, line.Focus[1]));
            yield return touch.Press(1, from);
            for (int step = 1; step <= 5; step++)
                yield return touch.Move(1, Vector2.Lerp(from, to, step / 5f));
            yield return touch.Release(1);
        }
        else
            yield return touch.Tap(1, ScreenCenter(GuideNode(session, target)));
        yield return null;

        if (target.Kind != MergeGuideTargetKind.Order)
            yield break;
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "点订单打开详情");
        yield return touch.Tap(1, ScreenCenter(Find("m_btnCloseDetail")));
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)), "详情关闭");
    }

    private static GameObject GuideNode(IMergeBoardSession session, MergeGuideTarget target)
    {
        GameObject Card() => Find($"MergeOrder{session.Rules.Days[session.State.Day - 1].OrderIds.ToList().IndexOf(target.Id)}");
        return target.Kind switch
        {
            MergeGuideTargetKind.Cell => Find($"MergeCell{target.Id}"),
            MergeGuideTargetKind.Order => Find(Card(), "m_rectCard"),
            MergeGuideTargetKind.OrderDeliver => Find(Card(), "m_btnDeliver"),
            MergeGuideTargetKind.Depot => Find("m_btnDepot"),
            MergeGuideTargetKind.Bag => Find("m_btnBag"),
            _ => throw new AssertionException($"走到这里之前不该指向 {target.Kind}")
        };
    }

    private static string Describe(MergeGuideLine line) => line == null
        ? "无"
        : $"{line.Key}「{line.Lead} / {line.Text}」手指 {(line.Hand is { } hand ? $"{hand.Kind}{hand.Id}" : "无")}";

    private static string DescribeBoard(IMergeQuery state) =>
        $"第 {state.Day} 天，体力 {state.Stamina}，订单 [{string.Join(",", state.OrderDone)}]，" +
        $"空格 {state.States.Count(cell => cell == CellState.Empty)} 个，" +
        $"临时奖励仓 [{string.Join(",", state.RewardDepot)}]，背包 [{string.Join(",", state.Backpack)}]\n棋盘（格:棋子 状态）：" +
        string.Join("，", Enumerable.Range(0, state.Cells.Count).Where(cell => state.States[cell] is not (CellState.Empty or CellState.NormalMask))
            .Select(cell => $"{cell}:{state.Cells[cell]} {state.States[cell]}"));
}
