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
            var firstStart = Find("m_tfFly").transform.Cast<Transform>().Single(child => child.name == "MergeRewardFly").position;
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
            Assert.That(EmitterStamina(center), Is.False, "自动发射器没有体力角标");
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
            Assert.That(EmitterStamina(nine) || EmitterStamina(ten), Is.False, "自动发射器没有体力角标");
            AssertBoard(session.State);
            yield return Capture("jewelry-box-9-10");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 首次合出 804（spec #118 Q11）：803 + 803 合成落地的同一帧，目标格已显示 804 的图标；
    /// 随后自动补位的第一件产物起飞时，804 格图标仍在。同一夹具记录从打开窗口到首次显示棋盘格的毫秒数。
    /// </summary>
    [UnityTest]
    public IEnumerator NewEmitterIconShowsTheFrameItLands() => Run(NewEmitterIconShowsTheFrameItLandsSteps());

    private static IEnumerator NewEmitterIconShowsTheFrameItLandsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        IMergeBoardSession session = null;
        bool merging = false, autoEmitted = false;
        int center = -1, source = -1;
        long openMs = -1;
        Sprite landed = null, atFirstFlight = null;
        bool landedSeen = false, flightSeen = false;
        var watch = new System.Diagnostics.Stopwatch();

        // 回调里不能断言：找不到节点时当作不显示（Exists 只在同名节点多于一个时断言失败）。
        Image Icon(int cell) => Exists($"MergeCell{cell}")
            ? Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/GameImage")?.GetComponent<Image>()
            : null;
        bool ItemShown(int cell) => Exists($"MergeCell{cell}") &&
                                Find($"MergeCell{cell}").transform.Find("ItemRoot/Item") is { } item && item.gameObject.activeSelf;
        bool Flying() => Exists("m_tfFly") &&
                         Find("m_tfFly").transform.Cast<Transform>().Any(child => child.name == "MergeRewardFly");
        // 画面渲染前读取：这一帧里落地刷新、起飞都已发生，读到的就是这一帧画出来的图标。
        void OnWillRender()
        {
            if (openMs < 0 && Exists("MergeCell0"))
                openMs = watch.ElapsedMilliseconds;
            if (merging && !landedSeen && !ItemShown(source))
            {
                landedSeen = true;
                landed = Icon(center).sprite;
            }
            if (autoEmitted && !flightSeen && Flying())
            {
                flightSeen = true;
                atFirstFlight = Icon(center).sprite;
            }
        }
        void OnCommitted(IMergeBoardSession from, MergeCommitted commit)
        {
            if (from == session && commit.Command.Kind == MergeCommandType.AutoEmit)
                autoEmitted = true;
        }
        Canvas.willRenderCanvases += OnWillRender;
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            const int box = JEWELRY_BOX - 1;
            Assert.That(production.Pieces[box].MergeResultId, Is.EqualTo(JEWELRY_BOX), "803 + 803 合成 804");
            Assert.That(production.Pieces[box].Emitter?.Mode, Is.Not.EqualTo(EmitMode.Auto), "803 不会自己补位");
            var config = AutoEmitterRules(production);
            center = config.Center;
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            watch.Start();
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Debug.Log($"GM 离线棋盘从打开窗口到首次显示棋盘格：{openMs} ms");
            Assert.That(openMs, Is.GreaterThanOrEqualTo(0), "记录到首次显示棋盘格");

            // 5×5 空地里、八邻格外的一格放另一个 803，拖到中心合成：804 落在中心，八邻格留给自动补位。
            source = center - 2 * session.State.Width - 2;
            yield return WaitForIdle();
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(center, box, 0), out var putTarget) &&
                putTarget == MergeRejection.None, Is.True, "GM 放 803 到中心");
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(source, box, 0), out var putSource) &&
                putSource == MergeRejection.None, Is.True, "GM 放另一个 803");
            yield return WaitForPresentation(session);
            yield return WaitForIdle();

            merging = true;
            yield return Drag(source, center);
            Assert.That(session.State.Cells[center], Is.EqualTo(JEWELRY_BOX), "合成出 804");
            yield return WaitFor(() => !ItemShown(source), "合成落地");
            yield return Capture("new-emitter-landed");
            yield return WaitFor(() => landedSeen, "落地这一帧画面渲染");
            string boxIcon = TbMergePieceConfig.DataMap[JEWELRY_BOX].Icon;
            Assert.That(landed, Is.Not.Null, "落地同一帧 804 格有图标");
            Assert.That(landed.name, Is.EqualTo(boxIcon), "落地同一帧显示的是 804 的图标");
            Assert.That(Icon(center).enabled, Is.True, "804 格图标显示着");

            yield return WaitFor(() => autoEmitted && Flying(), "自动补位第一件产物起飞");
            yield return Capture("new-emitter-first-flight");
            yield return WaitFor(() => flightSeen, "起飞这一帧画面渲染");
            Assert.That(atFirstFlight, Is.Not.Null, "第一件产物起飞时 804 格仍有图标");
            Assert.That(atFirstFlight.name, Is.EqualTo(boxIcon), "起飞时仍是 804 的图标");

            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Canvas.willRenderCanvases -= OnWillRender;
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>正式规则上把棋盘中部 5×5 摆成空格，中心格留给 GM 放珠宝盒。</summary>
    private static (MergeRules Rules, int Center) AutoEmitterRules(MergeRules production)
    {
        int width = production.Width;
        int cx = width / 2, cy = production.Height / 2;
        int center = cy * width + cx;
        Assert.That(production.Pieces[JEWELRY_BOX].Emitter?.Mode, Is.EqualTo(EmitMode.Auto), "804 是自动发射器");
        var cells = production.InitialBoard.Select(cell =>
            Math.Abs(cell.X - cx) > 2 || Math.Abs(cell.Y - cy) > 2 ? cell :
            new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)).ToArray();
        var tables = ControlledTables(production, "auto-emitter-test");
        tables.InitialCells = cells;
        return (MergeRules.FromTables(tables), center);
    }

    /// <summary>棋盘内部一格的八邻格，按 X、再按 Y 从小到大（与自动补位的补位顺序相同）。</summary>
    internal static int[] NeighboursOf(int width, int cell) =>
        (from x in Enumerable.Range(cell % width - 1, 3)
            from y in Enumerable.Range(cell / width - 1, 3)
            where x != cell % width || y != cell / width
            select y * width + x).ToArray();

    /// <summary>这一格的棋子节点显示着（不等图标加载）。</summary>
    private static bool PieceShown(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item") is { } item && item.gameObject.activeSelf;

    private static IEnumerator Frames(int count)
    {
        for (int i = 0; i < count; i++)
            yield return null;
    }
}
