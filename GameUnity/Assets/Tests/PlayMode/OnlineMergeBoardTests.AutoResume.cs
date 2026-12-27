using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using Fantasy;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 自动续传（spec #520，#523）：确认丢失、存档失败、分歧后重新开局失败都不用玩家点按钮；永久失败不重发，按快照恢复并提示重做。
/// 用例受 8 秒确认期限、退避间隔和 3 秒重连间隔限制，多数超过 20 秒。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    private const double RPC_DEADLINE_SECONDS = 8;

    /// <summary>服务端已存下、确认丢了一次：超时后 3 秒内在原连接上用原序号重发，只结算一次。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LostConfirmationResendsWithoutATap() => Run(PlayOnline(LoseOneConfirmation));

    private static IEnumerator LoseOneConfirmation(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        var session = online.BoardSession;
        int batch = online.Batches.Count, commit = online.Commits.Count, confirmed = online.ConfirmedEvents.Count;
        var (at, empty) = FirstMove(session);
        online.LoseConfirmations = 1;
        yield return PlayMove(online, at, empty);
        yield return PlayMove(online, empty, at);
        Assert.That(session.PendingCount, Is.EqualTo(2), "确认丢了，两步都在积压里");
        yield return WaitFor(() => online.Batches.Count > batch + 1, "确认超时后自动重发");
        Assert.That(online.SentAt[batch + 1] - online.SentAt[batch],
            Is.InRange(RPC_DEADLINE_SECONDS - 0.1, RPC_DEADLINE_SECONDS + 3), "超时后 3 秒内重发");
        yield return WaitForSynced(online);

        Assert.That(online.Batches, Has.Count.EqualTo(batch + 2));
        Assert.That(online.Batches[batch + 1].Branch, Is.EqualTo(online.Batches[batch].Branch), "仍在原分支");
        Assert.That(online.Batches[batch].Commands, Is.EqualTo(new[] { ((long)commit + 1, MergeCommandType.Drag, at, empty) }));
        Assert.That(online.Batches[batch + 1].Commands, Is.EqualTo(new[]
            { ((long)commit + 1, MergeCommandType.Drag, at, empty), ((long)commit + 2, MergeCommandType.Drag, empty, at) }),
            "按原序号重发，再带上等待期间的新操作");
        Assert.That(online.Batches[batch + 1].Times[0], Is.EqualTo(online.Batches[batch].Times[0]), "重发保留原来的逻辑时间");
        Assert.That(online.GateLogins, Is.EqualTo(1), "没有断开重连");
        Assert.That(online.LostEvents.Single(), Is.EqualTo(online.Commits[commit].Events), "丢掉的确认已经结算过第一步");
        Assert.That(online.ConfirmedEvents.Skip(confirmed), Is.EqualTo(online.Commits.Skip(commit).SelectMany(item => item.Events)),
            "服务器事件与本地预测逐条相同");
        yield return AssertSettledOnce(online);
    }

    /// <summary>同一连接上连续丢两次：断开并自动重连，握手发现服务器已处理，积压直接出队，不再重发。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator LostConfirmationTwiceReconnectsWithoutATap() => Run(PlayOnline(LoseTwoConfirmations));

    private static IEnumerator LoseTwoConfirmations(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        var session = online.BoardSession;
        int batch = online.Batches.Count, commit = online.Commits.Count;
        var (at, empty) = FirstMove(session);
        online.LoseConfirmations = 2;
        yield return PlayMove(online, at, empty);
        yield return PlayMove(online, empty, at);
        yield return WaitFor(() => online.Recoveries == 1, "第二次超时后断开并自动重连", 30);
        yield return WaitForSynced(online);

        Assert.That(online.Batches, Has.Count.EqualTo(batch + 2), "重连后服务器已处理的部分不再重发");
        Assert.That(online.GateLogins, Is.EqualTo(2), "断开后重新进了一次 Gate");
        Assert.That(online.GateLoginAt - online.DisconnectedAt, Is.LessThanOrEqualTo(0.5), "断开后立即开始第一轮重连");
        Assert.That(online.LostEvents, Has.Count.EqualTo(2));
        Assert.That(online.LostEvents[0], Is.EqualTo(online.Commits[commit].Events));
        Assert.That(online.LostEvents[1], Is.EqualTo(online.Commits.Skip(commit).SelectMany(item => item.Events)),
            "重发的第一步返回同一份事件，与本地预测逐条相同");
        yield return AssertSettledOnce(online);
    }

    /// <summary>连续 4 次存档失败：依次隔约 1、2、4、8 秒自动重发，第 5 次成功；期间玩家照常操作，新操作一起同步。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedSavesRetryUntilConfirmed() => Run(PlayOnline(FailFourSaves));

    private static IEnumerator FailFourSaves(OnlineFixture online)
    {
        var intervals = new double[] { 1, 2, 4, 8 };
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        var session = online.BoardSession;
        int batch = online.Batches.Count;
        var (at, empty) = FirstMove(session);
        online.FailSaves = intervals.Length;
        yield return PlayMove(online, at, empty);
        yield return WaitFor(() => online.SaveFailedAt.Count == 3, "自动重发了两次", 10);
        yield return PlayMove(online, empty, at);
        Assert.That(session.PendingCount, Is.EqualTo(2), "等待期间照常操作");
        Assert.That(Feedback(), Is.EqualTo("正在同步（待同步 2）"), "退避等待里状态栏显示待同步数量");
        yield return WaitFor(() => online.Batches.Count == batch + 5, "第 5 次发送", 20);
        yield return WaitForSynced(online);

        for (int i = 0; i < intervals.Length; i++)
            Assert.That(online.SentAt[batch + i + 1] - online.SaveFailedAt[i], Is.InRange(intervals[i] - 0.1, intervals[i] + 1),
                $"第 {i + 1} 次失败后的重发间隔");
        Assert.That(online.Batches, Has.Count.EqualTo(batch + 5));
        Assert.That(online.Batches.Skip(batch).Select(item => item.Commands[0]).Distinct().Count(), Is.EqualTo(1), "每次都从原序号重发");
        Assert.That(online.GateLogins, Is.EqualTo(1), "存档失败不断开连接");
        yield return AssertSettledOnce(online);
    }

    /// <summary>退避等待里点“重试”：立即重发，之后的间隔从 1 秒重新算起。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedSavesRetryButtonResendsAtOnceAndResetsTheInterval() => Run(PlayOnline(TapRetryWhileWaiting));

    private static IEnumerator TapRetryWhileWaiting(OnlineFixture online)
    {
        yield return online.Login();
        yield return MakeEmptyCells(online, 1);
        int batch = online.Batches.Count;
        var (at, empty) = FirstMove(online.BoardSession);
        online.FailSaves = 4;
        yield return PlayMove(online, at, empty);
        yield return WaitFor(() => online.SaveFailedAt.Count == 3 && Exists("m_btnRetry"), "第 3 次失败，等 4 秒再重发", 10);
        // 按钮刚激活的那一帧画布还没重建，射线点不到，下一帧再点。
        yield return null;
        double tapped = Time.realtimeSinceStartupAsDouble;
        yield return ClickDetailButton(Find("m_btnRetry"));
        yield return WaitFor(() => online.Batches.Count == batch + 5, "点重试的一次和间隔重置后的一次", 5);
        Assert.That(online.SentAt[batch + 3] - tapped, Is.LessThan(0.5), "点了立即重发");
        Assert.That(online.SentAt[batch + 4] - online.SaveFailedAt[3], Is.InRange(0.9, 2), "间隔重置为 1 秒");
        yield return WaitForSynced(online);
        // 点重试前的那次 4 秒等待已作废，不会再多发一批。
        yield return new WaitForSecondsRealtime(4);
        Assert.That(online.Batches, Has.Count.EqualTo(batch + 5));
        yield return AssertSettledOnce(online);
    }

    /// <summary>确认的摘要对不上，重新开局的第一份快照又读不了：自动继续重连，恢复后提示重做，之后照常同步。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedReopenKeepsReconnecting() => Run(PlayOnline(FailFirstReopen));

    private static IEnumerator FailFirstReopen(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        online.CorruptFirstRecoveryDigest = true;
        online.TamperConfirmation = response => response.Snapshot.Digest = "bad-digest";
        yield return MergeFirstPair(online, FirstMergeablePair(session));
        yield return WaitFor(() => online.Recoveries == 1 && session.Status == EMergeSessionStatus.RecoveryFailed, "第一次重新开局失败");
        yield return WaitFor(() => session.Status == EMergeSessionStatus.Ready, "不点按钮也恢复", 10);
        yield return AssertRestoredForReplay(online);
        Assert.That(online.Recoveries, Is.EqualTo(2));
        Assert.That(online.GateLogins, Is.EqualTo(1), "连接一直正常，只是重新开局");
        yield return MergeNext(session);
        yield return WaitForConfirmed(online);
    }

    /// <summary>重新开局等回包时断线：第一轮重连立即开始，恢复前不显示“网络不稳”，也没有断开提示。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedReopenByDisconnectStartsTheFirstRoundAtOnce() => Run(PlayOnline(DropWhileReopening));

    private static IEnumerator DropWhileReopening(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        // 首次登录会注册隔离账号，留下“注册成功”；等它消失，后面才能断言没有断开提示。
        yield return WaitForTipGone("注册提示消失");
        online.TamperConfirmation = response => response.Snapshot.Digest = "bad-digest";
        online.Sending = (_, message) =>
        {
            if (message is C2G_OpenMergeRequest)
                online.Net.Gate.HoldReplies = true;
        };
        int openings = online.Openings;
        yield return MergeFirstPair(online, FirstMergeablePair(session));
        yield return WaitFor(() => online.Openings > openings, "重新开局已发出");
        online.Net.Gate.DropClients();
        yield return WaitFor(() => !GameClient.Instance.IsStatusEnter, "重新开局途中断线", 1);
        online.Sending = null;
        online.Net.Gate.HoldReplies = false;
        var late = After(5);
        while (session.Status != EMergeSessionStatus.Ready)
        {
            Assert.That(late(), Is.False, "5 秒内恢复");
            Assert.That(Feedback(), Does.Not.Contain("网络不稳"), "第一轮结束前");
            Assert.That(TipText(), Is.Null, "第一轮结束前没有提示");
            yield return null;
        }
        Assert.That(online.GateLoginAt - online.DisconnectedAt, Is.InRange(0, 0.5), "断线后立即开始第一轮重连");
        yield return AssertRestoredForReplay(online);
    }

    /// <summary>重新开局回未认证（正好这时邀请被撤销）：断开并重新认证，被拒后回登录页，不在原连接上反复重试。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedReopenByRevocationReturnsToLogin() => Run(PlayOnline(RevokeWhileReopening));

    private static IEnumerator RevokeWhileReopening(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        online.TamperConfirmation = response => response.Snapshot.Digest = "bad-digest";
        online.Sending = (_, message) => online.Revoked |= message is C2G_OpenMergeRequest;
        var pair = FirstMergeablePair(session);
        yield return Drag(pair.Source, pair.Target);
        yield return ExpectRejected(online, session, "重新开局被拒");
    }

    /// <summary>
    /// 断网期间另一台设备登录并开局两次，服务器已不认本机的分支：回来后自动接上。对方没动时接着发积压，对方走过一步时整页恢复并提示重做。
    /// </summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator OldDeviceRecoversAfterAnotherDeviceOpenedTwice([Values] bool played) =>
        Run(PlayOnline(online => ReturnToTheOldDevice(online, played)));

    private static IEnumerator ReturnToTheOldDevice(OnlineFixture online, bool played)
    {
        yield return LoginWithAnEmptyCell(online);
        var session = online.BoardSession;
        byte[] opening = online.OpeningState;
        int batch = online.Batches.Count, confirmed = online.Commits.Count, restores = online.Restores;
        var pair = FirstMergeablePair(session);
        online.HoldOffline();
        var (at, empty) = FirstMove(session);
        yield return PlayMove(online, at, empty);
        yield return PlayMove(online, empty, at);
        yield return WaitFor(() => BacklogFiles(online).Length == 1, "积压存到本机", 2);
        online.PlayOnAnotherDevice(played ? MergeCommand.Drag(pair.Source, pair.Target) : null).Coroutine();
        yield return WaitFor(() => online.OtherDeviceLeft, "另一台设备开局两次后下线", 5);

        online.Net.GoOnline();
        yield return WaitFor(() => session.Status == EMergeSessionStatus.Ready, "旧设备回来后恢复");
        Assert.That(online.PreviousBranch, Is.Empty, "以空分支开局");
        Assert.That(session.SavedProgress, Is.Null, "仍是局内恢复，不读本机文件");
        if (played)
        {
            yield return AssertRestoredForReplay(online);
            Assert.That(online.Restores, Is.EqualTo(restores + 1), "整页恢复");
            Assert.That(session.State.Cells[pair.Target], Is.EqualTo(pair.Result), "进度是另一台设备的");
            Assert.That(online.Batches, Has.Count.EqualTo(batch), "对不上的积压没有发出");
            (at, empty) = FirstMove(session);
            yield return PlayMove(online, at, empty);
            yield return WaitForConfirmed(online);
            yield break;
        }

        yield return WaitForSynced(online);
        Assert.That(online.Restores, Is.EqualTo(restores), "没有整页恢复");
        Assert.That(online.Batches.Skip(batch).SelectMany(item => item.Commands).Select(command => command.Sequence),
            Is.EqualTo(new[] { confirmed + 1L, confirmed + 2L }), "积压按原序号各发一次");
        yield return AssertSettledOnce(online, opening);
    }

    /// <summary>写档连续失败、正等着重发时断网：恢复后按原序号续发，断线前的那次等待作废，不多发。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedSavesThenOfflineResumeOnce() => Run(PlayOnline(GoOfflineWhileSavesFail));

    private static IEnumerator GoOfflineWhileSavesFail(OnlineFixture online)
    {
        yield return LoginWithAnEmptyCell(online);
        var session = online.BoardSession;
        int confirmed = online.Commits.Count, gates = online.GateLogins, restores = online.Restores;
        var (at, empty) = FirstMove(session);
        online.SavesDown = true;
        yield return PlayMove(online, at, empty);
        yield return WaitFor(() => online.SaveFailedAt.Count == 3, "第 3 次失败，等 4 秒再重发", 10);
        int batch = online.Batches.Count;
        online.HoldOffline();
        yield return PlayMove(online, empty, at);
        Assert.That(Feedback(), Does.Contain("待同步 2"), "断网后照常操作");
        online.SavesDown = false;
        online.Net.GoOnline();
        yield return WaitForSynced(online);
        yield return new WaitForSecondsRealtime(4);
        Assert.That(online.Batches.Skip(batch).SelectMany(item => item.Commands).Select(command => command.Sequence),
            Is.EqualTo(new[] { confirmed + 1L, confirmed + 2L }), "按原序号各发一次");
        Assert.That(online.GateLogins, Is.EqualTo(gates + 1));
        Assert.That(online.Restores, Is.EqualTo(restores), "没有整页恢复");
        yield return AssertSettledOnce(online);
    }

    /// <summary>一批在途时断线不算存档失败：之后第一次真正失败仍从 1 秒重发。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator FailedSavesIntervalIgnoresDroppedBatches() => Run(PlayOnline(DropABatchThenFailASave));

    private static IEnumerator DropABatchThenFailASave(OnlineFixture online)
    {
        yield return LoginWithAnEmptyCell(online);
        var (at, empty) = FirstMove(online.BoardSession);
        online.Net.Gate.HoldReplies = true;
        int sent = online.Batches.Count;
        yield return PlayMove(online, at, empty);
        yield return WaitFor(() => online.Batches.Count > sent, "一批已发出");
        online.Net.Gate.DropClients();
        yield return WaitFor(() => !GameClient.Instance.IsStatusEnter, "一批在途时断线", 1);
        online.Net.Gate.HoldReplies = false;
        yield return WaitForSynced(online);

        int batch = online.Batches.Count;
        online.FailSaves = 1;
        yield return PlayMove(online, empty, at);
        yield return WaitFor(() => online.Batches.Count == batch + 2, "失败后重发", 5);
        Assert.That(online.SentAt[batch + 1] - online.SaveFailedAt[0], Is.InRange(0.9, 1.8), "第一次失败后的重发间隔");
        yield return WaitForSynced(online);
        yield return AssertSettledOnce(online);
    }

    /// <summary>真实服务器回“不支持的指令”或“序号不合法”：只发这一次，按快照恢复并提示重做，下一步沿用同一序号照常同步。</summary>
    [UnityTest, Timeout(180_000)]
    public IEnumerator PermanentRejectionRestoresWithoutResending() => Run(PlayOnline(RejectPermanently));

    private static IEnumerator RejectPermanently(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var tampers = new (string What, Action<C2G_MergeCommandRequest> Tamper)[]
        {
            ("不支持的指令", request => request.Commands[0].Kind = int.MaxValue),
            ("序号不合法", request => request.Commands[0].Sequence = 0)
        };
        foreach (var (what, tamper) in tampers)
        {
            yield return WaitForIdle();
            var cells = session.State.Cells.ToArray();
            int batch = online.Batches.Count, restores = online.Restores;
            online.TamperCommands = tamper;
            var pair = FirstMergeablePair(session);
            yield return Drag(pair.Source, pair.Target);
            yield return WaitFor(() => online.Restores == restores + 1, $"{what}：按快照恢复", 5);
            yield return AssertRestoredForReplay(online);
            Assert.That(session.State.Cells, Is.EqualTo(cells), $"{what}：回到服务器的棋盘");
            // 比前两次退避间隔更久，仍没有重发。
            yield return new WaitForSecondsRealtime(4);
            Assert.That(online.Batches, Has.Count.EqualTo(batch + 1), $"{what}：没有重发");

            yield return MergeNext(session);
            yield return WaitForConfirmed(online);
            Assert.That(online.Batches[^1].Commands[0].Sequence, Is.EqualTo(online.Batches[batch].Commands[0].Sequence),
                $"{what}：服务器没有记下被拒的序号");
        }
    }

    private static IEnumerator AssertRestoredForReplay(OnlineFixture online)
    {
        yield return WaitForPresentation(online.BoardSession);
        Assert.That(online.BoardSession.NeedsReplay, Is.True, "丢弃了对不上的操作");
        Assert.That(online.BoardSession.PendingCount, Is.Zero);
        Assert.That(Feedback(), Is.EqualTo(G.R(Texts.RestoredReplay)), "提示重做");
    }

    private static IEnumerator WaitForConfirmed(OnlineFixture online)
    {
        yield return WaitFor(() => online.BoardSession.Status == EMergeSessionStatus.Ready && online.BoardSession.PendingCount == 0,
            "之后的操作照常同步");
        Assert.That(online.ConfirmedState, Is.Not.Null);
        Assert.That(MergeGame.Restore(online.BoardSession.Rules, online.ConfirmedState).State.Cells,
            Is.EqualTo(online.BoardSession.State.Cells), "服务器存档与客户端相同");
    }
}
