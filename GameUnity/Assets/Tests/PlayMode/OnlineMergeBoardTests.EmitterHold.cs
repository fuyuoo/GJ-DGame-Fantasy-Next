using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>长按发射器连续发射（#651）的联机一路：每件一条点击发射指令，都得到服务器确认；断线时停下，断网续玩里重新按住照常发、重连后补发。</summary>
public sealed partial class OnlineMergeBoardTests
{
    [UnityTest]
    public IEnumerator EmitterHoldOnlineIsConfirmedAndStopsOnDisconnect() => Run(PlayOnline(HoldEmitterOnline));

    private static IEnumerator HoldEmitterOnline(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var commits = online.Commits;
        yield return MakeEmptyCells(online, 3);
        int emitter = PutByGm(online, ROUND_CHARGE_EMITTER);
        yield return WaitForIdle();
        yield return online.AssertConfirmedAsPredicted("摆好发射器");
        var center = CellCenter(emitter);
        using var touch = new VirtualTouch();
        int before = commits.Count;
        int empties = session.State.States.Count(state => state == CellState.Empty);
        Assert.That(empties, Is.GreaterThanOrEqualTo(2), "至少能连发两件");

        // 在线按住不放直到发满，每件一条指令，发满就停。
        yield return touch.Press(1, center);
        yield return WaitFor(() => commits.Count == before + empties, "连发到盘满", 5);
        yield return WaitForTip(TEXT_BOARD_FULL, "盘满的原提示");
        yield return touch.Release(1);
        int sent = commits.Count;
        Assert.That(commits.Skip(before).Select(commit => commit.Command), Is.All.EqualTo(MergeCommand.TapEmitter(emitter)), "每件一条点击发射");
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "服务器没有拒绝");
        yield return online.AssertConfirmedAsPredicted("在线连发");
        Assert.That(commits, Has.Count.EqualTo(sent), "松手后没有多发");

        // 腾一格，进度圈走动时断线：停下，不发也不点按。
        yield return FreeOneCell(online, emitter);
        yield return WaitForIdle();
        yield return online.AssertConfirmedAsPredicted("腾出一格");
        sent = commits.Count;
        yield return touch.Press(1, center);
        yield return WaitFor(() => Exists("m_imgHoldFill"), "进度圈出现", 2);
        online.HoldOffline();
        yield return null;
        yield return null;
        Assert.That(Exists("m_imgHoldFill"), Is.False, "断线收起进度圈");
        yield return new WaitForSecondsRealtime(1);
        yield return touch.Release(1);
        Assert.That(commits, Has.Count.EqualTo(sent), "断线后不发射");

        // 断网续玩里重新按住照常发，重连后补发并确认，状态与预测一致。
        yield return touch.Press(1, center);
        yield return WaitFor(() => commits.Count > sent,"断网续玩里发出一件", 5);
        yield return touch.Release(1);
        Assert.That(session.PendingCount, Is.EqualTo(commits.Count - sent), "留在本地等补发");
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == commits.Count && session.PendingCount == 0, "重连补发并得到确认", 60);
        yield return WaitForPresentation(session);
        Assert.That(online.ServerRejections, Is.All.EqualTo((int)MergeRejection.None), "补发没有被拒绝");
        yield return online.AssertConfirmedAsPredicted("断线续传");
    }
}
