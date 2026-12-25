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
/// 版本协商（spec #291 B2，#296）：开局报告实际装载的发布号、宿主与协议；同 PlayVersion 的兼容发布号照常续玩；
/// 错版、协议不合、宿主过旧与目标缺失各有提示且不进棋盘；旧版确认与目标提示同时到达时先记原确认，剩余操作保留并提示重连。
/// 真实服务器的宿主检查、部署目标与切换通知由 MergeAuthority（Run-Isolated.ps1）验证。
/// </summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>报告另一个兼容发布号登录：照常进棋盘；断线后合成一对，重连按原序号补发一次、确认与本地预测一致。</summary>
    [UnityTest]
    public IEnumerator PatchNegotiationContinuesOnACompatibleReleaseAndResendsOnce() => Run(PlayOnline(ContinueOnCompatibleRelease));

    private static IEnumerator ContinueOnCompatibleRelease(OnlineFixture online)
    {
        online.OverrideRelease = "fixture-compatible-release";
        yield return online.Login();
        var (release, host, protocol) = online.ReportedOpenings[0];
        Assert.That(release, Is.EqualTo(GameModule.ResourceModule.GetPackageVersion()), "开局报告当前生效的资源清单版本，不是候选");
        Assert.That(release, Is.Not.Empty);
        Assert.That(host, Is.EqualTo(Application.version), "开局报告安装包版本");
        Assert.That(protocol, Is.EqualTo(MergeVersionCheck.ProtocolVersion), "开局报告客户端协议版本");

        var session = online.BoardSession;
        online.HoldOffline();
        var first = FirstMergeablePair(session);
        yield return MergeFirstPair(online, first);
        online.Net.GoOnline();
        yield return WaitFor(() => online.Confirmed == 1, "重连后按原序号补发并得到确认", 30);
        yield return CaptureSettled("patch-negotiation-compatible-release");
        Assert.That(online.Recoveries, Is.EqualTo(1), "兼容发布号重连只恢复一次");
        Assert.That(online.ReportedOpenings.Count, Is.EqualTo(2));
        Assert.That(online.Batches, Has.Count.EqualTo(1), "积压只补发一批");
        Assert.That(online.Batches[0].Commands, Is.EqualTo(new[] { (1L, MergeCommandType.Drag, first.Source, first.Target) }));
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)),
            "服务器只结算一次，事件与本地预测逐条相同");
        Assert.That(session.Status, Is.EqualTo(EMergeSessionStatus.Ready));
        Assert.That(session.NeedsReplay, Is.Not.True);
    }

    /// <summary>
    /// 登录时目标缺失、宿主过旧、协议不合、错版各给出对应提示，不装载角色、不打开棋盘；最后正常进入。
    /// 前两种改写真实开局回包，后两种由回环服务器真实判定。
    /// </summary>
    [UnityTest]
    public IEnumerator PatchNegotiationNamesEachLoginDisposition() => Run(PlayOnline(NameLoginDispositions));

    private static IEnumerator NameLoginDispositions(OnlineFixture online)
    {
        var cases = new (string What, Action Arrange, int Text)[]
        {
            ("目标缺失", () => online.TamperOpening = response => response.Target = null, PatchTexts.VERSION_UNKNOWN),
            ("宿主过旧", () => online.TamperOpening = response =>
            {
                response.Status = MergePlayStatus.VersionMismatch;
                response.Target.Action = MergeVersionAction.UpgradeHost;
                response.Target.MinHostVersion = "99.0.0";
            }, PatchTexts.UPGRADE_HOST),
            ("协议不合", () => online.OverrideProtocol = MergeVersionCheck.ProtocolVersion + 1, PatchTexts.UPDATE_RELOGIN),
            ("错版", () => online.WrongVersion = true, PatchTexts.UPDATE_RELOGIN)
        };
        for (int i = 0; i < cases.Length; i++)
        {
            var (what, arrange, text) = cases[i];
            arrange();
            if (i == 0)
                yield return online.StartLogin();
            else
                yield return Click(Find("m_btnStartGame"));
            yield return WaitFor(() => TipText() == G.R(text), $"{what}：登录页提示对应处置", 10);
            if (i == 1)
                yield return Capture("patch-negotiation-upgrade-host-tip");
            Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Null, $"{what}：不打开棋盘");
            Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null, $"{what}：不装载角色");
            Assert.That(online.FuncQueries, Is.Zero, $"{what}：不查询功能开放");
            Assert.That(Exists("m_btnStartGame"), Is.True, $"{what}：留在登录页可重试");
            yield return WaitFor(() => TipText() == null, "提示消失", 4);
            online.TamperOpening = null;
            online.OverrideProtocol = null;
            online.WrongVersion = false;
        }

        yield return Click(Find("m_btnStartGame"));
        yield return online.EnterBoard();
    }

    /// <summary>
    /// 首批确认被暂扣时再合成一对；放行的确认带“更新重登”目标：先记下第一条原确认，第二条留在账本、不再发送，
    /// 说明栏提示保留并重连，不回登录页，这时点背包扩容提示不能操作；点重试重新协商后按原序号 2 补发一次。
    /// </summary>
    [UnityTest]
    public IEnumerator PatchNegotiationKeepsTheLedgerWhenATargetArrivesWithAConfirmation() => Run(PlayOnline(KeepLedgerOnTarget));

    private static IEnumerator KeepLedgerOnTarget(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var batches = online.Batches;
        online.HoldFirstConfirmation = true;
        online.TamperConfirmation = response => response.Target.Action = MergeVersionAction.UpdateRelogin;
        var first = FirstMergeablePair(session);
        yield return MergeFirstPair(online, first);
        yield return WaitFor(() => online.HeldConfirmation != null, "暂扣首条确认");
        var second = FirstMergeablePair(session);
        yield return MergeSecondPair(session, second);
        Assert.That(session.PendingCount, Is.EqualTo(2));
        Release(ref online.HeldConfirmation);

        yield return WaitFor(() => session.Status == EMergeSessionStatus.ReconnectRequired, "目标不允许继续，停在提示重连");
        yield return WaitFor(() => Feedback() == G.R(PatchTexts.RECONNECT_KEPT, 1), "说明栏提示保留 1 项并重连");
        yield return CaptureSettled("patch-negotiation-reconnect-kept");
        Assert.That(session.PendingCount, Is.EqualTo(1), "先记下第一条原确认，第二条留在账本");
        Assert.That(batches, Has.Count.EqualTo(1), "停下后不再发送");
        Assert.That(GameModule.UIModule.GetWindow<MergeBoardUI>(), Is.Not.Null, "不回登录页、不自动重启");
        Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Not.Null);
        Assert.That(Exists("m_btnRetry"), Is.True, "可手动重连");

        // 这时不能操作：点背包扩容提示一句。背包盖着信息栏，提示不提下方的说明。
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("m_btnCloseBag"), "打开背包");
        yield return ClickDetailButton(BagSlot(session.State.BackpackCapacity, "m_btnExpand"));
        yield return WaitForTip(51000937, "不能操作时点扩容");
        Assert.That(session.PendingCount, Is.EqualTo(1), "没有提交");
        yield return Click(Find("m_btnCloseBag"));

        yield return ClickDetailButton(Find("m_btnRetry"));
        yield return WaitFor(() => online.Confirmed == 2, "重连协商后补发第二条并得到确认", 30);
        Assert.That(batches, Has.Count.EqualTo(2));
        Assert.That(batches[1].Commands, Is.EqualTo(new[] { (2L, MergeCommandType.Drag, second.Source, second.Target) }),
            "按原序号 2 补发，不换号、不重发已确认的 1");
        Assert.That(batches[1].Branch, Is.Not.EqualTo(batches[0].Branch), "重连后换到新分支");
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)),
            "两条各结算一次，事件与本地预测逐条相同");
        Assert.That(session.Status, Is.EqualTo(EMergeSessionStatus.Ready));
        Assert.That(session.NeedsReplay, Is.Not.True, "没有丢弃本地操作");
    }
}
