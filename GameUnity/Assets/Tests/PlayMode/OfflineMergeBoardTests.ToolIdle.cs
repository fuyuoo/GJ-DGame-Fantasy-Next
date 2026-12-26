using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 道具棋子在棋盘上的待机动效（#611）：画面在动、同种共用一份网格、不改棋子和图标节点的姿态，
/// 所以拿起、点按、入场、入包和整段表现照常；关页后没有残留。画面与策划版的对照看截图。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int IDLE_BUTTERFLY = 16, IDLE_MAGNET = 18, IDLE_STYLER = 20, IDLE_OTHER_STYLER = 31, IDLE_OTHER_BUTTERFLY = 32;

    [UnityTest]
    public IEnumerator ToolPiecesIdleOnTheBoard() => Run(IdleBoard(IdleLookSteps));

    private static IEnumerator IdleBoard(Func<IMergeBoardSession, RenderTexture, IEnumerator> steps)
    {
        yield return LoadLogin();
        yield return OnToolSampleBoard("idle", production => IdleRules(production, index => index switch
        {
            IDLE_BUTTERFLY or IDLE_OTHER_BUTTERFLY => MergeToolSampleData.Butterfly,
            IDLE_MAGNET or 33 => MergeToolSampleData.Magnet,
            IDLE_STYLER or IDLE_OTHER_STYLER => MergeToolSampleData.Dryer,
            30 => 301,
            _ => 0
        }), WhenWarmed);
        yield return WaitFor(() => IdleMeshes() == 0, "关页后没有残留的网格", 1);

        IEnumerator WhenWarmed(IMergeBoardSession session, RenderTexture screen)
        {
            yield return WaitForWarm();
            yield return steps(session, screen);
        }
    }

    // 开盘后道具表现分帧预热：量帧耗、核对残留粒子前要等它做完。
    private static IEnumerator WaitForWarm() => WaitFor(() => !IntroBoard().ToolShow.gameObject.activeSelf, "道具表现预热完");

    private static MergeRules IdleRules(MergeRules production, Func<int, int> pieceAt)
    {
        var tables = ControlledTables(production, "tool-idle");
        ArrangeCells(production, tables, index => (pieceAt(index), pieceAt(index) == 0 ? CellState.Empty : CellState.Normal));
        ArrangeSampleDay(tables);
        return MergeRules.FromTables(tables);
    }

    private static IEnumerator IdleLookSteps(IMergeBoardSession session, RenderTexture screen)
    {
        var tools = new[] { IDLE_BUTTERFLY, IDLE_MAGNET, IDLE_STYLER };
        var before = tools.Select(cell => IdleShape(cell, "m_rectIdleIcon")).ToArray();
        yield return WaitFor(() => tools.Select((cell, i) => IdleShape(cell, "m_rectIdleIcon").SequenceEqual(before[i])).All(same => !same),
            "三种道具都在动", 2);
        foreach (int cell in tools)
        {
            Assert.That(CellNode(cell, "m_imgPiece").GetComponent<Image>().enabled, Is.False, $"{cell}：图标由待机画面代替");
            AssertIdlePose(cell, "待机时");
        }
        Assert.That(Exists(Find("MergeCell30"), "m_itemToolIdle"), Is.False, "普通棋子没有待机画面");
        Assert.That(IdleShape(IDLE_OTHER_BUTTERFLY, "m_rectIdleIcon"), Is.EqualTo(IdleShape(IDLE_BUTTERFLY, "m_rectIdleIcon")), "同种道具的画面相同");

        // 文件名里的时刻就是动效的时钟，策划版按同一时刻取图对照。
        for (int i = 0; i < (Shooting ? 6 : 1); i++)
        {
            yield return new WaitForSeconds(0.23f);
            yield return CaptureTarget(screen, FormattableString.Invariant($"tool-idle-{Time.time:0.0000}"));
        }

        // 被全屏窗口盖住时停下，露出后接着动。
        var icon = IdleNode(IDLE_BUTTERFLY, "m_rectIdleIcon").GetComponent<CanvasRenderer>();
        Vector3[] covered;
        GameModule.UIModule.ShowWindow<GameMainUI>();
        try
        {
            yield return WaitFor(() => !IntroBoard().IsVisible, "全屏窗口盖住棋盘页");
            covered = icon.GetMesh().vertices;
            yield return new WaitForSeconds(0.25f);
            Assert.That(icon.GetMesh().vertices, Is.EqualTo(covered), "盖住时不重画");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GameMainUI>();
        }
        yield return WaitFor(() => !icon.GetMesh().vertices.SequenceEqual(covered), "露出后接着动", 2);
    }

    /// <summary>拿起造型机时机身不晃、松手后又晃；发夹拿着时照样扇翅膀。</summary>
    [UnityTest]
    public IEnumerator ToolPiecesIdleWhileLifted() => Run(IdleBoard(IdleLiftSteps));

    private static IEnumerator IdleLiftSteps(IMergeBoardSession session, RenderTexture screen)
    {
        foreach (var (cell, sways) in new[] { (IDLE_STYLER, false), (IDLE_BUTTERFLY, true) })
        {
            var item = Find(Find($"MergeCell{cell}"), "m_rectIdleIcon").GetComponent<CanvasRenderer>();
            var pointer = ScreenPointer.Press(CellCenter(cell), Find($"MergeCell{cell}"));
            pointer.MoveTo(CellCenter(24));
            yield return null;
            var held = item.GetMesh().vertices;
            yield return new WaitForSeconds(0.25f);
            Assert.That(item.GetMesh().vertices.SequenceEqual(held), Is.EqualTo(!sways), $"{cell}：拿着时{(sways ? "照样动" : "机身不晃")}");
            yield return CaptureTarget(screen, $"tool-idle-lifted-{cell}");
            pointer.MoveTo(ScreenCenter(Find("m_btnDay")));
            pointer.Release();
            yield return WaitSettled();
            var settled = item.GetMesh().vertices;
            yield return WaitFor(() => !item.GetMesh().vertices.SequenceEqual(settled), $"{cell}：放回后接着动", 2);
            AssertIdlePose(cell, "放回后");
        }

        // 两台合为一体：右边那台也是同一种画面，变回一台后收起。
        var twin = ScreenPointer.Press(CellCenter(IDLE_STYLER), Find($"MergeCell{IDLE_STYLER}"));
        twin.MoveTo(CellCenter(IDLE_OTHER_STYLER));
        yield return WaitFor(() => Exists("m_imgTwinPiece"), "停够后合为一体", 3);
        yield return null;
        Assert.That(Find(Find("m_imgTwinPiece"), "m_itemToolIdle").activeInHierarchy, Is.True, "右边那台也有方底和光环");
        yield return CaptureTarget(screen, "tool-idle-twin");
        twin.MoveTo(ScreenCenter(Find("m_btnDay")));
        twin.Release();
        yield return WaitSettled();
        Assert.That(Exists("m_imgTwinPiece"), Is.False, "变回一台");
        AssertIdlePose(IDLE_STYLER, "变回一台后");
    }

    /// <summary>入场的缩放、点按的回弹、入包都照常，之后待机画面姿态正确；入包后那一格不再有画面。</summary>
    [UnityTest]
    public IEnumerator ToolPiecesIdleThroughIntroTapAndBag() => Run(IdleBoard(IdleOtherMotionSteps));

    private static IEnumerator IdleOtherMotionSteps(IMergeBoardSession session, RenderTexture screen)
    {
        var board = IntroBoard();
        board.HideForIntro();
        yield return null;
        Assert.That(IdleScale(IDLE_MAGNET), Is.EqualTo(0).Within(1e-3f), "入场前藏起来");
        board.PlayIntro();
        yield return WaitFor(() => IdleScale(IDLE_MAGNET) is > 0.05f and < 0.95f, "跟着入场放大", 5);
        yield return WaitForIdle();
        AssertIdlePose(IDLE_MAGNET, "入场后");

        float rest = IdleScale(IDLE_MAGNET);
        PressCell(IDLE_MAGNET, false).Release();
        yield return WaitFor(() => IdleScale(IDLE_MAGNET) > rest * 1.03f, "点按时跟着弹一下", 1);
        yield return WaitFor(() => Mathf.Abs(IdleScale(IDLE_MAGNET) - rest) < 1e-3f, "弹完回到原来大小", 1);

        var pointer = ScreenPointer.Press(CellCenter(IDLE_MAGNET), Find($"MergeCell{IDLE_MAGNET}"));
        pointer.MoveTo(ScreenCenter(Find("m_btnBag")));
        yield return null;
        pointer.Release();
        yield return WaitForIdle();
        Assert.That(session.State.Cells[IDLE_MAGNET], Is.Zero, "入包了");
        Assert.That(IdleShown(IDLE_MAGNET), Is.False, "那一格不再有待机画面");
        Assert.That(IdleShown(33), Is.True, "另一枚照常");

        static float IdleScale(int cell) =>
            IdleNode(cell, "m_itemToolIdle").transform.lossyScale.x / Find($"MergeCell{cell}").transform.lossyScale.x * 148 / 150;
    }

    /// <summary>整段表现接管时，用掉的道具当场收起待机画面，别的道具照常动。</summary>
    [UnityTest]
    public IEnumerator ToolPiecesIdleStopsWhenUsed() => Run(OnPointerBoard(IdleUseSteps, ArrangeButterflyBoard));

    private static IEnumerator IdleUseSteps(IMergeBoardSession session)
    {
        DropTool(BUTTERFLY, BUTTERFLY_OTHER);
        Assert.That(IntroBoard().Idle, Is.False, "整段表现在播");
        Assert.That(IdleShown(BUTTERFLY) || IdleShown(BUTTERFLY_OTHER), Is.False, "用掉的两只收起");
        var before = IdleShape(BUTTERFLY_STYLER, "m_rectIdleIcon");
        yield return WaitFor(() => !IdleShape(BUTTERFLY_STYLER, "m_rectIdleIcon").SequenceEqual(before), "造型机照常动", 1);
        Assert.That(IntroBoard().Idle, Is.False, "这时还在播");
        yield return WaitForIdle();
        AssertBoard(session.State);
        Assert.That(IdleShown(BUTTERFLY), Is.False, "播完也没有再出现");
    }

    /// <summary>
    /// 合成吸引：旁边的普通棋子互相靠拢时，道具不跟着挪，待机照常。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPiecesIdleBesideAnAttractingPair() => Run(OnPointerBoard(IdleAttractSteps, ArrangeButterflyBoard));

    private static IEnumerator IdleAttractSteps(IMergeBoardSession session)
    {
        ((IMergeBoardView)IntroBoard()).PlayAttract(30, 31);
        var before = IdleShape(BUTTERFLY, "m_rectIdleIcon");
        yield return WaitFor(() => !IdleShape(BUTTERFLY, "m_rectIdleIcon").SequenceEqual(before), "待机照常", 1);
        Assert.That(Settling(), Is.True, "吸引在播");
        AssertIdlePose(BUTTERFLY, "吸引时");
        ((IMergeBoardView)IntroBoard()).StopAttract(true);
    }

    /// <summary>
    /// 应援礼盒按固定次序发的道具各领一次：落地前目标格没有待机画面，落地当帧就有、在原位、在动；
    /// 期间有订单标记的格子显示的就是逻辑上的棋子，播完后标记就是订单保留的格子。每种道具播完整一段。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistGiftToolsIdleOnceTheyLand()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => IdleGiftSteps(session));
        }
    }

    private static IEnumerator IdleGiftSteps(IMergeBoardSession session)
    {
        var tools = session.Rules.Assist.FixedTools;
        Assert.That(tools, Is.Not.Empty, "礼盒有固定发的道具");
        while (session.State.AssistBoxes < tools.Count)
        {
            LeaveEmpty(session, 3);
            yield return ReadyGift(session);
            ClaimGift(session);
            var board = GiftBoard();
            var show = board.AssistGift;
            var gifts = show.Plan.Gifts;
            int index = Enumerable.Range(0, gifts.Count).Single(i => gifts[i].Tool), cell = gifts[index].Cell, piece = gifts[index].Piece;
            Assert.That(cell, Is.GreaterThanOrEqualTo(0), $"{piece} 落到棋盘");
            yield return AtTimeScale(3, WatchTheGift());

            IEnumerator WatchTheGift()
            {
                while (!board.Idle)
                {
                    Assert.That(IdleShown(cell), Is.EqualTo(index < show.Landed), $"{piece}，{show.Age:0.000} 秒：落地后才有待机画面");
                    foreach (var (marked, _) in ShownBadges())
                        Assert.That(IconName(marked), Is.EqualTo(TbMergePieceConfig.DataMap[session.State.Cells[marked]].Icon),
                            $"{piece}，{show.Age:0.000} 秒：格 {marked} 有标记，显示的就是逻辑上的棋子");
                    yield return null;
                }

                AssertIdlePose(cell, "礼盒发完后");
                var before = IdleShape(cell, "m_rectIdleIcon");
                yield return WaitFor(() => !IdleShape(cell, "m_rectIdleIcon").SequenceEqual(before), $"{piece} 在动", 2);
                Assert.That(ShownBadges().Select(badge => badge.Item1),
                    Is.EqualTo(MergeOrders.Reserve(session.Rules, session.State).Cells.OrderBy(item => item)), $"{piece}：播完后就是订单保留的格子");
                yield return Capture($"assist-gift-idle-{piece}");
            }
        }
    }

    /// <summary>
    /// 满盘棋子、其中 20 件道具：整盘照常。<c>Library/DGame.ToolSample</c> 存在时量帧耗，与同一盘全是普通棋子的比。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPiecesIdleOnAFullBoard() => Run(IdleFullBoard());

    private static IEnumerator IdleFullBoard()
    {
        yield return LoadLogin();
        var report = new List<string>();
        foreach (bool tools in new[] { false, true, false, true })
        {
            yield return OnToolSampleBoard("idle-full", production => IdleRules(production, index => tools && index % 3 == 0 && index < 60
                ? (index / 3 % 3) switch { 0 => MergeToolSampleData.Butterfly, 1 => MergeToolSampleData.Magnet, _ => MergeToolSampleData.Dryer }
                : new[] { 301, 503, 902, 1003 }[index % 4]), Steps);
            yield return WaitFor(() => IdleMeshes() == 0, "关页后没有残留的网格", 1);

            IEnumerator Steps(IMergeBoardSession session, RenderTexture screen)
            {
                yield return WaitForWarm();
                Assert.That(Enumerable.Range(0, session.State.Cells.Count).Count(IdleShown), Is.EqualTo(tools ? 20 : 0));
                if (tools)
                    yield return CaptureTarget(screen, "tool-idle-full");
                if (Directory.Exists(TOOL_SAMPLE_DIRECTORY))
                    yield return Measure();
            }

            IEnumerator Measure()
            {
                int vsync = QualitySettings.vSyncCount, rate = Application.targetFrameRate;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                try
                {
                    yield return new WaitForSecondsRealtime(1);
                    var frames = new List<float>();
                    using var update = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame", 256);
                    for (float end = Time.realtimeSinceStartup + 4; Time.realtimeSinceStartup < end;)
                    {
                        yield return null;
                        frames.Add(Time.unscaledDeltaTime * 1000);
                    }
                    var allocated = update.ToArray().Select(sample => sample.Value).OrderBy(value => value).ToArray();
                    frames.Sort();
                    report.Add($"{(tools ? "20 件道具" : "全是普通棋子")}：平均 {frames.Average():0.00} 中位 {frames[frames.Count / 2]:0.00} " +
                               $"95% {frames[(int)(frames.Count * 0.95f)]:0.00} ms（{frames.Count} 帧）；每帧分配中位 {allocated[allocated.Length / 2]} 字节");
                }
                finally
                {
                    QualitySettings.vSyncCount = vsync;
                    Application.targetFrameRate = rate;
                }
            }
        }
        if (report.Count > 0)
            File.WriteAllLines(Path.Combine(TOOL_SAMPLE_DIRECTORY, "idle-full.txt"), report);
    }

    private static Vector3[] IdleShape(int cell, string layer) => IdleNode(cell, layer).GetComponent<CanvasRenderer>().GetMesh().vertices;

    // 只在图标节点下找：合为一体时右边那台也有一份待机画面。
    private static GameObject IdleNode(int cell, string name) => Find(CellNode(cell, "m_imgPiece"), name);

    private static bool IdleShown(int cell) => Exists(CellNode(cell, "m_imgPiece"), "m_itemToolIdle") &&
                                               IdleNode(cell, "m_itemToolIdle").activeInHierarchy;

    private static int IdleMeshes() => Resources.FindObjectsOfTypeAll<Mesh>().Count(mesh => mesh != null && mesh.name == nameof(MergeToolIdle));

    /// <summary>待机只画在自己的网格里：棋子和图标节点都在原位、原大小、不旋转。</summary>
    private static void AssertIdlePose(int cell, string when)
    {
        Assert.That(IdleShown(cell), Is.True, $"{cell} {when}：有待机画面");
        foreach (string name in new[] { "m_rectItem", "m_imgPiece" })
        {
            var node = (RectTransform)CellNode(cell, name).transform;
            Assert.That((node.localScale - Vector3.one).magnitude + node.anchoredPosition.magnitude + Quaternion.Angle(node.localRotation, Quaternion.identity),
                Is.LessThan(1e-3f), $"{cell} {when}：{name} 在原位");
        }
    }
}
