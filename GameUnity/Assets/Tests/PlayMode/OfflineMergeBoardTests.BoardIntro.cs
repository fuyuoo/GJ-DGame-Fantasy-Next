using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 棋盘页开局入场部件（spec #481 V2）：在离线棋盘上直接调用“藏起来、播放、收尾”，并经真实入口 <c>OnApplicationPause(true)</c> 与
/// <c>OnMergeBoardRestored</c> 验证“藏起来阶段不响应、播放中收到终态”。入场计划的排期由 GameClientTests 覆盖。
/// 要看棋子外层节点、订单底板与订单卡时走部件暴露的内部属性（<see cref="MergeBoardUI.Intro"/>），不按路径找节点。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    internal static MergeBoardUI IntroBoard() => (MergeBoardUI)GameModule.UIModule.GetWindow<GmMergeBoardUI>();

    /// <summary>有棋子且没被遮罩盖住的格子：开局入场缩放的棋子。</summary>
    internal static int[] EnteringCells(IMergeQuery state) => Enumerable.Range(0, state.Cells.Count)
        .Where(cell => state.Cells[cell] != 0 && !IsMasked(state.States[cell])).ToArray();

    /// <summary>入场涉及的全部节点的缩放与位置：每格的棋子与订单底板、订单卡、顶栏。终态须与入场前逐项相等。</summary>
    internal static (string Name, Vector3 Scale, Vector2 Position)[] IntroPose(MergeBoardUI board, IMergeQuery state)
    {
        var intro = board.Intro;
        var nodes = new List<(string, RectTransform)>();
        for (int cell = 0; cell < state.Cells.Count; cell++)
        {
            nodes.Add(($"格 {cell} 棋子", intro.PieceNode(cell)));
            nodes.Add(($"格 {cell} 订单底板", intro.BadgeNode(cell)));
        }
        for (int order = 0; order < intro.OrderNodes.Count; order++)
            nodes.Add(($"订单卡 {order}", intro.OrderNodes[order]));
        nodes.Add(("顶栏", (RectTransform)Find("m_canvasTopBar").transform));
        // 穿透转场只在入场期间放大窗口根，终态须是 1:1。
        nodes.Add(("棋盘窗口根", board.rectTransform));
        return nodes.Select(node => (node.Item1, node.Item2.localScale, node.Item2.anchoredPosition)).ToArray();
    }

    /// <summary>
    /// 入场各节点与 <paramref name="rest"/> 逐项相等：节点与顺序相同，缩放、位置容许 1e-3。
    /// <c>anchoredPosition</c> 写入再读回会差约 1e-5，与入场无关，也远小于一个像素。
    /// </summary>
    internal static void AssertIntroPose(MergeBoardUI board, IMergeQuery state, (string Name, Vector3 Scale, Vector2 Position)[] rest,
        string message)
    {
        var now = IntroPose(board, state);
        Assert.That(now.Select(node => node.Name), Is.EqualTo(rest.Select(node => node.Name)), message);
        Assert.That(IntroPoseDiff(now, rest), Is.Empty, message);
    }

    /// <summary>缩放或位置与 <paramref name="rest"/> 相差达到 1e-3 的节点。</summary>
    private static string[] IntroPoseDiff((string Name, Vector3 Scale, Vector2 Position)[] now, (string Name, Vector3 Scale, Vector2 Position)[] rest) =>
        now.Zip(rest, (after, before) => (After: after, Before: before))
            .Where(pair => !(Vector3.Distance(pair.After.Scale, pair.Before.Scale) < 1e-3f &&
                             Vector2.Distance(pair.After.Position, pair.Before.Position) < 1e-3f))
            .Select(pair => $"{pair.After.Name}：缩放 {pair.Before.Scale:F5}→{pair.After.Scale:F5}，" +
                            $"位置 {pair.Before.Position:F5}→{pair.After.Position:F5}")
            .ToArray();

    /// <summary>藏起来：入场的棋子与订单底板、订单卡缩放为 0，没入场的格子不动，顶栏整个在设计区域之上；棋盘页不空闲。</summary>
    internal static void AssertIntroHidden(MergeBoardUI board, IMergeQuery state, string when)
    {
        var intro = board.Intro;
        var entering = EnteringCells(state);
        Assert.That(entering, Is.Not.Empty, $"{when}：棋盘上有会入场的棋子");
        for (int cell = 0; cell < state.Cells.Count; cell++)
        {
            var expected = entering.Contains(cell) ? Vector3.zero : Vector3.one;
            Assert.That(intro.PieceNode(cell).localScale, Is.EqualTo(expected), $"{when}：格 {cell} 的棋子节点");
            Assert.That(intro.BadgeNode(cell).localScale, Is.EqualTo(expected), $"{when}：格 {cell} 的订单底板");
        }
        Assert.That(intro.OrderNodes, Is.Not.Empty, $"{when}：有订单卡");
        Assert.That(intro.OrderNodes.Count, Is.EqualTo(OrderCards().Length), $"{when}：订单卡都在栏里");
        foreach (var card in intro.OrderNodes)
            Assert.That(card.localScale, Is.EqualTo(Vector3.zero), $"{when}：订单卡");

        var camera = Find("m_btnDay").GetComponentInParent<GraphicRaycaster>().eventCamera;
        // 没解锁的应援礼盒不显示，但位移量照样按它算，所以从入口组件取，不按显示的节点找。
        var lowest = new[] { (RectTransform)Find("m_btnDay").transform, (RectTransform)Find("m_btnBoardGm").transform, board.Assist.rectTransform }
            .Select(node => (node.name, Bottom: Heights(node).Min())).OrderBy(node => node.Bottom).First();
        Assert.That(lowest.Bottom, Is.GreaterThanOrEqualTo(Heights((RectTransform)Find("m_rectDesign").transform).Max() - 0.5f),
            $"{when}：头像、GM 按钮、应援礼盒里最低的 {lowest.name} 在设计区域顶边之上");
        Assert.That(board.Idle, Is.False, $"{when}：藏起来时棋盘页不空闲");

        IEnumerable<float> Heights(RectTransform node)
        {
            var corners = new Vector3[4];
            node.GetWorldCorners(corners);
            return corners.Select(corner => RectTransformUtility.WorldToScreenPoint(camera, corner).y);
        }
    }

    private static int IntroTweens(MergeBoardUI board) => (DOTween.TweensByTarget(board.Intro) ?? new List<Tween>()).Count;

    /// <summary>有一颗入场棋子已经开始弹出：播放中的中间态。</summary>
    private static bool AnyPieceEntered(MergeBoardUI board, IMergeQuery state) =>
        EnteringCells(state).Any(cell => board.Intro.PieceNode(cell).localScale.x > 0f);

    /// <summary>棋盘页的订单需求棋子：放到空格上，该格出现订单底板。</summary>
    private static int PutNeededPiece(IMergeBoardSession session, MergeOrder order)
    {
        int empty = EmptyCells(session.State).First();
        Submit(session, MergeCommand.GmPutPiece(empty, order.Requirements[0].PieceId, 0), "放订单要的棋子");
        return empty;
    }

    private static IEnumerable<int> EmptyCells(IMergeQuery state) => Enumerable.Range(0, state.Cells.Count)
        .Where(cell => state.Cells[cell] == 0 && state.States[cell] == CellState.Empty);

    /// <summary>
    /// 藏起来时棋子、订单卡、顶栏不可见；其间改变体力与订单、触发刷新后仍不可见，期间新出现的棋子同样不可见，有订单需求的格子不露空底板。
    /// </summary>
    [UnityTest]
    public IEnumerator IntroHidesThePiecesOrdersAndTopBar() => Run(OnOrderRulesBoard(IntroHidesTheBoardSteps));

    private static IEnumerator IntroHidesTheBoardSteps(IMergeBoardSession session, (MergeRules Rules, MergeOrder Big, MergeOrder Small) config)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        board.HideForIntro();
        yield return null;
        AssertIntroHidden(board, session.State, "藏起来后");

        // 订单变化：放一枚订单要的棋子，新出现的棋子与它的订单底板同样不可见。
        int needed = PutNeededPiece(session, config.Small);
        yield return WaitForPresentation(session);
        yield return null;
        Assert.That(board.Intro.BadgeNode(needed).gameObject.activeSelf, Is.True, "订单要的棋子所在的格子垫了底板");
        AssertIntroHidden(board, session.State, "订单变化后");

        // 体力变化：放一个手动发射器再点它，消耗体力，产物落地的格子同样不可见。
        int emitter = EmptyCells(session.State).First();
        Submit(session, MergeCommand.GmPutPiece(emitter, session.Rules.Pieces.Values.OrderBy(piece => piece.Id)
            .First(piece => piece.Emitter?.Mode == EmitMode.Manual).Id, 0), "放手动发射器");
        yield return WaitForPresentation(session);
        int stamina = session.State.Stamina;
        Submit(session, MergeCommand.TapEmitter(emitter), "点发射器");
        Assert.That(session.State.Stamina, Is.LessThan(stamina), "体力变了");
        yield return WaitForPresentation(session);
        yield return null;
        AssertIntroHidden(board, session.State, "体力变化后");

        // 触发刷新。
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(session);
        yield return null;
        AssertIntroHidden(board, session.State, "刷新后");
        board.FinishIntro();
    }

    /// <summary>绿勾跟着棋子入场：藏起来时不可见，弹出中与棋子同样大，播完回到原大小。</summary>
    [UnityTest]
    public IEnumerator IntroScalesTheOrderTickWithThePiece() => Run(OnPointerBoard(IntroTickSteps, ArrangeBadgeBoard));

    private static IEnumerator IntroTickSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var tick = OrderTick(BADGE_HALF);
        Assert.That(tick.activeInHierarchy, Is.True, "只齐一件的画勾");
        // 弹出会过冲，按棋盘的缩放换算成倍数。
        float Scale() => tick.transform.lossyScale.x / Find("m_gridBoard").transform.lossyScale.x;
        board.HideForIntro();
        yield return null;
        Assert.That(Scale(), Is.Zero, "藏起来时看不见");
        var done = board.PlayIntro();
        bool popping = false;
        while (done.Status == UniTaskStatus.Pending)
        {
            float piece = board.Intro.PieceNode(BADGE_HALF).localScale.x;
            Assert.That(Scale(), Is.EqualTo(piece).Within(1e-3f), "与棋子同样大");
            popping |= piece > 0f && piece < 1f;
            yield return null;
        }
        Assert.That(popping, Is.True, "取到了弹出的中间态");
        Assert.That(Scale(), Is.EqualTo(1f).Within(1e-3f), "播完回到原大小");
        Assert.That(tick.activeInHierarchy, Is.True, "播完仍有勾");
    }

    /// <summary>
    /// 藏起来期间经真实入口切后台与快照恢复，仍是起点；随后播放照常，播完终态各节点的缩放与位置与入场前相等（含顶栏），入场补间为 0，
    /// 棋盘页恢复空闲，“入场完成”信号完成。
    /// </summary>
    [UnityTest]
    public IEnumerator IntroStaysHiddenThroughPauseAndRestoreThenPlays() => Run(OnOrderRulesBoard(IntroStaysHiddenSteps));

    private static IEnumerator IntroStaysHiddenSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, session.State);
        board.HideForIntro();
        yield return null;
        SimulatePause(true);
        yield return null;
        AssertIntroHidden(board, session.State, "切后台后");
        SimulatePause(false);
        yield return null;
        AssertIntroHidden(board, session.State, "回前台后");
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return null;
        AssertIntroHidden(board, session.State, "快照恢复后");

        var done = board.PlayIntro();
        Assert.That(board.Idle, Is.False, "播放中不空闲");
        yield return WaitFor(() => AnyPieceEntered(board, session.State), "第一颗棋子开始弹出", 5);
        Assert.That(done.Status, Is.EqualTo(UniTaskStatus.Pending), "还没播完时信号未完成");
        yield return WaitFor(() => board.Idle, "入场播完后棋盘页空闲", 10);
        AssertIntroPose(board, session.State, rest, "终态与入场前逐项相等");
        Assert.That(IntroTweens(board), Is.Zero, "入场补间为 0");
        Assert.That(done.Status, Is.EqualTo(UniTaskStatus.Succeeded), "播完后信号完成");
    }

    /// <summary>播放中切后台：立即收到终态，棋盘页空闲，入场补间为 0，信号完成。</summary>
    [UnityTest]
    public IEnumerator PausingWhileTheIntroPlaysJumpsToTheEnd() =>
        Run(OnOrderRulesBoard(session => IntroJumpsToTheEndSteps(session, () => SimulatePause(true), () => SimulatePause(false))));

    /// <summary>播放中快照恢复：立即收到终态，棋盘页空闲，入场补间为 0，信号完成。</summary>
    [UnityTest]
    public IEnumerator RestoringWhileTheIntroPlaysJumpsToTheEnd() =>
        Run(OnOrderRulesBoard(session => IntroJumpsToTheEndSteps(session,
            () => DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session), () => { })));

    private static IEnumerator IntroJumpsToTheEndSteps(IMergeBoardSession session, Action trigger, Action after)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, session.State);
        board.HideForIntro();
        yield return null;
        var done = board.PlayIntro();
        yield return WaitFor(() => AnyPieceEntered(board, session.State), "第一颗棋子开始弹出", 5);
        Assert.That(IntroPoseDiff(IntroPose(board, session.State), rest), Is.Not.Empty, "触发前入场在播");

        trigger();
        AssertIntroPose(board, session.State, rest, "触发的当时入场立即收到终态");
        Assert.That(IntroTweens(board), Is.Zero, "入场补间为 0");
        Assert.That(done.Status, Is.EqualTo(UniTaskStatus.Succeeded), "信号完成");
        after();
        yield return WaitForPlacement();
        Assert.That(board.Idle, Is.True);
        AssertIntroPose(board, session.State, rest, "之后仍是终态");
    }

    /// <summary>收尾：对藏起来收到终态，对播放中收到终态并完成信号；已经在终态时再收尾无操作。</summary>
    [UnityTest]
    public IEnumerator FinishSettlesAHiddenAndAPlayingIntro() => Run(OnOrderRulesBoard(FinishSettlesTheIntroSteps));

    private static IEnumerator FinishSettlesTheIntroSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        var rest = IntroPose(board, session.State);

        board.FinishIntro();
        AssertIntroPose(board, session.State, rest, "未启用时收尾无操作");
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Off));

        board.HideForIntro();
        yield return null;
        board.FinishIntro();
        AssertIntroPose(board, session.State, rest, "藏起来时收尾收到终态");
        Assert.That(board.Idle, Is.True);

        board.HideForIntro();
        var done = board.PlayIntro();
        yield return WaitFor(() => AnyPieceEntered(board, session.State), "第一颗棋子开始弹出", 5);
        board.FinishIntro();
        AssertIntroPose(board, session.State, rest, "播放中收尾收到终态");
        Assert.That(IntroTweens(board), Is.Zero, "入场补间为 0");
        Assert.That(done.Status, Is.EqualTo(UniTaskStatus.Succeeded), "信号完成");
        Assert.That(board.Idle, Is.True);

        board.FinishIntro();
        AssertIntroPose(board, session.State, rest, "再收尾无操作");
    }

    /// <summary>播放中关闭棋盘页：无异常日志，没有残留补间（<c>PlayingAnimations()</c> 为空），信号完成；对已销毁的棋盘收尾无操作。</summary>
    [UnityTest]
    public IEnumerator ClosingTheBoardWhileTheIntroPlaysLeavesNothingBehind() =>
        Run(OnOrderRulesBoard(ClosingTheBoardDuringTheIntroSteps));

    private static IEnumerator ClosingTheBoardDuringTheIntroSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        board.HideForIntro();
        yield return null;
        var done = board.PlayIntro();
        yield return WaitFor(() => AnyPieceEntered(board, session.State), "第一颗棋子开始弹出", 5);

        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "棋盘页关闭");
        Assert.That(done.Status, Is.EqualTo(UniTaskStatus.Succeeded), "棋盘销毁时信号完成");
        Assert.That(IntroTweens(board), Is.Zero, "入场补间为 0");
        Assert.That(PlayingAnimations(), Is.Empty, "没有残留补间");
        Assert.DoesNotThrow(() => board.FinishIntro(), "对已销毁的棋盘收尾无操作");

        // 外层夹具还要点关闭按钮：重新打开。
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
    }

    /// <summary>入场不等弹窗：带待拍照日程弹窗的离线局面，弹窗开着时入场照常播完，终态与入场前相等。</summary>
    [UnityTest]
    public IEnumerator IntroPlaysBehindThePendingPhotoPopup() => Run(IntroBehindThePhotoPopupSteps());

    private static IEnumerator IntroBehindThePhotoPopupSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"intro-{Guid.NewGuid():N}");
        var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, null);
        try
        {
            StarScheduleUI.ExportDirectoryForTests = saves + ".photos";
            int day = session.Rules.Schedules.Keys.Min();
            FastForwardTo(session, day, ForwardStop.AllOrders);
            var schedule = session.Rules.Schedules[day];
            Submit(session, MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0], schedule.RequiresInk ? ScheduleInk.Flower : null),
                "拍照");
            Assert.That(MergeGame.HasPendingPhoto(session.State), Is.True, "有待领取的照片");
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var board = IntroBoard();
            yield return WaitFor(() => Exists(nameof(StarScheduleUI)), "待拍照日程弹窗打开", 10);
            yield return WaitFor(() => PlayingAnimations().Length == 0, "弹窗展开", 10);
            var rest = IntroPose(board, session.State);
            board.HideForIntro();
            var done = board.PlayIntro();
            yield return WaitFor(() => done.Status == UniTaskStatus.Succeeded, "弹窗盖着时入场照常播完", 10);
            Assert.That(Exists(nameof(StarScheduleUI)), Is.True, "入场没有关掉弹窗");
            AssertIntroPose(board, session.State, rest, "终态与入场前相等");
        }
        finally
        {
            StarScheduleUI.ExportDirectoryForTests = null;
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(saves);
            DeleteGmSaves(saves + ".photos");
        }
    }

    /// <summary>入场不处理选中格：带选中格的离线局面，入场播完后选中框仍在，各节点回到入场前。</summary>
    [UnityTest]
    public IEnumerator IntroLeavesTheSelectedCellAlone() => Run(OnOrderRulesBoard(IntroWithASelectionSteps));

    private static IEnumerator IntroWithASelectionSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForPlacement();
        yield return Tap(EnteringCells(session.State).First());
        Assert.That(Find("m_tfChoose").activeSelf, Is.True, "选中了一格");
        var rest = IntroPose(board, session.State);
        board.HideForIntro();
        var done = board.PlayIntro();
        yield return WaitFor(() => done.Status == UniTaskStatus.Succeeded, "入场播完", 10);
        Assert.That(Find("m_tfChoose").activeSelf, Is.True, "选中框不受入场影响");
        AssertIntroPose(board, session.State, rest, "终态与入场前相等");
    }

    /// <summary>
    /// 像素差的补充证据（取图票临时建截图目录时才存图）：局面不含发射器与满级棋子，同一实例先拍基线、再藏起来、播放后再拍；
    /// 入场前后的棋盘区与顶栏区由 <c>compare_shots.py diff</c> 比较。断言本身仍是结构断言。
    /// </summary>
    [UnityTest]
    public IEnumerator IntroShotsOfTheBoardBeforeHiddenAndAfter() => Run(IntroShotsSteps());

    /// <summary>
    /// 取图用的受控棋盘（不含发射器与满级棋子，避免循环粒子相位不同）：发射器和没有下一级的棋子换成空格，前 12 个普通遮罩格也打开成空格，
    /// 再用 GM 在空格摆一批有下一级的产品棋子。
    /// </summary>
    internal static IMergeBoardSession ShotsSession(string slot, string stateId)
    {
        var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
        var tables = ControlledTables(production, stateId);
        var opened = production.InitialBoard.Select((cell, index) => (cell, index)).Where(item => item.cell.State == CellState.NormalMask)
            .Take(12).Select(item => item.index).ToHashSet();
        tables.InitialCells = production.InitialBoard.Select((cell, index) => opened.Contains(index) ||
            cell.State == CellState.Normal && !(cell.PieceId != 0 && production.Pieces[cell.PieceId] is { Emitter: null, MergeResultId: not 0 })
            ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
            : cell).ToArray();
        var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product && piece.Emitter == null &&
                piece.MergeResultId != 0).OrderBy(piece => piece.Id).Take(4).Select(piece => piece.Id).ToArray();
        var empties = EmptyCells(session.State).Take(10).ToArray();
        Assert.That(empties.Length, Is.GreaterThanOrEqualTo(6), "棋盘上有足够的空格");
        for (int i = 0; i < empties.Length; i++)
            Submit(session, MergeCommand.GmPutPiece(empties[i], products[i % products.Length], 0), $"GM 摆棋子 {i}");
        return session;
    }

    private static IEnumerator IntroShotsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var session = ShotsSession(slot, "intro-shots");
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var board = IntroBoard();
            yield return WaitForPlacement();
            var rest = IntroPose(board, session.State);
            yield return CaptureSettled("intro-baseline");

            board.HideForIntro();
            yield return null;
            AssertIntroHidden(board, session.State, "藏起来后");
            yield return Capture("intro-hidden");

            var done = board.PlayIntro();
            yield return WaitFor(() => done.Status == UniTaskStatus.Succeeded, "入场播完", 10);
            yield return WaitForPlacement();
            AssertIntroPose(board, session.State, rest, "终态与入场前相等");
            yield return CaptureSettled("intro-after");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }
}
