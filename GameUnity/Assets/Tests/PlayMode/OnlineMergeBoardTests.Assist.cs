using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>联机的粉丝应援（spec #588，票 #594）。</summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>
    /// 联机攒星与领取：快进到应援解锁日，点订单卡交付到攒满，弹窗自动打开；关掉后点礼盒领取，发奖整段播完。
    /// 每段都经服务器确认、与本地预测一致；下一盒有一颗星时重新登录，星数和已领盒数不变。
    /// </summary>
    [UnityTest]
    public IEnumerator PlayerClaimsAnAssistBoxOnline() => Run(PlayOnline(ClaimAssistBox));

    private static IEnumerator ClaimAssistBox(OnlineFixture online)
    {
        yield return online.Login();
        var opening = online.OpeningState;
        var session = online.BoardSession;
        var assist = session.Rules.Assist;
        FastForwardTo(session, assist.UnlockDay);
        yield return SkipForwardedPresentation();
        Assert.That((session.State.AssistStars, session.State.AssistBoxes), Is.EqualTo((0, 0)), "解锁日从零开始攒");

        for (int i = 0; i < assist.FirstTarget; i++)
            yield return DeliverFirstOrder(session);
        Assert.That(session.State.AssistStars, Is.EqualTo(assist.FirstTarget), "交单攒满");
        yield return WaitFor(() => Exists(nameof(MergeAssistPopupUI)), "攒满后自动弹出", 30);
        yield return online.AssertConfirmedAsPredicted("交单攒满");

        // 三件落到棋盘，其余进临时奖励仓。
        LeaveEmpty(session, 3);
        yield return ReadyGift(session);
        yield return PlayGift(session, null);
        yield return online.AssertConfirmedAsPredicted("领取应援礼盒");
        Assert.That(online.Commits.Count(commit => commit.Command.Kind == MergeCommandType.ClaimAssistBox), Is.EqualTo(1), "只领一次");
        Assert.That(online.Commits.Any(commit => commit.Command.Kind == MergeCommandType.GmAddAssistStars), Is.False, "星星都来自交单");
        Assert.That((session.State.AssistStars, session.State.AssistBoxes, session.State.AssistBoxesToday), Is.EqualTo((0, 1, 1)), "领取后星数清零");

        // 重登前让星数不为零。发奖把棋盘填满了，摆不下订单棋子，这颗星用 GM 加。
        Assert.That(session.TrySubmit(MergeCommand.GmAddAssistStars(1), out var added) && added == MergeRejection.None, Is.True, "加一颗星");
        yield return WaitForIdle();
        string shown = $"1/{assist.LaterTarget}";
        Assert.That(AssistCount(), Is.EqualTo(shown), "下一盒的第一颗星");
        yield return online.AssertConfirmedAsPredicted("下一盒的第一颗星");

        yield return ReloginAndCompare(online, "应援进度从服务器恢复");
        session = OnlineSession();
        yield return WaitForIdle();
        Assert.That((session.State.AssistStars, session.State.AssistBoxes, session.State.AssistBoxesToday), Is.EqualTo((1, 1, 1)), "星数和已领盒数不变");
        Assert.That(AssistCount(), Is.EqualTo(shown), "入口显示的进度不变");
        AssertBoard(session.State);
        AssertServerReplays(online, session, opening);
    }
}
