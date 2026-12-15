using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>遮罩翻开帧动画（spec #135 Q18、Q19、Q24；多格同时翻开见 repo-maintain 分诊）：只看界面节点，遮罩解开的规则由共享玩法与 GameClientTests 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 来源 Slot.prefab 的 MaskAnim：16 帧、25 fps。
    private const float MASK_UNLOCK_SECONDS = 16 / 25f;

    /// <summary>
    /// GM 离线棋盘相邻合成解开普通遮罩：遮罩当帧隐藏、下面的半遮罩棋子已显示、帧动画节点激活且当前帧在推进，期间棋盘页不空闲（该格锁定）；
    /// 约 0.64 秒后节点隐藏、格子解锁。另开一局同样合成，帧动画播放中关闭棋盘页，重开后没有激活的帧动画、遮罩按状态隐藏。
    /// </summary>
    [UnityTest]
    public IEnumerator MaskUnlockPlaysTheTableclothFrames() => Run(MaskUnlockPlaysTheTableclothFramesSteps());

    private static IEnumerator MaskUnlockPlaysTheTableclothFramesSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slots = new List<string>();
        IMergeBoardSession session = null;
        var commits = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session)
                commits.Add(commit);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);

        // 新开一局正式规则的 GM 离线棋盘，拖第一对可合成的棋子，返回被解开的第一个普通遮罩格，等它的帧动画开始。
        IEnumerator MergeNextToANormalMask(Action<int> unmasked)
        {
            var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
            slots.Add(slot);
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            var before = session.State.States.ToArray();
            var merge = FirstMergeablePair(session);
            commits.Clear();
            // 松手当帧核对（#271 起合成结果当帧落地、目标格回弹，回弹播完才翻开遮罩；首次起播特效的一帧可能长过回弹）。
            MergeRelease(merge.Source, merge.Target);
            Assert.That(commits, Has.Count.EqualTo(1), "合成生效");
            int cell = commits[0].Events.Where(item => item.Kind == MergeEventKind.CellStateChanged &&
                before[item.Target] == CellState.NormalMask).Select(item => item.Target).DefaultIfEmpty(-1).First();
            Assert.That(cell, Is.Not.Negative, "合成解开了相邻的普通遮罩");
            Assert.That(MaskActive(cell), Is.True, "合成回弹时遮罩还在");
            yield return WaitFor(() => MaskUnlockActive(cell), "遮罩翻开帧动画开始", 3);
            unmasked(cell);
        }

        try
        {
            int cell = -1;
            yield return MergeNextToANormalMask(found => cell = found);
            float started = Time.time;
            var frame = MaskUnlockImage(cell).sprite;
            Assert.That(MaskActive(cell), Is.False, "帧动画开始当帧遮罩已隐藏");
            Assert.That(session.State.States[cell], Is.EqualTo(CellState.HalfMask), "普通遮罩解开为半遮罩");
            Assert.That(CellNode(cell, "m_goHalfMask").activeInHierarchy, Is.True, "半遮罩已显示");
            Assert.That(IconName(cell), Is.EqualTo(TbMergePieceConfig.DataMap[session.State.Cells[cell]].Icon),
                "下面的棋子已显示");
            yield return WaitFor(() => MaskUnlockImage(cell).sprite != frame, "帧动画在推进", 1);
            Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>() is MergeBoardUI { Idle: false }, Is.True,
                "帧动画播放中表现任务没完成，格子锁定");
            // 起始、中段、结束各一张，与来源 src-44-mask-* / src-reward-08-03 对照。
            yield return CaptureSequence("mask-unlock", 4, MASK_UNLOCK_SECONDS / 4);
            yield return WaitFor(() => !MaskUnlockActive(cell), "帧动画播完收起", 2);
            Assert.That(Time.time - started, Is.InRange(MASK_UNLOCK_SECONDS - 0.1f, MASK_UNLOCK_SECONDS + 0.4f),
                "约 16 帧 / 25 fps 播完");
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return CaptureSettled("mask-unlock-settled");
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");

            // 另开一局：帧动画播放中关闭棋盘页，重开后没有激活的帧动画，遮罩按状态隐藏。
            yield return MergeNextToANormalMask(found => cell = found);
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(Exists("m_goMaskUnlockAnim"), Is.False, "重开后没有激活的帧动画");
            Assert.That(MaskActive(cell), Is.False, "重开后遮罩按状态隐藏");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            foreach (var slot in slots)
                DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 领取日奖励换天一次解开多格经营日遮罩：点领取即（与弹窗收起、奖励飞行同时）各格桌布翻开帧动画在同一帧激活、遮罩同时隐藏，
    /// 整批约 0.64 秒各自收起（不是逐格累加），之后棋盘页空闲、显示与逻辑一致。连拍与来源 src-reward-08-03/04 对照。
    /// </summary>
    [UnityTest]
    public IEnumerator DayAdvanceFlipsTheMasksTogether() => Run(OnOrderRulesBoard(DayAdvanceFlipsTheMasksTogetherSteps));

    private static IEnumerator DayAdvanceFlipsTheMasksTogetherSteps(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
            session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
        Assert.That(unlocking, Has.Length.GreaterThan(1), "换天一次解开多格经营日遮罩");
        yield return DeliverDayAndOpenRewardPopup(session);
        var claim = Find("m_btnClaimReward").GetComponent<Button>();
        yield return WaitFor(() => claim.IsInteractable(), "入场播完后可以点领取", 30);
        yield return Click(claim.gameObject);

        yield return WaitFor(() => unlocking.Any(MaskUnlockActive), "遮罩翻开帧动画开始", 1);
        float started = Time.time;
        Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.True, "遮罩在弹窗收起时就翻开，不等弹窗关闭");
        Assert.That(unlocking.Where(cell => !MaskUnlockActive(cell)), Is.Empty, "各格帧动画同一帧激活");
        Assert.That(unlocking.Where(MaskActive), Is.Empty, "各格遮罩同时隐藏");
        yield return CaptureSequence("mask-day-unlock", 4, MASK_UNLOCK_SECONDS / 4);
        yield return WaitFor(() => !unlocking.Any(MaskUnlockActive), "各格帧动画播完收起", 2);
        Assert.That(Time.time - started, Is.InRange(MASK_UNLOCK_SECONDS - 0.1f, MASK_UNLOCK_SECONDS + 0.4f),
            "整批约 16 帧 / 25 fps 播完，不按格数累加");
        yield return SkipNewDay();
        yield return WaitForPresentation(session);
        AssertBoard(session.State);
        yield return CaptureSettled("mask-day-unlock-settled");
    }

    private static bool MaskUnlockActive(int cell) => CellNode(cell, "m_goMaskUnlockAnim").activeInHierarchy;

    private static Image MaskUnlockImage(int cell) => CellNode(cell, "m_goMaskUnlockAnim").GetComponent<Image>();
}
