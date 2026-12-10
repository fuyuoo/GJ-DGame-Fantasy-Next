using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UI;

/// <summary>奖励弹窗的来源 Timeline 入场（spec #135 Q11–Q14、Q16）：只看界面节点，换天与奖励结算由共享玩法与 GameClientTests 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 入场连拍：Timeline 降到 1/4 速，按 Timeline 时间每 0.45 秒一帧，共 11 帧（约 0–4.6 秒），与来源 src-reward-07-01…11 对照。
    private const float REWARD_POPUP_TIME_SCALE = 0.25f;
    private const int REWARD_POPUP_FRAMES = 11;
    private const float REWARD_POPUP_FRAME_SECONDS = 0.45f;

    /// <summary>
    /// 领取日奖励后弹窗上 <c>m_goPopupDirector</c> 的 Director 唤醒即播；<c>open</c> 组动画轨道播完之前领取按钮不可点、之后可点；
    /// 烟花时段内烟花粒子在播；点领取后弹窗关闭，随后奖励入账、遮罩解开、新一天的订单入场。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardPopupEntersWithTheSourceTimeline() => Run(RewardPopupEntersWithTheSourceTimelineSteps());

    private static IEnumerator RewardPopupEntersWithTheSourceTimelineSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, OrderRules(production).Rules);
            var rules = session.Rules;
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int day = session.State.Day;
            var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
                session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
            yield return DeliverDayAndOpenRewardPopup(session);

            var director = Find("m_goPopupDirector").GetComponent<PlayableDirector>();
            var timeline = (TimelineAsset)director.playableAsset;
            var open = timeline.GetRootTracks().Single(track => track.name == "open");
            double openEnd = open.GetChildTracks().OfType<AnimationTrack>().SelectMany(track => track.GetClips()).Max(clip => clip.end);
            var fireworkClips = open.GetChildTracks().Single(track => track.name == "firework").GetChildTracks()
                .SelectMany(track => track.GetClips()).ToArray();
            double fireworkStart = fireworkClips.Min(clip => clip.start), fireworkEnd = fireworkClips.Max(clip => clip.end);
            var claim = Find("m_btnClaimReward").GetComponent<Button>();
            Assert.That(director.state, Is.EqualTo(PlayState.Playing), "Director 唤醒即播");
            Assert.That(director.time, Is.LessThan(openEnd));
            Assert.That(claim.IsInteractable(), Is.False, "open 组动画轨道播完之前不能点领取");

            // 连拍期间逐帧看：open 组结束前不可点，结束后（留一帧余量）可点；烟花时段里烟花粒子在播。
            var fireworks = Find("fx_minecart_board_firework").GetComponentsInChildren<ParticleSystem>(true);
            bool sawLocked = false, sawUnlocked = false, sawFireworks = false;
            Time.timeScale = REWARD_POPUP_TIME_SCALE;
            var sequence = CaptureSequence("reward-popup-enter", REWARD_POPUP_FRAMES,
                REWARD_POPUP_FRAME_SECONDS / REWARD_POPUP_TIME_SCALE);
            while (sequence.MoveNext())
            {
                double time = director.time;
                if (time < openEnd)
                {
                    Assert.That(claim.IsInteractable(), Is.False, $"Timeline {time:0.00}s，open 组 {openEnd:0.00}s 播完之前不能点领取");
                    sawLocked = true;
                }
                else if (time > openEnd + 0.1)
                {
                    Assert.That(claim.IsInteractable(), Is.True, $"Timeline {time:0.00}s，open 组 {openEnd:0.00}s 播完后可以点领取");
                    sawUnlocked = true;
                }
                if (time > fireworkStart + 0.2 && time < fireworkEnd && fireworks.Any(ps => ps.particleCount > 0))
                    sawFireworks = true;
                yield return sequence.Current;
            }
            Time.timeScale = 1;
            Assert.That(sawLocked && sawUnlocked, Is.True, "连拍覆盖了 open 组结束前后");
            Assert.That(sawFireworks, Is.True, $"烟花时段（{fireworkStart:0.00}–{fireworkEnd:0.00}s）有烟花粒子在播");
            Assert.That(director.state, Is.EqualTo(PlayState.Playing), "循环特效继续播，不等 Director 结束");

            yield return Click(Find("m_btnClaimReward"));
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "点领取后弹窗关闭", 30);
            yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "弹窗关闭后显示新一天的订单");
            yield return WaitForPresentation(session);
            yield return WaitForIcons(session);
            foreach (int cell in unlocking)
                Assert.That(MaskActive(cell), Is.False, "弹窗关闭后经营日遮罩解开");
            Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }
}
