using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 合成在目标格回弹（spec #266 BoardMergeRebound，票 #271）：松手当帧源棋子消失、目标格显示结果、选框在目标格，光晕与爆发起播；
/// 以 30 帧每秒为基准 1/1/4/2 帧缩放 1 → 0.70 → 0.50 → 1.15 → 1，回弹期间只锁源格和目标格，播完才翻开相邻遮罩；
/// 光晕 1 秒、爆发 1.5 秒后各自收起，不延长锁格。关页、切后台、恢复快照时立即清干净，之后照常操作。
/// 落地次数、事件顺序与出错兜底由 GameClientTests 的 BoardMergeRebound 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：A→B 正常合成，R 是 B 合成后的同种结果（同格再合成）；HS→H 合成到半遮罩；MS→MT 合成揭开右边的普通遮罩 MASK；
    // U1、U2 是无关的一对。p 与它的合成结果 r 都能再合成、合成都不掉额外棋子。
    private const int REBOUND_A = 22, REBOUND_B = 15, REBOUND_R = 16, REBOUND_HS = 24, REBOUND_H = 31, REBOUND_MS = 43,
        REBOUND_MT = 44, REBOUND_MASK = 45, REBOUND_U1 = 57, REBOUND_U2 = 58;
    private const float REBOUND_FRAME = 1f / 30f;

    /// <summary>
    /// 正常合成放慢到 0.1 倍逐帧取样：松手当帧落地、选框跟目标、后层光晕与前层爆发起播；缩放按回弹自身进度对照 1/1/4/2 帧曲线，
    /// 期间目标格拖不起、无关格照常合成；连拍松手、压缩、回弹与收尾。爆发是四个非循环粒子、光晕五个也都不循环，分别画在棋子后面和前面。
    /// 同格随即再合成：光晕与爆发从头播，表现播完（空闲）时尾效仍在、各自约 1 秒与 1.5 秒收起。
    /// 半遮罩合成同样当帧落地；揭开普通遮罩的合成回弹播完才翻开遮罩。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardMergeReboundLandsInPlaceAndPlaysTheEffects() =>
        Run(OnPointerBoard(BoardMergeReboundSteps, ArrangeReboundBoard));

    private static IEnumerator BoardMergeReboundSteps(IMergeBoardSession session)
    {
        using var log = new CommitLog(session);
        int p = session.State.Cells[REBOUND_A], r = session.Rules.Pieces[p].MergeResultId;
        string resultIcon = TbMergePieceConfig.DataMap[r].Icon;
        float timeScale = Time.timeScale;
        try
        {
            // 慢放：回弹 8 帧（约 0.267 秒）在 0.1 倍下约 2.7 秒，逐帧取样。
            Time.timeScale = 0.1f;
            MergeRelease(REBOUND_A, REBOUND_B);
            Assert.That(log.Drags, Is.EqualTo(new[] { (REBOUND_A, REBOUND_B) }), "正常合成提交一次");
            AssertLandedThisFrame(REBOUND_A, REBOUND_B, resultIcon, "正常合成");
            Assert.That(Vector2.Distance(ScreenCenter(Find("m_tfChoose")), CellCenter(REBOUND_B)), Is.LessThan(1f), "选框当帧在目标格");
            var item = (RectTransform)CellNode(REBOUND_B, "m_rectItem").transform;
            var rebound = DOTween.TweensByTarget(item)?.SingleOrDefault();
            Assert.That(rebound, Is.Not.Null, "目标格在回弹");
            AssertEffectLayers(REBOUND_B);

            var samples = new List<(float Elapsed, float Scale)>();
            var shots = new[] { 0f, 1f, 2f, 4f, 6f, 8f };
            int shot = 0, attempts = 0;
            bool lockedChecked = false;
            while (rebound.IsActive() && !rebound.IsComplete())
            {
                float elapsed = rebound.Elapsed();
                samples.Add((elapsed, item.localScale.x));
                if (shot < shots.Length && elapsed >= shots[shot] * REBOUND_FRAME)
                    yield return Capture($"board-merge-rebound-{++shot:00}");
                else
                    yield return null;
                if (!lockedChecked && rebound.IsActive() && rebound.Elapsed() > 2 * REBOUND_FRAME)
                {
                    // 回弹中：目标格拖不起（不拿起、不提交），无关的一对照常合成。
                    lockedChecked = true;
                    var locked = ScreenPointer.Press(CellCenter(REBOUND_B), Find($"MergeCell{REBOUND_B}"));
                    locked.MoveTo(CellCenter(REBOUND_R));
                    Assert.That(Settling(), Is.False, "回弹中的目标格拖不起");
                    locked.Release();
                    MergeRelease(REBOUND_U1, REBOUND_U2);
                    Assert.That(log.Drags.Skip(1), Is.EqualTo(new[] { (REBOUND_U1, REBOUND_U2) }), "回弹中无关格照常合成，目标格不提交");
                }
                Assert.That(++attempts, Is.LessThan(2000), "回弹结束");
            }
            samples.Add((8 * REBOUND_FRAME, item.localScale.x));
            yield return Capture($"board-merge-rebound-{++shot:00}");
            Time.timeScale = timeScale;
            Assert.That(lockedChecked, Is.True, "回弹中核对过锁格");
            foreach (var (elapsed, scale) in samples)
                Assert.That(scale, Is.EqualTo(ReboundScale(elapsed)).Within(0.02f), $"回弹 {elapsed / REBOUND_FRAME:0.00} 帧的缩放");
            Assert.That(samples.Min(sample => sample.Scale), Is.EqualTo(0.5f).Within(0.05f), "压到约 0.5");
            Assert.That(samples.Max(sample => sample.Scale), Is.EqualTo(1.15f).Within(0.05f), "放到约 1.15");
            Assert.That(item.localScale, Is.EqualTo(Vector3.one), "回弹收尾回到 1 倍");
            Debug.Log($"[BoardMergeRebound] samples={samples.Count} min={samples.Min(s => s.Scale):0.000} max={samples.Max(s => s.Scale):0.000}");

            // 同格随即再合成（第一次的光晕仍在）：光晕与爆发从头播，表现播完时尾效仍在，各自到时收起。
            yield return WaitForIdle();
            Assert.That(CellNode(REBOUND_B, "m_goMergeHalo").activeSelf, Is.True, "慢放下第一次的光晕仍在");
            MergeRelease(REBOUND_R, REBOUND_B);
            float started = Time.time;
            AssertLandedThisFrame(REBOUND_R, REBOUND_B, TbMergePieceConfig.DataMap[session.Rules.Pieces[r].MergeResultId].Icon,
                "同格再合成");
            yield return Capture("board-merge-again-01");
            yield return Capture("board-merge-again-02");
            // 来源光晕粒子带 0–0.13 秒的随机起播延迟。
            yield return WaitFor(() => ParticleCount(REBOUND_B, "m_goMergeHalo") > 0, "光晕在发射", 0.3f);
            yield return WaitFor(() => ParticleCount(REBOUND_B, "m_goMergeBurst") > 0, "爆发在发射", 0.3f);
            yield return WaitForIdle();
            float idle = Time.time - started;
            Assert.That(idle, Is.LessThan(MERGE_TAIL_HALO - 0.2f), "回弹播完即空闲，不等尾效");
            Assert.That(CellNode(REBOUND_B, "m_goMergeHalo").activeSelf, Is.True, "空闲时光晕尾效仍在");
            Assert.That(CellNode(REBOUND_B, "m_goMergeBurst").activeSelf, Is.True, "空闲时爆发尾效仍在");
            // 逐帧记下两者收起的时刻，途中在 0.6、0.9、1.2 秒各拍一张尾效。
            float halo = -1, burst = -1;
            int tail = 0;
            while (burst < 0 || halo < 0)
            {
                float now = Time.time - started;
                if (halo < 0 && !CellNode(REBOUND_B, "m_goMergeHalo").activeSelf)
                    halo = now;
                if (burst < 0 && !CellNode(REBOUND_B, "m_goMergeBurst").activeSelf)
                    burst = now;
                Assert.That(now, Is.LessThan(3f), "光晕与爆发收起");
                if (tail < 3 && now >= 0.6f + 0.3f * tail)
                    yield return Capture($"board-merge-tail-{++tail:00}");
                else
                    yield return null;
            }
            Debug.Log($"[BoardMergeRebound] idle {idle:0.000}s halo {halo:0.000}s burst {burst:0.000}s");
            Assert.That(halo, Is.EqualTo(MERGE_TAIL_HALO).Within(0.15f), "光晕约 1 秒收起（从再合成算起）");
            Assert.That(burst, Is.EqualTo(MERGE_TAIL_BURST).Within(0.15f), "爆发约 1.5 秒收起");

            // 半遮罩合成：同样当帧落地，播完后不再是半遮罩。
            int drags = log.Drags.Count;
            MergeRelease(REBOUND_HS, REBOUND_H);
            Assert.That(log.Drags.Skip(drags), Is.EqualTo(new[] { (REBOUND_HS, REBOUND_H) }), "半遮罩合成提交一次");
            AssertLandedThisFrame(REBOUND_HS, REBOUND_H, resultIcon, "半遮罩合成");
            yield return WaitForIdle();
            Assert.That(CellNode(REBOUND_H, "m_goHalfMask").activeSelf, Is.False, "播完后半遮罩解开");

            // 揭开普通遮罩：回弹播完前遮罩仍盖着，回弹结束后才播翻开。
            MergeRelease(REBOUND_MS, REBOUND_MT);
            AssertLandedThisFrame(REBOUND_MS, REBOUND_MT, resultIcon, "揭开遮罩的合成");
            var mtItem = CellNode(REBOUND_MT, "m_rectItem").transform;
            Assert.That(MaskActive(REBOUND_MASK), Is.True, "回弹中遮罩仍盖着");
            yield return WaitFor(() => MaskUnlockActive(REBOUND_MASK), "遮罩翻开开始", 3);
            Assert.That(DOTween.TweensByTarget(mtItem)?.Count ?? 0, Is.Zero, "遮罩翻开时回弹已播完");
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return CaptureSettled("board-merge-rebound-after");
        }
        finally
        {
            Time.timeScale = timeScale;
        }
    }

    /// <summary>
    /// 回弹与尾效播放中提前关页、切后台、恢复快照：当帧（关页为重开后）没有激活的光晕与爆发、目标格棋子回到 1 倍，棋盘页空闲且与逻辑一致，
    /// 没有补发的提交；随后同一格还能继续操作。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardMergeReboundInterruptionsLeaveNothingBehind() =>
        Run(OnPointerBoard(BoardMergeReboundInterruptSteps, ArrangeReboundBoard));

    private static IEnumerator BoardMergeReboundInterruptSteps(IMergeBoardSession session)
    {
        using var log = new CommitLog(session);
        var pairs = new[] { (REBOUND_A, REBOUND_B), (REBOUND_HS, REBOUND_H), (REBOUND_U1, REBOUND_U2) };
        var modes = new[] { "关页", "切后台", "恢复快照" };
        for (int i = 0; i < pairs.Length; i++)
        {
            var (source, target) = pairs[i];
            int commits = log.Commits.Count;
            MergeRelease(source, target);
            Assert.That(log.Commits.Count, Is.EqualTo(commits + 1), $"{modes[i]}：合成提交一次");
            Assert.That(CellNode(target, "m_goMergeBurst").activeSelf, Is.True, $"{modes[i]}：爆发在播");
            switch (i)
            {
                case 0:
                    yield return Click(Find("m_btnCloseBoard"));
                    yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
                    GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                    yield return OpenBoard(session);
                    break;
                case 1:
                    SimulatePause(true);
                    SimulatePause(false);
                    break;
                default:
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                    break;
            }
            Assert.That(ActiveMergeEffects(), Is.Empty, $"{modes[i]}：没有激活的光晕与爆发");
            Assert.That(CellNode(target, "m_rectItem").transform.localScale, Is.EqualTo(Vector3.one), $"{modes[i]}：目标格回到 1 倍");
            Assert.That(DOTween.TweensByTarget(CellNode(target, "m_rectItem").transform)?.Count ?? 0, Is.Zero,
                $"{modes[i]}：没有残留的回弹");
            yield return WaitForIdle();
            AssertBoard(session.State);
            Assert.That(log.Commits.Count, Is.EqualTo(commits + 1), $"{modes[i]}：没有补发的提交");

            // 随后同一格照常操作：结果拖回源格（移动）被接受。
            yield return SnapRelease(target, CellCenter(source));
            Assert.That(log.Drags.Last(), Is.EqualTo((target, source)), $"{modes[i]}：之后同一格照常操作");
            yield return WaitForIdle();
        }
        AssertBoard(session.State);
    }

    /// <summary>同步派发：从 <paramref name="source"/> 拿起移到 <paramref name="target"/> 中心松手，不等下一帧（核对松手当帧）。</summary>
    private static void MergeRelease(int source, int target)
    {
        var pointer = ScreenPointer.Press(CellCenter(source), Find($"MergeCell{source}"));
        pointer.MoveTo(CellCenter(target));
        Assert.That(Settling(), Is.True, "已拿起");
        pointer.Release();
    }

    /// <summary>松手这一帧（还没渲染）：源格棋子已隐藏，目标格显示结果图标，光晕与爆发都已激活。</summary>
    private static void AssertLandedThisFrame(int source, int target, string icon, string what)
    {
        Assert.That(PieceShown(source), Is.False, $"{what}：松手当帧源棋子消失");
        Assert.That(IconName(target), Is.EqualTo(icon), $"{what}：松手当帧目标格显示结果");
        Assert.That(CellNode(target, "m_goMergeHalo").activeSelf, Is.True, $"{what}：后层光晕起播");
        Assert.That(CellNode(target, "m_goMergeBurst").activeSelf, Is.True, $"{what}：前层爆发起播");
    }

    /// <summary>光晕挂在棋子图标之前（后层），爆发挂在之后（前层）；爆发四个、光晕五个粒子都不循环。</summary>
    private static void AssertEffectLayers(int cell)
    {
        var halo = CellNode(cell, "m_goMergeHalo").transform;
        var burst = CellNode(cell, "m_goMergeBurst").transform;
        var piece = CellNode(cell, "m_imgPiece").transform;
        Assert.That(halo.parent.parent, Is.EqualTo(piece.parent), "光晕在棋子节点的后层挂点下");
        Assert.That(burst.parent.parent, Is.EqualTo(piece.parent), "爆发在棋子节点的前层挂点下");
        Assert.That(halo.parent.GetSiblingIndex(), Is.LessThan(piece.GetSiblingIndex()), "光晕画在棋子后面");
        Assert.That(burst.parent.GetSiblingIndex(), Is.GreaterThan(piece.GetSiblingIndex()), "爆发画在棋子前面");
        var bursts = burst.GetComponentsInChildren<ParticleSystem>(true);
        var halos = halo.GetComponentsInChildren<ParticleSystem>(true);
        Assert.That(bursts.Length, Is.EqualTo(4), "来源爆发四个粒子");
        Assert.That(bursts.Where(particle => particle.main.loop), Is.Empty, "爆发不循环");
        Assert.That(halos.Length, Is.EqualTo(5), "来源光晕五个粒子");
        Assert.That(halos.Where(particle => particle.main.loop), Is.Empty, "光晕五处循环覆盖为关");
    }

    private static int ParticleCount(int cell, string effect) =>
        CellNode(cell, effect).GetComponentsInChildren<ParticleSystem>(true).Sum(particle => particle.particleCount);

    /// <summary>激活着光晕或爆发的格子与特效名。</summary>
    private static string[] ActiveMergeEffects()
    {
        int count = Find("m_gridBoard").transform.childCount;
        return Enumerable.Range(0, count).SelectMany(cell => new[] { "m_goMergeHalo", "m_goMergeBurst" }
            .Where(effect => CellEffect(cell, effect) is { activeSelf: true }).Select(effect => $"{cell}/{effect}")).ToArray();
    }

    private const float MERGE_TAIL_HALO = 1f, MERGE_TAIL_BURST = 1.5f;

    /// <summary>来源 DoShake 在回弹自身进度 <paramref name="elapsed"/> 秒时的缩放。</summary>
    private static float ReboundScale(float elapsed)
    {
        float frame = elapsed / REBOUND_FRAME;
        if (frame < 1)
            return Mathf.Lerp(1f, 0.7f, frame);
        if (frame < 2)
            return Mathf.Lerp(0.7f, 0.5f, frame - 1);
        if (frame < 6)
        {
            float u = (frame - 2) / 4;
            return Mathf.Lerp(0.5f, 1.15f, 1 - (1 - u) * (1 - u));
        }
        if (frame < 8)
        {
            float u = (frame - 6) / 2;
            return Mathf.Lerp(1.15f, 1f, u * u);
        }
        return 1f;
    }

    /// <summary>BoardMergeRebound 的受控棋盘，见 <see cref="REBOUND_A"/> 处的说明。</summary>
    private static void ArrangeReboundBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).OrderBy(piece => piece.Id).ToArray();
        var p = products.First(piece => piece.MergeResultId != 0 && piece.AfterMergeDrops.Count == 0 &&
            production.Pieces[piece.MergeResultId].MergeResultId != 0 &&
            production.Pieces[piece.MergeResultId].AfterMergeDrops.Count == 0);
        // 同格再合成（R + B）的结果去掉额外掉落：掉落飞行（约 0.73 秒）由 BoardProductFlight 覆盖，这里只看回弹与尾效的时序。
        int again = production.Pieces[p.MergeResultId].MergeResultId;
        tables.Pieces = tables.Pieces.Select(piece =>
            piece.Id == again ? WithRules(piece, new PieceDrop[0], piece.Emitter) : piece).ToArray();
        ArrangeCells(production, tables, index => index switch
        {
            REBOUND_A or REBOUND_B or REBOUND_HS or REBOUND_MS or REBOUND_MT or REBOUND_U1 or REBOUND_U2 => (p.Id, CellState.Normal),
            REBOUND_R => (p.MergeResultId, CellState.Normal),
            REBOUND_H => (p.Id, CellState.HalfMask),
            REBOUND_MASK => (p.Id, CellState.NormalMask),
            _ => (0, CellState.Empty)
        });
    }
}
