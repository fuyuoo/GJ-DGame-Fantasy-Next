using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 自动发射器（spec #100 Q10、Q11）：棋盘页在空闲、没有拿着棋子、有可补位的自动发射器时自己提交自动补位。
/// 用例只用 GM 放棋子和界面操作，自己不提交自动补位，只观察页面提交了几条、补到哪里。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // spec #100 点名的珠宝盒：804 是 4 级自动发射器，809、810 是补导入的 9、10 级。
    internal const int JEWELRY_BOX = 804;
    private const int JEWELRY_BOX_NINE = 809;
    private const int JEWELRY_BOX_TEN = 810;

    /// <summary>
    /// GM 放 804：放置落地前没有自动补位；空闲后页面恰好提交一条，产物从 804 飞到八邻格，落地前不显示；
    /// 补满后到下一次整体重算之前、以及重算后再等 60 帧都不再提交；804 没有体力角标。
    /// </summary>
    [UnityTest]
    public IEnumerator AutoEmitterFillsNeighboursWhenTheBoardIsIdle() =>
        Run(AutoEmitterFillsNeighboursWhenTheBoardIsIdleSteps());

    private static IEnumerator AutoEmitterFillsNeighboursWhenTheBoardIsIdleSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        IMergeBoardSession session = null;
        var autoEmits = new List<(MergeCommitted Commit, bool BoxShown)>();
        int center = -1;
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session && commit.Command.Kind == MergeCommandType.AutoEmit)
                autoEmits.Add((commit, PieceShown(center)));
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = AutoEmitterRules(production);
            center = config.Center;
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var neighbours = NeighboursOf(session.State.Width, center);
            Assert.That(neighbours.All(cell => session.State.Cells[cell] == 0), Is.True, "八邻格开局都是空格");
            yield return WaitForIdle();

            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(center, JEWELRY_BOX, 0), out var put) &&
                put == MergeRejection.None, Is.True, "GM 放 804");
            Assert.That(autoEmits, Is.Empty, "放置表现落地前没有提交自动补位");
            yield return WaitFor(() => autoEmits.Count > 0, "棋盘空闲后页面提交自动补位");
            Assert.That(autoEmits[0].BoxShown, Is.True, "提交时 804 已经落地显示");
            var spawned = autoEmits[0].Commit.Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).ToArray();
            Assert.That(spawned.Select(item => item.Source), Is.All.EqualTo(center), "产物都从 804 飞出");
            Assert.That(spawned.Select(item => item.Target), Is.EqualTo(neighbours), "补满八邻格，按 X、再按 Y");
            Assert.That(neighbours.Any(PieceShown), Is.False, "产物落地前不显示");
            // 截图要等帧，先记下第一件刚出发的位置。
            var firstStart = Find("tempFly").transform.Cast<Transform>().Single(child => child.name == "MergeRewardFly").position;
            yield return Capture("auto-emit-flying");

            var flights = new List<Flight>();
            yield return TrackFlights(session, flights);
            Assert.That(flights, Has.Count.EqualTo(spawned.Length), "每件产物一次飞行");
            var origin = Find($"MergeCell{center}").transform.position;
            for (int i = 0; i < spawned.Length; i++)
            {
                var target = Find($"MergeCell{spawned[i].Target}").transform.position;
                float distance = Vector3.Distance(origin, target);
                var start = i == 0 ? firstStart : flights[i].Start;
                Assert.That(flights[i].Icon, Is.EqualTo(TbMergePieceConfig.DataMap[spawned[i].Piece].Icon));
                Assert.That(Vector3.Distance(start, origin), Is.LessThan(0.1f * distance), $"第 {i} 件从 804 飞出");
                Assert.That(Vector3.Distance(flights[i].Last, target), Is.LessThan(0.1f * distance), $"第 {i} 件落在邻格");
            }
            AssertBoard(session.State);
            Assert.That(EmitterBadge(center), Is.False, "自动发射器没有体力角标");
            // 正式 804 每层 16 次、自动补位体力 0（spec #100 Q1、Q6），一轮 8 件不进充能。
            Assert.That(ChargeActive(center), Is.False, "16 次只用了 8 次，没有充能遮罩");
            yield return Capture("auto-emit-filled");

            // 补满后：到下一次整体重算之前，以及重算（选中变化）后再等 60 帧，都不再提交。
            yield return WaitForIdle();
            yield return Frames(30);
            Assert.That(autoEmits, Has.Count.EqualTo(1), "补满后到下一次整体重算之前不再提交");
            yield return Tap(neighbours[0]);
            yield return Frames(60);
            Assert.That(autoEmits, Has.Count.EqualTo(1), "整体重算后再等 60 帧，提交条数不变");
            yield return Click(Find("CloseMergeBoard"));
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
    /// 受控规则：804 每层 3 次、充能 12 秒，八邻格先摆 6 件，GM 放下后补满剩下 2 格。
    /// 删掉一个邻格的棋子后补上（次数用尽，显示充能遮罩）；充能中再删一格不提交；点跳过按钮后补上；
    /// 再删两格用尽次数、删第三格等充能结束，自己补上；最后点 804 两次，在八邻格外产出一件。
    /// </summary>
    [UnityTest]
    public IEnumerator AutoEmitterRefillsAfterSpaceAndCharge() => Run(AutoEmitterRefillsAfterSpaceAndChargeSteps());

    private static IEnumerator AutoEmitterRefillsAfterSpaceAndChargeSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        IMergeBoardSession session = null;
        var autoEmits = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session && commit.Command.Kind == MergeCommandType.AutoEmit)
                autoEmits.Add(commit);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            const int uses = 3, chargeSeconds = 12, prefilled = 6;
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = AutoEmitterRules(production, prefilled, rule => new MergeEmitterRule(mode: rule.Mode,
                dropBag: rule.DropBag, usesPerLayer: uses, layers: 1, chargeSeconds: chargeSeconds,
                skipChargeFactor: rule.SkipChargeFactor, depletedPieceId: rule.DepletedPieceId));
            int center = config.Center;
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var neighbours = NeighboursOf(session.State.Width, center);
            int[] Filled(MergeCommitted commit) => commit.Events.Where(item => item.Kind == MergeEventKind.PieceSpawned)
                .Select(item => item.Target).ToArray();
            IEnumerator Refilled(int count, int cell, string expected)
            {
                yield return WaitFor(() => autoEmits.Count == count, expected);
                Assert.That(Filled(autoEmits[count - 1]), Is.EqualTo(new[] { cell }), expected);
                yield return WaitForPresentation(session);
            }

            yield return WaitForIdle();
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(center, JEWELRY_BOX, 0), out var put) &&
                put == MergeRejection.None, Is.True, "GM 放 804");
            yield return WaitFor(() => autoEmits.Count == 1, "空闲后补位");
            Assert.That(Filled(autoEmits[0]), Is.EqualTo(neighbours.Skip(prefilled)), "只补空着的两格");
            yield return WaitForPresentation(session);

            // 腾出一格就补上；这一件用掉最后一次，显示充能遮罩。
            yield return DeleteByHand(session, neighbours[0]);
            yield return Refilled(2, neighbours[0], "删掉一个邻格的棋子后补上");
            Assert.That(session.Project().ChargeEndTime(center), Is.GreaterThan(0), "次数用尽进入充能");
            yield return WaitFor(() => ChargeActive(center), "次数用尽显示充能遮罩");
            yield return Capture("auto-emit-charging");

            // 充能中腾出的格子不补。
            yield return DeleteByHand(session, neighbours[1]);
            yield return WaitForIdle();
            yield return Frames(60);
            Assert.That(session.Project().ChargeEndTime(center), Is.GreaterThan(0), "仍在充能");
            Assert.That(autoEmits, Has.Count.EqualTo(2), "充能中不提交");
            Assert.That(session.State.Cells[neighbours[1]], Is.Zero);

            // 跳过充能后补上。
            yield return Tap(center);
            yield return WaitFor(() => GameObject.Find("CDSkip") != null, "选中充能中的 804 出现跳过按钮");
            yield return Click(Find("CDSkip"));
            yield return Refilled(3, neighbours[1], "点跳过按钮后补位");
            yield return WaitFor(() => !ChargeActive(center), "跳过后充能遮罩消失");

            // 再腾两格用尽次数，第三格等充能结束自己补上。
            yield return DeleteByHand(session, neighbours[2]);
            yield return Refilled(4, neighbours[2], "腾出的格子补上");
            yield return DeleteByHand(session, neighbours[3]);
            yield return Refilled(5, neighbours[3], "腾出的格子补上");
            long chargeEnd = session.Project().ChargeEndTime(center);
            Assert.That(chargeEnd, Is.GreaterThan(0), "次数再次用尽");
            yield return DeleteByHand(session, neighbours[4]);
            yield return WaitForIdle();
            Assert.That(session.LogicalTime, Is.LessThan(chargeEnd), "删第三格时仍在充能");
            Assert.That(autoEmits, Has.Count.EqualTo(5), "充能中不提交");
            yield return WaitFor(() => autoEmits.Count == 6, "充能结束自己补位", chargeSeconds + 5);
            Assert.That(autoEmits[5].After.LogicalTime, Is.GreaterThanOrEqualTo(chargeEnd), "到充能结束才补");
            Assert.That(Filled(autoEmits[5]), Is.EqualTo(new[] { neighbours[4] }));
            yield return WaitForPresentation(session);

            // 八邻格满了，点 804：先选中，再点产出一件，落在八邻格外最近的空格。
            var taps = new List<MergeCommitted>();
            void OnTapped(IMergeBoardSession source, MergeCommitted commit)
            {
                if (source == session && commit.Command.Kind == MergeCommandType.TapEmitter)
                    taps.Add(commit);
            }
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnTapped);
            try
            {
                yield return WaitForIdle();
                yield return Tap(center);
                Assert.That(taps, Is.Empty, "第一次点是选中");
                yield return Tap(center);
            }
            finally
            {
                GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnTapped);
            }
            Assert.That(taps, Has.Count.EqualTo(1), "第二次点产出");
            var outside = Filled(taps[0]);
            Assert.That(outside, Has.Length.EqualTo(1), "每次一件");
            Assert.That(neighbours.Contains(outside[0]) || outside[0] == center, Is.False, "落在八邻格外");
            yield return WaitForPresentation(session);
            yield return WaitForIdle();
            yield return Frames(60);
            Assert.That(autoEmits, Has.Count.EqualTo(6), "八邻格满时不再补位");
            yield return Click(Find("CloseMergeBoard"));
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
    /// 拿起一个邻格的棋子不松手：期间腾出的另一个邻格不被补位；松手把棋子放到八邻格外，
    /// 移动落地后页面才提交一条，补上两格。
    /// </summary>
    [UnityTest]
    public IEnumerator AutoEmitWaitsForTheDraggedPiece() => Run(AutoEmitWaitsForTheDraggedPieceSteps());

    private static IEnumerator AutoEmitWaitsForTheDraggedPieceSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        IMergeBoardSession session = null;
        var autoEmits = new List<MergeCommitted>();
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session && commit.Command.Kind == MergeCommandType.AutoEmit)
                autoEmits.Add(commit);
        }
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = AutoEmitterRules(production);
            int center = config.Center;
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int width = session.State.Width;
            var neighbours = NeighboursOf(width, center);
            // 八邻格外、5×5 空地里的一格：拖着的棋子放到这里。
            int outside = center - 2 * width - 2;
            yield return WaitForIdle();
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(center, JEWELRY_BOX, 0), out var put) &&
                put == MergeRejection.None, Is.True, "GM 放 804");
            yield return WaitFor(() => autoEmits.Count == 1, "空闲后补位");
            yield return WaitForPresentation(session);
            yield return WaitForIdle();
            Assert.That(session.State.Cells[outside], Is.Zero, "放下的位置是空格");

            int held = neighbours[0], vacated = neighbours[7];
            var cell = Find($"MergeCell{held}");
            var raycaster = cell.GetComponentInParent<GraphicRaycaster>();
            PointerEventData PointerOver(int index) => new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                pointerPressRaycast = new RaycastResult { module = raycaster },
                pointerCurrentRaycast = new RaycastResult { gameObject = Find($"MergeCell{index}") },
                position = RectTransformUtility.WorldToScreenPoint(raycaster.eventCamera, Find($"MergeCell{index}").transform.position)
            };
            ExecuteEvents.Execute(cell, PointerOver(held), ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(cell, PointerOver(outside), ExecuteEvents.dragHandler);
            yield return null;
            Assert.That(cell.transform.Find("ItemRoot/Item"), Is.Null, "棋子被拿起");

            // 拿着棋子时腾出另一个邻格：删除落地、棋盘空闲后也不补。
            Assert.That(session.TrySubmit(MergeCommand.Delete(vacated), out var deleted) && deleted == MergeRejection.None,
                Is.True, "删掉一个邻格的棋子");
            yield return WaitFor(() => !PieceShown(vacated), "删除落地");
            yield return WaitForIdle();
            yield return Frames(60);
            Assert.That(autoEmits, Has.Count.EqualTo(1), "拿着棋子时腾出的邻格不被补位");
            Assert.That(session.State.Cells[vacated], Is.Zero);
            yield return Capture("auto-emit-waits-for-drag");

            // 松手：棋子移到八邻格外，移动落地后页面才提交，补上两格。
            ExecuteEvents.Execute(cell, PointerOver(outside), ExecuteEvents.endDragHandler);
            Assert.That(session.State.Cells[held], Is.Zero, "松手后棋子移走");
            Assert.That(autoEmits, Has.Count.EqualTo(1), "松手当帧还没提交");
            yield return WaitFor(() => autoEmits.Count == 2, "松手后补位");
            Assert.That(autoEmits[1].Events.Where(item => item.Kind == MergeEventKind.PieceSpawned).Select(item => item.Target),
                Is.EqualTo(new[] { held, vacated }),
                "补上拿走的格子和腾出的格子");
            yield return WaitForPresentation(session);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>GM 放 809、810：各自显示棋子表里配置的图标，与 8 级不同，没有体力角标。</summary>
    [UnityTest]
    public IEnumerator JewelryBoxNineAndTenShowTheirIcons() => Run(JewelryBoxNineAndTenShowTheirIconsSteps());

    private static IEnumerator JewelryBoxNineAndTenShowTheirIconsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = AutoEmitterRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int width = session.State.Width;
            int nine = config.Center, ten = config.Center - 2 * width - 2;
            yield return WaitForIdle();
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(nine, JEWELRY_BOX_NINE, 0), out var putNine) &&
                putNine == MergeRejection.None, Is.True, "GM 放 809");
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(ten, JEWELRY_BOX_TEN, 0), out var putTen) &&
                putTen == MergeRejection.None, Is.True, "GM 放 810");
            // 两个珠宝盒都会自己补位：等补满、表现落地后再看图标。
            yield return WaitFor(() => !MergeCellAccess.CanAutoEmit(session.Rules, session.Project()), "自动补位补满");
            yield return WaitForPresentation(session);

            string nineIcon = TbMergePieceConfig.DataMap[JEWELRY_BOX_NINE].Icon;
            string tenIcon = TbMergePieceConfig.DataMap[JEWELRY_BOX_TEN].Icon;
            Assert.That(new[] { nineIcon, tenIcon }.Distinct().Count(), Is.EqualTo(2), "9、10 级配了不同的图标");
            Assert.That(new[] { nineIcon, tenIcon }, Has.None.EqualTo(TbMergePieceConfig.DataMap[808].Icon), "与 8 级不同");
            Assert.That(IconName(nine), Is.EqualTo(nineIcon), "809 显示自己的图标");
            Assert.That(IconName(ten), Is.EqualTo(tenIcon), "810 显示自己的图标");
            var sprite = Find($"MergeCell{ten}").transform.Find("ItemRoot/Item/GameImage").GetComponent<Image>().sprite;
            Assert.That(sprite.texture, Is.Not.Null, "810 的图标是加载出来的贴图");
            Assert.That(EmitterBadge(nine) || EmitterBadge(ten), Is.False, "自动发射器没有体力角标");
            AssertBoard(session.State);
            yield return Capture("jewelry-box-9-10");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 正式规则上把棋盘中部 5×5 摆成空的普通格，中心格留给 GM 放珠宝盒；八邻格里按 X、再按 Y 的前
    /// <paramref name="filled"/> 格先摆上 804 掉落袋的第一种棋子（可删除）。<paramref name="emitter"/> 不为空时替换 804 的发射器规则。
    /// </summary>
    private static (MergeRules Rules, int Center) AutoEmitterRules(MergeRules production, int filled = 0,
        Func<MergeEmitterRule, MergeEmitterRule> emitter = null)
    {
        int width = production.Width;
        int cx = width / 2, cy = production.Height / 2;
        int center = cy * width + cx;
        var box = production.Pieces[JEWELRY_BOX];
        Assert.That(box.Emitter?.Mode, Is.EqualTo(EmitMode.Auto), "804 是自动发射器");
        int drop = box.Emitter.DropBag[0].PieceId;
        Assert.That(production.Pieces[drop].Disposal, Is.EqualTo(PieceDisposal.Delete), "掉落袋第一种棋子可删除");
        var prefilled = NeighboursOf(width, center).Take(filled).ToHashSet();
        var cells = production.InitialBoard.Select((cell, index) =>
            Math.Abs(cell.X - cx) > 2 || Math.Abs(cell.Y - cy) > 2 ? cell :
            prefilled.Contains(index) ? new MergeInitialCell(cell.Id, cell.X, cell.Y, drop, CellState.Normal, 0, cell.Rewards) :
            new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)).ToArray();
        var tables = ControlledTables(production, "auto-emitter-test");
        tables.InitialCells = cells;
        if (emitter != null)
        {
            tables.Pieces = production.Pieces.Values.Select(piece => piece.Id != JEWELRY_BOX ? piece : new MergePiece(
                id: piece.Id, kind: piece.Kind, resourceType: piece.ResourceType, level: piece.Level, chainId: piece.ChainId,
                mergeResultId: piece.MergeResultId, resourceValue: piece.ResourceValue,
                bubbleReleasePrice: piece.BubbleReleasePrice, disposal: piece.Disposal, sellPrice: piece.SellPrice,
                afterMergeDrops: piece.AfterMergeDrops, emitter: emitter(piece.Emitter))).ToArray();
        }
        return (MergeRules.FromTables(tables), center);
    }

    /// <summary>棋盘内部一格的八邻格，按 X、再按 Y 从小到大（与自动补位的补位顺序相同）。</summary>
    internal static int[] NeighboursOf(int width, int cell) =>
        (from x in Enumerable.Range(cell % width - 1, 3)
            from y in Enumerable.Range(cell / width - 1, 3)
            where x != cell % width || y != cell / width
            select y * width + x).ToArray();

    /// <summary>选中一格，等出现删除按钮后点删除。</summary>
    private static IEnumerator DeleteByHand(IMergeBoardSession session, int cell)
    {
        yield return WaitForIdle();
        yield return Tap(cell);
        yield return WaitFor(() => GameObject.Find("Delete") != null, $"选中第 {cell} 格出现删除按钮");
        yield return Click(Find("Delete"));
        Assert.That(session.State.Cells[cell], Is.Zero, $"第 {cell} 格的棋子被删除");
    }

    /// <summary>这一格的棋子节点显示着（不等图标加载）。</summary>
    private static bool PieceShown(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item") is { } item && item.gameObject.activeSelf;

    private static IEnumerator Frames(int count)
    {
        for (int i = 0; i < count; i++)
            yield return null;
    }
}
