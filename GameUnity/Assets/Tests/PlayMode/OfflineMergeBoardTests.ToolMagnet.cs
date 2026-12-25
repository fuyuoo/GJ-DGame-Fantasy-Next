using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>单磁铁、双磁铁和磁力龙卷的完整表现（#586）：每轮的结果、信息栏、入仓时机和残留。排期由 GameClientTests 的 ToolShow* 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 三种效果各在样片局面上用一次：每一轮最后一对命中的那一帧，玩家看到的整盘棋子（格子里的加上表现画的）等于该轮之后的棋盘；
    /// 播完后与逻辑状态一致，没有残留。期间信息栏先写道具名，再写累计连击，龙卷接着写卷入和产物件数，结束后恢复。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayShowsEveryMagnetRound() => Run(MagnetRounds());

    private static IEnumerator MagnetRounds()
    {
        yield return LoadLogin();
        yield return OnToolSampleBoard("single", MergeToolSampleData.Magnet, MergeToolSampleData.SinglePiece, 0,
            (session, _) => WatchMagnet(session, MergeToolSampleData.SingleTarget, G.R(TbMergePieceConfig.DataMap[MergeToolSampleData.Magnet].NameTextId)));
        yield return OnToolSampleBoard("double", MergeToolSampleData.Magnet, MergeToolSampleData.Magnet, 0,
            (session, _) => WatchMagnet(session, MergeToolSampleData.Target, G.R(51000813)));
        yield return OnToolSampleBoard("storm", MergeToolSampleData.Magnet, MergeToolSampleData.Dryer, 0,
            (session, _) => WatchMagnet(session, MergeToolSampleData.Target, G.R(51000814)));
    }

    private static IEnumerator WatchMagnet(IMergeBoardSession session, int target, string title)
    {
        var board = IntroBoard();
        var plan = MergeTools.PlanMagnet(session.Rules, session.State, MergeToolSampleData.Source, target);
        // 每轮之后的棋盘，道具用掉后为空。
        var expected = session.State.Cells.ToArray();
        expected[MergeToolSampleData.Source] = 0;
        if (plan.Effect != MergeToolEffect.Magnet)
            expected[target] = 0;
        var notes = new List<string>();
        int round = 0, hits = plan.Rounds[0].Count;
        // 每帧固定推进六十分之一秒，轮与轮之间的 0.15 秒不会整个跳过。
        Time.captureFramerate = TOOL_SAMPLE_FPS;
        try
        {
            Submit(session, MergeCommand.UseMagnet(MergeToolSampleData.Source, target), title);
            for (float deadline = Time.time + 20; !board.Idle; )
            {
                Assert.That(Time.time, Is.LessThan(deadline), $"{title}：在期限内播完");
                string note = Shown("m_textGuideNote");
                if (notes.Count == 0 || notes[^1] != note)
                    notes.Add(note);
                if (round < plan.Rounds.Count && note == G.R(51000815, title, hits))
                {
                    foreach (var pair in plan.Rounds[round])
                    {
                        expected[pair.Source] = 0;
                        expected[pair.Target] = pair.Result;
                    }
                    AssertSeen(expected, $"{title}：第 {round + 1} 轮之后");
                    round++;
                    hits += round < plan.Rounds.Count ? plan.Rounds[round].Count : 0;
                }
                yield return null;
            }
        }
        finally
        {
            Time.captureFramerate = 0;
        }
        Assert.That(round, Is.EqualTo(plan.Rounds.Count), $"{title}：每一轮都看到了");
        AssertBoard(session.State);
        // 收尾和弦比画面多响一会儿。
        yield return WaitFor(() => !WindSounds().Any(), $"{title}：声音放完", 2);
        AssertNoWindLeft(title);
        Assert.That(Exists("m_textGuideNote"), Is.False, $"{title}：信息栏恢复");
        Assert.That(notes[0], Is.EqualTo(title), "先写道具名");
        if (plan.Wind != null)
            Assert.That(notes.Skip(notes.Count - 2), Is.EqualTo(new[]
                { G.R(51000816, title, plan.Wind.SweptCells.Count), G.R(51000817, title, plan.Wind.Products.Count) }), "龙卷的件数");
    }

    // 看到的整盘棋子：格子里显示的，加上表现层画在格子中央的；同一格两处都有时必须相同。carried 是悬在盘上、不算棋子的道具图。
    private static void AssertSeen(IReadOnlyList<int> expected, string what, string carried = null)
    {
        var seen = Enumerable.Range(0, expected.Count).Select(IconName).ToArray();
        foreach (var image in IntroBoard().ToolShow.gameObject.GetComponentsInChildren<Image>())
        {
            if (!image.name.StartsWith("m_imgToolPiece") || image.sprite.name == carried)
                continue;
            var at = image.rectTransform.anchoredPosition / MergeToolWindPlan.CELL;
            int cell = Mathf.FloorToInt(-at.y) * MergeToolSampleData.Columns + Mathf.FloorToInt(at.x);
            Assert.That(seen[cell], Is.Null.Or.EqualTo(image.sprite.name), $"{what}：第 {cell} 格只有一种棋子");
            seen[cell] = image.sprite.name;
        }
        for (int cell = 0; cell < seen.Length; cell++)
            Assert.That(seen[cell], Is.EqualTo(expected[cell] == 0 ? null : TbMergePieceConfig.DataMap[expected[cell]].Icon), $"{what}：第 {cell} 格");
    }

    /// <summary>
    /// 盘上只有磁铁、造型机、两件 301 和一件 505，其余都罩着：龙卷先合出一件 302，再换出七件缺件，空格不够的进临时奖励仓。
    /// 散开之前仓里件数不变，散开时才入仓，此后仍锁着。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayStormStoresWhenItBlasts() => Run(OnPointerBoard(StormDepotSteps, ArrangeStormBoard));

    /// <summary>龙卷卷起时切后台：当场解锁、显示结果，长的风声一起停，没有残留。</summary>
    [UnityTest]
    public IEnumerator ToolPlayStormStopsWhenInterrupted() => Run(OnPointerBoard(StormInterruptSteps, ArrangeStormBoard));

    private static IEnumerator StormInterruptSteps(IMergeBoardSession session)
    {
        const string spin = "MergeTool_StormSpin";
        Submit(session, MergeCommand.UseMagnet(MergeToolSampleData.Source, MergeToolSampleData.Target), "磁力龙卷");
        yield return WaitFor(() => WindSounds().Contains(spin), "龙卷卷起", 5);
        SimulatePause(true);
        SimulatePause(false);
        Assert.That(IntroBoard().Idle, Is.True, "切后台当场解锁");
        Assert.That(WindSounds(), Has.None.EqualTo(spin), "风声停了");
        AssertBoard(session.State);
        yield return WaitFor(() => !WindSounds().Any(), "短促的命中声放完", 2);
        AssertNoWindLeft("切后台");
    }

    private static void ArrangeStormBoard(MergeRules production, MergeRuleSources tables)
    {
        ArrangeCells(production, tables, index => index switch
        {
            0 or 1 => (WIND_FILLER, CellState.Normal),
            WIND_CENTER => (WIND_RICH, CellState.Normal),
            MergeToolSampleData.Source => (MergeToolSampleData.Magnet, CellState.Normal),
            MergeToolSampleData.Target => (MergeToolSampleData.Dryer, CellState.Normal),
            _ => (WIND_FILLER, CellState.HalfMask)
        });
        tables.Tools = MergeToolSampleData.Tools;
        int order = production.Orders.Keys.Max() + 1;
        tables.Orders = new[] { new MergeOrder(order, new[] { new PieceCount(WIND_WANTED, WIND_WANTED_COUNT) }, Array.Empty<RewardEntry>()) };
        tables.Days = new[] { new MergeDay(1, new[] { new RewardEntry(RewardType.Diamond, 0, 1) }, new[] { order }) };
        tables.Schedules = new[] { production.Schedules[1] };
    }

    private static IEnumerator StormDepotSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        Submit(session, MergeCommand.UseMagnet(MergeToolSampleData.Source, MergeToolSampleData.Target), "磁力龙卷");
        int depot = session.State.RewardDepot.Count;
        Assert.That(depot, Is.GreaterThan(0), "有放不下的产物");
        string goods = G.R(51000817, G.R(51000814), WIND_WANTED_COUNT);
        bool blasted = false;
        while (!board.Idle)
        {
            blasted |= Shown("m_textGuideNote") == goods;
            int shown = Exists("MergeRewardDepot")
                ? int.Parse(Find(Find("MergeRewardDepot"), "m_textDepotCount").GetComponent<Text>().text) : 0;
            Assert.That(shown, Is.EqualTo(blasted ? depot : 0), blasted ? "散开时已入仓" : "散开前没有提前入仓");
            yield return null;
        }
        Assert.That(blasted, Is.True, "信息栏写了七件产物");
        AssertBoard(session.State);
        yield return WaitFor(() => !WindSounds().Any(), "声音放完", 2);
        AssertNoWindLeft("磁力龙卷");
    }
}
