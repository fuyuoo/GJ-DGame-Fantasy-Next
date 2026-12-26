using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 棋盘格的订单底板与绿勾（#636）：图、位置、大小和叠放次序照策划版 <c>src/board.js</c> 的 <c>drawBoard</c>、<c>drawBoardToken</c>。
/// 哪些格子有标记由 GameClientTests 的 <c>OrderBadge*</c> 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列），三张订单各占一行。第一单 304、901 全齐；第二单 503、303 只齐 503，多出一件 503；第三单要一件 302，盘上有三件。
    private const int BADGE_FULL = 15, BADGE_FULL2 = 17, BADGE_HALF = 29, BADGE_HALF_SPARE = 31, BADGE_EXTRA = 43, BADGE_SPARE = 45,
        BADGE_SPARE2 = 47;

    /// <summary>
    /// 三档屏幕：全齐的两件垫底；只齐一件的画勾、不垫底；多出来的同款不标。底边长是格距的 143/148，居中；
    /// 勾中心在格子中心右 39/148、下 40/148 格处，宽 64/148 格。底在棋子下面，选中框和合成提示在底的上面。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderBadgeFollowsThePlanner() => Run(OnBoardScreens(OrderBadgeSteps, ArrangeBadgeBoard));

    private static IEnumerator OrderBadgeSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        yield return WaitForPlacement();
        AssertBadges(name, (BADGE_FULL, BADGE_READY), (BADGE_FULL2, BADGE_READY), (BADGE_HALF, BADGE_TICK), (BADGE_EXTRA, BADGE_READY));

        var plate = IntroBoard().Intro.BadgeNode(BADGE_FULL);
        AssertBadgeRect(name + " 底", plate, BADGE_FULL, Vector2.zero, new Vector2(143, 143));
        AssertBadgeRect(name + " 勾", OrderTick(BADGE_HALF).transform, BADGE_HALF, new Vector2(39, -40), new Vector2(64, 57.6f));
        int plateDepth = Depth(plate.gameObject);
        Assert.That(plateDepth, Is.LessThan(Depth(CellNode(BADGE_FULL, "m_imgPiece"))), $"{name}：底在棋子下面");
        Assert.That(Depth(OrderTick(BADGE_HALF)), Is.GreaterThan(Depth(CellNode(BADGE_HALF, "m_imgPiece"))), $"{name}：勾在棋子上面");
        yield return CaptureTarget(target, $"order-badge-{name}");

        yield return Tap(BADGE_FULL);
        yield return WaitForIdle();
        Assert.That(Depth(Find("m_tfChooseFrame")), Is.GreaterThan(plateDepth), $"{name}：选中框在底上面");
        yield return CaptureSettled($"order-badge-{name}-selected-plate", target: target);
        yield return Tap(BADGE_HALF);
        yield return WaitForIdle();
        yield return CaptureSettled($"order-badge-{name}-selected-tick", target: target);

        var pointer = PressCell(BADGE_SPARE, false);
        pointer.MoveTo(CellCenter(BADGE_EXTRA));
        Assert.That(MergeHints(), Is.EqualTo(new[] { BADGE_EXTRA }), $"{name}：提示能合成");
        // 提示是粒子，等它发出来再取图。
        yield return new WaitForSeconds(0.3f);
        AssertBadges($"{name} 提示合成时", (BADGE_FULL, BADGE_READY), (BADGE_FULL2, BADGE_READY), (BADGE_HALF, BADGE_TICK),
            (BADGE_EXTRA, BADGE_READY));
        var hints = CellNode(BADGE_EXTRA, "m_goCanMerge").GetComponentsInChildren<Graphic>().Where(graphic => graphic.depth >= 0).ToArray();
        Assert.That(hints, Is.Not.Empty, $"{name}：提示画出来了");
        Assert.That(hints.Min(graphic => graphic.depth), Is.GreaterThan(Depth(IntroBoard().Intro.BadgeNode(BADGE_EXTRA).gameObject)),
            $"{name}：合成提示在底上面");
        yield return CaptureTarget(target, $"order-badge-{name}-merge-hint");
        pointer.MoveTo(OffBoard());
        pointer.Release();
        yield return WaitSettled();
    }

    private static int Depth(GameObject node) => node.GetComponent<Graphic>().depth;

    /// <summary>节点相对格子中心的偏移与大小，按策划版的格距 148 换算后与 <paramref name="offset"/>、<paramref name="size"/> 相差不到一个像素。</summary>
    private static void AssertBadgeRect(string what, Transform node, int cell, Vector2 offset, Vector2 size)
    {
        var home = Find($"MergeCell{cell}").transform;
        float unit = 148 / Mathf.Abs(home.InverseTransformPoint(Find($"MergeCell{cell + 1}").transform.position).x);
        Vector2 center = home.InverseTransformPoint(node.position) * unit;
        var actual = ((RectTransform)node).rect.size * unit;
        Assert.That(Vector2.Distance(center, offset), Is.LessThan(1f), $"{what}：偏移 {center}，策划版 {offset}");
        Assert.That(Vector2.Distance(actual, size), Is.LessThan(1f), $"{what}：大小 {actual}，策划版 {size}");
    }

    /// <summary>
    /// 双风期间：画着底板的格子显示的就是逻辑上的棋子，卷走还没落地的不留空底；播完后与订单保留一致。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderBadgeNeverMarksAnEmptyCellDuringTheWind()
    {
        yield return Run(LoadLogin());
        yield return Run(OnToolSampleBoard("badge", MergeToolSampleData.Dryer, MergeToolSampleData.Dryer, 0, OrderBadgeWindSteps));
    }

    private static IEnumerator OrderBadgeWindSteps(IMergeBoardSession session, RenderTexture target)
    {
        var board = IntroBoard();
        Assert.That(ShownBadges(), Is.Not.Empty, "开始前有底板");
        yield return CaptureTarget(target, "order-badge-wind-before");
        Submit(session, MergeCommand.UseStyler(MergeToolSampleData.Source, MergeToolSampleData.Target, MergeToolSampleData.Target), "双风");
        yield return AtTimeScale(Shooting ? 1 : 4, WatchTheWind());

        IEnumerator WatchTheWind()
        {
            float start = Time.time, next = 0.5f;
            while (!board.Idle)
            {
                foreach (var (cell, _) in ShownBadges())
                    Assert.That(IconName(cell), Is.EqualTo(TbMergePieceConfig.DataMap[session.State.Cells[cell]].Icon),
                        $"第 {Time.time - start:0.00} 秒：格 {cell} 有标记，显示的就是逻辑上的棋子");
                if (Shooting && Time.time - start >= next)
                {
                    yield return CaptureTarget(target, $"order-badge-wind-{next:0.0}");
                    next += 1;
                }
                yield return null;
            }
            Assert.That(ShownBadges().Select(badge => badge.Item1),
                Is.EqualTo(MergeOrders.Reserve(session.Rules, session.State).Cells.OrderBy(cell => cell)), "播完后就是订单保留的格子");
            yield return CaptureTarget(target, "order-badge-wind-after");
        }
    }

    private static void ArrangeBadgeBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        ArrangeCells(production, tables, index => index switch
        {
            BADGE_FULL => (304, CellState.Normal),
            BADGE_FULL2 => (901, CellState.Normal),
            BADGE_HALF or BADGE_HALF_SPARE => (503, CellState.Normal),
            BADGE_EXTRA or BADGE_SPARE or BADGE_SPARE2 => (302, CellState.Normal),
            _ => (0, CellState.Empty)
        });
        ArrangeSampleDay(tables, new[] { Order(1, 304, 901), Order(2, 503, 303), Order(3, 302) });

        static MergeOrder Order(int id, params int[] pieces) =>
            new(id, pieces.Select(piece => new PieceCount(piece, 1)).ToArray(), Array.Empty<RewardEntry>());
    }
}
