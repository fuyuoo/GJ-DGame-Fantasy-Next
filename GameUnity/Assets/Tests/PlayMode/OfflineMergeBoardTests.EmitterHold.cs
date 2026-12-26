using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 长按发射器连续发射（#651）：经实际输入模块的虚拟触屏按住，核对进度圈的位置和显隐、发射的时刻、松手和移开、切后台。
/// 停止条件和不响应的棋子由 GameClientTests 的 EmitterHold 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 普通一列和最右一列（7 列）各一台手动发射器，其余为空格。
    private const int HOLD_EMITTER = 24, HOLD_RIGHTMOST = 27;

    [UnityTest]
    public IEnumerator EmitterHoldFiresRepeatedlyAndStopsThroughTheInputModule() => Run(OnPointerBoard(EmitterHoldSteps, ArrangeHoldBoard));

    /// <summary>
    /// 触屏按住发射器滑 25 设计像素仍能连发、连发中也不停，滑过 30 停止；走满前滑过 30 是拖动。
    /// 触屏的普通棋子和鼠标按住的发射器仍按棋盘操作配置表的起拖阈值拿起。
    /// </summary>
    [UnityTest]
    public IEnumerator EmitterHoldToleratesFingerDriftOnTouchOnly() => Run(OnPointerBoard(EmitterHoldDriftSteps));

    private static IEnumerator EmitterHoldDriftSteps(IMergeBoardSession session)
    {
        // 策划版的数值（#651）：触屏按住发射器 30 设计像素起拖，屏宽按 1080 算。
        float pixel = Screen.width / 1080f;
        Vector2 inside = Vector2.up * (25 * pixel), outside = Vector2.up * (32 * pixel);
        int threshold = BoardGestureConfigMgr.Instance.Config.DragThresholdPixels;
        int stamina = session.State.Stamina, cost = session.Rules.Settings.EmitterStaminaCost;
        int Emits() => (stamina - session.State.Stamina) / cost;
        var emitter = CellCenter(POINTER_EMITTER);
        using (var touch = new VirtualTouch())
        {
            yield return touch.Press(1, emitter);
            yield return touch.Move(1, emitter + inside);
            yield return WaitFor(() => Emits() == 1, "滑 25 仍发出第一件", 5);
            yield return touch.Move(1, emitter - inside);
            yield return WaitFor(() => Emits() == 2, "连发中滑 25 接着发", 5);
            yield return touch.Move(1, emitter + outside);
            int fired = Emits();
            Assert.That(HoldRingShown(), Is.False, "滑过 30 停止");
            yield return new WaitForSecondsRealtime(0.5f);
            yield return touch.Release(1);
            Assert.That(Emits(), Is.EqualTo(fired), "停止后不再发");
            yield return WaitForIdle();

            yield return touch.Press(1, emitter);
            yield return touch.Move(1, emitter + inside);
            Assert.That(HoldLifted(POINTER_EMITTER), Is.False, "走满前滑 25 没拿起");
            yield return touch.Move(1, emitter + outside);
            Assert.That(HoldLifted(POINTER_EMITTER), Is.True, "走满前滑过 30 是拖动");
            yield return touch.Release(1);
            yield return WaitSettled();

            var product = CellCenter(POINTER_A);
            yield return touch.Press(1, product);
            yield return touch.Move(1, product + Vector2.up * threshold);
            Assert.That(HoldLifted(POINTER_A), Is.True, "普通棋子的起拖距离不变");
            yield return touch.Release(1);
            yield return WaitSettled();
        }

        var mouse = ScreenPointer.Press(emitter, Find($"MergeCell{POINTER_EMITTER}"));
        mouse.MoveTo(emitter + Vector2.up * threshold);
        Assert.That(HoldLifted(POINTER_EMITTER), Is.True, "鼠标按住发射器的起拖距离不变");
        mouse.Release();
        yield return WaitSettled();
    }

    /// <summary>拿起的棋子挂在飞行层，不在自己的格子里。</summary>
    private static bool HoldLifted(int cell) => !Exists(Find($"MergeCell{cell}"), "m_rectItem");

    private static void ArrangeHoldBoard(MergeRules production, MergeRuleSources tables)
    {
        int emitter = production.Pieces.Values.OrderBy(piece => piece.Id).First(piece => piece.Emitter?.Mode == EmitMode.Manual).Id;
        ArrangeCells(production, tables, index => index is HOLD_EMITTER or HOLD_RIGHTMOST
            ? (emitter, CellState.Normal) : (0, CellState.Empty));
    }

    private static bool HoldRingShown() => Exists("m_imgHoldFill");

    /// <summary>进度圈中心相对格子中心的位置，以格子宽高为 1。</summary>
    private static Vector2 HoldRingOffset(int cell)
    {
        var size = ScreenSize(Find($"MergeCell{cell}"));
        var offset = ScreenCenter(Find("m_imgHoldFill")) - CellCenter(cell);
        return new Vector2(offset.x / size.x, offset.y / size.y);
    }

    /// <summary>取图时等进度圈走过四成再拍，不取图时不等。</summary>
    private static IEnumerator CaptureHoldRing(string name)
    {
        if (!Shooting)
            yield break;
        yield return WaitFor(() => Find("m_imgHoldFill").GetComponent<Image>().fillAmount > 0.4f, "进度圈走过四成", 2);
        yield return Capture(name);
    }

    private static IEnumerator EmitterHoldSteps(IMergeBoardSession session)
    {
        var settings = GameModule.ResourceModule.LoadAsset<MergeEmitterHoldSettings>(nameof(MergeEmitterHoldSettings));
        var times = settings.Times;
        var piece = CellNode(HOLD_EMITTER, "m_imgPiece").transform;
        var emits = new List<double>();
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source != session)
                return;
            Assert.That(commit.Command.Kind, Is.EqualTo(MergeCommandType.TapEmitter), "只有点击发射");
            emits.Add(Time.unscaledTimeAsDouble);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        using var touch = new VirtualTouch();
        try
        {
            // 走满前松手：进度圈出现过，松手只是点选。
            var center = CellCenter(HOLD_EMITTER);
            yield return touch.Press(1, center);
            Assert.That(HoldRingShown(), Is.False, "刚按下没有进度圈");
            Assert.That(piece.localScale.x, Is.LessThan(1), "按下时棋子缩小");
            yield return WaitFor(HoldRingShown, "进度圈出现", 2);
            var offset = HoldRingOffset(HOLD_EMITTER);
            Assert.That(offset.x, Is.EqualTo(settings.RingOffset.x).Within(0.01f), "普通一列在右边");
            Assert.That(offset.y, Is.EqualTo(settings.RingOffset.y).Within(0.01f), "在上方");
            yield return CaptureHoldRing("emitter-hold-ring");
            yield return touch.Release(1);
            Assert.That(HoldRingShown(), Is.False, "松手收起进度圈");
            Assert.That(emits, Is.Empty, "没选中时松手只选中");
            Assert.That(Exists("m_tfChoose"), Is.True, "选中发射器");

            // 走满前移动：正常拿起，放回原格。
            yield return touch.Press(1, center);
            yield return WaitFor(HoldRingShown, "进度圈出现", 2);
            yield return touch.Move(1, center + Vector2.up * 40);
            Assert.That(HoldRingShown(), Is.False, "拿起时收起进度圈");
            Assert.That(HoldLifted(HOLD_EMITTER), Is.True, "拿起棋子");
            yield return touch.Move(1, center);
            yield return touch.Release(1);
            yield return WaitSettled();
            Assert.That(emits, Is.Empty, "拖动不发射");

            // 走满连发三件：第一件在走满时，之后按间隔，松手不多发。
            double pressed = Time.unscaledTimeAsDouble;
            yield return touch.Press(1, center);
            float longest = 0;
            yield return WaitFor(() =>
            {
                longest = Mathf.Max(longest, Time.unscaledDeltaTime);
                return emits.Count == 3;
            }, "连发三件", 5);
            Assert.That(HoldRingShown(), Is.True, "连发时进度圈还在");
            Assert.That(Find("m_imgHoldFill").GetComponent<Image>().fillAmount, Is.EqualTo(1).Within(0.001f), "进度圈是满的");
            yield return Capture("emitter-hold-repeating");
            yield return touch.Release(1);
            int fired = emits.Count;
            Debug.Log($"[EmitterHold] 按下后 {string.Join("、", emits.Select(time => (time - pressed).ToString("0.000")))} 秒发出，最长一帧 {longest:0.000}");
            Assert.That(emits[0] - pressed, Is.InRange(times.Delay + times.Fill - 0.001, times.Delay + times.Fill + 3 * longest), "第一件");
            for (int i = 1; i < 3; i++)
                Assert.That(emits[i] - emits[i - 1], Is.InRange(times.Repeat - 0.001, times.Repeat + 2 * longest), $"第 {i + 1} 件的间隔");
            yield return new WaitForSecondsRealtime((float)times.Repeat * 2);
            Assert.That(emits, Has.Count.EqualTo(fired), "松手后不多发");
            Assert.That(HoldRingShown(), Is.False, "松手收起进度圈");
            yield return WaitForIdle();
            Assert.That(piece.localScale.x, Is.EqualTo(1).Within(0.001f), "棋子回到原大小");

            // 最右一列在左上方；连发后移开就停，也不拿起。
            var right = CellCenter(HOLD_RIGHTMOST);
            emits.Clear();
            yield return touch.Press(1, right);
            yield return WaitFor(HoldRingShown, "最右一列的进度圈出现", 2);
            Assert.That(HoldRingOffset(HOLD_RIGHTMOST).x, Is.EqualTo(-settings.RingOffset.x).Within(0.01f), "最右一列在左边");
            yield return CaptureHoldRing("emitter-hold-ring-rightmost");
            yield return WaitFor(() => emits.Count > 0, "发出一件", 5);
            yield return touch.Move(1, right + Vector2.up * 40);
            fired = emits.Count;
            Assert.That(HoldLifted(HOLD_RIGHTMOST) || HoldRingShown(), Is.False, "移开后停止，不拿起");
            yield return new WaitForSecondsRealtime((float)times.Repeat * 2);
            yield return touch.Release(1);
            Assert.That(emits, Has.Count.EqualTo(fired), "移开后不再发");
            yield return WaitForIdle();

            // 按住时切后台：收起，回来后不接着发，松手也不点按。
            emits.Clear();
            yield return touch.Press(1, right);
            yield return WaitFor(HoldRingShown, "进度圈出现", 2);
            SimulatePause(true);
            SimulatePause(false);
            Assert.That(HoldRingShown(), Is.False, "切后台收起进度圈");
            yield return new WaitForSecondsRealtime((float)(times.Delay + times.Fill));
            yield return touch.Release(1);
            Assert.That(emits, Is.Empty, "切后台后不发射");
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.ResourceModule.UnloadAsset(settings);
        }    }
}
