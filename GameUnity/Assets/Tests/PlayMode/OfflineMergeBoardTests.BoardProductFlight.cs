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
/// 产物飞入（spec #266 BoardProductFlight，票 #272）：发射器产物借落点格的棋子节点挂在飞行层，按格距定时长、沿顶高半格的抛物线飞、
/// 在来向 30 单位处落下再回中，回中即落地，随后播落地光环与普通落地回弹 Play_2；合成额外掉落直线飞 0.5 秒、余程 25% 起播光晕、
/// 气泡全程罩着、无光环。轨迹与缩放的逐帧数值由 GameClientTests 的 BoardProductFlight 用例按同一模型覆盖，这里在真实界面上按
/// 落点格局部坐标逐帧对照，并核对层级、特效、锁格、接管与中断。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：手动发射器 EMITTER 在第 4 行中间，空格 FLIGHT_EMPTY 分布在一格、三格、五格（斜向）和下方四格外，其余摆不相关的填充棋子。
    // 左下角 DROP_A→DROP_B 合成必掉一件带气泡的棋子，最近的空格是腾空的 DROP_A；DROP_C 是另一对的源，与 DROP_D 合成。
    private const int FLIGHT_EMITTER = 31, DROP_A = 56, DROP_B = 49, DROP_C = 42, DROP_D = 35;
    private static readonly int[] s_flightEmpty = { 30, 32, 0, 34, 59, 62 };
    private const float FLIGHT_FRAME = 1f / 30f, FLIGHT_CELL = 150f, FLIGHT_SLOW = 0.25f;

    /// <summary>
    /// 慢放到 0.25 倍连点三次：每次花费立即显示、产物当场起飞（棋子节点挂到飞行层、格子里不显示），多枚同时在飞；
    /// 每枚按落点格局部坐标逐帧对照发射轨迹（时长、拱高、偏移点、回中），图标先放大到 1.2 内、压到约 0.42、恢复到 1；
    /// 回中当帧落地、播光环，图标随后按 Play_2 回弹（最小约 0.911、最大约 1.024），最后一枚落地当帧棋盘已空闲。
    /// 正常速度再发一枚：回弹中拿起它，回弹立即停下、停留超过回弹时长也不被旧回调挂回；移走后同一格再落一枚，光环与回弹从头播。
    /// 棋盘缩到 0.8 倍再发一枚：落点格局部坐标里的轨迹与偏移不变，最终在格子中心。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardProductFlightArcsLandsAndBounces() =>
        Run(OnPointerBoard(BoardProductFlightArcSteps, ArrangeFlightBoard));

    private static IEnumerator BoardProductFlightArcSteps(IMergeBoardSession session)
    {
        using var log = new CommitLog(session);
        var parts = CellParts();
        var board = (RectTransform)Find("m_rectBoard").transform;
        var boardScale = board.localScale;
        try
        {
            yield return Tap(FLIGHT_EMITTER);
            var flights = new List<ProductFlight>();
            bool idleChecked = false;
            yield return AtTimeScale(FLIGHT_SLOW, EmitThree());

            IEnumerator EmitThree()
            {
                // 慢放采样期间每帧固定推进 1/CAPTURE_FPS 秒（再乘慢放倍率），机器卡一下也不漏采压缩的谷底。
                Time.captureDeltaTime = 1f / CAPTURE_FPS;
                int frame = 0, shots = 0;
                while (flights.Count < 3 || flights.Any(flight => !flight.Bounced))
                {
                    if (flights.Count < 3 && frame == flights.Count * 8)
                    {
                        int commits = log.Commits.Count;
                        PressCell(FLIGHT_EMITTER, false).Release();
                        Assert.That(log.Commits.Count, Is.EqualTo(commits + 1), $"第 {flights.Count} 次点发射器产出");
                        Assert.That(Shown("m_textStamina"), Is.EqualTo(session.State.Stamina.ToString()), "花费立即显示");
                        var flight = new ProductFlight(parts, SpawnedBy(log));
                        Assert.That(flight.Flying, Is.True, "提交当场起飞");
                        Assert.That(PieceShown(flight.Target), Is.False, "落点格在落地前不显示");
                        if (flights.Count > 0)
                            Assert.That(flights.Count(other => other.Flying), Is.GreaterThanOrEqualTo(1), "飞行中可再点发射器");
                        flights.Add(flight);
                    }
                    foreach (var flight in flights)
                        flight.Sample();
                    var last = flights.LastOrDefault();
                    if (!idleChecked && flights.Count == 3 && flights.All(flight => flight.End >= 0f))
                    {
                        idleChecked = true;
                        Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>() is MergeBoardUI { Idle: true }, Is.True,
                            "最后一枚回中当帧棋盘空闲，不等落地回弹");
                        Assert.That(flights.Any(flight => !flight.Bounced), Is.True, "此时回弹还在播");
                    }
                    if (shots < 8 && last != null && last.Flying && frame % 6 == 0)
                        yield return Capture($"board-product-flight-{++shots:00}");
                    else
                        yield return null;
                    frame++;
                    Assert.That(frame, Is.LessThan(3000), "三枚都落地并回弹完");
                }
                Time.captureDeltaTime = 0;
            }

            Assert.That(idleChecked, Is.True, "核对过落地当帧空闲");
            Assert.That(FlyingIcons(), Is.Empty, "产物不用临时飞行图标");
            foreach (var flight in flights)
                AssertEmitterFlight(flight, $"第 {flights.IndexOf(flight)} 枚");
            Assert.That(flights.Select(flight => flight.CellsAway).Max(), Is.GreaterThan(2.5f), "有远格飞行");
            yield return WaitForIdle();
            AssertBoard(session.State);

            // 正常速度：回弹中拿起接管，回弹立即停下，旧回调不挂回；移走后同一格再落一枚，光环与回弹从头播。
            var taken = new ProductFlight(parts, EmitOnce(log));
            while (taken.End < 0f)
            {
                taken.Sample();
                yield return null;
            }
            Assert.That(taken.RingShown, Is.True, "落地播光环");
            Assert.That(DOTween.TweensByTarget(taken.Piece)?.Count ?? 0, Is.GreaterThan(0), "落地回弹在播");
            var grab = ScreenPointer.Press(CellCenter(taken.Target), Find($"MergeCell{taken.Target}"));
            grab.MoveTo(CellCenter(taken.Target) + Vector2.up * ScreenSize(Find($"MergeCell{taken.Target}")).y / 3);
            Assert.That(taken.Item.parent.name, Is.EqualTo("m_tfFly"), "回弹中可以拿起");
            Assert.That(taken.Piece.localScale, Is.EqualTo(Vector3.one), "拿起即停下回弹");
            Assert.That(DOTween.TweensByTarget(taken.Piece)?.Count ?? 0, Is.Zero, "没有残留的回弹");
            yield return new WaitForSeconds(0.8f);
            Assert.That(taken.Item.parent.name, Is.EqualTo("m_tfFly"), "旧回调不把拿起的棋子挂回");
            Assert.That(taken.Piece.localScale, Is.EqualTo(Vector3.one), "旧回调不改图标缩放");
            int moveTo = Enumerable.Range(0, session.State.Cells.Count).First(cell =>
                session.State.Cells[cell] == 0 && session.State.States[cell] == CellState.Empty);
            grab.MoveTo(CellCenter(moveTo));
            grab.Release();
            Assert.That(log.Drags.Last(), Is.EqualTo((taken.Target, moveTo)), "接管后移到空格");
            yield return WaitSettled();
            yield return WaitForIdle();
            var again = new ProductFlight(parts, EmitOnce(log));
            Assert.That(again.Target, Is.EqualTo(taken.Target), "腾空的格子再落一枚");
            while (again.End < 0f)
            {
                again.Sample();
                yield return null;
            }
            Assert.That(again.RingShown, Is.True, "同格再落地光环从头播");
            Assert.That(DOTween.TweensByTarget(again.Piece)?.Count ?? 0, Is.GreaterThan(0), "同格再落地回弹从头播");
            yield return WaitForIdle();

            // 短屏：棋盘缩到 0.8 倍，落点格局部坐标里的轨迹不变，最终在格子中心。
            board.localScale = boardScale * 0.8f;
            yield return null;
            ProductFlight shortFlight = null;
            yield return AtTimeScale(FLIGHT_SLOW, EmitOnTheShortScreen());

            IEnumerator EmitOnTheShortScreen()
            {
                Time.captureDeltaTime = 1f / CAPTURE_FPS;
                shortFlight = new ProductFlight(parts, EmitOnce(log));
                int shots = 0;
                while (!shortFlight.Bounced)
                {
                    shortFlight.Sample();
                    if (shots < 4 && shortFlight.Flying && shortFlight.Path.Count % 10 == 1)
                        yield return Capture($"board-product-flight-short-{++shots:00}");
                    else
                        yield return null;
                }
                Time.captureDeltaTime = 0;
            }

            AssertEmitterFlight(shortFlight, "短屏");
            Assert.That(Vector3.Distance(shortFlight.Item.position, shortFlight.Home.position), Is.LessThan(0.01f), "短屏落在格子中心");
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return CaptureSettled("board-product-flight-after");
        }
        finally
        {
            Time.captureDeltaTime = 0;
            board.localScale = boardScale;
        }
    }

    /// <summary>
    /// 慢放到 0.25 倍合成：合成落地当帧腾空的源格不显示掉落；回弹后掉落从目标格直线飞回源格（每帧都在连线上），移动 0.5 秒、
    /// 总时长含 7 帧压缩与恢复，余程约 25% 时源格光晕起播一次；气泡全程罩着，不出现落地光环，也不用临时飞行图标；
    /// 落地后源格显示带气泡的掉落棋子。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardProductFlightDropFliesStraightWithBubble() =>
        Run(OnPointerBoard(BoardProductFlightDropSteps, ArrangeFlightBoard));

    private static IEnumerator BoardProductFlightDropSteps(IMergeBoardSession session)
    {
        using var log = new CommitLog(session);
        var parts = CellParts();
        try
        {
            MergeEvent spawned = default;
            ProductFlight drop = null;
            yield return AtTimeScale(FLIGHT_SLOW, MergeAndDrop());

            IEnumerator MergeAndDrop()
            {
                Time.captureDeltaTime = 1f / CAPTURE_FPS;
                MergeRelease(DROP_A, DROP_B);
                spawned = log.Commits.Last().Events.Single(item => item.Kind == MergeEventKind.PieceSpawned);
                Assert.That((spawned.Source, spawned.Target), Is.EqualTo((DROP_B, DROP_A)), "掉落从目标格飞回腾空的源格");
                Assert.That(spawned.IsBubble, Is.True, "掉落带气泡");
                Assert.That(PieceShown(DROP_A), Is.False, "合成落地当帧腾空的源格不显示掉落");
                drop = new ProductFlight(parts, DROP_A);
                int shots = 0;
                while (!drop.Bounced)
                {
                    drop.Sample();
                    if (!drop.Flying && drop.End < 0f)
                        Assert.That(PieceShown(DROP_A), Is.False, "回弹中源格仍不显示掉落");
                    Assert.That(FlyingIcons(), Is.Empty, "掉落不用临时飞行图标");
                    if (shots < 6 && drop.Flying && drop.Path.Count % 8 == 1)
                        yield return Capture($"board-product-drop-{++shots:00}");
                    else
                        yield return null;
                    Assert.That(drop.Path.Count, Is.LessThan(3000), "掉落落地");
                }
                Time.captureDeltaTime = 0;
            }

            var start = drop.Path[0].Offset;
            Assert.That(drop.Duration, Is.EqualTo(0.5f + 7 * FLIGHT_FRAME).Within(0.001f), "移动 0.5 秒加 2 帧压缩、5 帧恢复");
            Assert.That(drop.Path[0].Time, Is.LessThan(0.02f), "从第一帧开始记录");
            Assert.That(start.magnitude, Is.EqualTo(FLIGHT_CELL).Within(2f), "从相邻的目标格中心起飞");
            var land = drop.Path.Where(sample => sample.Time <= 0.5f).Last().Offset;
            foreach (var sample in drop.Path.Where(sample => sample.Time <= 0.5f))
            {
                float cross = Mathf.Abs((sample.Offset.x - start.x) * (land.y - start.y) - (sample.Offset.y - start.y) * (land.x - start.x)) /
                              Mathf.Max(1f, (land - start).magnitude);
                Assert.That(cross, Is.LessThan(1f), $"{sample.Time:0.000} 秒在起点到偏移点的直线上");
            }
            // 光晕在飞行补间推进到 0.25 秒的那一帧起播：前一帧还没到 0.25、这一帧已过（帧间隔随 Editor 负载变化，不按固定误差）。
            Debug.Log($"[BoardProductFlight] 掉落光晕 before={drop.HaloBefore:0.000} at={drop.HaloAt:0.000}");
            Assert.That(drop.HaloBefore, Is.LessThan(0.25f), "余程 25%（0.25 秒）前光晕未起播");
            Assert.That(drop.HaloAt, Is.InRange(0.25f, 0.25f + 0.1f), "余程 25%（0.25 秒）的那一帧起播光晕");
            // 落地帧棋子节点从飞行层挂回源格：光晕接着播，不因节点显隐重新起播。
            Debug.Log($"[BoardProductFlight] 掉落光晕粒子进度 flying={drop.HaloPlayedFlying:0.000} landed={drop.HaloPlayedLanded:0.000}");
            Assert.That(drop.HaloPlayedFlying, Is.GreaterThan(0f), "飞行中光晕在播");
            Assert.That(drop.HaloPlayedLanded, Is.GreaterThanOrEqualTo(drop.HaloPlayedFlying), "落地帧光晕接着播、不重播");
            Assert.That(drop.BubbleAlways, Is.True, "气泡全程罩着");
            Assert.That(drop.RingSeen, Is.False, "掉落没有落地光环");
            Assert.That(drop.Path.Min(sample => sample.Scale), Is.EqualTo(0.42f).Within(0.03f), "压到约 0.42");
            yield return WaitForIdle();
            Assert.That(BubbleActive(DROP_A), Is.True, "落地后显示气泡");
            Assert.That(IconName(DROP_A), Is.EqualTo(TbMergePieceConfig.DataMap[spawned.Piece].Icon), "落地后显示掉落的棋子");
            Assert.That(drop.Piece.localScale, Is.EqualTo(Vector3.one), "落地后图标 1 倍");
            AssertBoard(session.State);
            yield return CaptureSettled("board-product-drop-after");
        }
        finally
        {
            Time.captureDeltaTime = 0;
        }
    }

    /// <summary>
    /// 产物飞行中关页、切后台、恢复快照，以及掉落飞行中恢复快照：当帧（关页为重开后）飞行层没有棋子、没有光环，
    /// 棋盘空闲后与逻辑一致，没有补发或重复的提交。GM 直接生成和背包取出不飞、不播光环。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardProductFlightInterruptionsLeaveNothingBehind() =>
        Run(OnPointerBoard(BoardProductFlightInterruptSteps, ArrangeFlightBoard));

    private static IEnumerator BoardProductFlightInterruptSteps(IMergeBoardSession session)
    {
        using var log = new CommitLog(session);
        yield return Tap(FLIGHT_EMITTER);
        var modes = new[] { "关页", "切后台", "恢复快照", "掉落中恢复快照" };
        for (int i = 0; i < modes.Length; i++)
        {
            int commits = log.Commits.Count;
            if (i < 3)
                EmitOnce(log);
            else
            {
                MergeRelease(DROP_C, DROP_D);
                yield return WaitFor(Settling, "掉落起飞", 3);
            }
            Assert.That(log.Commits.Count, Is.EqualTo(commits + 1), $"{modes[i]}：提交一次");
            Assert.That(Settling(), Is.True, $"{modes[i]}：产物在飞");
            yield return null;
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
            Assert.That(Settling(), Is.False, $"{modes[i]}：飞行层没有棋子");
            Assert.That(ActiveLandingRings(), Is.Empty, $"{modes[i]}：没有光环");
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return Frames(30);
            Assert.That(log.Commits.Count, Is.EqualTo(commits + 1), $"{modes[i]}：没有补发或重复的提交");
            AssertBoard(session.State);
        }

        // GM 直接生成、背包取出：不飞、不播光环。
        int empty = Enumerable.Range(0, session.State.Cells.Count).First(cell =>
            session.State.Cells[cell] == 0 && session.State.States[cell] == CellState.Empty);
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(empty, session.State.Cells[DROP_B], 0), out var put) &&
                    put == MergeRejection.None, Is.True, "GM 直接生成");
        Assert.That(Settling() || FlyingIcons().Length > 0, Is.False, "GM 生成不飞");
        yield return WaitForIdle();
        Assert.That(ActiveLandingRings(), Is.Empty, "GM 生成不播光环");
        Assert.That(session.TrySubmit(MergeCommand.StoreToBag(empty), out var stored) && stored == MergeRejection.None, Is.True, "入包");
        yield return WaitForIdle();
        Assert.That(session.TrySubmit(MergeCommand.TakeFromBag(0), out var taken) && taken == MergeRejection.None, Is.True, "背包取出");
        Assert.That(Settling() || FlyingIcons().Length > 0, Is.False, "背包取出不飞");
        yield return WaitForIdle();
        Assert.That(ActiveLandingRings(), Is.Empty, "背包取出不播光环");
        AssertBoard(session.State);
    }

    /// <summary>发射飞行按落点格局部坐标逐帧对照：时长、轨迹（拱高半格）、偏移点、回中、缩放范围、落地光环与 Play_2 回弹。</summary>
    private static void AssertEmitterFlight(ProductFlight flight, string what)
    {
        var start = flight.Path[0].Offset;
        float cells = flight.CellsAway;
        float move = 0.41f + Mathf.Max(0f, cells - 1f) * 0.04f;
        Assert.That(flight.Path[0].Time, Is.LessThan(0.001f), $"{what}：起飞当帧开始记录");
        Assert.That(flight.Duration, Is.EqualTo(move + 7 * FLIGHT_FRAME).Within(0.001f), $"{what}：{cells:0.00} 格的总时长");
        var land = start.normalized * Mathf.Min(30f, start.magnitude);
        foreach (var (time, offset, _) in flight.Path)
        {
            Vector2 expected;
            if (time < move)
            {
                float u = time / move, progress = u * (2f - u);
                expected = Vector2.Lerp(start, land, progress) + Vector2.up * (FLIGHT_CELL * 0.5f * 4f * progress * (1f - progress));
            }
            else
            {
                float u = Mathf.Clamp01((time - move - 2 * FLIGHT_FRAME) / (5 * FLIGHT_FRAME));
                expected = land * (1f - u * (2f - u));
            }
            Assert.That(Vector2.Distance(offset, expected), Is.LessThan(1.5f),
                $"{what}：{time:0.000} 秒位置 {offset} 应为 {expected}（落点格局部单位）");
        }
        float apex = flight.Path.Where(sample => sample.Time < move).Max(sample =>
        {
            float u = sample.Time / move;
            return sample.Offset.y - Mathf.Lerp(start.y, land.y, u * (2f - u));
        });
        Assert.That(apex, Is.EqualTo(FLIGHT_CELL * 0.5f).Within(2f), $"{what}：最高比连线拱起半格");
        var scales = flight.Path.Select(sample => sample.Scale).ToArray();
        Assert.That(scales[0], Is.EqualTo(1.2f * 0.939f).Within(0.01f), $"{what}：起飞即放大到约 1.13");
        Assert.That(scales.Max(), Is.InRange(1.15f, 1.2f + 0.001f), $"{what}：最大不超过 1.2");
        Assert.That(scales.Min(), Is.EqualTo(0.42f).Within(0.03f), $"{what}：压到约 0.42");
        Assert.That(flight.RingAtLanding, Is.True, $"{what}：落地当帧播光环");
        Assert.That(flight.RingSeen, Is.False, $"{what}：飞行中没有光环");
        Assert.That(flight.HaloAt, Is.LessThan(0f), $"{what}：发射没有光晕");
        Assert.That(flight.Bounce.Count, Is.GreaterThan(5), $"{what}：记录到落地回弹");
        Assert.That(flight.Bounce.Min(), Is.EqualTo(0.911f).Within(0.02f), $"{what}：Play_2 先压到约 0.911");
        Assert.That(flight.Bounce.Max(), Is.EqualTo(1.024f).Within(0.015f), $"{what}：Play_2 回弹到约 1.024");
        Assert.That(flight.Piece.localScale, Is.EqualTo(Vector3.one), $"{what}：回弹结束 1 倍");
        Debug.Log($"[BoardProductFlight] {what} cells={cells:0.00} duration={flight.Duration:0.000} samples={flight.Path.Count} " +
                  $"scale={scales.Min():0.000}-{scales.Max():0.000} bounce={flight.Bounce.Min():0.000}-{flight.Bounce.Max():0.000}");
    }

    /// <summary>同步点发射器产出一次（选中已被移走、清掉时先点一下选中），返回产物的落点格。</summary>
    private static int EmitOnce(CommitLog log)
    {
        int commits = log.Commits.Count;
        PressCell(FLIGHT_EMITTER, false).Release();
        if (log.Commits.Count == commits)
            PressCell(FLIGHT_EMITTER, false).Release();
        Assert.That(log.Commits.Count, Is.EqualTo(commits + 1), "点发射器产出一次");
        return SpawnedBy(log);
    }

    /// <summary>最近一条提交（点发射器）产物的落点格。</summary>
    private static int SpawnedBy(CommitLog log)
    {
        var commit = log.Commits.Last();
        Assert.That(commit.Command.Kind, Is.EqualTo(MergeCommandType.TapEmitter), "最近一条提交是点发射器");
        return commit.Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target;
    }

    private static string[] ActiveLandingRings() => Enumerable.Range(0, Find("m_gridBoard").transform.childCount)
        .Where(LandingRingActive)
        .Select(cell => $"MergeCell{cell}").ToArray();

    /// <summary>每格棋子节点及其中要观察的子节点：飞入中棋子节点挂在飞行层，要在都在格子里时先取好。</summary>
    private static Dictionary<int, GameObject> CellParts() => Enumerable.Range(0, Find("m_gridBoard").transform.childCount)
        .ToDictionary(cell => cell, cell => CellNode(cell, "m_rectItem"));

    /// <summary>
    /// 一次产物飞入：逐帧记下飞行补间的进度时间、棋子中心相对格子中心的偏移（落点格局部单位）与图标缩放，
    /// 飞行结束（挂回格子）后再记落地回弹的图标缩放，直到回弹播完。
    /// </summary>
    private sealed class ProductFlight
    {
        public readonly int Target;
        public readonly RectTransform Item;
        public readonly Transform Piece;
        public readonly RectTransform Cell;
        public readonly Transform Home;
        private readonly GameObject m_bubble;
        public readonly List<(float Time, Vector2 Offset, float Scale)> Path = new();
        public readonly List<float> Bounce = new();
        public string Icon;
        // HaloAt：第一次看到光晕激活那帧的飞行进度时间；HaloBefore：它前一帧（光晕还没激活）的进度时间。
        public float Duration = -1f, HaloAt = -1f, HaloBefore = -1f, Started = -1f, End = -1f;
        // 光晕粒子的播放进度：飞行中最后一帧与落地那一帧（没在播为 -1），用来确认落地不重播。
        public float HaloPlayedFlying = -1f, HaloPlayedLanded = -1f;
        public bool RingSeen, RingAtLanding, BubbleAlways = true, Bounced;

        public ProductFlight(Dictionary<int, GameObject> parts, int target)
        {
            Target = target;
            Item = (RectTransform)parts[target].transform;
            Piece = Find(parts[target], "m_imgPiece").transform;
            m_bubble = Find(parts[target], "m_rectBubble");
            Cell = (RectTransform)Find($"MergeCell{target}").transform;
            Home = Find(Cell.gameObject, "ItemRoot").transform;
            Sample();
        }

        /// <summary>落地光环在播（特效第一次播放时才创建，每次现查）。</summary>
        public bool RingShown => EffectIn(Item.gameObject, "m_goLandingRing") is { activeInHierarchy: true };

        private GameObject Halo => EffectIn(Item.gameObject, "m_goMergeHalo");

        public bool Flying => Item.parent != null && Item.parent.name == "m_tfFly";

        /// <summary>起点相对落点格中心的格距（按格宽高换算）。</summary>
        public float CellsAway => new Vector2(Path[0].Offset.x / Cell.rect.width, Path[0].Offset.y / Cell.rect.height).magnitude;

        /// <summary>每帧记录的棋子世界坐标，与 <see cref="Path"/> 同序。</summary>
        public readonly List<Vector3> World = new();

        public void Sample()
        {
            if (Flying)
            {
                var tween = DOTween.TweensByTarget(Home)?.FirstOrDefault(item => item.IsActive());
                Assert.That(tween, Is.Not.Null, $"MergeCell{Target} 的飞行补间");
                if (Started < 0f)
                {
                    Started = Time.time;
                    Duration = tween.Duration();
                    Icon = Piece.GetComponent<UnityEngine.UI.Image>().sprite.name;
                }
                float time = tween.Elapsed();
                Vector2 offset = Cell.InverseTransformPoint(Item.position) - Cell.InverseTransformPoint(Home.position);
                Path.Add((time, offset, Piece.localScale.x));
                World.Add(Item.position);
                RingSeen |= RingShown;
                BubbleAlways &= m_bubble.activeInHierarchy;
                if (HaloAt < 0f && Halo is { activeSelf: true })
                    HaloAt = time;
                else if (HaloAt < 0f)
                    HaloBefore = time;
                HaloPlayedFlying = HaloPlayed();
                return;
            }
            if (Started < 0f || Bounced)
                return;
            if (End < 0f)
            {
                End = Time.time;
                RingAtLanding = RingShown;
                HaloPlayedLanded = HaloPlayed();
            }
            bool bouncing = (DOTween.TweensByTarget(Piece)?.Count ?? 0) > 0;
            if (bouncing)
                Bounce.Add(Piece.localScale.x);
            else if (Bounce.Count > 0 || Time.time - End > 0.2f)
                Bounced = true;
        }

        private float HaloPlayed() => Halo is { activeInHierarchy: true } halo
            ? halo.GetComponentsInChildren<ParticleSystem>().Max(particle => particle.time)
            : -1f;
    }

    /// <summary>逐帧记录一组产物飞入，直到都飞完（挂回格子）。</summary>
    private static IEnumerator TrackProductFlights(IReadOnlyList<ProductFlight> flights)
    {
        var deadline = Time.realtimeSinceStartup + 30;
        while (flights.Any(flight => flight.Started < 0f || flight.End < 0f))
        {
            foreach (var flight in flights)
                flight.Sample();
            Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "产物都飞完");
            yield return null;
        }
    }

    /// <summary>BoardProductFlight 的受控棋盘，见 <see cref="FLIGHT_EMITTER"/> 处的说明；发射器每层 20 次，合成结果必掉一件带气泡的填充棋子。</summary>
    private static void ArrangeFlightBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var pieces = production.Pieces.Values.OrderBy(piece => piece.Id).ToArray();
        var emitter = pieces.First(piece => piece.Emitter?.Mode == EmitMode.Manual);
        var p = pieces.First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0 &&
                                      production.Pieces[piece.MergeResultId].Kind == PieceKind.Product);
        var filler = pieces.First(piece => piece.Kind == PieceKind.Product && piece.ChainId != p.ChainId &&
                                           piece.ChainId != production.Pieces[p.MergeResultId].ChainId);
        tables.Pieces = pieces.Select(piece =>
            piece.Id == emitter.Id ? WithRules(piece, piece.AfterMergeDrops, new MergeEmitterRule(mode: piece.Emitter.Mode,
                dropBag: piece.Emitter.DropBag, usesPerLayer: 20, layers: 1, chargeSeconds: 600,
                skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: piece.Emitter.DepletedPieceId)) :
            piece.Id == p.MergeResultId ? WithRules(piece, new[] { new PieceDrop(filler.Id, 1, true) }, piece.Emitter) :
            piece).ToArray();
        ArrangeCells(production, tables, index => index switch
        {
            FLIGHT_EMITTER => (emitter.Id, CellState.Normal),
            DROP_A or DROP_B or DROP_C or DROP_D => (p.Id, CellState.Normal),
            _ when s_flightEmpty.Contains(index) => (0, CellState.Empty),
            _ => (filler.Id, CellState.Normal)
        });
    }
}
