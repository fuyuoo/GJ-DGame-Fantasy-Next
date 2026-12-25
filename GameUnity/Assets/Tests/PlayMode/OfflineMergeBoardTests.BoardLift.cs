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
/// 拿起棋子时的订单底板（spec #513，票 #514）：拿起时隐藏原格底板，手势结束后每格按最新显示数据显示。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：q 的订单已凑齐，两枚 p 的订单还差一枚（一共要三枚，照样垫底），w 没有订单要，其余为空格。
    private const int LIFT_Q = 22, LIFT_P = 24, LIFT_P2 = 26, LIFT_W = 36, LIFT_EMPTY = 30, LIFT_EMPTY2 = 32, LIFT_EMPTY3 = 40,
        LIFT_EMPTY4 = 44;
    // 订单标记的图：留给订单的格子垫底板；一共要两件只齐一件的画绿勾，不垫底。
    private const string BADGE_READY = "MelodyOrderSatisfied", BADGE_TICK = "MelodyOrderCheck";

    /// <summary>
    /// 整单已齐、三枚只齐两枚都垫底：只按下、没到起拖阈值时不变，拿起后原格隐藏；拿着时别处放入棋子
    /// 原格仍隐藏，其他格照常更新，多出来的同款不标；松手后底板出现在新格上。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLiftHidesTheOrderBadgeUntilRelease() =>
        Run(OnPointerBoard(BoardLiftHidesSteps, ArrangeLiftBoard));

    private static IEnumerator BoardLiftHidesSteps(IMergeBoardSession session)
    {
        int q = session.State.Cells[LIFT_Q], p = session.State.Cells[LIFT_P];
        yield return WaitForBadges((LIFT_Q, BADGE_READY), (LIFT_P, BADGE_READY), (LIFT_P2, BADGE_READY));

        // 整单已齐。拿着时在更靠右的一列放一枚多出来的 q：订单仍留原来那枚，新放的不标。
        var pointer = PressCell(LIFT_Q, false);
        pointer.MoveTo(CellCenter(LIFT_Q) + Vector2.up * 3);
        yield return Capture("board-lift-ready-1-pressed");
        Assert.That(Settling(), Is.False, "只按下没有拿起");
        AssertBadges("只按下", (LIFT_Q, BADGE_READY), (LIFT_P, BADGE_READY), (LIFT_P2, BADGE_READY));
        pointer.MoveTo(CellCenter(LIFT_EMPTY));
        Assert.That(Settling(), Is.True, "已拿起");
        yield return Capture("board-lift-ready-2-lifted");
        AssertBadges("拿起整单已齐的棋子", (LIFT_P, BADGE_READY), (LIFT_P2, BADGE_READY));
        yield return PutPiece(session, LIFT_EMPTY2, q);
        AssertBadges("多出来的同款不标，原格仍隐藏", (LIFT_P, BADGE_READY), (LIFT_P2, BADGE_READY));
        pointer.Release();
        yield return WaitForBadges((LIFT_EMPTY, BADGE_READY), (LIFT_P, BADGE_READY), (LIFT_P2, BADGE_READY));
        yield return CaptureSettled("board-lift-ready-3-released");

        // 三枚只齐两枚：拿着时补上最后一枚，新放的垫底，原格仍不显示。
        pointer = PressCell(LIFT_P, false);
        yield return Capture("board-lift-needed-1-pressed");
        AssertBadges("只按下", (LIFT_EMPTY, BADGE_READY), (LIFT_P, BADGE_READY), (LIFT_P2, BADGE_READY));
        pointer.MoveTo(CellCenter(LIFT_EMPTY4));
        yield return Capture("board-lift-needed-2-lifted");
        AssertBadges("拿起三枚里的一枚", (LIFT_EMPTY, BADGE_READY), (LIFT_P2, BADGE_READY));
        yield return PutPiece(session, LIFT_EMPTY3, p);
        yield return WaitForBadges((LIFT_EMPTY, BADGE_READY), (LIFT_P2, BADGE_READY), (LIFT_EMPTY3, BADGE_READY));
        pointer.Release();
        yield return WaitForBadges((LIFT_EMPTY, BADGE_READY), (LIFT_P2, BADGE_READY), (LIFT_EMPTY3, BADGE_READY), (LIFT_EMPTY4, BADGE_READY));
        yield return CaptureSettled("board-lift-needed-3-released");
    }

    /// <summary>
    /// 每种结束方式都先确认拿起时原格的底板或绿勾已隐藏，结束后每格标记与棋子最终所在的格子一致；没有产生指令的结束方式当帧恢复，
    /// 不等棋子收拢完。逐步收集不符，最后一起断言。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLiftRestoresTheOrderBadgeWhereThePieceEnds() =>
        Run(OnPointerBoard(BoardLiftRestoresSteps, ArrangeLiftBoard));

    private static IEnumerator BoardLiftRestoresSteps(IMergeBoardSession session)
    {
        var failures = new List<string>();
        var badges = new Dictionary<int, string> { [LIFT_Q] = BADGE_READY, [LIFT_P] = BADGE_READY, [LIFT_P2] = BADGE_READY };
        yield return WaitForBadges(Expected());

        (int, string)[] Expected() => badges.Select(badge => (badge.Key, badge.Value)).ToArray();

        void Check(string what)
        {
            string expected = Describe(Expected()), actual = Describe(ShownBadges());
            if (actual != expected)
                failures.Add($"{what}：应为 {expected}，实际 {actual}");
        }

        ScreenPointer Lift(int cell, Vector2 to, string what)
        {
            var pointer = PressCell(cell, false);
            pointer.MoveTo(to);
            Assert.That(Settling(), Is.True, $"{what}：已拿起");
            badges.Remove(cell, out string badge);
            Check($"{what}，拿起中");
            badges[cell] = badge;
            return pointer;
        }

        IEnumerator Settled(string what)
        {
            yield return WaitSettled();
            yield return WaitForIdle();
            Check(what);
        }

        // 移到空格。
        Lift(LIFT_Q, CellCenter(LIFT_EMPTY), "移动").Release();
        badges.Remove(LIFT_Q);
        badges[LIFT_EMPTY] = BADGE_READY;
        yield return Settled("移动");

        // 交换：原格换来的 p 也有底板。
        Lift(LIFT_EMPTY, CellCenter(LIFT_P), "交换").Release();
        badges[LIFT_P] = BADGE_READY;
        badges[LIFT_EMPTY] = BADGE_READY;
        yield return Settled("交换");

        // 退回原格：收拢还没播完底板就在。
        Lift(LIFT_P, OffBoard(), "退回原格").Release();
        Assert.That(Settling(), Is.True, "还在收拢");
        Check("退回原格，收拢中");
        yield return Settled("退回原格");

        // 中断：当帧恢复，迟到的抬手不改变。
        var pointer = Lift(LIFT_P, CellCenter(LIFT_EMPTY2), "切后台");
        SimulatePause(true);
        SimulatePause(false);
        Check("切后台");
        pointer.Release();
        yield return Settled("切后台后迟到的抬手");

        pointer = Lift(LIFT_P, CellCenter(LIFT_EMPTY2), "快照恢复");
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        Check("快照恢复");
        pointer.Release();
        yield return Settled("快照恢复后迟到的抬手");

        // 同一指针没抬手又在另一格按下：上一次拿起的棋子和底板都回到原格。
        Lift(LIFT_P, CellCenter(LIFT_EMPTY2), "重新按下");
        pointer = PressCell(LIFT_W, false);
        if (Settling())
            failures.Add("重新按下：上一次拿起的棋子还留在飞行层");
        Check("重新按下");
        pointer.Release();
        yield return Settled("重新按下后抬手");

        yield return PutBubble(session, LIFT_EMPTY3);
        pointer = Lift(LIFT_P, CellCenter(LIFT_EMPTY2), "戳破确认");
        yield return ClickDetailButton(Find("m_btnPopBubble"));
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.True, "打开戳破确认");
        Check("戳破确认");
        yield return ClickDetailButton(Find("m_btnCancelBubble"));
        pointer.Release();
        yield return Settled("戳破确认后迟到的抬手");

        // 合成：订单要两枚 r，两枚 p 合出第一枚，画勾。
        Lift(LIFT_EMPTY, CellCenter(LIFT_P2), "合成").Release();
        badges.Remove(LIFT_EMPTY);
        badges[LIFT_P2] = BADGE_TICK;
        yield return Settled("合成");
        Assert.That(session.State.Cells[LIFT_EMPTY], Is.Zero, "已合成");

        // 背包只有一格：第一枚入包，第二枚（带勾）被拒，勾随拿起隐藏、收拢时跟着棋子。
        var bag = ScreenCenter(Find("m_btnBag"));
        Lift(LIFT_P, bag, "入包成功").Release();
        badges.Remove(LIFT_P);
        yield return Settled("入包成功");
        Assert.That(session.State.Backpack, Has.Count.EqualTo(1), "已入包");
        Lift(LIFT_P2, bag, "入包被拒").Release();
        Check("入包被拒，收拢中");
        yield return Settled("入包被拒");
        Assert.That(session.State.Backpack, Has.Count.EqualTo(1), "满包被拒");

        Assert.That(failures, Is.Empty, "拿起时隐藏原格标记，结束后每格标记与最终棋子一致");
    }

    /// <summary>整个棋盘上正在显示的订单标记：格子与底板或绿勾的图片名，按格子下标。绿勾跟着棋子走，挂在飞行层时也算原格的。</summary>
    private static (int, string)[] ShownBadges()
    {
        var intro = IntroBoard().Intro;
        return Enumerable.Range(0, Find("m_gridBoard").transform.childCount)
            .SelectMany(cell => new[] { intro.BadgeNode(cell).gameObject, OrderTick(cell) }.Select(node => (Cell: cell, Node: node)))
            .Where(badge => badge.Node.activeInHierarchy)
            .Select(badge => (badge.Cell, badge.Node.GetComponent<Image>().sprite.name)).ToArray();
    }

    private static GameObject OrderTick(int cell) => Find(IntroBoard().Intro.PieceNode(cell).gameObject, "m_goOrderTick");

    private static string Describe((int Cell, string Badge)[] badges) =>
        string.Join("、", badges.OrderBy(badge => badge.Cell).Select(badge => $"{badge.Cell}:{badge.Badge}"));

    private static void AssertBadges(string what, params (int, string)[] expected) =>
        Assert.That(Describe(ShownBadges()), Is.EqualTo(Describe(expected)), what);

    private static IEnumerator WaitForBadges(params (int, string)[] expected) =>
        WaitFor(() => Describe(ShownBadges()) == Describe(expected), $"订单标记为 {Describe(expected)}", 3);

    /// <summary>BoardLift 的受控棋盘、单格背包与订单：1 个 q；3 个 p；2 个 r（p 的合成结果），只有一枚 r 时画勾。</summary>
    private static void ArrangeLiftBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).OrderBy(piece => piece.Id).ToArray();
        // 取合成不掉额外棋子的 p，免得掉落占掉用例要用的空格。
        var p = products.Where(piece => piece.MergeResultId != 0).OrderBy(piece => piece.AfterMergeDrops.Count).First();
        var others = products.Where(piece => piece.ChainId != p.ChainId).ToArray();
        int q = others[0].Id, w = others.First(piece => piece.ChainId != others[0].ChainId).Id;
        ArrangeCells(production, tables, index => index switch
        {
            LIFT_Q => (q, CellState.Normal),
            LIFT_P or LIFT_P2 => (p.Id, CellState.Normal),
            LIFT_W => (w, CellState.Normal),
            _ => (0, CellState.Empty)
        });
        tables.Settings = BagSettings(production.Settings, 1, 3, 7);
        tables.BackpackExpansions = new[] { new MergeBackpackExpansion(2, 7), new MergeBackpackExpansion(3, 9) };
        int id = production.Orders.Keys.Max() + 1;
        var reward = new[] { new RewardEntry(RewardType.Diamond, 0, 1) };
        tables.Orders = new[]
        {
            new MergeOrder(id, new[] { new PieceCount(q, 1) }, reward),
            new MergeOrder(id + 1, new[] { new PieceCount(p.Id, 3) }, reward),
            new MergeOrder(id + 2, new[] { new PieceCount(p.MergeResultId, 2) }, reward)
        };
        tables.Days = new[] { new MergeDay(1, reward, new[] { id, id + 1, id + 2 }) };
    }
}
