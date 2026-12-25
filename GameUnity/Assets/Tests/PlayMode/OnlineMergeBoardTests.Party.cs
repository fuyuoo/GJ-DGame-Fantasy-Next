using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>联机棋盘上的升级派对（spec #595、票 #599）：规则参数、棋子和经营日都取自配置，正常调数不影响。</summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>
    /// 开放日当天在界面上拖出触发等级：派对播完，服务器确认的事件与状态和预测一致；同账号重登后记录还在，再合出同一等级不再触发。
    /// </summary>
    [UnityTest]
    public IEnumerator PlayerStartsAPartyOnline() => Run(PlayOnline(PartyOnline));

    private static IEnumerator PartyOnline(OnlineFixture online)
    {
        yield return ReachPartyDay(online);
        var session = online.BoardSession;
        var party = ArrangeParty(session);
        yield return Drag(party.From, party.At);
        AssertPartyStarted(online, party);
        yield return WaitFor(() => OnlineBoard().Party is { Age: >= 0 }, "派对画面开始");
        yield return WaitForIdle();
        AssertPartyGone(session, "播完后", OnlineBoard());
        yield return online.AssertConfirmedAsPredicted("升级派对");
        Assert.That(online.ConfirmedEvents.Count(item => item.Kind == MergeEventKind.PartyStarted), Is.EqualTo(1), "服务器确认了一场派对");

        yield return ReloginAndCompare(online, "派对之后从服务器恢复");
        yield return online.WaitForBoard();
        session = online.BoardSession;
        Assert.That(session.State.PartyLevels, Does.Contain(party.Level), "重登后记得这个等级触发过");
        yield return MakeEmptyCells(online, 2);
        int source = session.Rules.Pieces.Values.First(piece => piece.MergeResultId == party.Result).Id;
        int from = PutPiece(session, source), at = PutPiece(session, source);
        yield return WaitForIdle();
        yield return Drag(from, at);
        Assert.That(session.State.Cells[at], Is.EqualTo(party.Result), "重登后又合出同一等级");
        Assert.That(online.Commits[^1].Events.Any(item => item.Kind == MergeEventKind.PartyStarted), Is.False, "不再触发派对");
        yield return online.AssertConfirmedAsPredicted("重登后的合成");
        Assert.That(online.ConfirmedEvents.Count(item => item.Kind == MergeEventKind.PartyStarted), Is.EqualTo(1), "服务器也没有再触发");
    }

    /// <summary>
    /// 派对播到一半，这次合成的确认摘要对不上，按服务器快照整页恢复：直接显示结果并解锁，画面和派对的声音收起，棋盘音乐恢复。
    /// </summary>
    [UnityTest]
    public IEnumerator PartySettlesWhenTheServerRestoresOnline() => Run(PlayOnline(RestoreDuringParty));

    private static IEnumerator RestoreDuringParty(OnlineFixture online)
    {
        // 全长放到远比一次重新开局长，恢复一定落在派对中途；声波照常先到。
        using var times = MergePartyShowConfigMgr.OverrideForTests(new MergePartyShowConfig
        {
            StartDelaySeconds = 0.6f, TotalSeconds = 60, WaveStartSeconds = 1.2f, WaveSeconds = 1.2f, SwapDelaySeconds = 0.2f
        });
        bool music = GameModule.AudioModule.MusicEnable;
        try
        {
            GameModule.AudioModule.MusicEnable = true;
            yield return Steps();
        }
        finally
        {
            GameModule.AudioModule.MusicEnable = music;
        }

        IEnumerator Steps()
        {
            yield return ReachPartyDay(online);
            var session = online.BoardSession;
            var party = ArrangeParty(session);
            yield return WaitForIdle();
            yield return WaitForSynced(online);
            // 快进后几张订单卡同时凑齐，提示音加上合成的一声会占满界面音效的 4 个声道，派对的声音就播不出来：等它们播完，只剩棋盘音乐。
            yield return WaitFor(() => Lobby(session) is { isPlaying: true } lobby &&
                UnityEngine.Object.FindObjectsOfType<UnityEngine.AudioSource>().All(source => source == lobby || !source.isPlaying), "只有棋盘音乐在响");
            // 从这一批起暂扣：下一批就是触发派对的合成。
            online.HoldFirstConfirmation = true;
            online.CorruptHeldDigest = true;
            yield return Drag(party.From, party.At);
            AssertPartyStarted(online, party);
            yield return WaitFor(() => online.HeldConfirmation != null && OnlineBoard().Party is { Count: > 0 }, "有棋子升级，确认还扣着");
            Assert.That(PartyGraphics(), Is.Not.Empty, "派对画面在播");
            Assert.That(PartySounds(), Is.True, "派对的声音在播");
            Assert.That(Lobby(session).isPlaying, Is.False, "棋盘音乐停着");

            int restores = online.Restores;
            bool playing = false;
            Release(ref online.HeldConfirmation);
            yield return WaitFor(() =>
            {
                if (online.Restores > restores)
                    return true;
                playing = !OnlineBoard().Idle;
                return false;
            }, "按服务器快照恢复", 30);
            Assert.That(playing, Is.True, "恢复前派对还在播");
            yield return null;
            yield return null;
            Assert.That(session.State.PartyLevels, Does.Contain(party.Level), "服务器快照里派对已经结算");
            Assert.That(session.State.Cells[party.At], Is.EqualTo(party.Result), "显示合成结果");
            AssertPartyGone(session, "快照恢复后", OnlineBoard());
            yield return AssertRestoredForReplay(online);
            yield return WaitFor(() => Lobby(session) is { isPlaying: true } && !PartySounds(), "棋盘音乐恢复，派对的声音停掉", 3);
        }
    }

    private static MergeBoardUI OnlineBoard() => (MergeBoardUI)GameModule.UIModule.GetWindow<MergeBoardUI>();

    // 登录后快进到派对开放日，腾出摆棋子的 3 格。
    private static IEnumerator ReachPartyDay(OnlineFixture online)
    {
        yield return online.Login();
        FastForwardTo(online.BoardSession, online.BoardSession.Rules.Settings.PartyUnlockDay);
        yield return SkipForwardedPresentation();
        yield return MakeEmptyCells(online, 3);
    }

    private static int PutPiece(IMergeBoardSession session, int piece)
    {
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var rejection) && rejection == MergeRejection.None,
            Is.True, $"放 {piece}（{rejection}）");
        return cell;
    }

    /// <summary>
    /// 摆一对再合一次就到触发等级的产品，和一件会升级的 1 级产品；都不是在场订单要的。触发等级取还没触发过的最低一级，
    /// 快进途中触发过也不影响。
    /// </summary>
    private static (int From, int At, int Result, int Level, int LowCell, int Low) ArrangeParty(IMergeBoardSession session)
    {
        var rules = session.Rules;
        var state = session.State;
        var orders = rules.Days[state.Day - 1].OrderIds;
        var needed = MergeOrders.Active(rules, state).SelectMany(index => MergeOrders.Needs(rules, state, orders[index]))
            .Select(need => need.PieceId).ToHashSet();
        int level = Enumerable.Range(rules.Settings.PartyTriggerLevel, state.PartyLevels.Count + 1)
            .First(item => !state.PartyLevels.Contains(item));
        var products = rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0 &&
            !needed.Contains(piece.Id)).OrderBy(piece => piece.Id).ToArray();
        int low = products.First(piece => piece.Level == 1).Id;
        var source = products.First(piece => piece.Level == level - 1);
        int lowCell = PutPiece(session, low);
        return (PutPiece(session, source.Id), PutPiece(session, source.Id), source.MergeResultId, level, lowCell, low);
    }

    private static void AssertPartyStarted(OnlineFixture online, (int From, int At, int Result, int Level, int LowCell, int Low) party)
    {
        var session = online.BoardSession;
        Assert.That(session.State.Cells[party.At], Is.EqualTo(party.Result), "合出触发等级");
        var events = online.Commits[^1].Events;
        var started = events.Single(item => item.Kind == MergeEventKind.PartyStarted);
        var upgrades = events.Where(item => item.Kind == MergeEventKind.PartyPieceUpgraded).ToArray();
        Assert.That((started.Source, started.Piece, started.UpgradeCount), Is.EqualTo((party.At, party.Result, upgrades.Length)));
        Assert.That(upgrades.Single(item => item.Target == party.LowCell).UpgradedFrom, Is.EqualTo(party.Low), "摆上的 1 级产品升级了");
        Assert.That(session.State.PartyLevels, Does.Contain(party.Level));
        Assert.That(OnlineBoard().Idle, Is.False, "派对期间整盘锁定");
    }
}
