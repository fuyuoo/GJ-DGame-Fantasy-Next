using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 格子表现（spec #118 Q2、Q4、Q5、Q7、Q18）：满级标、发射器角标粒子与发射器产物落地光环只看界面节点。
/// 满级标与角标三态的判定由 GameClientTests 的 CellMarkCases 覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// GM 离线棋盘：链顶棋子格显示满级标、次顶级不显示；手动发射器显示星星和体力闪电，自动发射器只有星星，充能中都不显示；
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
            yield return Capture("cell-max-level");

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
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            piece.Id == productTop.Id ? WithRules(piece, new[] { new PieceDrop(resourceTop.Id, 1, 0) }, piece.Emitter) :
            piece).ToArray();
        return (MergeRules.FromTables(tables), center, emitter.Id, productTop.Id, belowTop.Id, resourceTop.Id);
    }

    private static bool MaxLevelShown(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/Superscript/IsMax").gameObject.activeInHierarchy;

    private static GameObject LandingRing(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/RearFX/BoardItemEmitterLandingRingEffect").gameObject;

    private static bool LandingRingActive(int cell) => LandingRing(cell).activeInHierarchy;

    private static ParticleSystem StarParticles(int cell) => Find($"MergeCell{cell}").transform
        .Find("ItemRoot/Item/Superscript/Transmitter/BoardItemTransmitterHintEffect/lizi").GetComponent<ParticleSystem>();
}
