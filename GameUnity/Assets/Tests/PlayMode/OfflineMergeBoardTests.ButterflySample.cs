using System.Collections;
using System.Linq;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 双蝶、蝶加磁铁的样片（#610）：离线棋盘页摆成策划版 GM 试用档的局面，提交真实指令。画面和声音来自正式部件 <see cref="MergeToolShow"/>，
/// 订单卡在星光到达时逐件放行。录制与帧耗同 <c>OfflineMergeBoardTests.ToolSample.cs</c>。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>规则在样片局面上补的件就是策划版的那三件；播完后整盘解锁、没有残留，棋盘停在最终状态。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleTwinButterfly() => Run(ToolSample("butterfly", production => ButterflySampleRules(production, false),
        session => UseSampleButterfly(session, MergeToolSampleData.TwinButterflyEvents)));

    /// <summary>同 <see cref="ToolPlaySampleTwinButterfly"/>，规则算出的两轮吸合和补件与策划版一致。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleButterflyMagnet() => Run(ToolSample("butterfly-magnet", production => ButterflySampleRules(production, true),
        session => UseSampleButterfly(session, MergeToolSampleData.ButterflyMagnetEvents)));

    private static void UseSampleButterfly(IMergeBoardSession session, MergeEvent[] expected)
    {
        var board = IntroBoard();
        MergeEvent[] events = null;
        board.StageSource = commit =>
        {
            if (commit.Command.Kind != MergeCommandType.UseButterfly)
                return null;
            events = commit.Events;
            return new ButterflySampleStage(board);
        };
        Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Target), "用蝴蝶发夹");
        Assert.That(events, Is.EqualTo(expected), "事件与策划版相同");
    }

    private static MergeRules ButterflySampleRules(MergeRules production, bool magnet)
    {
        var tables = ControlledTables(production, "butterfly-sample");
        ArrangeCells(production, tables, index =>
        {
            int piece = index switch
            {
                MergeToolSampleData.Source => magnet ? MergeToolSampleData.Magnet : MergeToolSampleData.Butterfly,
                MergeToolSampleData.Target => MergeToolSampleData.Butterfly,
                _ => MergeToolSampleData.ButterflyBoard[index]
            };
            return (piece, piece == 0 ? CellState.Empty : CellState.Normal);
        });
        ArrangeSampleDay(tables, MergeToolSampleData.ButterflyOrders);
        return MergeRules.FromTables(tables);
    }

    /// <summary>播放前后每帧核对：起播前表现、压暗层和飘字都没有露出来；起播第一帧压暗从 0 开始；播完后层次和裁剪还原。</summary>
    [UnityTest]
    public IEnumerator ToolPlayButterflyStaysHiddenOutsideThePlay()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-hidden", production => ButterflySampleRules(production, false), (session, _) => WatchButterflyFocus(session));
        }
    }

    private static IEnumerator WatchButterflyFocus(IMergeBoardSession session)
    {
        var board = IntroBoard();
        // 开棋盘时的预热在这之后还会走一阵，期间表现缩到看不见，压暗层和订单卡都不动。
        for (float end = Time.time + 2; Time.time < end;)
        {
            AssertButterflyUnfocused("起播前");
            Assert.That(!board.ToolShow.gameObject.activeSelf || Find("m_rectToolStage").transform.localScale.x < 0.001f, Is.True, "起播前看不见表现");
            yield return null;
        }
        UseSampleButterfly(session, MergeToolSampleData.TwinButterflyEvents);
        var veil = Find("m_imgToolVeil").GetComponent<Image>().canvasRenderer;
        Assert.That(veil.GetAlpha(), Is.Zero, "压暗从 0 淡入");
        Assert.That(ButterflyCards().Count(card => card.GetComponent<Canvas>() != null), Is.EqualTo(3), "三张目标订单卡提到压暗之上");
        for (float deadline = Time.time + 10; !board.Idle && Time.time < deadline;)
            yield return null;
        AssertButterflyUnfocused("播完后");
        AssertNothingFloats("播完后");
    }

    /// <summary>双蝶播到飞行、命中和星光回订单时，分别切后台、恢复快照：当场解锁、显示结果；接着再用一次照常播完，没有残留。</summary>
    [UnityTest]
    public IEnumerator ToolPlayButterflyReleasesWhenInterrupted()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            for (int i = 0; i < 2; i++)
            {
                int way = i;
                yield return OnToolSampleBoard("butterfly-stop", production => ButterflySampleRules(production, false), (session, _) => InterruptButterfly(session, way));
            }
        }
    }

    private static IEnumerator InterruptButterfly(IMergeBoardSession session, int way)
    {
        var board = IntroBoard();
        var (what, interrupt) = Interruptions(session)[way];
        UseSampleButterfly(session, MergeToolSampleData.TwinButterflyEvents);
        yield return new WaitForSeconds(way == 0 ? 1.4f : 2.5f);
        Assert.That(board.ToolShow.Playing, Is.True, $"{what}：还在播");
        interrupt();
        Assert.That(board.Idle, Is.True, $"{what}：当场解锁");
        AssertBoard(session.State);
        AssertButterflyUnfocused(what);
        AssertNothingFloats(what);
        yield return WaitFor(() => !WindSounds().Any(), $"{what}：短促的声音放完", 2);
        AssertNoWindLeft(what);

        // 还有一张订单没补齐，再放一只，单独用掉。
        Submit(session, MergeCommand.GmPutPiece(MergeToolSampleData.Source, MergeToolSampleData.Butterfly, 0), "再放一只");
        yield return WaitForIdle();
        Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Source), "再用一次");
        yield return WaitForIdle();
        AssertButterflyUnfocused($"{what}后再用一次");
        AssertBoard(session.State);
    }

    // 压暗层收起、没有订单卡提着、表现回到棋盘的层次和裁剪。
    private static void AssertButterflyUnfocused(string what)
    {
        Assert.That(Exists("m_imgToolVeil"), Is.False, $"{what}：没有压暗");
        Assert.That(ButterflyCards().Where(card => card.GetComponent<Canvas>() != null), Is.Empty, $"{what}：订单卡在原来的层次");
        var show = IntroBoard().ToolShow.gameObject;
        Assert.That(show.GetComponent<Canvas>().overrideSorting, Is.False, $"{what}：表现在棋盘的层次");
        // 平时只比棋盘多露出一圈边框。
        Assert.That(Find(show, "m_rectToolStage").GetComponent<RectMask2D>().padding.w, Is.GreaterThan(-50), $"{what}：表现裁在棋盘内");
    }

    private static void AssertNothingFloats(string what)
    {
        var show = IntroBoard().ToolShow.gameObject;
        Assert.That(show.activeSelf, Is.False, $"{what}：表现收起");
        Assert.That(show.GetComponentsInChildren<Text>(true).Where(text => text.gameObject.activeSelf), Is.Empty, $"{what}：没有留下飘字");
    }

    // 有的局面只放其中几张。
    private static GameObject[] ButterflyCards() => Enumerable.Range(0, MergeToolSampleData.ButterflyOrders.Length)
        .Select(index => $"MergeOrder{index}").Where(name => Exists(name)).Select(name => Find(name)).ToArray();

    /// <summary>样片用的整段表现：用掉的道具起手就不见了，星光到达时放行那一件；信息栏的分步说明归 #612。</summary>
    private sealed class ButterflySampleStage : MergeAsyncStage
    {
        private readonly MergeBoardUI m_board;

        public ButterflySampleStage(MergeBoardUI board) => m_board = board;

        public override bool LocksBoard => true;
        public override bool DelaysDeliverable => true;

        protected override async UniTask PlayAsync(IMergeStageRun run)
        {
            using var music = m_board.PauseMusic();
            for (int i = 0; run.Events[i].Kind is MergeEventKind.ToolUsed or MergeEventKind.SecondToolUsed; i++)
                run.Land(i, MergeStageCell.Empty(run.Events[i].Source));
            var rules = m_board.Rules;
            var plan = MergeToolButterflyPlan.Of(rules.Width, run.Events, m_board.ShownPiece, rules.LowerLevelOf);
            await m_board.ToolShow.PlayButterfly(plan, rules.Tools.Butterfly.PieceId, m_board.OrderBar, run.Show, run.Token,
                receipted: index => run.ReleaseOrder(plan.Fills[index].OrderId, plan.Fills[index].Piece));
        }
    }
}
