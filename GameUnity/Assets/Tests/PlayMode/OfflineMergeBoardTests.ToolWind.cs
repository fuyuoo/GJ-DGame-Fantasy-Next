using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>单风、双风的完整表现（#585）：产物何时露出、入仓、信息栏、音乐，连用与关页后的残留。排期由 GameClientTests 的 ToolShow* 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int WIND_STYLER = 32;
    private const int WIND_CENTER = 24;
    private const int TWIN_STYLER = 60;
    private const int TWIN_OTHER_STYLER = 61;
    private const int TWIN_CENTER = 45;
    private const int WIND_FILLER = 301;
    private const int WIND_RICH = 505;
    private const int WIND_WANTED = 1003;
    private const int WIND_WANTED_COUNT = 7;

    /// <summary>
    /// 满盘先单风、再双风。单风给七件产物，四件落在被扣的格子、一件落在造型机腾出的格子，两件进临时奖励仓；双风补上还缺的两件。
    /// 每次：第一件飞出之前，棋盘上不多出产物、临时奖励仓不变；飞出时入仓，此后仍锁着；播完后棋盘、仓里件数与逻辑状态一致。
    /// 期间信息栏显示卷入件数、棋盘音乐停着，结束后都恢复。第二次播完没有多出节点，也没有留下补间、粒子和声音。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayShowsTheWindResult() => Run(OnWindBoard(WindResultSteps));

    private static IEnumerator WindResultSteps(IMergeBoardSession session)
    {
        yield return UseWind(session, MergeCommand.UseStyler(WIND_STYLER, WIND_CENTER), false);
        Assert.That(session.State.RewardDepot, Is.EqualTo(new[] { WIND_WANTED, WIND_WANTED }), "两件入仓");
        yield return UseWind(session, MergeCommand.UseStyler(TWIN_STYLER, TWIN_CENTER, TWIN_OTHER_STYLER), true);
        int nodes = IntroBoard().ToolShow.gameObject.GetComponentsInChildren<Transform>(true).Length;
        // 卖掉两件产物，又缺两件；空出的两格放造型机，再来一次双风。
        var wanted = Enumerable.Range(0, session.State.Cells.Count).Where(cell => session.State.Cells[cell] == WIND_WANTED).Take(2).ToArray();
        foreach (int cell in wanted)
        {
            Submit(session, MergeCommand.Sell(cell), "腾出一格");
            yield return WaitForIdle();
            Submit(session, MergeCommand.GmPutPiece(cell, MergeToolSampleData.Dryer, 0), "GM 放造型机");
            yield return WaitForIdle();
        }
        yield return UseWind(session, MergeCommand.UseStyler(wanted[0], TWIN_CENTER, wanted[1]), true);
        Assert.That(IntroBoard().ToolShow.gameObject.GetComponentsInChildren<Transform>(true), Has.Length.EqualTo(nodes), "再用一次没有多出节点");
    }

    private static IEnumerator UseWind(IMergeBoardSession session, MergeCommand command, bool dual)
    {
        string what = dual ? "双风" : "单风";
        var board = IntroBoard();
        var music = Lobby(session);
        yield return WaitFor(() => music.isPlaying, $"{what}：棋盘音乐在响", 3);
        int stored = session.State.RewardDepot.Count, pieces = Wanted();
        var wind = MergeTools.PlanStyler(session.Rules, session.State, command.A, command.B, dual ? command.C : MergeCommand.NoOtherStyler).Wind;
        var plan = MergeToolWindPlan.Create(session.Rules.Width, wind.Area, command.B, dual, TbMergeToolConfig.ShowSpeed,
            Array.Empty<MergeToolPiece>(), Array.Empty<MergeToolPiece>());
        float start = Time.time, flying = plan.Return / plan.Tempo, noted = plan.NoteEnd / plan.Tempo;
        Submit(session, command, what);
        int depot = session.State.RewardDepot.Count;
        Assert.That(IconName(command.A), Is.Null, $"{what}：造型机起手就不见了");

        // 补间不会比时钟快；慢一帧加半格余量后，应该发生的都已发生。
        const float slack = 0.15f;
        bool sawStored = false;
        while (!board.Idle)
        {
            float age = Time.time - start;
            Assert.That(age, Is.LessThan(plan.Seconds + 3), $"{what}：在期限内播完");
            Assert.That(music.isPlaying, Is.False, $"{what}：第 {age:0.00} 秒音乐停着");
            if (age < flying)
            {
                Assert.That(Wanted(), Is.LessThanOrEqualTo(pieces), $"{what}：第 {age:0.00} 秒没有提前露出产物");
                Assert.That(DepotShown(), Is.EqualTo(stored), $"{what}：第 {age:0.00} 秒还没入仓");
            }
            else if (age > flying + slack + Time.deltaTime)
            {
                Assert.That(DepotShown(), Is.EqualTo(depot), $"{what}：飞出后已入仓");
                sawStored = true;
            }
            if (age < noted)
                Assert.That(Shown("m_textGuideNote"), Is.EqualTo(G.R(51000812, wind.SweptCells.Count)), $"{what}：信息栏");
            else if (age > noted + slack + Time.deltaTime)
                Assert.That(Exists("m_textGuideNote"), Is.False, $"{what}：信息栏恢复");
            yield return null;
        }
        Assert.That(sawStored, Is.True, $"{what}：入仓后还在播");
        AssertBoard(session.State);
        Assert.That(DepotShown(), Is.EqualTo(depot), $"{what}：临时奖励仓件数");
        Assert.That(wind.Products.Count, Is.EqualTo(wind.SpentCells.Count(cell => session.State.Cells[cell] == WIND_WANTED) +
            depot - stored + (dual ? 0 : 1)), $"{what}：产物都有着落");
        AssertNoWindLeft(what);
        yield return WaitFor(() => music.isPlaying, $"{what}：播完音乐恢复", 3);

        int Wanted() => Enumerable.Range(0, session.State.Cells.Count)
            .Count(cell => IconName(cell) == TbMergePieceConfig.DataMap[WIND_WANTED].Icon);
        static int DepotShown() => Exists("MergeRewardDepot")
            ? int.Parse(Find(Find("MergeRewardDepot"), "m_textDepotCount").GetComponent<Text>().text) : 0;
    }

    private static void AssertNoWindLeft(string what)
    {
        var show = IntroBoard().ToolShow;
        Assert.That(show.Playing, Is.False, $"{what}：表现收起");
        Assert.That(show.Load.Particles, Is.Zero, $"{what}：没有残留粒子");
        Assert.That(DOTween.IsTweening(show), Is.False, $"{what}：没有残留补间");
        Assert.That(WindSounds(), Is.Empty, $"{what}：没有残留声音");
    }

    private static IEnumerable<string> WindSounds() => UnityEngine.Object.FindObjectsOfType<AudioSource>()
        .Where(source => source.isPlaying && source.clip != null && source.clip.name.StartsWith("MergeTool_")).Select(source => source.clip.name);

    /// <summary>单风、双风播到一半，分别切后台、恢复快照：当场解锁、显示结果，信息栏恢复，没有残留。</summary>
    [UnityTest]
    public IEnumerator ToolPlayWindReleasesWhenInterrupted() => Run(OnWindBoard(WindInterruptSteps));

    private static IEnumerator WindInterruptSteps(IMergeBoardSession session)
    {
        var commands = new[]
        {
            MergeCommand.UseStyler(WIND_STYLER, WIND_CENTER), MergeCommand.UseStyler(TWIN_STYLER, TWIN_CENTER, TWIN_OTHER_STYLER)
        };
        foreach (var ((what, interrupt), command) in Interruptions(session).Zip(commands, (way, command) => (way, command)))
        {
            Submit(session, command, what);
            yield return new WaitForSeconds(1.5f);
            Assert.That(IntroBoard().Idle, Is.False, $"{what}：风在播");
            interrupt();
            Assert.That(IntroBoard().Idle, Is.True, $"{what}：当场解锁");
            AssertBoard(session.State);
            AssertNoWindLeft(what);
            Assert.That(Exists("m_textGuideNote"), Is.False, $"{what}：信息栏恢复");
        }
    }

    /// <summary>双风播到一半关页：表现节点、补间和声音一起释放，不报错。</summary>
    [UnityTest]
    public IEnumerator ToolPlayWindReleasesWhenClosed() => Run(OnWindBoard(WindCloseSteps));

    private static IEnumerator WindCloseSteps(IMergeBoardSession session)
    {
        Submit(session, MergeCommand.UseStyler(TWIN_STYLER, TWIN_CENTER, TWIN_OTHER_STYLER), "双风");
        var show = IntroBoard().ToolShow;
        yield return WaitFor(() => show.Load.Particles > 0 && WindSounds().Any(), "双风在播", 3);
        yield return new WaitForSeconds(1.5f);
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        Assert.That(DOTween.IsTweening(show), Is.False, "补间已停");
        Assert.That(WindSounds(), Is.Empty, "声音已停");
        Assert.That(Exists("m_rectToolStage"), Is.False, "表现节点已销毁");
        yield return null;
    }

    /// <summary>
    /// 满盘：全是 301，落点中间一件 505（价值 16），三台造型机；订单要七件 1003（价值 4）。音乐开着、已在响，开关用完还原。
    /// </summary>
    private static IEnumerator OnWindBoard(Func<IMergeBoardSession, IEnumerator> steps)
    {
        yield return LoadLogin();
        bool enabled = GameModule.AudioModule.MusicEnable;
        try
        {
            GameModule.AudioModule.MusicEnable = true;
            yield return OnPointerBoard(steps, (production, tables) =>
            {
                ArrangeCells(production, tables, index => (index switch
                {
                    WIND_CENTER => WIND_RICH,
                    WIND_STYLER or TWIN_STYLER or TWIN_OTHER_STYLER => MergeToolSampleData.Dryer,
                    _ => WIND_FILLER
                }, CellState.Normal));
                tables.Tools = MergeToolSampleData.Tools;
                int order = production.Orders.Keys.Max() + 1;
                tables.Orders = new[] { new MergeOrder(order, new[] { new PieceCount(WIND_WANTED, WIND_WANTED_COUNT) }, Array.Empty<RewardEntry>()) };
                tables.Days = new[] { new MergeDay(1, new[] { new RewardEntry(RewardType.Diamond, 0, 1) }, new[] { order }) };
                tables.Schedules = new[] { production.Schedules[1] };
            });
        }
        finally
        {
            GameModule.AudioModule.MusicEnable = enabled;
        }
    }
}
