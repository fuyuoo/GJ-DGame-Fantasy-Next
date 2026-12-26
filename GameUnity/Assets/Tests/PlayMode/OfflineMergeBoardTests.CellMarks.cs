using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 格子表现（spec #118 Q2、Q4、Q5、Q7、Q18；#135 Q7）：满级标、资源满级光效、发射器角标粒子与发射器产物落地光环只看界面节点。
/// 满级标、资源满级光效与角标三态的判定由 GameClientTests 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>主稿的 7×9 棋盘。用真实屏幕射线拖过四角和中心，覆盖移动、交换与合成。</summary>
    [UnityTest]
    public IEnumerator BoardCornersAndCenterAcceptScreenDrags() => Run(BoardCornersAndCenterAcceptScreenDragsSteps());

    private static IEnumerator BoardCornersAndCenterAcceptScreenDragsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var tables = ControlledTables(production, "board-drag-test");
            var product = production.Pieces.Values.OrderBy(piece => piece.Id)
                .First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId != 0);
            tables.InitialCells = production.InitialBoard.Select((cell, index) =>
            {
                int piece = index switch { 0 or 56 => product.Id, 6 => product.MergeResultId, _ => 0 };
                return new MergeInitialCell(cell.Id, cell.X, cell.Y, piece,
                    piece == 0 ? CellState.Empty : CellState.Normal, 0, Array.Empty<RewardEntry>());
            }).ToArray();
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            Assert.That((session.State.Width, session.State.Cells.Count), Is.EqualTo((7, 63)));
            var cells = Enumerable.Range(0, 63).Select(i => Find($"MergeCell{i}")).ToArray();
            var raycaster = cells[0].GetComponentInParent<GraphicRaycaster>();
            Vector2 ScreenPoint(Vector3 world) => RectTransformUtility.WorldToScreenPoint(raycaster.eventCamera, world);
            var centers = cells.Select(cell => ScreenPoint(cell.transform.position)).ToArray();
            float side = centers[1].x - centers[0].x;
            // #247 主稿格距 150，长屏按 1080 设计宽铺开，短屏允许缩小。
            if (Screen.safeArea.height * 1080 / Screen.width >= 2350)
                Assert.That(side * 1080 / Screen.width, Is.EqualTo(150f).Within(0.1f));
            for (int i = 0; i < cells.Length; i++)
            {
                var rect = (RectTransform)cells[i].transform;
                var size = ScreenPoint(rect.TransformPoint(rect.rect.max)) - ScreenPoint(rect.TransformPoint(rect.rect.min));
                Assert.That(Vector2.Distance(size, Vector2.one * side), Is.LessThan(0.1f), $"格 {i} 正方形且无缝");
                var expected = centers[0] + new Vector2(i % 7, -(i / 7)) * side;
                Assert.That(Vector2.Distance(centers[i], expected), Is.LessThan(0.1f), $"格 {i} 等距");
                Assert.That(RaycastTop(expected).transform.IsChildOf(rect), Is.True, $"格 {i} 可点");
                if (i is 0 or 6 or 31 or 56 or 62)
                {
                    foreach (var corner in new[] { new Vector2(-1, -1), new Vector2(-1, 1), new Vector2(1, -1), Vector2.one })
                        Assert.That(RaycastTop(expected + corner * (side / 2 - 1)).transform.IsChildOf(rect),
                            Is.True, $"格 {i} 距角点一像素处仍命中本格");
                }
            }
            var viewport = (RectTransform)Find("m_rectOrderScroll").transform;
            var bottom = (RectTransform)Find("m_rectBottomPart").transform;
            Assert.That(centers[0].y + side / 2, Is.LessThan(ScreenPoint(viewport.TransformPoint(viewport.rect.min)).y));
            Assert.That(centers[62].y - side / 2, Is.GreaterThan(ScreenPoint(bottom.TransformPoint(bottom.rect.max)).y));
            yield return Tap(0);
            Assert.That(Find("m_tfChooseFrame").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyBoardSelect"));
            Assert.That(Vector2.Distance(ScreenPoint(Find("m_tfChooseFrame").transform.position), centers[0]),
                Is.LessThan(0.1f), "左上角选中框对齐格心");
            yield return CaptureSettled("board-selected-corner");

            IEnumerator DragAcross(int source, int target)
            {
                var pointer = ScreenPointer.Press(centers[source], cells[source]);
                pointer.MoveTo(centers[target]);
                yield return null;
                pointer.Release();
                yield return WaitForIdle();
                yield return WaitSettled();
                AssertBoard(session.State);
            }

            yield return DragAcross(0, 31);
            Assert.That(session.State.Cells[31], Is.EqualTo(product.Id));
            yield return DragAcross(31, 6);
            Assert.That(session.State.Cells[31], Is.EqualTo(product.MergeResultId), "交换");
            Assert.That(session.State.Cells[6], Is.EqualTo(product.Id));
            yield return DragAcross(6, 62);
            Assert.That(session.State.Cells[62], Is.EqualTo(product.Id));
            yield return DragAcross(62, 56);
            Assert.That(session.State.Cells[56], Is.EqualTo(product.MergeResultId), "合成");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// GM 离线棋盘：链顶棋子格显示满级标、次顶级不显示；资源链顶另有前后两层满级光效在播，拖起时跟着棋子走，产品链顶没有；手动发射器显示星星和体力闪电，自动发射器只有星星，充能中都不显示；
    /// 点击发射器的产物落地后该格光环在播、播完收起；GM 生成的棋子和合成掉落不播光环；光环播到一半关闭棋盘页，重开后没有光环。
    /// </summary>
    [UnityTest]
    public IEnumerator CellMarksAndEmitterEffectsFollowTheBoard() =>
        Run(CellMarksAndEmitterEffectsFollowTheBoardSteps());

    private static IEnumerator CellMarksAndEmitterEffectsFollowTheBoardSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        IMergeBoardSession session = null;
        var emits = new List<MergeCommitted>();
        var merges = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session && commit.Command.Kind is MergeCommandType.TapEmitter or MergeCommandType.AutoEmit)
                emits.Add(commit);
            if (source == session && commit.Command.Kind == MergeCommandType.Drag)
                merges.Add(commit);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = CellMarkRules(production);
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            int width = session.State.Width, center = config.Center;
            int top = center - 2 * width - 2, belowTop = center - 2 * width - 1, resourceTop = center - 2 * width + 2;
            int auto = center + 2 * width + 2;

            // 满级标：链顶的产品与资源棋子显示，次顶级不显示。GM 生成的棋子落地时不播光环。
            foreach (var (cell, piece) in new[] { (top, config.ProductTop), (belowTop, config.BelowTop), (resourceTop, config.ResourceTop) })
            {
                Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var put) &&
                    put == MergeRejection.None, Is.True, $"GM 放 {piece}");
                yield return WaitFor(() => PieceShown(cell), $"{piece} 落地");
                Assert.That(LandingRingActive(cell), Is.False, "GM 生成的棋子落地不播光环");
            }
            yield return WaitForPresentation(session);
            Assert.That(MaxLevelShown(top), Is.True, "产品链顶显示满级标");
            Assert.That(MaxLevelShown(belowTop), Is.False, "次顶级不显示满级标");
            Assert.That(MaxLevelShown(resourceTop), Is.True, "资源链顶显示满级标");
            // 资源满级光效（spec #135 Q7）：只在资源链顶，前后两层都在播；产品链顶、次顶级没有。
            Assert.That(MaxResourceGlowShown(resourceTop), Is.True, "资源链顶前后两层满级光效都显示");
            Assert.That(MaxResourceGlowAny(top) || MaxResourceGlowAny(belowTop), Is.False, "产品链顶与次顶级没有资源满级光效");
            yield return WaitFor(() => MaxResourceGlowPlaying(CellNode(resourceTop, "m_rectItem")), "满级光效两层粒子都在播放", 2);
            yield return Capture("cell-max-level");
            // 循环光效一明一暗，连拍挑帧与来源 src-33 对照。
            yield return CaptureSequence("cell-max-resource", 6, 0.25f);

            // 拖起资源链顶棋子：两层光效跟着棋子挂到飞行层，仍在播放，不挡住落点射线；在盘外松手，收拢回原格。
            {
                var cell = Find($"MergeCell{resourceTop}");
                var item = (RectTransform)Find(cell, "m_rectItem").transform;
                var pointer = ScreenPointer.Press(CellCenter(resourceTop), cell);
                pointer.MoveTo(CellCenter(center));
                yield return null;
                Assert.That(item.parent.name, Is.EqualTo("m_tfFly"), "资源链顶棋子已拖起");
                foreach (var layer in s_maxResourceLayers)
                {
                    var glow = Find(item.gameObject, layer).transform;
                    Assert.That(glow.IsChildOf(item) && glow.gameObject.activeInHierarchy, Is.True, $"拖动中 {layer} 仍在棋子下、保持激活");
                }
                Assert.That(MaxResourceGlowPlaying(item.gameObject), Is.True, "拖动中光效仍在播放");
                Assert.That(RaycastTop(CellCenter(center)).transform.IsChildOf(Find($"MergeCell{center}").transform), Is.True,
                    "拿起的棋子和光效不挡住落点射线");
                yield return Capture("cell-max-resource-dragging");
                pointer.MoveTo(OffBoard());
                pointer.Release();
                yield return null;
                Assert.That(item.parent.name, Is.EqualTo("m_tfFly"), "盘外松手后从松手位置收拢");
                Assert.That(MaxResourceGlowPlaying(item.gameObject), Is.True, "收拢中光效仍在播放");
                yield return WaitSettled();
                Assert.That(item.parent, Is.SameAs(Find(cell, "ItemRoot").transform), "收拢完成后棋子回到原格");
                Assert.That(MaxResourceGlowShown(resourceTop), Is.True, "回到原格后光效仍显示");
            }

            // 手动发射器：星星加体力闪电。
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(center, config.Emitter, 0), out var putEmitter) &&
                putEmitter == MergeRejection.None, Is.True, "GM 放手动发射器");
            yield return WaitForPresentation(session);
            Assert.That(EmitterStars(center) && EmitterStamina(center), Is.True, "手动发射器显示星星和体力闪电");
            yield return WaitFor(() => StarParticles(center).particleCount > 0, "星星粒子在闪", 5);
            yield return Capture("emitter-badge-manual");

            // 点击发射器：产物落地后该格光环在播，播完收起。
            yield return WaitForIdle();
            yield return Tap(center);
            yield return Tap(center);
            Assert.That(emits, Has.Count.EqualTo(1), "点击发射器产出一件");
            int landed = emits[0].Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target;
            Assert.That(LandingRingActive(landed), Is.False, "落地前没有光环");
            yield return WaitFor(() => LandingRingActive(landed), "产物落地后播光环");
            // UIParticle 自己推进粒子模拟，isPlaying 读不出在播：看有没有活着的粒子。启用当帧还没发射，下一帧起有。
            var ring = LandingRing(landed).GetComponentInChildren<ParticleSystem>();
            yield return WaitFor(() => ring.particleCount > 0, "光环粒子在播放", 1);
            // 截图取光环放大到一半的时刻。
            yield return WaitFor(() => ring.time >= 0.15f, "光环播到一半", 1);
            yield return Capture("emitter-landing-ring");
            yield return WaitFor(() => !LandingRingActive(landed), "光环播完收起", 5);

            // 受控规则每层 2 次：再点一次进入充能，角标粒子都不显示。
            yield return WaitForIdle();
            yield return Tap(center);
            yield return WaitForPresentation(session);
            yield return WaitFor(() => ChargeActive(center), "充能中显示时钟遮罩");
            Assert.That(EmitterStars(center) || EmitterStamina(center), Is.False, "充能中不显示角标粒子");
            yield return Capture("emitter-charging-no-badge");

            // 自动发射器只有星星；它自己补位的产物落地也播光环，播到一半关闭棋盘页。
            yield return WaitForIdle();
            emits.Clear();
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(auto, JEWELRY_BOX, 0), out var putAuto) &&
                putAuto == MergeRejection.None, Is.True, "GM 放 804");
            yield return WaitFor(() => PieceShown(auto), "804 落地");
            Assert.That(EmitterStars(auto), Is.True, "自动发射器显示星星");
            Assert.That(EmitterStamina(auto), Is.False, "自动发射器没有体力闪电");
            yield return WaitFor(() => emits.Count > 0, "空闲后页面提交自动补位");
            var filled = emits[0].Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).Select(item => item.Target)
                .ToArray();
            yield return WaitFor(() => filled.Any(LandingRingActive), "自动补位的产物落地播光环");
            Assert.That(EmitterStars(auto) && !EmitterStamina(auto), Is.True, "补位后仍只有星星");
            yield return Click(Find("m_btnCloseBoard"));

            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(Enumerable.Range(0, session.State.Cells.Count).Where(LandingRingActive), Is.Empty,
                "重开后没有光环");
            Assert.That(MaxLevelShown(top) && MaxLevelShown(resourceTop) && !MaxLevelShown(belowTop), Is.True,
                "重开后满级标按状态重建");
            Assert.That(MaxResourceGlowShown(resourceTop) && !MaxResourceGlowAny(top) && !MaxResourceGlowAny(belowTop), Is.True,
                "重开后资源满级光效按状态重建");
            yield return WaitFor(() => MaxResourceGlowPlaying(CellNode(resourceTop, "m_rectItem")), "重开后满级光效在播放", 2);
            Assert.That(EmitterStars(auto) && !EmitterStamina(auto), Is.True, "重开后自动发射器仍只有星星");
            yield return WaitFor(() => StarParticles(auto).particleCount > 0, "星星粒子在闪", 5);
            // 星星一闪一闪，隔 0.3 秒连拍三张。
            for (int shot = 1; shot <= 3; shot++)
            {
                yield return Capture($"auto-emitter-stars-{shot}");
                yield return new WaitForSeconds(0.3f);
            }

            // 合成掉落：再放一个次顶级拖到次顶级上，合成出的链顶掉落一件资源链顶，落地时不播光环。
            yield return WaitForIdle();
            int spare = Enumerable.Range(0, session.State.Cells.Count).First(cell =>
                session.State.Cells[cell] == 0 && session.State.States[cell] == CellState.Empty);
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(spare, config.BelowTop, 0), out var putSpare) &&
                putSpare == MergeRejection.None, Is.True, "GM 放第二个次顶级");
            yield return WaitForPresentation(session);
            yield return Drag(spare, belowTop);
            Assert.That(merges, Has.Count.EqualTo(1), "两个次顶级合成");
            int dropped = merges[0].Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target;
            yield return WaitFor(() => IconName(dropped) == IconName(resourceTop), "合成掉落落地");
            Assert.That(LandingRingActive(dropped), Is.False, "合成掉落落地不播光环");
            Assert.That(MaxResourceGlowShown(dropped), Is.True, "掉落的资源链顶落地后显示满级光效");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 正式规则上把棋盘中部 5×5 摆成空格，按棋子种类取一个产品链顶、它的次顶级和一个资源链顶；
    /// 第一个手动发射器改成 1 层 2 次、充能 600 秒，好在两次点击后进入充能；合成出产品链顶时必掉一件资源链顶（不带气泡）。
    /// 棋子 ID 都取自正式棋子表。
    /// </summary>
    private static (MergeRules Rules, int Center, int Emitter, int ProductTop, int BelowTop, int ResourceTop) CellMarkRules(
        MergeRules production)
    {
        var pieces = production.Pieces.Values.OrderBy(piece => piece.Id).ToArray();
        var productTop = pieces.First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId == 0 &&
            pieces.Any(lower => lower.MergeResultId == piece.Id));
        var belowTop = pieces.First(piece => piece.MergeResultId == productTop.Id);
        var resourceTop = pieces.First(piece => piece.Kind == PieceKind.Resource && piece.MergeResultId == 0);
        var emitter = pieces.First(piece => piece.Emitter?.Mode == EmitMode.Manual);
        var (rules, center) = AutoEmitterRules(production);
        var tables = ControlledTables(rules, "cell-marks-test");
        tables.Pieces = pieces.Select(piece =>
            piece.Id == emitter.Id ? WithRules(piece, piece.AfterMergeDrops, new MergeEmitterRule(mode: piece.Emitter.Mode,
                dropBag: piece.Emitter.DropBag, usesPerLayer: 2, layers: 1, chargeSeconds: 600,
                skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: piece.Emitter.DepletedPieceId)) :
            piece.Id == productTop.Id ? WithRules(piece, new[] { new PieceDrop(resourceTop.Id, 1, false) }, piece.Emitter) :
            piece).ToArray();
        return (MergeRules.FromTables(tables), center, emitter.Id, productTop.Id, belowTop.Id, resourceTop.Id);
    }

    private static bool MaxLevelShown(int cell) => CellNode(cell, "m_goMaxLevel").activeInHierarchy;

    // 资源满级光效的前后两层。
    private static readonly string[] s_maxResourceLayers = { "m_goMaxResourceFront", "m_goMaxResourceRear" };

    private static bool MaxResourceGlowShown(int cell) =>
        s_maxResourceLayers.All(layer => CellEffect(cell, layer) is { activeInHierarchy: true });

    private static bool MaxResourceGlowAny(int cell) =>
        s_maxResourceLayers.Any(layer => CellEffect(cell, layer) is { activeInHierarchy: true });

    // 两层各自有活着的粒子才算在播放。
    private static bool MaxResourceGlowPlaying(GameObject item) =>
        s_maxResourceLayers.All(layer => Particles(Find(item, layer)) > 0);

    private static GameObject LandingRing(int cell) => CellNode(cell, "m_goLandingRing");

    // 产物飞入中棋子节点挂在飞行层、不在格子下面：这时还没落地，光环不算在播。
    private static bool LandingRingActive(int cell) => CellEffect(cell, "m_goLandingRing") is { activeInHierarchy: true };

    private static ParticleSystem StarParticles(int cell) => EmitterStarNode(cell).GetComponent<ParticleSystem>();

    /// <summary>
    /// 三档屏幕：发射器角标的体力闪电和星星按屏幕像素量都与原图同比例（原图是正方形），静止、点按回弹、拖起时都一样；
    /// 静止时闪电的大小和位置照策划版 <c>drawEmitterReady</c>：格距 148 时图宽在 39 到 48 之间呼吸，中心在格心右 43、下 37。
    /// </summary>
    [UnityTest]
    public IEnumerator EmitterBadgeKeepsItsProportions() => Run(EmitterBadgeScreens());

    private static IEnumerator EmitterBadgeScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("emitter-badge", target => OnPointerBoard(_ => EmitterBadgeSteps(target)));
    }

    private static IEnumerator EmitterBadgeSteps(RenderTexture target)
    {
        const string bolt = "fx_energy";
        string name = target.name;
        var badge = CellNode(POINTER_EMITTER, "m_itemEmitterBadge");
        var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
        float pitch = Vector2.Distance(CellCenter(0), CellCenter(1));
        var center = CellCenter(POINTER_EMITTER);

        // 静止：闪电一次呼吸 2.5 秒，取图在最大的时候。
        yield return new WaitForSeconds(1.2f);
        yield return CaptureTarget(target, $"{name}-rest");
        var bolts = new List<Rect>();
        int stars = 0;
        yield return Watch(2.6f, "静止", bolts);
        Assert.That(stars, Is.GreaterThan(0), $"{name}：量到星星");
        float min = bolts.Min(rect => rect.width) / pitch, max = bolts.Max(rect => rect.width) / pitch;
        var offset = (bolts[0].center - center) / pitch;
        Debug.Log($"[EmitterBadge] {name} 闪电宽 {min * 148:0.0}～{max * 148:0.0}，中心 ({offset.x * 148:0.0}, {offset.y * 148:0.0})");
        Assert.That(min * 148, Is.EqualTo(39).Within(1.5f), $"{name}：闪电最小");
        Assert.That(max * 148, Is.EqualTo(48).Within(1.5f), $"{name}：闪电最大");
        Assert.That((offset - new Vector2(43, -37) / 148).magnitude * 148, Is.LessThan(4), $"{name}：闪电的位置");

        PressCell(POINTER_EMITTER, false).Release();
        yield return Watch(0.4f, "点按回弹", new List<Rect>());

        var pointer = PressCell(POINTER_EMITTER, false);
        pointer.MoveTo(CellCenter(POINTER_EMITTER - 1));
        Assert.That(Settling(), Is.True, $"{name}：已拿起");
        yield return Watch(0.6f, "拖起", new List<Rect>());
        yield return CaptureTarget(target, $"{name}-lifted");
        pointer.MoveTo(OffBoard());
        pointer.Release();
        yield return WaitSettled();

        // 每帧取角标上每个粒子的四边形，在屏幕上量宽和高。
        IEnumerator Watch(float seconds, string when, List<Rect> found)
        {
            for (float end = Time.time + seconds; Time.time < end;)
            {
                yield return null;
                foreach (var graphic in badge.GetComponentsInChildren<MaskableGraphic>())
                {
                    var mesh = graphic.canvasRenderer.GetMesh();
                    if (mesh == null || mesh.vertexCount < 4)
                        continue;
                    var corners = mesh.vertices.Select(vertex =>
                        RectTransformUtility.WorldToScreenPoint(camera, graphic.transform.TransformPoint(vertex))).ToArray();
                    string picture = graphic.materialForRendering.mainTexture.name;
                    for (int i = 0; i + 3 < corners.Length; i += 4)
                    {
                        var quad = corners.Skip(i).Take(4).ToArray();
                        var rect = Rect.MinMaxRect(quad.Min(point => point.x), quad.Min(point => point.y),
                            quad.Max(point => point.x), quad.Max(point => point.y));
                        // 刚出现的星星只有零点几个像素，量不准。
                        if (rect.height < 4)
                            continue;
                        Assert.That(rect.width / rect.height, Is.EqualTo(1f).Within(0.01f), $"{name} {when}：{picture} 的宽高比");
                        if (picture == bolt)
                            found.Add(rect);
                        else
                            stars++;
                    }
                }
            }
            Assert.That(found, Is.Not.Empty, $"{name} {when}：量到闪电");
        }
    }
}
