using System;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using GameLogic;
using NUnit.Framework;
using NUnit.Framework.Constraints;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Playables;
using UnityEngine.UI;

/// <summary>
/// 输入与动画失败的诊断快照（spec #406，票 #407）：只在断言失败或 <see cref="WaitFor"/> 超时时构造，附在失败消息后面。
/// 手势辅助（<see cref="ScreenPointer"/>、<see cref="VirtualTouch"/>）按下时开始逐帧把帧号与帧间隔写进 5 帧的环形缓冲，
/// 并记下按下时各滚动容器的位置；缓冲只记录、不输出，也不增加等待。字段只取公开成员，不用反射。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 同 <c>Assert.That</c>：条件、阈值和消息不变，失败时在消息后附 <see cref="Diagnostics.Snapshot"/>；通过时不构造快照。
    /// </summary>
    internal static void AssertTraced<T>(T actual, IResolveConstraint expression, string message)
    {
        var constraint = expression.Resolve();
        if (!constraint.ApplyTo(actual).IsSuccess)
            Assert.That(actual, constraint, message + Diagnostics.Snapshot());
    }

    /// <summary>
    /// 订单卡滑动补位的逐帧记录，用来查 <see cref="RefreshingWhileAnOrderCardSlidesKeepsItsArrivalTime"/> 的偶发失败（#570）：
    /// 卡片位置、仓入口与飞行图标何时出现、期间有没有切后台。内容和上一条相同的帧不重复记，最多 <see cref="MAX"/> 行。
    /// </summary>
    private sealed class SlideTrace : IDisposable
    {
        private const int MAX = 200;
        private readonly RectTransform m_card;
        private readonly List<string> m_lines = new();
        private string m_last;

        public SlideTrace(RectTransform card)
        {
            m_card = card;
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnPause);
        }

        public void Sample() => Add($"第一张卡在={Exists("MergeOrder0")} 第二张卡 x={(m_card == null ? "已销毁" : m_card.anchoredPosition.x.ToString("0.0"))} " +
                                    $"仓入口={Exists("MergeRewardDepot")} 飞行图标={FlyingIcons().Length} 有焦点={Application.isFocused}");

        /// <summary>接在失败消息后面的记录；失败报告只留前几行，同时写一份进日志。<paramref name="passed"/> 时为空。</summary>
        public string Report(bool passed)
        {
            if (passed)
                return string.Empty;
            string text = $"\n—— 滑动记录 ——\n{string.Join("\n", m_lines)}";
            Debug.Log(text);
            return text;
        }

        public void Dispose() => DGame.Utility.UnityUtil.RemoveOnApplicationPauseListener(OnPause);

        private void OnPause(bool paused) => Add($"切后台={paused}");

        private void Add(string content)
        {
            if (content == m_last || m_lines.Count == MAX)
                return;
            m_last = content;
            m_lines.Add($"#{Time.frameCount} t={Time.time:0.000} dt={Time.deltaTime:0.000} {content}");
        }
    }

    internal static class Diagnostics
    {
        private const int FRAMES = 5;
        private const string NO_GESTURE = "无（本用例未运行手势辅助）";
        private static readonly Queue<(int Frame, float Delta)> s_frames = new();
        private static GameObject s_recorder;
        private static string s_pointer;
        private static Vector2? s_point;
        private static PressRecord s_press;
        private static string s_test;
        private static readonly List<string> s_escape = new();

        /// <summary>本次 Play 里构造过的快照数；用例全部通过时为 0。用例失败时由 TearDown 里的 <see cref="Stop"/> 写进日志。</summary>
        public static int Snapshots { get; private set; }

        /// <summary>手势按下：开始逐帧记录，记下按下点的命中和按下时各滚动容器的位置。</summary>
        /// <param name="hit">按下点的射线命中；为空时按 <paramref name="position"/> 现取。</param>
        public static void Pressed(string pointer, Vector2 position, GameObject hit = null, ScreenPointer screenPointer = null)
        {
            OwnedByCurrentTest();
            if (s_recorder == null)
            {
                s_recorder = new GameObject("DGame.TestDiagnostics", typeof(FrameRecorder)) { hideFlags = HideFlags.HideInHierarchy };
                UnityEngine.Object.DontDestroyOnLoad(s_recorder);
            }
            s_press = new PressRecord(hit != null ? hit : RaycastAll(position).FirstOrDefault().gameObject, screenPointer);
            Record();
            Pointer(pointer, position);
        }

        /// <summary>记下指针此刻的阶段（按下、移动、抬手等，写在 <paramref name="pointer"/> 里）和位置。</summary>
        public static void Pointer(string pointer, Vector2 position)
        {
            OwnedByCurrentTest();
            s_pointer = pointer;
            s_point = position;
        }

        // 联机用例没有调 Stop 的 TearDown：换了用例就丢掉上一个用例留下的记录。
        private static void OwnedByCurrentTest()
        {
            string test = TestContext.CurrentContext.Test.FullName;
            if (s_test == test)
                return;
            Clear();
            s_test = test;
        }

        /// <summary>用例结束：失败时把快照构造次数写进日志（通过时不输出），停止逐帧记录并清空。</summary>
        public static void Stop()
        {
            if (TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Failed)
                Debug.Log($"[Diagnostics] {TestContext.CurrentContext.Test.Name} 快照构造次数={Snapshots}");
            Clear();
        }

        private static void Clear()
        {
            s_test = null;
            if (s_recorder != null)
                UnityEngine.Object.Destroy(s_recorder);
            s_recorder = null;
            s_frames.Clear();
            s_pointer = null;
            s_point = null;
            s_press = null;
            s_escape.Clear();
        }

        /// <summary>
        /// <see cref="PressBoardEscape"/> 投递按下前调用：丢掉上一次 Esc 的记录，记下此刻各层顶部窗口。
        /// 之后按下那一帧、抬起那一帧各调一次 <see cref="Escape"/>，用来判断 Esc 那一帧有没有窗口开关、Esc 有没有被别的窗口接走。
        /// 只用 UIModule 与 Unity 的公开成员，只在失败快照里输出。
        /// </summary>
        public static void EscapeBegin()
        {
            OwnedByCurrentTest();
            s_escape.Clear();
            Escape("按下前");
        }

        /// <summary>记下 <paramref name="stage"/> 这一刻的帧号与各层顶部窗口（见 <see cref="EscapeBegin"/>）。</summary>
        public static void Escape(string stage)
        {
            OwnedByCurrentTest();
            s_escape.Add($"{stage}（帧 {Time.frameCount}）{WindowTops()}");
        }

        private static string WindowTops()
        {
            var ui = GameModule.UIModule;
            var tops = Enum.GetValues(typeof(UILayer)).Cast<UILayer>()
                .Select(layer => (Layer: layer, Name: ui.GetTopWindow((int)layer)))
                .Where(top => top.Name.Length > 0)
                .Select(top => $"{top.Layer}={top.Name.Substring(top.Name.LastIndexOf('.') + 1)}");
            // 详情页收到 Esc 后先播关闭动画再关窗，按下帧就能看出 Esc 有没有送到详情页。
            return string.Join(" ", tops) +
                   (ui.GetWindow<MergePieceDetailUI>() is MergePieceDetailUI { IsPrepared: true } detail ? $" 详情播关闭动画={detail.Closing}" : "");
        }

        /// <summary>构造一份快照（计数加一），格式为换行起头的多行文本，直接接在失败消息后面。</summary>
        public static string Snapshot()
        {
            Snapshots++;
            OwnedByCurrentTest();
            s_sceneFrame = -1; // 按名找节点的分组按当前场景重取
            if (s_recorder != null)
                Record(); // 失败所在的这一帧也算进最近 5 帧
            var fields = new[]
            {
                Field("屏幕尺寸", () => $"{Screen.width}×{Screen.height}"),
                Field("首个射线命中", Hit),
                Field("指针阶段", Phase),
                Field("最近 5 帧", Frames),
                Field("滚动（按下时→现在）", Scrolls),
                Field("选中格", SelectedCell),
                Field("在播动画", Animations),
                Field("拿起棋子", PressedPiece),
                Field("最近一次 Esc", () => s_escape.Count == 0 ? "无（本用例未按 Esc）" : string.Join(" → ", s_escape)),
            };
            return $"\n—— 诊断快照 #{Snapshots}（帧 {Time.frameCount}）——\n{string.Join("\n", fields)}";
        }

        // 快照在失败路径上构造：单个字段取值出错只写进这个字段，不盖掉原来的失败。
        private static string Field(string name, Func<string> value)
        {
            try
            {
                return $"{name}：{value()}";
            }
            catch (Exception error)
            {
                return $"{name}：取值失败 {error.GetType().Name} {error.Message}";
            }
        }

        private static string Hit()
        {
            if (s_point == null)
                return NO_GESTURE;
            var hits = RaycastAll(s_point.Value);
            return hits.Count == 0 ? $"{s_point.Value} 无命中" : $"{s_point.Value} → {Hierarchy(hits[0].gameObject.transform)}（共 {hits.Count} 个）";
        }

        private static string Phase()
        {
            if (s_point == null)
                return NO_GESTURE;
            var lifted = FlyItems().Where(item => !BlocksRaycasts(item)).Select(Hierarchy).ToArray();
            string board = $"棋盘拿起中={(lifted.Length == 0 ? "无" : string.Join("、", lifted))}";
            if (s_press?.ScreenPointer == null)
                return $"{s_pointer}；{board}";
            var data = s_press.ScreenPointer.Data;
            return $"{s_pointer}；按下对象={Name(data.pointerPress)}，拖动中={data.dragging}，拖动对象={Name(data.pointerDrag)}；{board}";
        }

        private static string Frames() => s_frames.Count == 0
            ? NO_GESTURE
            : string.Join("，", s_frames.Select(frame => $"#{frame.Frame} {frame.Delta * 1000:0.0}ms"));

        private static string Scrolls()
        {
            if (s_press == null)
                return NO_GESTURE;
            var now = UnityEngine.Object.FindObjectsByType<ScrollRect>(FindObjectsSortMode.None);
            var lines = s_press.Scrolls.Select(pair => pair.Key == null
                    ? $"{pair.Value.Name} {pair.Value.Position}→已销毁"
                    : $"{pair.Value.Name} {pair.Value.Position}→{ContentPosition(pair.Key)}")
                .Concat(now.Where(scroll => !s_press.Scrolls.ContainsKey(scroll))
                    .Select(scroll => $"{scroll.name} 按下后出现→{ContentPosition(scroll)}"))
                .ToArray();
            return lines.Length == 0 ? "无滚动容器" : string.Join("；", lines);
        }

        private static string SelectedCell()
        {
            var choose = SceneNodes("m_tfChoose", false, false).FirstOrDefault();
            if (choose == null)
                return "没有选中框节点";
            if (!choose.activeInHierarchy)
                return "无（选中框隐藏）";
            var center = ScreenPoint(choose.transform);
            var cell = Cells().OrderBy(node => Vector2.Distance(ScreenPoint(node.transform), center)).FirstOrDefault();
            return cell == null ? $"选中框在 {center}，没有格子" : $"{cell.name}（选中框中心 {center}）";
        }

        private static string Animations()
        {
            var playing = (DOTween.PlayingTweens() ?? new List<Tween>())
                .Select(tween => $"补间 {Describe(tween.target)} {tween.Elapsed(false):0.00}/{tween.Duration(false):0.00}s" +
                                 (tween.Loops() == -1 ? "（无限循环）" : ""))
                .Concat(UnityEngine.Object.FindObjectsByType<SpriteAnim>(FindObjectsSortMode.None)
                    .Where(anim => anim.IsPlaying).Select(anim => $"帧动画 {anim.name}"))
                .Concat(UnityEngine.Object.FindObjectsByType<PlayableDirector>(FindObjectsSortMode.None)
                    .Where(director => director.state == PlayState.Playing)
                    .Select(director => $"Director {director.name} {director.time:0.00}/{director.duration:0.00}s"))
                .ToArray();
            return playing.Length == 0 ? "无" : string.Join("；", playing);
        }

        private static string PressedPiece()
        {
            if (s_press == null)
                return NO_GESTURE;
            if (s_press.Item == null)
                return $"按下点 {Name(s_press.Hit)} 不在棋子上";
            var item = s_press.Item.transform;
            var parent = item.parent;
            bool flying = parent != null && parent.name == "m_tfFly";
            return $"{(s_press.Cell == null ? "按下时已在飞行层的" : s_press.Cell.name + " 按下时的")}棋子，" +
                   $"父节点={(parent == null ? "无" : parent.name)}，收拢中={flying && BlocksRaycasts(item)}，" +
                   $"拿起中={flying && !BlocksRaycasts(item)}";
        }

        private static List<RaycastResult> RaycastAll(Vector2 position)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current?.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            return hits;
        }

        private static IEnumerable<GameObject> Cells() => Enumerable.Range(0, int.MaxValue)
            .Select(index => SceneNodes($"MergeCell{index}", true, false).FirstOrDefault()).TakeWhile(cell => cell != null);

        private static IEnumerable<Transform> FlyItems() => SceneNodes("m_tfFly", false, false)
            .SelectMany(fly => Named(fly, "m_rectItem")).Select(item => item.transform);

        // 拿起时棋子不挡射线，松手收拢时恢复挡射线（MergeBoardCell.BeginDrag / SettleFrom）。
        private static bool BlocksRaycasts(Transform item) => item.GetComponent<CanvasGroup>() is { blocksRaycasts: true };

        private static Vector2 ContentPosition(ScrollRect scroll) => scroll.content == null ? Vector2.zero : scroll.content.anchoredPosition;

        private static Vector2 ScreenPoint(Transform node)
        {
            var camera = node.GetComponentInParent<GraphicRaycaster>()?.eventCamera;
            var world = node is RectTransform rect ? rect.TransformPoint(rect.rect.center) : node.position;
            return RectTransformUtility.WorldToScreenPoint(camera, world);
        }

        private static string Name(GameObject node) => node == null ? "无" : node.name;

        // 只用于在失败消息里写出命中节点在哪，不用来找节点。
        private static string Hierarchy(Transform node)
        {
            var names = new List<string>();
            for (var current = node; current != null; current = current.parent)
                names.Add(current.name);
            names.Reverse();
            return string.Join("/", names);
        }

        // 每帧至多记一次：逐帧的 Update、按下和构造快照都会调到。
        private static void Record()
        {
            if (s_frames.Count > 0 && s_frames.Last().Frame == Time.frameCount)
                return;
            if (s_frames.Count == FRAMES)
                s_frames.Dequeue();
            s_frames.Enqueue((Time.frameCount, Time.unscaledDeltaTime));
        }

        /// <summary>按下那一刻的记录。按到的格子和棋子当场取：拿起后棋子挂到飞行层，事后看不出来自哪一格。</summary>
        private sealed class PressRecord
        {
            public readonly GameObject Hit, Cell, Item;

            /// <summary>经实际输入模块分发的手势没有。</summary>
            public readonly ScreenPointer ScreenPointer;

            /// <summary>各滚动容器的名字和内容位置。</summary>
            public readonly Dictionary<ScrollRect, (string Name, Vector2 Position)> Scrolls = new();

            public PressRecord(GameObject hit, ScreenPointer screenPointer)
            {
                ScreenPointer = screenPointer;
                foreach (var scroll in UnityEngine.Object.FindObjectsByType<ScrollRect>(FindObjectsSortMode.None))
                    Scrolls[scroll] = (scroll.name, ContentPosition(scroll));
                Hit = hit;
                if (hit == null)
                    return;
                var items = SceneNodes("m_rectItem", false, false);
                Cell = Cells().FirstOrDefault(cell => hit.transform.IsChildOf(cell.transform));
                Item = items.FirstOrDefault(item => hit.transform.IsChildOf(item.transform)) ??
                       (Cell == null ? null : items.FirstOrDefault(item => item.transform.IsChildOf(Cell.transform)));
            }
        }

        private sealed class FrameRecorder : MonoBehaviour
        {
            private void Update() => Record();
        }
    }
}
