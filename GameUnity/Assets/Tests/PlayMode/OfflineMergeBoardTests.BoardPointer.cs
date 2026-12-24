using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 棋盘手势（spec #266 BoardPointer，票 #269）：手势经实际输入模块（InputSystemUIInputModule）分发，用虚拟触屏按下、移动和抬手，
/// 不直接调用拖拽回调。阈值两侧、点选与复点、首指独占、锁格与遮罩、中断后的旧指针、点击反馈、选中框呼吸、拿起跟手与长短屏。
/// 手势状态机本身的边界由 GameClientTests 的 BoardPointer 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：两枚同种可合成产品、一个手动发射器、一枚普通遮罩下的产品，其余为空格。
    private const int POINTER_A = 22, POINTER_B = 24, POINTER_EMITTER = 26, POINTER_MASKED = 36, POINTER_EMPTY = 30;

    /// <summary>
    /// 起拖阈值取生产配置与 6、14 两组受控值：位移差一像素不拿起，抬手是点选；刚达到和超过都拿起，抬手不点选。
    /// 零阈值时静止点按仍是点选，移动一像素就拿起。发射器短按只选中，拿起后原地抬手不发射，复点才发射一次；点空格清选。
    /// 订单栏横滑仍按输入模块的全局阈值。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardPointerThresholdsThroughTheInputModule() =>
        Run(OnPointerBoard(BoardPointerThresholdsSteps));

    private static IEnumerator BoardPointerThresholdsSteps(IMergeBoardSession session)
    {
        var config = BoardGestureConfigMgr.Instance.Config;
        int production = config.DragThresholdPixels;
        var item = Find(Find($"MergeCell{POINTER_A}"), "m_rectItem").transform;
        var choose = Find("m_tfChoose", active: false);
        var commits = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session)
                commits.Add(commit);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        using var touch = new VirtualTouch();
        try
        {
            IEnumerator ClearSelection()
            {
                var state = session.State;
                int empty = Enumerable.Range(0, state.Cells.Count).First(index => state.States[index] == CellState.Empty);
                yield return touch.Tap(1, CellCenter(empty));
                Assert.That(choose.activeSelf, Is.False, "点空格清选");
            }

            IEnumerator Gesture(int threshold, float distance, bool lifts)
            {
                config.DragThresholdPixels = threshold;
                yield return ClearSelection();
                string what = $"阈值 {threshold}、位移 {distance}";
                var start = CellCenter(POINTER_A);
                yield return touch.Press(1, start);
                yield return touch.Move(1, start + Vector2.right * distance);
                Assert.That(item.parent.name == "m_tfFly", Is.EqualTo(lifts), $"{what}：是否拿起");
                yield return touch.Release(1);
                yield return WaitSettled();
                Assert.That(item.parent, Is.SameAs(Find(Find($"MergeCell{POINTER_A}"), "ItemRoot").transform), $"{what}：抬手后回到原格");
                Assert.That(choose.activeSelf, Is.EqualTo(!lifts), lifts ? $"{what}：拿起后抬手不点选" : $"{what}：未达阈值的抖动仍是点选");
                Assert.That(commits.Where(commit => commit.Command.Kind != MergeCommandType.Drag), Is.Empty, $"{what}：没有其他指令");
            }

            // 生产阈值随调数变化，只取正数时测它两侧（零阈值单独测）。
            foreach (int threshold in new[] { production, 6, 14 }.Where(threshold => threshold > 0).Distinct())
            {
                yield return Gesture(threshold, threshold - 1, false);
                yield return Gesture(threshold, threshold, true);
                yield return Gesture(threshold, threshold + 1, true);
            }
            yield return Gesture(0, 0, false);
            yield return Gesture(0, 1, true);
            Assert.That(session.State.Cells[POINTER_A], Is.Not.Zero, "拿起后在原格抬手不移动棋子");

            // 发射器：短按选中不发射；拿起后原地抬手不发射；复点发射一次。
            config.DragThresholdPixels = production;
            int Emits() => commits.Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter);
            var emitter = CellCenter(POINTER_EMITTER);
            yield return touch.Tap(1, emitter);
            Assert.That(choose.activeSelf && Vector2.Distance(ScreenCenter(choose), emitter) < 1, Is.True, "短按选中发射器");
            Assert.That(Emits(), Is.Zero, "短按不发射");
            yield return touch.Press(1, emitter);
            yield return touch.Move(1, emitter + Vector2.up * 40);
            yield return touch.Move(1, emitter);
            yield return touch.Release(1);
            Assert.That(Emits(), Is.Zero, "拿起后的抬手不激活");
            yield return touch.Tap(1, emitter);
            Assert.That(Emits(), Is.EqualTo(1), "复点发射一次");
            yield return WaitForIdle();
            yield return ClearSelection();

            // 订单栏横滑不用棋盘的阈值：棋盘阈值改为 0 或 14 时，订单栏仍在输入模块的全局阈值处开始横滑。
            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
            var from = ScreenCenter(scroll.viewport.gameObject);
            Assert.That(ExecuteEvents.GetEventHandler<IDragHandler>(RaycastTop(from)), Is.SameAs(scroll.gameObject), "按在订单栏上");
            int global = EventSystem.current.pixelDragThreshold;
            var probe = scroll.gameObject.AddComponent<BeginDragProbe>();
            try
            {
                foreach (int threshold in new[] { 0, 14 })
                {
                    config.DragThresholdPixels = threshold;
                    foreach (var (distance, begins) in new[] { (global - 1, 0), (global, 1) })
                    {
                        probe.Begins = 0;
                        yield return touch.Press(1, from);
                        yield return touch.Move(1, from + Vector2.left * distance);
                        Assert.That(probe.Begins, Is.EqualTo(begins), $"棋盘阈值 {threshold}：订单栏位移 {distance} 按全局阈值 {global}");
                        yield return touch.Release(1);
                        yield return WaitFor(() => Mathf.Abs(scroll.velocity.x) < 1, "横滑惯性结束");
                    }
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(probe);
            }
        }
        finally
        {
            config.DragThresholdPixels = production;
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        }
    }

    /// <summary>
    /// 真实 Play：点按棋子的点击反馈到峰值后回到 1 倍，连拍取图；选中框按四段（放大、停、收回、停）呼吸；
    /// 拿起后选中框隐藏，棋子按拿起倍数居中跟指针，落后不超过最大落后格数，不挡住落点射线；短屏（棋盘缩小）同样成立。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardPointerTapBounceSelectionBreathAndLiftFollow() =>
        Run(OnPointerBoard(BoardPointerTapAndLiftSteps));

    private static IEnumerator BoardPointerTapAndLiftSteps(IMergeBoardSession session)
    {
        var config = BoardGestureConfigMgr.Instance.Config;
        var cell = Find($"MergeCell{POINTER_B}");
        var piece = Find(cell, "m_imgPiece").transform;
        var frame = Find("m_tfChooseFrame", active: false).transform;
        using var touch = new VirtualTouch();

        // 点击反馈：抬手当帧起播，逐帧取图标缩放。来源 Play_3 约 0.083 秒到 1.1 倍，约 0.233 秒回到 1 倍。
        yield return touch.Press(1, CellCenter(POINTER_B));
        yield return touch.Release(1);
        float start = Time.time;
        var samples = new List<(float Time, float Scale)>();
        while (Time.time - start < 0.4f)
        {
            samples.Add((Time.time - start, piece.localScale.x));
            yield return null;
        }
        var peak = samples.OrderByDescending(sample => sample.Scale).First();
        Debug.Log($"[BoardPointer] tap samples {string.Join(" ", samples.Select(sample => $"{sample.Time:0.000}:{sample.Scale:0.000}"))}");
        Assert.That(peak.Scale, Is.InRange(1.06f, 1.1001f), "点击反馈放到约 1.1 倍");
        Assert.That(peak.Time, Is.InRange(0.02f, 0.16f), "约 0.083 秒到峰值");
        Assert.That(samples.Where(sample => sample.Time > 0.25f).Select(sample => sample.Scale),
            Is.All.EqualTo(1f).Within(0.001f), "约 0.233 秒后回到 1 倍");
        // 再点一次（产品不可激活，仍是选中）取连拍。
        yield return touch.Press(1, CellCenter(POINTER_B));
        yield return touch.Release(1);
        yield return CaptureSequence("board-pointer-tap", 6, 0.05f);

        // 选中框：按呼吸序列自己的进度核对四段，覆盖两轮。
        var breath = DOTween.TweensByTarget(frame).OfType<Sequence>().Single();
        var phases = new int[4];
        float breathStart = Time.time;
        while (Time.time - breathStart < 2.2f)
        {
            float elapsed = breath.Elapsed(false), ratio = frame.localScale.x / 1.5f;
            int phase = Mathf.Min(3, (int)(elapsed / 0.5f));
            float local = elapsed - phase * 0.5f;
            float expected = phase switch
            {
                0 => 1 + 0.15f * local / 0.5f,
                1 => 1.15f,
                2 => 1.15f - 0.15f * local / 0.5f,
                _ => 1f
            };
            Assert.That(ratio, Is.EqualTo(expected).Within(0.005f), $"选中框第 {phase + 1} 段 {elapsed:0.000}s");
            phases[phase]++;
            yield return null;
        }
        Assert.That(phases, Is.All.GreaterThan(0), "四段都取到样本");
        yield return CaptureSequence("board-pointer-choose-breath", 8, 0.25f);

        // 拿起跟手，先按当前长屏，再把棋盘缩小到短屏比例重做一遍。
        var board = (RectTransform)Find("m_rectBoard").transform;
        var boardScale = board.localScale;
        try
        {
            foreach (float shrink in new[] { 1f, 0.8f })
            {
                board.localScale = boardScale * shrink;
                yield return null;
                var item = (RectTransform)Find(cell, "m_rectItem").transform;
                var target = CellCenter(POINTER_EMPTY);
                yield return touch.Press(1, CellCenter(POINTER_B));
                yield return touch.Move(1, CellCenter(POINTER_B) + Vector2.down * 40);
                Assert.That(item.parent.name, Is.EqualTo("m_tfFly"), "越过阈值拿起");
                Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.False, "拿起后选中框隐藏");
                Assert.That(item.lossyScale.x / cell.transform.lossyScale.x, Is.EqualTo(config.LiftScale).Within(0.001f),
                    $"按格子显示大小放大 {config.LiftScale} 倍（棋盘缩放 {shrink}）");
                yield return touch.Move(1, target);
                Assert.That(LagCells(item, cell, target), Is.LessThanOrEqualTo(config.FollowMaxLagCells + 0.001f),
                    "移动当帧中心落后不超过最大落后格数");
                for (int i = 0; i < 10; i++)
                {
                    yield return null;
                    Assert.That(LagCells(item, cell, target), Is.LessThanOrEqualTo(config.FollowMaxLagCells + 0.001f),
                        "平滑追随中落后不超过最大落后格数");
                }
                Assert.That(RaycastTop(target).transform.IsChildOf(Find($"MergeCell{POINTER_EMPTY}").transform), Is.True,
                    "拿起的棋子不挡住落点射线");
                yield return Capture($"board-pointer-lifted-{(shrink < 1 ? "short" : "long")}");
                // 移到棋盘外抬手：不产生指令，棋子回到原格、恢复大小，选中框回来。
                var state = session.State;
                yield return touch.Move(1, new Vector2(Screen.width / 2f, Screen.height - 2));
                yield return touch.Release(1);
                Assert.That(session.State, Is.SameAs(state), "棋盘外抬手不产生指令");
                yield return WaitSettled();
                Assert.That(item.parent, Is.SameAs(Find(cell, "ItemRoot").transform));
                Assert.That(item.localScale, Is.EqualTo(Vector3.one));
                Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.True, "放回后选中框回来");
            }
        }
        finally
        {
            board.localScale = boardScale;
        }
    }

    /// <summary>
    /// 首指独占：第二指按住另一格移动不拿起、抬手不点选。合成播放中的目标格和遮罩格越过阈值也拿不起。
    /// 拿起后切后台、恢复快照、打开戳破确认：棋子立即放回，旧指针之后的移动和抬手无效，新指针可以照常拖动。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardPointerFirstTouchOwnsAndInterruptsDropTheOldTouch() =>
        Run(OnPointerBoard(BoardPointerOwnershipSteps));

    private static IEnumerator BoardPointerOwnershipSteps(IMergeBoardSession session)
    {
        var choose = Find("m_tfChoose", active: false);
        GameObject Item(int index) => Find(Find($"MergeCell{index}"), "m_rectItem");
        bool Lifted(int index) => Exists(Find($"MergeCell{index}"), "m_rectItem") == false;
        using var touch = new VirtualTouch();

        // 首指按住 A，第二指在 B 上移动并抬手：B 拿不起、没有被选中；首指照常拿起。
        yield return touch.Press(1, CellCenter(POINTER_A));
        yield return touch.Press(2, CellCenter(POINTER_B));
        yield return touch.Move(2, CellCenter(POINTER_B) + Vector2.down * 50);
        Assert.That(Lifted(POINTER_B), Is.False, "第二指拿不起");
        yield return touch.Release(2);
        Assert.That(choose.activeSelf, Is.False, "第二指抬手不点选");
        yield return touch.Move(1, CellCenter(POINTER_A) + Vector2.down * 50);
        Assert.That(Lifted(POINTER_A), Is.True, "首指照常拿起");
        yield return touch.Move(1, new Vector2(Screen.width / 2f, Screen.height - 2));
        yield return touch.Release(1);
        yield return WaitSettled();
        Assert.That(Lifted(POINTER_A), Is.False);

        // 合成后目标格播放中锁定，越过阈值也拿不起；遮罩格拿不起。
        yield return Drag(POINTER_A, POINTER_B);
        Assert.That(session.State.Cells[POINTER_A], Is.Zero, "合成提交");
        yield return touch.Press(1, CellCenter(POINTER_B));
        yield return touch.Move(1, CellCenter(POINTER_B) + Vector2.down * 50);
        Assert.That(Lifted(POINTER_B), Is.False, "播放中的目标格拿不起");
        yield return touch.Release(1);
        yield return WaitForIdle();
        yield return touch.Press(1, CellCenter(POINTER_MASKED));
        yield return touch.Move(1, CellCenter(POINTER_MASKED) + Vector2.down * 50);
        Assert.That(Lifted(POINTER_MASKED), Is.False, "遮罩格拿不起");
        yield return touch.Release(1);

        // 中断：选中一个气泡好打开戳破确认，再依次切后台、恢复快照、戳破确认。
        int bubble = POINTER_EMPTY;
        yield return PutBubble(session, bubble);
        int piece = POINTER_B;
        foreach (string interrupt in new[] { "切后台", "恢复快照", "戳破确认" })
        {
            yield return WaitForIdle();
            int empty = Enumerable.Range(0, session.State.Cells.Count).First(index =>
                session.State.States[index] == CellState.Empty && index != bubble);
            // 恢复快照清掉了选中，打开戳破确认前重新选中气泡。
            if (interrupt == "戳破确认")
                yield return Tap(bubble);
            yield return touch.Press(1, CellCenter(piece));
            yield return touch.Move(1, CellCenter(piece) + Vector2.down * 50);
            Assert.That(Lifted(piece), Is.True, $"{interrupt}前拿起");
            switch (interrupt)
            {
                case "切后台":
                    SimulatePause(true);
                    SimulatePause(false);
                    break;
                case "恢复快照":
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                    break;
                default:
                    yield return touch.Tap(3, ScreenCenter(Find("m_btnPopBubble")));
                    Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.True, "打开戳破确认");
                    break;
            }
            yield return null;
            Assert.That(Lifted(piece), Is.False, $"{interrupt}：棋子立即放回");
            Assert.That(Item(piece).GetComponent<CanvasGroup>().blocksRaycasts, Is.True, $"{interrupt}：放回后可再命中");
            if (interrupt == "戳破确认")
                yield return ClickDetailButton(Find("m_btnCancelBubble"));
            var state = session.State;
            yield return touch.Move(1, CellCenter(empty));
            Assert.That(Lifted(piece), Is.False, $"{interrupt}：旧指针移动无效");
            yield return touch.Release(1);
            Assert.That(session.State, Is.SameAs(state), $"{interrupt}：旧指针抬手无效");

            yield return touch.Press(2, CellCenter(piece));
            yield return touch.Move(2, CellCenter(empty));
            Assert.That(Lifted(piece), Is.True, $"{interrupt}：新指针拿起");
            yield return touch.Release(2);
            Assert.That(session.State.Cells[empty], Is.Not.Zero, $"{interrupt}：新指针移动棋子");
            yield return WaitSettled();
            piece = empty;
        }
        yield return CaptureSettled("board-pointer-after-interrupts");
    }

    /// <summary>
    /// 受控棋盘打开后执行 <paramref name="steps"/>，最后关棋盘页并清理。<paramref name="arrange"/> 在正式配置上改出受控表
    /// （不传时摆 BoardPointer 的棋盘），参数为正式规则和待改的表。
    /// </summary>
    private static IEnumerator OnPointerBoard(Func<IMergeBoardSession, IEnumerator> steps,
        Action<MergeRules, MergeRuleSources> arrange = null)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var tables = ControlledTables(production, "board-pointer-test");
            (arrange ?? ArrangePointerBoard)(production, tables);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return steps(session);
            if (Exists("m_btnCloseBoard"))
                yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBubblePopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>BoardPointer 的受控棋盘（7 列）：两枚同种可合成产品、一个手动发射器、一枚普通遮罩下的产品，其余为空格。</summary>
    private static void ArrangePointerBoard(MergeRules production, MergeRuleSources tables)
    {
        var pieces = production.Pieces.Values.OrderBy(piece => piece.Id).ToArray();
        var product = pieces.First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0);
        var emitter = pieces.First(piece => piece.Emitter?.Mode == EmitMode.Manual);
        ArrangeCells(production, tables, index => index switch
        {
            POINTER_A or POINTER_B => (product.Id, CellState.Normal),
            POINTER_EMITTER => (emitter.Id, CellState.Normal),
            POINTER_MASKED => (product.Id, CellState.NormalMask),
            _ => (0, CellState.Empty)
        });
    }

    /// <summary>按 <paramref name="cellAt"/> 摆初始棋盘（棋子与格子状态），没有遮罩奖励。</summary>
    private static void ArrangeCells(MergeRules production, MergeRuleSources tables, Func<int, (int Piece, CellState State)> cellAt) =>
        tables.InitialCells = production.InitialBoard.Select((cell, index) =>
        {
            var (piece, state) = cellAt(index);
            return new MergeInitialCell(cell.Id, cell.X, cell.Y, piece, state, 0, Array.Empty<RewardEntry>());
        }).ToArray();

    /// <summary>记下输入模块送来的开始拖拽次数，挂在订单栏上核对它仍按全局阈值开始横滑。</summary>
    private sealed class BeginDragProbe : MonoBehaviour, IBeginDragHandler
    {
        public int Begins;

        public void OnBeginDrag(PointerEventData eventData) => Begins++;
    }

    /// <summary>拿起的棋子中心落后指针的格数：按格子在屏幕上的宽高换算，取直线距离。</summary>
    internal static float LagCells(RectTransform item, GameObject cell, Vector2 pointer)
    {
        var camera = cell.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var center = RectTransformUtility.WorldToScreenPoint(camera, item.TransformPoint(item.rect.center));
        var lag = center - pointer;
        var size = ScreenSize(cell);
        return new Vector2(lag.x / size.x, lag.y / size.y).magnitude;
    }

    /// <summary>
    /// 经实际输入模块分发的虚拟触屏：每次按下、移动、抬手排一个触点状态事件，等一帧让输入系统和事件系统处理。
    /// Editor 的 Game 视图没有焦点时也送达；结束时移除设备、还原输入设置。触点编号从 1 起。
    /// </summary>
    internal sealed class VirtualTouch : IDisposable
    {
        private readonly Touchscreen m_screen;
        private readonly InputSettings.BackgroundBehavior m_background;
#if UNITY_EDITOR
        private readonly InputSettings.EditorInputBehaviorInPlayMode m_editor;
#endif
        private readonly Dictionary<int, Vector2> m_positions = new();
        private readonly InputActionMap m_uiActions;
        private readonly UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputDevice>? m_previousDevices;

        public VirtualTouch()
        {
            var module = (UnityEngine.InputSystem.UI.InputSystemUIInputModule)EventSystem.current.currentInputModule;
            m_uiActions = module.point.action.actionMap;
            if (m_uiActions.devices is { } devices)
                m_previousDevices = devices.ToArray();

            var settings = InputSystem.settings;
            m_background = settings.backgroundBehavior;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            m_editor = settings.editorInputBehaviorInPlayMode;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            m_screen = InputSystem.AddDevice<Touchscreen>("BoardPointerTouch");
            // 同帧的鼠标移动会使 UI 模块丢弃触摸。只隔离设备，保留虚拟触屏的所有触点和原指针策略。
            m_uiActions.devices = new InputDevice[] { m_screen };
        }

        public IEnumerator Press(int touch, Vector2 position) => Send(touch, UnityEngine.InputSystem.TouchPhase.Began, position);

        public IEnumerator Move(int touch, Vector2 position) => Send(touch, UnityEngine.InputSystem.TouchPhase.Moved, position);

        public IEnumerator Release(int touch) => Send(touch, UnityEngine.InputSystem.TouchPhase.Ended, m_positions[touch]);

        /// <summary>系统取消这次触摸（来电、手势栏等）。</summary>
        public IEnumerator Cancel(int touch) => Send(touch, UnityEngine.InputSystem.TouchPhase.Canceled, m_positions[touch]);

        /// <summary>原地按下再抬手。</summary>
        public IEnumerator Tap(int touch, Vector2 position)
        {
            yield return Press(touch, position);
            yield return Release(touch);
        }

        private IEnumerator Send(int touch, UnityEngine.InputSystem.TouchPhase phase, Vector2 position)
        {
            m_positions[touch] = position;
            if (phase == UnityEngine.InputSystem.TouchPhase.Began)
                Diagnostics.Pressed($"VirtualTouch#{touch} 按下", position);
            else
                Diagnostics.Moved($"VirtualTouch#{touch} {(phase == UnityEngine.InputSystem.TouchPhase.Ended ? "抬手" : "移动")}", position);
            InputSystem.QueueStateEvent(m_screen, new TouchState { touchId = touch, phase = phase, position = position });
            yield return null;
        }

        public void Dispose()
        {
            m_uiActions.devices = m_previousDevices;
            InputSystem.RemoveDevice(m_screen);
            var settings = InputSystem.settings;
            settings.backgroundBehavior = m_background;
#if UNITY_EDITOR
            settings.editorInputBehaviorInPlayMode = m_editor;
#endif
        }
    }
}
