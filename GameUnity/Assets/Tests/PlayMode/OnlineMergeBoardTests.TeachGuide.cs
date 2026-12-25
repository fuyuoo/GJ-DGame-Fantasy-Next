using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>联机棋盘上的应援教学和道具教学（spec #615，票 #623）：记录归登录的角色，重登后不再教。</summary>
public sealed partial class OnlineMergeBoardTests
{
    // 应援教学三句话、造型机的说明和示范，都是下行文本。
    private const int TEACH_ENTRY = 51000896, TEACH_STAR = 51000898, TEACH_GIFT = 51000900, TEACH_STYLER = 51000902, TEACH_STYLER_DEMO = 51000915;

    /// <summary>
    /// 新账号开着引导到第 3 天：解锁弹窗 → 演出 → 三句话 → 点礼盒，重登后不再教；交两单攒满领首盒，送来的造型机先说明、再示范到看完，
    /// 造型机还留在棋盘上，重登后也不再教。各段经服务器确认。约 30 秒：演出、发奖、说明和示范都按真实时间播完，另有两次重登。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistAndToolGuidesTeachOnceOnline() => Run(PlayOnline(TeachOnline));

    private static IEnumerator TeachOnline(OnlineFixture online)
    {
        yield return online.Login();
        var opening = online.OpeningState;
        var session = online.BoardSession;
        var assist = session.Rules.Assist;
        BoardGuideSaveData.Get.GuideOn = true;
        FastForwardTo(session, assist.UnlockDay);
        // 不用 SkipForwardedPresentation：它会关掉弹窗，等于跳过教学。
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitFor(() => Exists("m_canvasGroupAssistPanel"), "第 3 天开工弹出解锁弹窗", 10);
        Assert.That(Shown("m_textAssistTitle"), Is.EqualTo(G.R(51000890)), "是解锁弹窗");
        yield return WaitFor(() => OnlineBoard().AssistGift is { Prepared: true }, "演出画面备好");

        int commits = online.Commits.Count;
        yield return ClickNode("m_btnAssistMain");
        yield return WaitSays(TEACH_ENTRY, "第一句");
        yield return ClickNode("m_btnAssistNext");
        Assert.That(Says(TEACH_STAR), Is.True, "第二句");
        yield return ClickNode("m_btnAssistNext");
        Assert.That(Says(TEACH_GIFT), Is.True, "第三句");
        yield return ClickNode("m_btnAssistGift");
        yield return WaitFor(() => Exists("m_canvasGroupAssistPanel"), "点礼盒打开应援弹窗");
        Assert.That(online.Commits, Has.Count.EqualTo(commits), "教学不提交指令");
        yield return CloseAssistPopup();
        yield return online.AssertConfirmedAsPredicted("应援教学");

        // 此刻一单未交、星数和盒数都是 0，不再教只能是因为记录。
        yield return ReloginAndCompare(online, "教完应援后重登");
        session = OnlineSession();
        Assert.That((session.State.Day, session.State.AssistStars, session.State.AssistBoxes, session.State.OrderDone.Any(done => done)),
            Is.EqualTo((assist.UnlockDay, 0, 0, false)), "仍满足出现条件");
        yield return StaysUntaught("重登后不再教应援");

        for (int i = 0; i < assist.FirstTarget; i++)
            yield return DeliverFirstOrder(session);
        yield return WaitFor(() => Exists(nameof(MergeAssistPopupUI)), "攒满后自动弹出", 30);
        LeaveEmpty(session, 3);
        yield return ReadyGift(session);
        yield return PlayGift(session, null);
        int styler = session.Rules.Tools.StylerPieceId;
        Assert.That(session.State.Cells, Does.Contain(styler), "首盒送来造型机");

        yield return WaitSays(TEACH_STYLER, "造型机说明");
        yield return WaitSays(TEACH_STYLER_DEMO, "造型机示范");
        Assert.That(Exists("m_imgGuideHand") && Exists("m_btnSkipTool"), Is.True, "示范带手指，能跳过");
        yield return WaitFor(() => !Says(TEACH_STYLER_DEMO), "示范看完收起", BoardGuideConfigMgr.Instance.Config.ToolDemoSeconds + 3);
        yield return AssertConfirmed(online, session, "领首盒后");

        yield return ReloginAndCompare(online, "教完造型机后重登");
        session = OnlineSession();
        Assert.That(session.State.Cells, Does.Contain(styler), "造型机还在棋盘上");
        yield return StaysUntaught("重登后不再教造型机");
        AssertServerReplays(online, session, opening);
    }

    private static IEnumerator AssertConfirmed(OnlineFixture online, IMergeBoardSession session, string what)
    {
        yield return WaitFor(() => online.Confirmed == online.Commits.Count && session.PendingCount == 0, $"{what}得到服务器确认", 60);
        Assert.That(online.ConfirmedEvents, Is.EqualTo(online.Commits.SelectMany(commit => commit.Events)), $"{what}：事件与本地预测一致");
        AssertBoard(session.State);
    }

    /// <summary>引导开着、信息栏已经写出短句，之后 2 秒里解锁弹窗、应援三句话和造型机的说明、示范都不出现。</summary>
    private static IEnumerator StaysUntaught(string what)
    {
        yield return WaitForIdle();
        Assert.That(BoardGuideSaveData.Get.GuideOn, Is.True, $"{what}：引导开着");
        yield return WaitFor(() => Exists("m_textGuideNote"), $"{what}：引导已在判断");
        for (float end = Time.realtimeSinceStartup + 2; Time.realtimeSinceStartup < end;)
        {
            Assert.That(Exists(nameof(MergeAssistPopupUI)) || Exists("m_btnAssistSkip") || Exists("m_btnSkipTool"), Is.False, what);
            Assert.That(new[] { TEACH_ENTRY, TEACH_STYLER, TEACH_STYLER_DEMO }.Any(Says), Is.False, what);
            yield return null;
        }
    }
}
