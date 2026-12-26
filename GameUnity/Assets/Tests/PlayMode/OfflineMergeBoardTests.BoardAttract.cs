using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 合成吸引的棋盘表现（spec #495，票 #499）：检查间隔到点后被选中的一对棋子朝对方偏移并放大、一轮两次脉冲，画在其他格子上面而格子不动，
/// 各种打断在“停止复位时长”内回到原位原大小，无关刷新不重启，开局入场结束后才起播。候选、优先级、计时由 GameClientTests 的 BoardAttract 用例覆盖。
/// 配置用 <see cref="BoardAttractConfigMgr.OverrideForTests"/> 给受控值（公共夹具默认把检查间隔设得极大，其他用例不受吸引影响），
/// 预期从受控值和格子的实际宽度推导，统一在格子坐标系里量：位移以格宽为单位，大小是相对格子里原大小的倍数。
/// 吸引中的棋子挂在飞行层，所以这些用例不用以“飞行层没有棋子”为条件的等待（<see cref="WaitSettled"/>、<see cref="WaitForPresentation"/>）。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：O、A 是同种产品 p（竖直相邻，唯一一对）；X 是第 1 天唯一订单要的 q（订单底板，不参与）；D 是另一种产品 w；
    // 其余是空格。第 2 天的订单要棋盘上没有的 u，换天后这一对仍可吸引。
    private const int ATTRACT_O = 15, ATTRACT_A = 22, ATTRACT_X = 26, ATTRACT_D = 25, ATTRACT_EMPTY = 16, ATTRACT_FREE = 30,
        ATTRACT_FREE2 = 31, ATTRACT_CORNER = 8;
    // half 版棋盘里 O、A 左右两侧的四格（放无关棋子 u）。右侧的 ATTRACT_RIGHT_OF_O 就是 ATTRACT_EMPTY：half 版里它不再是空格。
    private const int ATTRACT_LEFT_OF_O = 14, ATTRACT_RIGHT_OF_O = ATTRACT_EMPTY, ATTRACT_LEFT_OF_A = 21, ATTRACT_RIGHT_OF_A = 23;
    private static readonly string[] s_attractOneShotEffects =
        { "m_goLandingRing", "m_goMergeHalo", "m_goHighTierLanding", "m_goOriginHint", "m_goMergeBurst", "m_goCanMerge" };

    /// <summary>受控的吸引配置：各段时长固定，检查间隔、位移比例和放大倍数按用例给。</summary>
    private static BoardAttractConfig AttractConfig(float interval = 0.6f, float ratio = 0.3f, float peak = 1.5f) => new()
    {
        CheckIntervalSeconds = interval, MoveCellRatio = ratio, PeakScale = peak, PullSeconds = 0.25f, ReturnSeconds = 0.2f,
        PulseGapSeconds = 0.1f, TailSeconds = 0.2f, StopSeconds = 0.4f
    };

    /// <summary>一轮的秒数：两次脉冲（拉出加收回）、脉冲间隔、尾停。</summary>
    private static float AttractRound(BoardAttractConfig config) =>
        2 * (config.PullSeconds + config.ReturnSeconds) + config.PulseGapSeconds + config.TailSeconds;

    /// <summary>一格的棋子节点（开局在格子里时取）、格子根和棋子在格子里的父节点；棋子挂到飞行层后仍按这三个量取姿态。</summary>
    private sealed class AttractNode
    {
        public readonly int Index;
        public readonly RectTransform Cell, Home, Item;

        public AttractNode(int index)
        {
            Index = index;
            var cell = Find($"MergeCell{index}");
            Cell = (RectTransform)cell.transform;
            Home = (RectTransform)Find(cell, "ItemRoot").transform;
            Item = CellItem(index);
        }

        public bool InFly => Item.parent.name == "m_tfFly";

        public bool AtHome => Item.parent == Home;

        /// <summary>棋子相对格子里原位的位移（格子坐标系，格宽为单位）与相对原大小的倍数。</summary>
        public (Vector2 Offset, float Scale) Pose => (
            (Vector2)(Cell.InverseTransformPoint(Item.position) - Cell.InverseTransformPoint(Home.position)) / Cell.rect.width,
            Item.lossyScale.x / Home.lossyScale.x);

        /// <summary>棋子回到格子：挂在格子里、原位原大小，没有本格的残留补间。</summary>
        public void AssertAtHome(string what)
        {
            Assert.That(AtHome, Is.True, $"{what}：格 {Index} 的棋子挂回格子");
            Assert.That(Vector3.Distance(Item.localScale, Vector3.one), Is.LessThan(1e-3f), $"{what}：格 {Index} 原大小");
            Assert.That(Item.anchoredPosition.magnitude, Is.LessThan(1e-3f), $"{what}：格 {Index} 原位");
            Assert.That(DOTween.TweensByTarget(Home) ?? new List<Tween>(), Is.Empty, $"{what}：格 {Index} 没有残留补间");
        }

        /// <summary>吸引不放特效：棋子与格子里的一次性特效节点都没有激活。</summary>
        public void AssertNoOneShotEffects()
        {
            foreach (string effect in s_attractOneShotEffects)
            {
                foreach (var root in new[] { Item.gameObject, Cell.gameObject })
                {
                    if (Exists(root, effect))
                        Assert.That(Find(root, effect).activeSelf, Is.False, $"格 {Index} 的 {effect} 未激活");
                }
            }
        }
    }

    /// <summary>棋子在“拉出到峰值”这段里：位移与放大都到了峰值倍数的这个比例以上。</summary>
    private static bool AtPeak(AttractNode node, BoardAttractConfig config, float share = 0.98f)
    {
        var pose = node.Pose;
        return pose.Offset.magnitude >= config.MoveCellRatio * share && pose.Scale >= 1 + (config.PeakScale - 1) * share;
    }

    // ———— BoardAttractPullsThePairTogetherAndBack ————

    [UnityTest]
    public IEnumerator BoardAttractPullsThePairTogetherAndBack() => Run(OnPointerBoard(BoardAttractPullSteps, ArrangeAttractBoard));

    private static IEnumerator BoardAttractPullSteps(IMergeBoardSession session)
    {
        var a = new AttractNode(ATTRACT_O);
        var b = new AttractNode(ATTRACT_A);
        Assert.That(Vector3.Distance(a.Item.position, a.Home.position), Is.LessThan(0.01f), "棋子在格子里时位于格子里的原位");
        using var feedback = new FeedbackLog();
        var production = TbBoardAttractConfig.Instance.Data;
        // 两组不同的受控值；取图时再加一组正式的幅度，看真实观感（断言照样按这一组的受控值推导）。
        var cases = new List<(float Ratio, float Peak)> { (0.3f, 1.5f), (0.2f, 1.25f) };
        if (Shooting)
            cases.Add((production.MoveCellRatio, production.PeakScale));
        var peaks = new List<float>();
        foreach (var (ratio, peak) in cases)
        {
            var config = AttractConfig(ratio: ratio, peak: peak);
            using var scope = BoardAttractConfigMgr.OverrideForTests(config);
            // 按下和抬手在同一帧里，计时从这一刻重新累计（Tap 返回时多半又过了一帧，帧长不定，不从返回后算）。
            float tapped = Time.unscaledTime;
            yield return Tap(ATTRACT_EMPTY);
            yield return WaitFor(() => a.AtHome && b.AtHome, "上一组的棋子复位", config.StopSeconds + 0.2f);
            var mark = feedback.Mark();
            yield return WaitFor(() => a.InFly && b.InFly, "等满一个检查间隔后起播", config.CheckIntervalSeconds + 2);
            float start = Time.unscaledTime;
            Assert.That(start - tapped, Is.GreaterThanOrEqualTo(config.CheckIntervalSeconds - 0.1f), "满一个间隔才播");

            var samples = new List<(float Time, Vector2 OffsetA, float ScaleA, Vector2 OffsetB, float ScaleB)>();
            bool shot = false;
            float round = AttractRound(config);
            while (Time.unscaledTime - start < round - 0.05f)
            {
                Assert.That(a.InFly && b.InFly, Is.True, "播放中棋子画在飞行层");
                var poseA = a.Pose;
                var poseB = b.Pose;
                samples.Add((Time.unscaledTime - start, poseA.Offset, poseA.Scale, poseB.Offset, poseB.Scale));
                a.AssertNoOneShotEffects();
                b.AssertNoOneShotEffects();
                if (Shooting && !shot && ratio == production.MoveCellRatio && AtPeak(a, config, 0.99f))
                {
                    shot = true;
                    yield return Capture("board-attract-peak");
                }
                yield return null;
            }

            // 朝对方格子中心的方向：两格的方向相反，峰值位移 = 位移距离 × 格宽、峰值大小 = 放大倍数。
            Vector2 towardB = a.Cell.InverseTransformPoint(b.Home.position) - a.Cell.InverseTransformPoint(a.Home.position);
            var best = samples.OrderByDescending(sample => sample.OffsetA.magnitude).First();
            Assert.That(best.OffsetA.magnitude, Is.InRange(config.MoveCellRatio * 0.95f, config.MoveCellRatio * 1.01f), "A 的峰值位移");
            Assert.That(best.OffsetB.magnitude, Is.InRange(config.MoveCellRatio * 0.95f, config.MoveCellRatio * 1.01f), "B 的峰值位移");
            Assert.That(Vector2.Dot(best.OffsetA.normalized, towardB.normalized), Is.GreaterThan(0.99f), "A 朝 B 偏移");
            Assert.That(Vector2.Dot(best.OffsetB.normalized, -towardB.normalized), Is.GreaterThan(0.99f), "B 朝 A 偏移");
            Assert.That(samples.Max(sample => sample.ScaleA), Is.InRange(config.PeakScale * 0.97f, config.PeakScale * 1.005f), "A 的峰值大小");
            Assert.That(samples.Max(sample => sample.ScaleB), Is.InRange(config.PeakScale * 0.97f, config.PeakScale * 1.005f), "B 的峰值大小");
            peaks.Add(best.OffsetA.magnitude);

            // 一轮内两次脉冲：位移向上穿过峰值的 80% 恰好两次；尾停时回到原位原大小。
            float level = config.MoveCellRatio * 0.8f;
            for (int i = 1, pulses = 0; i <= samples.Count; i++)
            {
                if (i == samples.Count)
                {
                    Assert.That(pulses, Is.EqualTo(2), "一轮两次脉冲");
                    break;
                }
                if (samples[i - 1].OffsetA.magnitude < level && samples[i].OffsetA.magnitude >= level)
                    pulses++;
            }
            var tail = samples.Where(sample => sample.Time > round - config.TailSeconds + 0.08f && sample.Time < round - 0.08f).ToArray();
            Assert.That(tail, Is.Not.Empty, "尾停里有采样");
            foreach (var sample in tail)
            {
                Assert.That(sample.OffsetA.magnitude, Is.LessThan(0.01f), "尾停回到原位");
                Assert.That(sample.ScaleA, Is.EqualTo(1f).Within(0.01f), "尾停回到原大小");
            }
            Assert.That(feedback.CountSince(mark), Is.Zero, "吸引没有音效和触感请求");
        }
        Assert.That(peaks[0], Is.GreaterThan(peaks[1] * 1.2f), "两组受控值下幅度随之变化");
    }

    // ———— BoardAttractDrawsThePairAboveOtherCellsWithoutMovingCells ————

    [UnityTest]
    public IEnumerator BoardAttractDrawsThePairAboveOtherCellsWithoutMovingCells() =>
        Run(OnPointerBoard(BoardAttractLayerSteps, (production, tables) => ArrangeAttractBoard(production, tables, half: true)));

    private static IEnumerator BoardAttractLayerSteps(IMergeBoardSession session)
    {
        // 放大到 1.8 倍，棋子才会盖到相邻格子上；位移取一般值。
        var config = AttractConfig(peak: 1.8f);
        using var scope = BoardAttractConfigMgr.OverrideForTests(config);
        int count = session.State.Cells.Count;
        var all = Enumerable.Range(0, count).Select(index => new AttractNode(index)).ToArray();
        var a = all[ATTRACT_O];
        var b = all[ATTRACT_A];
        var others = all.Where(node => node != a && node != b && session.State.Cells[node.Index] != 0).ToArray();
        Assert.That(session.State.States[ATTRACT_A], Is.EqualTo(CellState.HalfMask), "A 在半遮罩格");
        var positions = all.Select(node => node.Cell.position).ToArray();
        // 半遮罩罩层与棋子图是棋子节点的子节点，罩层在上；播放前后的同级顺序一致。
        int Overlay(AttractNode node) => Find(node.Item.gameObject, "m_goHalfMask").transform.GetSiblingIndex();
        int Icon(AttractNode node) => Find(node.Item.gameObject, "m_imgPiece").transform.GetSiblingIndex();
        int[] restOverlay = { Overlay(a), Overlay(b) }, restIcon = { Icon(a), Icon(b) };
        int restChildren = a.Home.childCount;
        Assert.That(Find(b.Item.gameObject, "m_goHalfMask").activeSelf, Is.True, "半遮罩格显示罩层");
        Assert.That(restOverlay[1], Is.GreaterThan(restIcon[1]), "罩层盖在棋子图上");

        yield return Tap(ATTRACT_CORNER);
        yield return WaitFor(() => a.InFly && b.InFly, "起播", config.CheckIntervalSeconds + 2);
        bool covered = false;
        float start = Time.unscaledTime;
        while (Time.unscaledTime - start < AttractRound(config) - 0.05f)
        {
            // 半遮罩的一对优先：普通组合不播，其余格的棋子都在原格。
            foreach (var node in others)
                Assert.That(node.AtHome, Is.True, $"格 {node.Index} 的棋子不参与吸引");
            for (int i = 0; i < count; i++)
                Assert.That(Vector3.Distance(all[i].Cell.position, positions[i]), Is.LessThan(0.01f), $"格子 {i} 的位置不变");
            foreach (var node in new[] { a, b })
            {
                Assert.That(Overlay(node), Is.EqualTo(node == a ? restOverlay[0] : restOverlay[1]), "播放中罩层的同级顺序不变");
                Assert.That(Icon(node), Is.EqualTo(node == a ? restIcon[0] : restIcon[1]), "播放中棋子图的同级顺序不变");
            }
            if (AtPeak(a, config, 0.97f) && AtPeak(b, config, 0.97f))
            {
                // 放大到盖住相邻格子时，重叠处最上层是这枚棋子自己（含半遮罩格的那枚的罩层）。
                foreach (var node in new[] { a, b })
                {
                    // 棋子节点自己是接收点击的那块图，它的范围与相邻格重叠的部分取中心点。
                    var itemRect = ScreenRectOf(node.Item);
                    foreach (var other in others)
                    {
                        var overlap = Rect.MinMaxRect(Mathf.Max(itemRect.xMin, ScreenRect(other.Index).xMin),
                            Mathf.Max(itemRect.yMin, ScreenRect(other.Index).yMin), Mathf.Min(itemRect.xMax, ScreenRect(other.Index).xMax),
                            Mathf.Min(itemRect.yMax, ScreenRect(other.Index).yMax));
                        if (overlap.width < 2 || overlap.height < 2)
                            continue;

                        covered = true;
                        var top = RaycastTop(overlap.center);
                        var hits = new List<UnityEngine.EventSystems.RaycastResult>();
                        UnityEngine.EventSystems.EventSystem.current.RaycastAll(
                            new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
                                { position = overlap.center }, hits);
                        // 两枚都盖过去的地方（斜对角的相邻格）最上层可能是另一枚，都是这一对的棋子。
                        Assert.That(top.transform.IsChildOf(a.Item) || top.transform.IsChildOf(b.Item), Is.True,
                            $"棋子 {node.Index} 与格 {other.Index} 重叠处画在上面，命中依次是 " +
                            string.Join("，", hits.Select(hit => $"{hit.gameObject.name}（父 {hit.gameObject.transform.parent.name}，深度 {hit.depth}）")));
                    }
                }
            }
            yield return null;
        }
        Assert.That(covered, Is.True, "峰值时棋子盖到了其他格子上");

        // 停止（按下棋盘格）：复位期间仍在上面，之后棋子回到所在格，层次与播放前一致，格子位置仍不变。
        yield return Tap(ATTRACT_CORNER);
        yield return WaitFor(() => a.AtHome && b.AtHome, "停止后回到所在格", config.StopSeconds + 0.2f);
        a.AssertAtHome("停止后");
        b.AssertAtHome("停止后");
        Assert.That(a.Home.childCount, Is.EqualTo(restChildren), "格子里的层级与播放前一致");
        Assert.That(a.Item.GetSiblingIndex(), Is.Zero, "棋子回到格子里的最底层");
        Assert.That(Overlay(a), Is.EqualTo(restOverlay[0]));
        Assert.That(Overlay(b), Is.EqualTo(restOverlay[1]));
        Assert.That(Icon(b), Is.EqualTo(restIcon[1]));
        for (int i = 0; i < count; i++)
            Assert.That(Vector3.Distance(all[i].Cell.position, positions[i]), Is.LessThan(0.01f), $"停止后格子 {i} 的位置不变");

        // 取图：正式的幅度下含半遮罩格的一对在播放中的峰值，和停止后的棋盘。
        if (Shooting)
        {
            var production = TbBoardAttractConfig.Instance.Data;
            var real = AttractConfig(ratio: production.MoveCellRatio, peak: production.PeakScale);
            using var realScope = BoardAttractConfigMgr.OverrideForTests(real);
            yield return Tap(ATTRACT_CORNER);
            yield return WaitFor(() => a.InFly && b.InFly, "取图：起播", real.CheckIntervalSeconds + 2);
            yield return WaitFor(() => AtPeak(a, real, 0.99f), "取图：拉到峰值", 2);
            yield return Capture("board-attract-halfmask-pair");
            yield return Tap(ATTRACT_CORNER);
            yield return WaitFor(() => a.AtHome && b.AtHome, "取图：停止后回到所在格", real.StopSeconds + 0.2f);
            yield return CaptureSettled("board-attract-stopped");
        }
    }

    // ———— BoardAttractResetsOnPressDragRefreshAndClose ————

    /// <summary>让吸引停下或换对的情形，每种一条用例，各自从头摆局面。</summary>
    public enum AttractStop
    {
        /// <summary>按下棋盘格。</summary>
        Press,

        /// <summary>拖动别的棋子。</summary>
        DragAnother,

        /// <summary>抓住这一对里的一枚。</summary>
        GrabThePair,

        /// <summary>到点换成另一对。</summary>
        PairChanges,

        /// <summary>这一对被合掉。</summary>
        MergedAway,

        /// <summary>领取日奖励换天，棋盘整盘模态。</summary>
        DayClaimed,

        /// <summary>关闭棋盘页。</summary>
        BoardClosed
    }

    [UnityTest]
    public IEnumerator BoardAttractResetsOnPressDragRefreshAndClose([Values] AttractStop stop) =>
        Run(OnPointerBoard(session => BoardAttractResetSteps(session, stop), ArrangeAttractBoard));

    private static IEnumerator BoardAttractResetSteps(IMergeBoardSession session, AttractStop stop)
    {
        // 间隔取长一点：换对后的观察窗口里不会碰上再下一次检查。
        var config = AttractConfig(interval: 1f);
        using var scope = BoardAttractConfigMgr.OverrideForTests(config);
        using var touch = new VirtualTouch();
        var nodes = new[] { new AttractNode(ATTRACT_O), new AttractNode(ATTRACT_A), new AttractNode(ATTRACT_FREE) };
        float within = config.StopSeconds + 0.15f;
        int p = session.State.Cells[ATTRACT_O];

        yield return stop switch
        {
            AttractStop.Press => Press(),
            AttractStop.DragAnother => DragAnother(),
            AttractStop.GrabThePair => GrabThePair(),
            AttractStop.PairChanges => PairChanges(),
            AttractStop.MergedAway => MergedAway(),
            AttractStop.DayClaimed => DayClaimed(),
            _ => BoardClosed()
        };
        // 停下以后还能再起播。
        if (stop != AttractStop.BoardClosed)
            yield return StartAttract();

        // 全部回到格子后重新计时，再等满一个间隔，恰有两格在播。
        IEnumerator StartAttract()
        {
            yield return Tap(ATTRACT_EMPTY);
            yield return WaitFor(() => nodes.All(node => node.AtHome), "上一次的棋子复位", within);
            yield return WaitFor(() => nodes.Count(node => node.InFly) == 2, "起播", config.CheckIntervalSeconds + 2);
        }

        AttractNode[] Playing() => nodes.Where(node => node.InFly).ToArray();

        // 复位期间仍在飞行层、位移只减不增，在复位时长内回到原位原大小。
        IEnumerator Press()
        {
            yield return StartAttract();
            yield return touch.Press(1, CellCenter(ATTRACT_FREE));
            var playing = Playing();
            Assert.That(playing, Has.Length.EqualTo(2), "复位期间仍画在飞行层");
            float pressed = Time.unscaledTime, last = playing[0].Pose.Offset.magnitude;
            while (playing.Any(node => !node.AtHome))
            {
                Assert.That(Time.unscaledTime - pressed, Is.LessThan(within), "按下后在复位时长内回到格子");
                float now = playing[0].AtHome ? 0 : playing[0].Pose.Offset.magnitude;
                Assert.That(now, Is.LessThanOrEqualTo(last + 0.005f), "复位中位移只减不增");
                last = now;
                yield return null;
            }
            foreach (var node in playing)
                node.AssertAtHome("按下后");
            yield return touch.Release(1);
        }

        IEnumerator DragAnother()
        {
            yield return StartAttract();
            var playing = Playing();
            yield return touch.Press(1, CellCenter(ATTRACT_D));
            yield return touch.Move(1, CellCenter(ATTRACT_FREE2));
            yield return WaitFor(() => playing.All(node => node.AtHome), "开始拖动后回到格子", within);
            foreach (var node in playing)
                node.AssertAtHome("拖动别的棋子");
            yield return touch.Release(1);
            yield return WaitSettled();
        }

        // 从原位拿起（按拿起倍数，不叠吸引的放大），另一枚回到原位。
        IEnumerator GrabThePair()
        {
            var lift = BoardGestureConfigMgr.Instance.Config.LiftScale;
            yield return StartAttract();
            var playing = Playing();
            var grabbed = playing[0];
            var partner = playing[1];
            yield return WaitFor(() => grabbed.Pose.Offset.magnitude > config.MoveCellRatio * 0.5f, "棋子拉出了一半以上", 2);
            yield return touch.Press(1, ScreenOf(grabbed.Item));
            yield return touch.Move(1, OffBoard());
            Assert.That(grabbed.InFly, Is.True, "拿起的棋子在飞行层");
            Assert.That(grabbed.Pose.Scale, Is.EqualTo(lift).Within(0.01f), "按拿起倍数，不叠吸引的放大");
            yield return WaitFor(() => partner.AtHome, "另一枚回到格子", within);
            partner.AssertAtHome("抓住这一对的一枚");
            yield return touch.Release(1);
            yield return WaitFor(() => grabbed.AtHome, "盘外松手后收拢回格", 3);
            grabbed.AssertAtHome("收拢后");
        }

        // 三枚同种 p 轮流，上一对的复位不影响新一对起播。
        IEnumerator PairChanges()
        {
            yield return PutPiece(session, ATTRACT_FREE, p);
            yield return StartAttract();
            var first = Playing();
            var entering = new AttractNode[0];
            yield return WaitFor(() => (entering = nodes.Where(node => node.InFly && !first.Contains(node)).ToArray()).Length == 1,
                "到点换对", config.CheckIntervalSeconds + 2);
            var incoming = entering[0];
            float swapped = Time.unscaledTime;
            var stayed = new HashSet<AttractNode>(first);
            float incomingPeak = 0;
            while (Time.unscaledTime - swapped < within)
            {
                foreach (var node in first.Where(node => node.AtHome).ToArray())
                {
                    if (Time.unscaledTime - swapped < 0.05f)
                        Assert.Fail($"换对当帧格 {node.Index} 不应已回到格子");
                    stayed.Remove(node);
                }
                incomingPeak = Mathf.Max(incomingPeak, incoming.Pose.Offset.magnitude);
                yield return null;
            }
            Assert.That(stayed.Count, Is.EqualTo(1), "上一对里留下的一格从当前姿态继续，没有回到格子");
            Assert.That(first.Count(node => node.AtHome), Is.EqualTo(1), "上一对里离开的一格在复位时长内回到格子");
            Assert.That(incomingPeak, Is.GreaterThanOrEqualTo(config.MoveCellRatio * 0.95f), "新一对照常起播并拉到峰值");
            Assert.That(Playing(), Has.Length.EqualTo(2), "换对后仍是两格在播");
        }

        // 随后的刷新里两格都回到原位原大小。
        IEnumerator MergedAway()
        {
            yield return PutPiece(session, ATTRACT_FREE, p);
            yield return StartAttract();
            var merging = Playing();
            Assert.That(merging, Has.Length.EqualTo(2));
            Submit(session, MergeCommand.Drag(merging[0].Index, merging[1].Index), "合成吸引中的这一对");
            yield return WaitFor(() => merging.All(node => node.AtHome), "合掉后回到格子", within);
            // 合成目标格随后播回弹（改它的缩放），播完再核对原大小。
            yield return WaitForIdle();
            foreach (var node in merging)
                node.AssertAtHome("合掉后");

            // 补一枚，和剩下的那枚 p 又成一对。
            int free = nodes.First(node => session.State.Cells[node.Index] == 0).Index;
            yield return PutPiece(session, free, p);
        }

        // 整盘模态让这一对回到原位原大小；之前的订单交付是无关刷新，不打断。
        IEnumerator DayClaimed()
        {
            yield return StartAttract();
            var playing = Playing();
            int order = session.Rules.Days[0].OrderIds[0];
            Submit(session, MergeCommand.DeliverOrder(order), "交付 q");
            yield return WaitForIdle();
            Assert.That(playing.All(node => node.InFly), Is.True, "订单交付不打断这一对");
            Submit(session, MergeCommand.ClaimDayReward(), "领取日奖励");
            Assert.That(IntroBoard().Idle, Is.False, "换天期间棋盘整盘模态");
            yield return WaitFor(() => playing.All(node => node.AtHome), "整盘模态打开后回到格子", within);
            foreach (var node in playing)
                node.AssertAtHome("整盘模态");
            yield return SkipForwardedPresentation();
        }

        // 没有本页启动的残留补间。
        IEnumerator BoardClosed()
        {
            yield return StartAttract();
            var running = Playing().SelectMany(node => DOTween.TweensByTarget(node.Home)).ToArray();
            Assert.That(running, Is.Not.Empty, "关页前吸引在播");
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            Assert.That(running.Any(tween => tween.active), Is.False, "关页后没有残留补间");
        }
    }

    // ———— BoardAttractKeepsPlayingThroughUnrelatedRefresh ————

    [UnityTest]
    public IEnumerator BoardAttractKeepsPlayingThroughUnrelatedRefresh() =>
        Run(OnPointerBoard(BoardAttractKeepSteps, ArrangeAttractBoard));

    private static IEnumerator BoardAttractKeepSteps(IMergeBoardSession session)
    {
        // 间隔比一轮长：观察的这一轮里不会碰上下一次检查（到点重播是另一回事）。
        var config = AttractConfig(interval: 1.5f);
        using var scope = BoardAttractConfigMgr.OverrideForTests(config);
        var pair = new[] { new AttractNode(ATTRACT_O), new AttractNode(ATTRACT_A) };
        yield return Tap(ATTRACT_EMPTY);
        yield return WaitFor(() => pair.All(node => node.InFly), "起播", config.CheckIntervalSeconds + 2);
        float start = Time.unscaledTime, round = AttractRound(config), level = config.MoveCellRatio * 0.5f;

        // 第一次拉出过半时，另一格落下一枚不成对的棋子（u 是第 2 天订单要的，第 1 天不显示订单底板，棋盘上只此一枚）。
        int u = session.Rules.Orders[session.Rules.Days[1].OrderIds[0]].Requirements[0].PieceId;
        string icon = TbMergePieceConfig.DataMap[u].Icon;
        yield return WaitFor(() => pair.All(node => node.Pose.Offset.magnitude > level), "拉出过半", config.PullSeconds + 0.2f);
        Submit(session, MergeCommand.GmPutPiece(ATTRACT_FREE, u, 0), "另一格落下 u");

        // 从落子到这一轮播完逐帧采样位移。时刻都从起播算：中途重启会多一次脉冲，或赶不上尾停。
        float shown = -1;
        var samples = new List<(float Time, float[] Offsets)>();
        while (Time.unscaledTime - start < round - 0.05f)
        {
            float now = Time.unscaledTime - start;
            Assert.That(pair.All(node => node.InFly), Is.True, "这一对仍在飞行层");
            if (shown < 0 && IconName(ATTRACT_FREE) == icon)
                shown = now;
            samples.Add((now, pair.Select(node => node.Pose.Offset.magnitude).ToArray()));
            yield return null;
        }
        Assert.That(session.State.Cells[ATTRACT_FREE], Is.EqualTo(u), "产物已落地");
        Assert.That(shown, Is.InRange(0, round - config.TailSeconds), "这一格在尾停之前显示出新棋子");

        // 缓动最快的一刻是平均速度的 2 倍，相邻两帧的位移变化不超过按它走一帧的距离。
        float fastest = 2 * config.MoveCellRatio / Mathf.Min(config.PullSeconds, config.ReturnSeconds);
        for (int k = 0; k < pair.Length; k++)
        {
            int pulses = 0;
            for (int i = 1; i < samples.Count; i++)
            {
                float before = samples[i - 1].Offsets[k], after = samples[i].Offsets[k];
                Assert.That(Mathf.Abs(after - before), Is.LessThanOrEqualTo(fastest * (samples[i].Time - samples[i - 1].Time) + 0.01f),
                    $"格 {pair[k].Index} 第 {samples[i].Time:0.000} 秒接着上一帧走，没有跳回起点");
                if (before < level && after >= level)
                    pulses++;
            }
            Assert.That(pulses, Is.EqualTo(1), $"格 {pair[k].Index} 落子后只剩第二次脉冲，没有重启");
            var tail = samples.Where(sample => sample.Time > round - config.TailSeconds + 0.08f && sample.Time < round - 0.08f).ToArray();
            Assert.That(tail, Is.Not.Empty, "尾停里有采样");
            Assert.That(tail.Max(sample => sample.Offsets[k]), Is.LessThan(0.01f), $"格 {pair[k].Index} 从起播算准点走到尾停");
        }
    }

    // ———— BoardAttractClearsHintParticlesWhenItStarts ————

    /// <summary>提示粒子（来源 HintDuration）收起前的秒数；检查间隔小于它，点数量角标后的起播才会落在粒子还亮着的窗口里。</summary>
    private const float ATTRACT_HINT_PARTICLE_SECONDS = 1.5f;

    [UnityTest]
    public IEnumerator BoardAttractClearsHintParticlesWhenItStarts() =>
        Run(OnPointerBoard(BoardAttractHintParticleSteps, ArrangeAttractBoard));

    private static IEnumerator BoardAttractHintParticleSteps(IMergeBoardSession session)
    {
        var config = AttractConfig();
        Assert.That(config.CheckIntervalSeconds, Is.LessThan(ATTRACT_HINT_PARTICLE_SECONDS), "间隔小于提示粒子的时长，起播时粒子还没到点收起");
        using var scope = BoardAttractConfigMgr.OverrideForTests(config);
        var a = new AttractNode(ATTRACT_O);
        var b = new AttractNode(ATTRACT_A);
        int p = session.State.Cells[ATTRACT_O];

        // 详情页里点数量角标关回棋盘：这一对（同种 p）的提示粒子播起来（粒子挂在棋子节点下，棋子在不在飞行层都按棋子节点找）。
        bool Lit(AttractNode node) => EffectIn(node.Item.gameObject, "m_goOriginHint") is { activeSelf: true };
        yield return OpenDetailFromInfoBar(ATTRACT_O);
        yield return Click(Find(ChainCard(p), "m_btnDetailCardCount"));
        float hinted = Time.unscaledTime;
        yield return WaitFor(() => Lit(a) && Lit(b), "点角标后两格的提示粒子播起来", 1);

        // 吸引（重新）起播时提示粒子随之收起：收起发生在粒子自己的时长到点之前，之后吸引中两格的一次性特效节点都未激活。
        yield return WaitFor(() => !Lit(a) && !Lit(b), "吸引起播时收起提示粒子", ATTRACT_HINT_PARTICLE_SECONDS);
        float cleared = Time.unscaledTime - hinted;
        Assert.That(cleared, Is.LessThan(ATTRACT_HINT_PARTICLE_SECONDS - 0.1f), "收起早于提示粒子自己的到点时间");
        yield return WaitFor(() => a.InFly && b.InFly, "吸引在飞行层播放", config.CheckIntervalSeconds + 2);
        for (int frame = 0; frame < 5; frame++)
        {
            a.AssertNoOneShotEffects();
            b.AssertNoOneShotEffects();
            yield return null;
        }
    }

    // ———— BoardAttractWaitsForTheIntro ————

    [UnityTest]
    public IEnumerator BoardAttractWaitsForTheIntro() => Run(OnPointerBoard(BoardAttractIntroSteps, ArrangeAttractBoard));

    private static IEnumerator BoardAttractIntroSteps(IMergeBoardSession session)
    {
        var config = AttractConfig();
        using var scope = BoardAttractConfigMgr.OverrideForTests(config);
        var board = IntroBoard();
        var a = new AttractNode(ATTRACT_O);
        var b = new AttractNode(ATTRACT_A);
        yield return Tap(ATTRACT_EMPTY);
        board.HideForIntro();
        yield return null;

        // 藏起来：等够两个间隔也不播。
        float hidden = Time.unscaledTime;
        while (Time.unscaledTime - hidden < config.CheckIntervalSeconds * 2)
        {
            Assert.That(a.InFly || b.InFly, Is.False, "入场藏起来时不起播");
            yield return null;
        }

        // 播放中：整个入场期间不起播；入场结束后满一个间隔才播。
        board.PlayIntro().Forget();
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Playing));
        while (!board.Intro.Idle)
        {
            Assert.That(a.InFly || b.InFly, Is.False, "入场播放中不起播");
            yield return null;
        }
        float finished = Time.unscaledTime;
        yield return WaitFor(() => a.InFly && b.InFly, "入场结束后满一个间隔起播", config.CheckIntervalSeconds + 2);
        Assert.That(Time.unscaledTime - finished, Is.GreaterThanOrEqualTo(config.CheckIntervalSeconds - 0.1f), "入场结束后满一个间隔才播");
    }

    // ———— 受控棋盘 ————

    /// <summary>
    /// BoardAttract 的受控棋盘，见 <see cref="ATTRACT_O"/> 处的说明。<paramref name="half"/> 时 A 在半遮罩格，另摆几对无关的棋子（普通组合）
    /// 围在这一对周围，用来核对优先组合独占与画在其他格子上面。
    /// </summary>
    private static void ArrangeAttractBoard(MergeRules production, MergeRuleSources tables) =>
        ArrangeAttractBoard(production, tables, half: false);

    private static void ArrangeAttractBoard(MergeRules production, MergeRuleSources tables, bool half)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).OrderBy(piece => piece.Id).ToArray();
        // 优先取合成不掉额外棋子的 p，免得掉落占掉用例要用的空格。
        var p = products.Where(piece => piece.MergeResultId != 0 && production.Pieces[piece.MergeResultId].MergeResultId != 0)
            .OrderBy(piece => piece.AfterMergeDrops.Count + production.Pieces[piece.MergeResultId].AfterMergeDrops.Count).First();
        var chains = products.Where(piece => piece.ChainId != p.ChainId).GroupBy(piece => piece.ChainId).Select(group => group.First())
            .Take(3).ToArray();
        int q = chains[0].Id, w = chains[1].Id, u = chains[2].Id;
        ArrangeCells(production, tables, index => index switch
        {
            ATTRACT_O => (p.Id, CellState.Normal),
            ATTRACT_A => (p.Id, half ? CellState.HalfMask : CellState.Normal),
            ATTRACT_X => (q, CellState.Normal),
            ATTRACT_D => (w, CellState.Normal),
            ATTRACT_LEFT_OF_O or ATTRACT_RIGHT_OF_O or ATTRACT_LEFT_OF_A or ATTRACT_RIGHT_OF_A when half => (u, CellState.Normal),
            _ => (0, CellState.Empty)
        });
        int id = production.Orders.Keys.Max() + 1;
        RewardEntry Gold(int count) => new(RewardType.Gold, 0, count);
        tables.Orders = new[]
        {
            new MergeOrder(id, new[] { new PieceCount(q, 1) }, System.Array.Empty<RewardEntry>()),
            new MergeOrder(id + 1, new[] { new PieceCount(u, 1) }, System.Array.Empty<RewardEntry>())
        };
        tables.Days = new[] { new MergeDay(1, new[] { Gold(1) }, new[] { id }), new MergeDay(2, new[] { Gold(1) }, new[] { id + 1 }) };
    }
}
