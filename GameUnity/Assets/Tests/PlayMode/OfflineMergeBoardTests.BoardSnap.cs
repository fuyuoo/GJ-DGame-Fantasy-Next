using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 拖动落点与合成提示（spec #266 BoardSnap，票 #270）：原始指针经当前相机换算到各格局部矩形，按普通范围、合成范围、格缝与同距、
/// 合成优先求唯一落点；只有合法合成提示（半遮罩可以，链顶、气泡目标、锁格、遮罩不行），换目标、移出、状态变化与中断立即撤销，
/// 松手重判。提示连拍放大与 2/4/1 帧摆动。背包命中只尝试入包，拦截输入的窗口不穿透。
/// 判定本身的边界由 GameClientTests 的 BoardSnap 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：源格 S 与上方两格是同种可合成产品 p（p 的合成结果 r 也能合成），半遮罩 p、普通遮罩 p、两枚链顶 t、
    // 一对用来锁格的 p 和一枚 r；其余为空格。行列：下标 = 行 × 7 + 列。
    private const int SNAP_S = 22, SNAP_UP = 15, SNAP_UP2 = 8, SNAP_LEFT = 14, SNAP_RIGHT = 16, SNAP_HALF = 24,
        SNAP_BUBBLE = 29, SNAP_MASK = 36, SNAP_TOP_A = 38, SNAP_TOP_B = 39, SNAP_LOCK_A = 43, SNAP_LOCK_B = 44, SNAP_RESULT = 46;

    /// <summary>
    /// 真实盘面上的范围与优先级（同步派发手势）：竖向格缝两格同距取显示顺序靠前的；离空格更近、但在合成范围内的合法合成格优先；
    /// 合成范围与普通范围的边界两侧（±0.5 局部单位）落点不同。松手按同一判定提交：移动、合成或回源。
    /// 换配置（合成额外范围 0）与短屏（棋盘缩到 0.8 倍）后仍由原始指针按局部单位决定落点。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSnapRangesSeamsAndPriorityDecideTheRelease() =>
        Run(OnPointerBoard(BoardSnapRangesSteps, ArrangeSnapBoard));

    private static IEnumerator BoardSnapRangesSteps(IMergeBoardSession session)
    {
        var config = BoardGestureConfigMgr.Instance.Config;
        float padding = config.TargetEdgePadding, ratio = config.TargetResponseRatio, extra = config.MergeExtraDistance;
        var board = (RectTransform)Find("m_rectBoard").transform;
        var boardScale = board.localScale;
        using var log = new CommitLog(session);
        int p = session.State.Cells[SNAP_S];
        Vector2 seam = (CellCenter(SNAP_UP2) + CellCenter(SNAP_UP)) / 2;
        try
        {
            // 受控范围（与 spec #266 的生产值相同）：普通范围半格 75 + 5，合成范围再加 30，下面的边界偏移按它算，生产调数不影响本用例。
            config.TargetEdgePadding = 5;
            config.TargetResponseRatio = 1;
            config.MergeExtraDistance = 30;

            var pointer = ScreenPointer.Press(CellCenter(SNAP_S), Find($"MergeCell{SNAP_S}"));
            pointer.MoveTo(seam);
            Assert.That(Settling(), Is.True, "拿起");
            Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_UP2 }), "竖向格缝两格同距、都能合成：提示显示顺序靠前的");
            pointer.MoveTo(LocalPoint(SNAP_UP, new Vector2(105, 0)));
            Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_UP }), "离空格更近、离合成格 105 局部单位：合成格优先");
            pointer.MoveTo(LocalPoint(SNAP_UP, new Vector2(109.5f, 0)));
            Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_UP }), "合成范围边界内");
            pointer.MoveTo(LocalPoint(SNAP_UP, new Vector2(110.5f, 0)));
            Assert.That(MergeHints(), Is.Empty, "合成范围边界外不提示");
            pointer.MoveTo(OffBoard());
            Assert.That(MergeHints(), Is.Empty, "盘外不提示");
            pointer.Release();
            yield return WaitSettled();
            Assert.That(log.Drags, Is.Empty, "盘外松手不提交");

            // 松手按同一判定：合成范围外落到最近的空格（移动）；普通范围边界两侧一侧移动、一侧回源。
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_UP, new Vector2(110.5f, 0)));
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_RIGHT)), "合成范围外落到最近的空格");
            yield return Drag(SNAP_RIGHT, SNAP_S);
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_LEFT, new Vector2(-80.5f, 0)));
            Assert.That(session.State.Cells[SNAP_S], Is.EqualTo(p), "普通范围外回源");
            int drags = log.Drags.Count;
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_LEFT, new Vector2(-79.5f, 0)));
            Assert.That(log.Drags.Skip(drags), Is.EqualTo(new[] { (SNAP_S, SNAP_LEFT) }), "普通范围边界内移动");
            yield return Drag(SNAP_LEFT, SNAP_S);

            // 短屏：棋盘缩到 0.8 倍，同样的局部偏移给出同样的落点。
            board.localScale = boardScale * 0.8f;
            yield return null;
            drags = log.Drags.Count;
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_LEFT, new Vector2(-80.5f, 0)));
            Assert.That(log.Drags.Count, Is.EqualTo(drags), "短屏普通范围外回源");
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_LEFT, new Vector2(-79.5f, 0)));
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_LEFT)), "短屏普通范围边界内移动");
            yield return Drag(SNAP_LEFT, SNAP_S);
            yield return Capture("board-snap-short-screen");
            board.localScale = boardScale;
            yield return null;

            // 换配置：合成额外范围为 0 时，离合成格 105 的指针不再提示，松手落到最近的空格。
            config.MergeExtraDistance = 0;
            pointer = ScreenPointer.Press(CellCenter(SNAP_S), Find($"MergeCell{SNAP_S}"));
            pointer.MoveTo(LocalPoint(SNAP_UP, new Vector2(105, 0)));
            Assert.That(MergeHints(), Is.Empty, "合成额外范围 0：105 不在合成范围");
            pointer.Release();
            yield return WaitSettled();
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_RIGHT)), "合成额外范围 0：落到最近的空格");
            config.MergeExtraDistance = 30;
            yield return Drag(SNAP_RIGHT, SNAP_S);

            // 格缝松手合成到显示顺序靠前的一格；合成格更远时仍合成到它。
            yield return SnapRelease(SNAP_S, seam);
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_UP2)), "格缝松手合成到靠前的一格");
            Assert.That(session.State.Cells[SNAP_UP2], Is.EqualTo(session.Rules.Pieces[p].MergeResultId));
            yield return WaitForIdle();
            yield return PutPiece(session, SNAP_S, p);
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_UP, new Vector2(105, 0)));
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_UP)), "合成格更远但在范围内：合成");
            Assert.That(session.State.Cells[SNAP_UP], Is.EqualTo(session.Rules.Pieces[p].MergeResultId));
            yield return WaitForIdle();
        }
        finally
        {
            config.TargetEdgePadding = padding;
            config.TargetResponseRatio = ratio;
            config.MergeExtraDistance = extra;
            board.localScale = boardScale;
        }
    }

    /// <summary>
    /// 三档屏幕上拿起棋子沿全盘和盘外一圈移动（每格取 3×3 点）：合成提示与逐格扫描逐点相同；再在几处空格松手，落点也相同。
    /// 扫描参照是 #542 之前的判定，写在用例里（<see cref="FullScanTarget"/>）。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSnapPathMatchesTheFullScanOnEveryScreen() => Run(OnBoardScreens(BoardSnapPathSteps));

    private static IEnumerator BoardSnapPathSteps(IMergeBoardSession session, RenderTexture target)
    {
        using var log = new CommitLog(session);
        int width = session.State.Width, count = session.State.Cells.Count;
        var effects = Enumerable.Range(0, count).Select(cell => CellNode(cell, "m_goCanMerge")).ToArray();
        var bag = (RectTransform)Find("m_btnBag").transform;
        var camera = bag.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var pointer = ScreenPointer.Press(CellCenter(SNAP_S), Find($"MergeCell{SNAP_S}"));
        pointer.MoveTo(CellCenter(SNAP_RIGHT));
        Assert.That(Settling(), Is.True, "拿起");

        int hinted = 0, samples = 0;
        for (int row = -3; row < count / width * 3 + 3; row++)
        for (int column = -3; column < width * 3 + 3; column++)
        {
            // 每格 150，取 -50、0、+50；盘外沿用最靠边的格子换算。
            int nearRow = Mathf.Clamp(Mathf.FloorToInt(row / 3f), 0, count / width - 1);
            int nearColumn = Mathf.Clamp(Mathf.FloorToInt(column / 3f), 0, width - 1);
            var at = LocalPoint(nearRow * width + nearColumn, new Vector2((column - nearColumn * 3 - 1) * 50, (nearRow * 3 + 1 - row) * 50));
            if (RectTransformUtility.RectangleContainsScreenPoint(bag, at, camera))
                continue;

            pointer.MoveTo(at);
            int expected = FullScanTarget(session, SNAP_S, at, camera, out bool merge);
            var shown = Enumerable.Range(0, count).Where(cell => effects[cell].activeSelf);
            AssertTraced(shown, Is.EqualTo(merge ? new[] { expected } : Array.Empty<int>()), $"{target.name} 指针 {at} 的合成提示");
            hinted += merge ? 1 : 0;
            samples++;
        }
        Debug.Log($"[BoardSnap] {target.name} 取样 {samples} 点，其中提示合成 {hinted} 点");
        Assert.That(hinted, Is.GreaterThan(20), "路径经过了合成格");
        pointer.MoveTo(OffBoard());
        pointer.Release();
        yield return WaitSettled();
        Assert.That(log.Drags, Is.Empty, "盘外松手不提交");

        // 松手落点：偏离格心、附近没有合成格的几处空格，棋子依次挪过去。
        int source = SNAP_S;
        foreach (var (cell, offset) in new[] { (30, new Vector2(60, -60)), (33, new Vector2(60, 60)), (12, new Vector2(-70, 74)) })
        {
            var at = LocalPoint(cell, offset);
            int expected = FullScanTarget(session, source, at, camera, out bool merge);
            Assert.That((expected, merge), Is.EqualTo((cell, false)), "用例取的是空格落点");
            yield return SnapRelease(source, at);
            Assert.That(log.Drags.Last(), Is.EqualTo((source, expected)), $"{target.name} 指针 {at} 的落点");
            source = expected;
        }
    }

    /// <summary>逐格扫描的落点参照：全部格子都量几何、都问共享核心会不会合成。没有落点为 -1。</summary>
    private static int FullScanTarget(IMergeBoardSession session, int source, Vector2 screen, Camera camera, out bool merge)
    {
        var config = BoardGestureConfigMgr.Instance.Config;
        var now = session.Project();
        int nearest = -1, merged = -1;
        float nearestDistance = float.PositiveInfinity, mergedDistance = float.PositiveInfinity;
        bool inRange = false;
        for (int cell = 0; cell < now.Cells.Count; cell++)
        {
            var node = (RectTransform)Find($"MergeCell{cell}").transform;
            var rect = node.rect;
            Assert.That(RectTransformUtility.ScreenPointToLocalPointInRectangle(node, screen, camera, out var point), Is.True);
            Vector2 offset = point - rect.center;
            float nx = offset.x / rect.width, ny = offset.y / rect.height, distance = nx * nx + ny * ny;
            var half = (rect.size * 0.5f + Vector2.one * config.TargetEdgePadding) * config.TargetResponseRatio;
            var reach = half + Vector2.one * config.MergeExtraDistance;
            if (distance < mergedDistance && Mathf.Abs(offset.x) <= reach.x && Mathf.Abs(offset.y) <= reach.y &&
                MergeCellAccess.CanMerge(session.Rules, now, source, cell))
                (merged, mergedDistance) = (cell, distance);
            if (distance < nearestDistance)
            {
                (nearest, nearestDistance) = (cell, distance);
                inRange = Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.y) <= half.y;
            }
        }
        merge = merged >= 0;
        return merge ? merged : inRange ? nearest : -1;
    }

    /// <summary>
    /// 经实际输入模块（虚拟触屏）：换目标、移出立即撤销；拦截输入的窗口盖住落点时不穿透。半遮罩合法合成提示，连拍放大 1.1 倍与
    /// 至少两轮 2/4/1 帧摆动，离开后复原。气泡目标、普通遮罩（最近的一格不可用时不改选旁边的空格）、链顶无提示，松手按原规则。
    /// 播放中的锁格不提示，播完（状态变化）就提示；切后台立即撤销。背包命中只尝试入包：气泡与满包回源，成功清选。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardSnapPreviewsOnlyLegalMergesAndUndoesThem() =>
        Run(OnPointerBoard(BoardSnapPreviewSteps, ArrangeSnapBoard));

    private static IEnumerator BoardSnapPreviewSteps(IMergeBoardSession session)
    {
        using var log = new CommitLog(session);
        using var touch = new VirtualTouch();
        int p = session.State.Cells[SNAP_S];

        // 换目标与移出。
        yield return touch.Press(1, CellCenter(SNAP_S));
        yield return touch.Move(1, CellCenter(SNAP_UP));
        Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_UP }), "悬停在同种棋子上提示合成");
        yield return touch.Move(1, CellCenter(SNAP_HALF));
        Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_HALF }), "换到半遮罩：旧目标撤销、新目标提示");
        yield return touch.Move(1, OffBoard());
        Assert.That(MergeHints(), Is.Empty, "移出撤销");
        yield return touch.Release(1);
        yield return WaitSettled();

        // 拦截输入的窗口：拿起后打开背包窗口，在被盖住的合成格上悬停不提示（与松手同一判定），在被盖住的格子上松手不穿透。
        yield return touch.Press(1, CellCenter(SNAP_S));
        yield return touch.Move(1, CellCenter(SNAP_RIGHT));
        yield return Click(Find("m_btnBag"));
        Assert.That(RaycastTop(CellCenter(SNAP_UP)).transform.IsChildOf(Find("m_gridBoard").transform), Is.False,
            "背包窗口盖住了合成格");
        yield return touch.Move(1, CellCenter(SNAP_UP));
        Assert.That(MergeHints(), Is.Empty, "窗口下的合成格不提示");
        yield return touch.Move(1, CellCenter(SNAP_RIGHT));
        Assert.That(RaycastTop(CellCenter(SNAP_RIGHT)).transform.IsChildOf(Find("m_gridBoard").transform), Is.False,
            "背包窗口盖住了落点");
        yield return touch.Release(1);
        yield return WaitSettled();
        Assert.That(log.Drags, Is.Empty, "窗口下的松手不提交");
        Assert.That(session.State.Cells[SNAP_S], Is.EqualTo(p), "棋子回到原格");
        GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        yield return null;

        // 半遮罩合法合成：提示粒子在播，图标放大 1.1 倍并按 2/4/1 帧摆动，逐帧核对至少两轮；离开后复原。
        var piece = CellNode(SNAP_HALF, "m_imgPiece").transform;
        var effect = CellNode(SNAP_HALF, "m_goCanMerge");
        Assert.That(effect.activeSelf, Is.False, "合成提示粒子默认关闭");
        yield return touch.Press(1, CellCenter(SNAP_S));
        yield return touch.Move(1, CellCenter(SNAP_HALF));
        Assert.That(effect.activeInHierarchy, Is.True, "半遮罩合成提示");
        yield return WaitFor(() => effect.GetComponentsInChildren<ParticleSystem>().Count(ps => ps.particleCount > 0) > 0,
            "提示粒子在播", 2);
        Assert.That(effect.GetComponentsInChildren<ParticleSystem>(true).Select(ps => ps.main.loop).ToArray(), Has.Length.EqualTo(6).And.All.True,
            "来源 BoardItemCanMergeEffect 的六个循环粒子");
        var wobble = DOTween.TweensByTarget(piece).OfType<Sequence>().Single();
        const float frame = 1f / 30f;
        var phases = new int[3];
        float start = Time.time;
        while (wobble.CompletedLoops() < 2 || Time.time - start < 0.5f)
        {
            float elapsed = wobble.Elapsed(false);
            float angle = Mathf.DeltaAngle(0, piece.localEulerAngles.z);
            int phase = elapsed < 2 * frame ? 0 : elapsed < 6 * frame ? 1 : 2;
            float expectedAngle = phase switch
            {
                0 => -10f * elapsed / (2 * frame),
                1 => -10f + 20f * (elapsed - 2 * frame) / (4 * frame),
                _ => 10f - 10f * (elapsed - 6 * frame) / frame
            };
            float expectedScale = phase == 0 ? 1 + 0.1f * elapsed / (2 * frame) : 1.1f;
            AssertTraced(angle, Is.EqualTo(expectedAngle).Within(0.3f), $"摆动第 {phase + 1} 段 {elapsed:0.000}s");
            AssertTraced(piece.localScale.x, Is.EqualTo(expectedScale).Within(0.005f), $"放大 {elapsed:0.000}s");
            phases[phase]++;
            AssertTraced(Time.time - start, Is.LessThan(3f), "摆动循环");
            yield return null;
        }
        Debug.Log($"[BoardSnap] wobble loops={wobble.CompletedLoops()} samples={string.Join("/", phases)}");
        Assert.That(phases, Is.All.GreaterThan(0), "三段都取到样本");
        yield return CaptureSequence("board-snap-hint", 8, 1f / 30f);
        yield return touch.Move(1, CellCenter(23));
        Assert.That(effect.activeSelf, Is.False, "离开后提示粒子收起");
        Assert.That(piece.localScale, Is.EqualTo(Vector3.one), "离开后图标回到 1 倍");
        Assert.That(Mathf.DeltaAngle(0, piece.localEulerAngles.z), Is.EqualTo(0f).Within(0.001f), "离开后不旋转");
        yield return touch.Move(1, OffBoard());
        yield return touch.Release(1);
        yield return WaitSettled();

        // 气泡目标不提示，松手被拒回源。
        yield return PutPiece(session, SNAP_BUBBLE, p, 600);
        Assert.That(session.State.States[SNAP_BUBBLE], Is.EqualTo(CellState.Bubble));
        var before = session.State;
        yield return HoverAndRelease(touch, SNAP_S, CellCenter(SNAP_BUBBLE), "气泡目标");
        Assert.That(session.State, Is.SameAs(before), "拖到气泡被拒，玩法不变");

        // 普通遮罩：指针偏向旁边的空格但最近的仍是遮罩格，不提示，松手被拒，不改选空格。
        yield return HoverAndRelease(touch, SNAP_S, LocalPoint(SNAP_MASK, new Vector2(60, 0)), "普通遮罩");
        Assert.That(session.State, Is.SameAs(before), "最近的遮罩格被拒，不改选旁边的空格");

        // 链顶同种：不提示，松手交换。
        yield return HoverAndRelease(touch, SNAP_TOP_A, CellCenter(SNAP_TOP_B), "链顶");
        Assert.That(log.Commits.Last().Events.Select(item => item.Kind), Does.Contain(MergeEventKind.PiecesSwapped), "链顶松手交换");

        // 锁格：一对 p 合成到 B，B 播放中锁定，r 拖到 B 上不提示；播完（状态变化）就提示；切后台立即撤销。
        yield return Drag(SNAP_LOCK_A, SNAP_LOCK_B);
        yield return touch.Press(1, CellCenter(SNAP_RESULT));
        yield return touch.Move(1, CellCenter(SNAP_LOCK_B));
        Assert.That(Settling(), Is.True, "r 已拿起");
        Assert.That(MergeHints(), Is.Empty, "播放中的锁格不提示");
        yield return WaitForIdle();
        yield return null;
        Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_LOCK_B }), "播完后同一指针下提示合成");
        SimulatePause(true);
        SimulatePause(false);
        Assert.That(MergeHints(), Is.Empty, "切后台撤销提示");
        Assert.That(Settling(), Is.False, "切后台棋子立即回格");
        yield return touch.Release(1);
        Assert.That(log.Drags.Last(), Is.Not.EqualTo((SNAP_RESULT, SNAP_LOCK_B)), "中断后的旧抬手不提交");
        yield return touch.Press(2, CellCenter(SNAP_RESULT));
        yield return touch.Move(2, CellCenter(SNAP_LOCK_B));
        Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_LOCK_B }), "新手势提示");
        yield return touch.Release(2);
        Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_RESULT, SNAP_LOCK_B)), "松手重判后合成");
        yield return WaitForIdle();

        // 背包：气泡不能入包回源；能入包的入包并清选；满包回源。
        yield return HoverAndRelease(touch, SNAP_BUBBLE, ScreenCenter(Find("m_btnBag")), "气泡到背包");
        Assert.That(session.State.States[SNAP_BUBBLE], Is.EqualTo(CellState.Bubble), "气泡不能入包，留在原格");
        yield return touch.Tap(1, CellCenter(SNAP_UP));
        Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.True, "选中");
        int stored = session.State.Backpack.Count;
        yield return HoverAndRelease(touch, SNAP_UP, ScreenCenter(Find("m_btnBag")), "入包");
        Assert.That(session.State.Backpack.Count, Is.EqualTo(stored + 1), "入包");
        Assert.That(session.State.Cells[SNAP_UP], Is.Zero);
        Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.False, "入包成功清选");
        while (session.State.Backpack.Count < session.State.BackpackCapacity)
        {
            yield return PutPiece(session, SNAP_UP, p);
            Assert.That(session.TrySubmit(MergeCommand.StoreToBag(SNAP_UP), out var result) && result == MergeRejection.None, Is.True);
            yield return WaitForIdle();
        }
        before = session.State;
        yield return HoverAndRelease(touch, SNAP_S, ScreenCenter(Find("m_btnBag")), "满包");
        Assert.That(session.State, Is.SameAs(before), "满包时入包被拒");
        Assert.That(session.State.Cells[SNAP_S], Is.EqualTo(p), "满包回源");

        // 背包按钮与合法合成格重叠（按钮临时挪到 UP2 上）：悬停与松手同一判定，背包优先，不提示合成，松手只尝试入包（满包回源）。
        var bag = Find("m_btnBag").transform;
        var bagPosition = bag.position;
        try
        {
            bag.position = Find($"MergeCell{SNAP_UP2}").transform.position;
            yield return HoverAndRelease(touch, SNAP_S, CellCenter(SNAP_UP2), "背包压在合成格上");
            Assert.That(session.State, Is.SameAs(before), "背包优先：没有合成，满包入包被拒");
        }
        finally
        {
            bag.position = bagPosition;
        }
        yield return CaptureSettled("board-snap-after");
    }

    /// <summary>从 <paramref name="source"/> 拿起移到 <paramref name="at"/>：断言没有合成提示，再松手等收拢结束。</summary>
    private static IEnumerator HoverAndRelease(VirtualTouch touch, int source, Vector2 at, string what)
    {
        yield return touch.Press(1, CellCenter(source));
        yield return touch.Move(1, at);
        Assert.That(Settling(), Is.True, $"{what}：已拿起");
        Assert.That(MergeHints(), Is.Empty, $"{what}：不提示合成");
        yield return touch.Release(1);
        yield return WaitSettled();
    }

    /// <summary>同步派发：从 <paramref name="source"/> 按下、移到 <paramref name="at"/> 松手，等收拢结束。</summary>
    private static IEnumerator SnapRelease(int source, Vector2 at)
    {
        var pointer = ScreenPointer.Press(CellCenter(source), Find($"MergeCell{source}"));
        pointer.MoveTo(at);
        Assert.That(Settling(), Is.True, "已拿起");
        pointer.Release();
        yield return null;
        yield return WaitSettled();
    }

    /// <summary>GM 在空格 <paramref name="cell"/> 放一枚 <paramref name="piece"/>（<paramref name="bubbleSeconds"/> 大于 0 时是气泡），等落地。</summary>
    private static IEnumerator PutPiece(IMergeBoardSession session, int cell, int piece, int bubbleSeconds = 0)
    {
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, bubbleSeconds), out var result) &&
            result == MergeRejection.None, Is.True, $"GM 在 {cell} 放 {piece}");
        yield return WaitForIdle();
    }

    /// <summary>正在显示合成提示的格子（提示粒子激活），按下标。</summary>
    internal static int[] MergeHints()
    {
        int count = Find("m_gridBoard").transform.childCount;
        return Enumerable.Range(0, count).Where(cell => Exists($"MergeCell{cell}") &&
            Exists(Find($"MergeCell{cell}"), "m_goCanMerge") && CellNode(cell, "m_goCanMerge").activeSelf).ToArray();
    }

    /// <summary>格子 <paramref name="cell"/> 中心偏移 <paramref name="local"/>（格子局部 UI 单位）处的屏幕坐标。</summary>
    internal static Vector2 LocalPoint(int cell, Vector2 local)
    {
        var rect = (RectTransform)Find($"MergeCell{cell}").transform;
        var camera = rect.GetComponentInParent<GraphicRaycaster>().eventCamera;
        return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center + local));
    }

    /// <summary>BoardSnap 的受控棋盘，见 <see cref="SNAP_S"/> 处的说明。</summary>
    private static void ArrangeSnapBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).OrderBy(piece => piece.Id).ToArray();
        // 优先取合成不掉额外棋子的 p 与 r，免得掉落占掉用例要用的空格。
        var p = products.Where(piece => piece.MergeResultId != 0 && production.Pieces[piece.MergeResultId].MergeResultId != 0)
            .OrderBy(piece => piece.AfterMergeDrops.Count + production.Pieces[piece.MergeResultId].AfterMergeDrops.Count).First();
        var top = products.First(piece => piece.MergeResultId == 0);
        ArrangeCells(production, tables, index => index switch
        {
            SNAP_S or SNAP_UP or SNAP_UP2 or SNAP_LOCK_A or SNAP_LOCK_B => (p.Id, CellState.Normal),
            SNAP_HALF => (p.Id, CellState.HalfMask),
            SNAP_MASK => (p.Id, CellState.NormalMask),
            SNAP_TOP_A or SNAP_TOP_B => (top.Id, CellState.Normal),
            SNAP_RESULT => (p.MergeResultId, CellState.Normal),
            _ => (0, CellState.Empty)
        });
    }

    /// <summary>记下棋盘会话被接受的提交（指令、事件），按提交顺序。</summary>
    private sealed class CommitLog : IDisposable
    {
        private readonly IMergeBoardSession m_session;
        public List<MergeCommitted> Commits { get; } = new();

        /// <summary>被接受的拖拽（源格、目标格）。</summary>
        public List<(int, int)> Drags => Commits.Where(commit => commit.Command.Kind == MergeCommandType.Drag)
            .Select(commit => (commit.Command.A, commit.Command.B)).ToList();

        public CommitLog(IMergeBoardSession session)
        {
            m_session = session;
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        }

        private void OnCommitted(IMergeBoardSession session, MergeCommitted commit)
        {
            if (session == m_session)
                Commits.Add(commit);
        }

        public void Dispose() => GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
    }
}
