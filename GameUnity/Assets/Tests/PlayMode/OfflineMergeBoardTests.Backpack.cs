using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    [UnityTest]
    public IEnumerator BackpackShelvesKeepTheLastSlotReachable() => Run(BackpackScreens());

    private static IEnumerator BackpackScreens()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        yield return OnEveryScreen("bag", target => OnPointerBoard(session => CheckBackpackScreen(session, target), ArrangeBag), () =>
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            GameModule.LocalizationModule.SetLanguage(language);
        });
    }

    private static void ArrangeBag(MergeRules production, MergeRuleSources tables)
    {
        ArrangeScrollableBag(production, tables);
        var pieces = production.Pieces.Values.Where(p => p.Kind == PieceKind.Product)
            .OrderBy(p => p.Id).Take(3).ToArray();
        ArrangeCells(production, tables, i => i < pieces.Length
            ? (pieces[i].Id, CellState.Normal) : (0, CellState.Empty));
    }

    // 五列七排，第二排有一个可见报价。容量和价表均由临时档提供，调正式表不改变滚动条件。
    private static void ArrangeScrollableBag(MergeRules production, MergeRuleSources tables)
    {
        tables.Settings = BagSettings(production.Settings, 8, 32, production.Settings.InitialDiamond);
        tables.BackpackExpansions = Enumerable.Range(9, 24)
            .Select(slots => new MergeBackpackExpansion(slots, 10)).ToArray();
    }

    [UnityTest]
    public IEnumerator BackpackMissingIconStillAllowsTakingThePiece() =>
        Run(OnPointerBoard(CheckMissingBagIcon, ArrangeBag));

    private static IEnumerator CheckMissingBagIcon(IMergeBoardSession session)
    {
        int previous = session.State.Cells[0];
        int current = session.State.Cells[1];
        yield return DragToBag(1);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包");
        var bag = GameModule.UIModule.GetWindow<MergeBackpackUI>();
        var slot = bag.CreateWidgetByPrefab<MergeBagSlot>(Find(bag.gameObject, "m_itemBagSlot"));
        try
        {
            slot.Init(false, () => session.TrySubmit(MergeCommand.TakeFromBag(0), out _), null, null);
            var body = Find(slot.gameObject, "m_btnPiece");
            var icon = body.GetComponent<Image>();
            slot.Show(true, true, previous, true, false, 0, default);
            yield return WaitFor(() => icon.sprite?.name == TbMergePieceConfig.DataMap[previous].Icon, "旧棋子已显示");
            // 取消和失败都不会回调 SetSprite，复用格子后不能露出旧图或丢失取出触区。
            slot.Show(true, true, current, true, false, 0, new System.Threading.CancellationToken(true));
            yield return null;
            yield return ClickDetailButton(body);
            Assert.That(session.State.Backpack, Is.Empty);
            Assert.That(session.State.Cells[1], Is.EqualTo(current));
            Assert.That(icon.sprite, Is.Null);
            Assert.That(icon.color.a, Is.Zero);
        }
        finally
        {
            slot.Destroy();
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
    }

    /// <summary>背包里的道具棋子没有感叹号，原来感叹号的位置也归取出按钮；旁边的普通棋子照常有。</summary>
    [UnityTest]
    public IEnumerator BackpackToolPieceHasNoDetailButton() => Run(OnPointerBoard(CheckBagToolPiece, ArrangeBag));

    private static IEnumerator CheckBagToolPiece(IMergeBoardSession session)
    {
        int tool = session.Rules.Pieces.Values.First(piece => piece.Kind == PieceKind.Tool).Id;
        int cell = Enumerable.Range(0, session.State.Cells.Count).First(i => session.State.States[i] == CellState.Empty);
        Submit(session, MergeCommand.GmPutPiece(cell, tool, 0), "GM 放道具");
        Submit(session, MergeCommand.StoreToBag(cell), "道具入包");
        Submit(session, MergeCommand.StoreToBag(0), "普通棋子入包");
        yield return WaitForPresentation(session);
        yield return ClickDetailButton(Find("m_btnBag"));
        try
        {
            yield return WaitFor(() => Exists("MergeBagSlot1"), "打开背包");
            yield return WaitForIcons(session);
            Assert.That(BagSlot(0, "m_btnBagInfo").activeInHierarchy, Is.False, "道具没有感叹号");
            Assert.That(BagSlot(1, "m_btnBagInfo").activeInHierarchy, Is.True, "普通棋子有感叹号");
            var piece = BagSlot(0, "m_btnPiece");
            var corner = ScreenCenter(piece) + ScreenCenter(BagSlot(1, "m_btnBagInfo")) - ScreenCenter(BagSlot(1, "m_btnPiece"));
            Assert.That(RaycastTop(corner), Is.EqualTo(piece), "感叹号的位置可以点按取出");
            yield return CaptureSettled("backpack-tool");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
    }

    private static IEnumerator CheckBackpackScreen(IMergeBoardSession session, RenderTexture target)
    {
        for (int i = 0; i < 3; ++i)
            yield return DragToBag(i);
        var state = session.State;
        Assert.That(state.Backpack.Count, Is.EqualTo(3));
        Assert.That(Shown("m_textBagCount"), Is.EqualTo($"3/{state.BackpackCapacity}"));
        GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "从棋盘打开背包");
        yield return WaitForIdle();
        var first = ScreenCenter(Find("MergeBagSlot0"));
        var fifth = ScreenCenter(Find("MergeBagSlot4"));
        Assert.That(fifth.y, Is.EqualTo(first.y).Within(1), "第一排放满五格");
        Assert.That(fifth.x, Is.GreaterThan(first.x));
        var sixth = ScreenCenter(Find("MergeBagSlot5"));
        Assert.That(sixth.x, Is.EqualTo(first.x).Within(1), "第六格换行");
        Assert.That(sixth.y, Is.LessThan(first.y));
        yield return WaitForIcons(session);
        AssertBag(session);
        int max = session.Rules.Settings.BackpackMaxSlots;
        Assert.That(Exists($"MergeBagSlot{max}"), Is.False, "末排不补格");
        var window = Find(nameof(MergeBackpackUI));
        var camera = window.GetComponent<GraphicRaycaster>().eventCamera;
        var screen = new Rect(0, 0, target.width, target.height);
        Assert.That(camera.pixelRect.size, Is.EqualTo(screen.size));
        Assert.That(Contains(screen, ScreenRect(Find("m_rectBagCabinet"), camera)), Is.True);
        Assert.That(Find(window, "Bottom").activeInHierarchy, Is.False, "双页签触区隐藏");
        Assert.That(Find("BagLamp").activeInHierarchy, Is.True, "柜顶单灯");
        var entry = ScreenCenter(Find("m_btnBag"));
        Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(RaycastTop(entry)), Is.EqualTo(Find("m_btnBagEntry")),
            "压暗层上底层背包入口处命中替身");
        var viewport = Find("m_scrollBagSlots").GetComponent<ScrollRect>().viewport.gameObject;
        var bounds = ScreenRect(viewport, camera);
        Assert.That(Contains(bounds, ScreenRect(BagSlot(0, "m_btnPiece"), camera)), Is.True, "第一排棋子完整");
        var info = BagSlot(0, "m_btnBagInfo");
        Assert.That(Contains(bounds, ScreenRect(info, camera)), Is.True, "第一排感叹号完整");
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ScreenCenter(info) }, hits);
        Assert.That(hits.First().gameObject, Is.EqualTo(info));
        Assert.That(hits.Select(hit => hit.gameObject), Has.No.Member(BagSlot(0, "m_btnPiece")),
            "感叹号触区排除取出按钮");
        Assert.That(bounds.Contains(ScreenCenter(Find("BagLamp"))), Is.True);
        var last = Find($"MergeBagSlot{max - 1}");
        Assert.That(bounds.Overlaps(ScreenRect(last, camera)), Is.False, "末格初始在视口外");
        var expand = BagSlot(state.BackpackCapacity, "m_btnExpand");
        Assert.That(Shown("m_textBagName"), Is.EqualTo("Backpack"), "英文环境首次打开");
        Assert.That(EnabledGraphic<Text>(Find(expand, "m_textBagExpandLabel")).text, Is.EqualTo("Expand"));
        foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
        {
            GameModule.LocalizationModule.SetLanguage(locale);
            yield return null;
            Assert.That(Shown("m_textBagName"), Is.EqualTo(G.R(51000001)));
            Assert.That(EnabledGraphic<Text>(Find(expand, "m_textBagExpandLabel")).text, Is.EqualTo(G.R(51000300)));
            Assert.That(EnabledGraphic<Text>(BagSlot(state.BackpackCapacity, "m_textExpandPrice")).text,
                Is.EqualTo(session.Rules.BackpackExpandPrices[state.BackpackCapacity + 1].ToString()));
            yield return CaptureSettled($"{target.name}-{locale}", target: target);
        }

        // 从棋子和价格按钮上分别起拖，抬手都不能提交指令。
        var piece = BagSlot(0, "m_btnPiece");
        SwipeBag(piece, bounds.height * .08f);
        yield return null;
        Assert.That(ScreenCenter(piece).y, Is.GreaterThan(first.y), "从棋子本体起拖");
        SwipeBag(expand, bounds.height * .55f);
        yield return null;
        Assert.That(session.State.Backpack, Is.EqualTo(state.Backpack));
        Assert.That(session.State.Diamond, Is.EqualTo(state.Diamond));
        Assert.That(session.State.BackpackCapacity, Is.EqualTo(state.BackpackCapacity));
        Assert.That(Contains(bounds, ScreenRect(last, camera)), Is.True, "末排完整可见");
        Assert.That(bounds.Overlaps(ScreenRect(piece, camera)), Is.False);
        Assert.That(RaycastTop(ScreenCenter(piece)), Is.Not.EqualTo(piece), "裁剪区外棋子不可点");
        yield return CaptureSettled($"{target.name}-bottom", target: target);
        yield return ClickDetailButton(Find("m_btnCloseBag"));
        Assert.That(Exists("m_btnCloseBag"), Is.False);
    }

    private static void SwipeBag(GameObject start, float distance)
    {
        var center = ScreenCenter(start);
        var pointer = ScreenPointer.Press(center, start);
        pointer.MoveTo(center + Vector2.up * 24);
        pointer.MoveTo(center + Vector2.up * (24 + distance));
        pointer.Release();
    }

    // 由输入系统投递按下和抬起，走 UIModule 的真实逐帧 Esc 分发。
    internal static IEnumerator PressBoardEscape()
    {
        var settings = InputSystem.settings;
        var background = settings.backgroundBehavior;
#if UNITY_EDITOR
        var editor = settings.editorInputBehaviorInPlayMode;
#endif
        Keyboard keyboard = null;
        try
        {
            // 先忽略焦点再加键盘：窗口失焦时按默认设置加入的设备当场被停用，之后改设置也不会启用，投递的 Esc 全被丢弃。
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>("BackpackEscape");
            Diagnostics.EscapeBegin();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return null;
            Diagnostics.Escape("按下帧");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Diagnostics.Escape("抬起帧");
        }
        finally
        {
            if (keyboard != null)
                InputSystem.RemoveDevice(keyboard);
            settings.backgroundBehavior = background;
#if UNITY_EDITOR
            settings.editorInputBehaviorInPlayMode = editor;
#endif
        }
    }

    /// <summary>
    /// Esc 那一帧有窗口开关（#409）：棋盘页上的探针在 Esc 那一帧的窗口更新里开或关一个等待窗，窗口数在 UIModule 的更新循环中途变化；
    /// Esc 照样关掉当时最上层的非 System 窗口，而且只关一次。
    /// </summary>
    [UnityTest]
    public IEnumerator EscOnWindowChangeFrame() => Run(OnPointerBoard(EscOnWindowChangeFrameSteps));

    private static IEnumerator EscOnWindowChangeFrameSteps(IMergeBoardSession session)
    {
        var ui = GameModule.UIModule;
        var board = ui.GetWindow<GmMergeBoardUI>();
        var root = new GameObject(nameof(WindowChangeProbeWidget), typeof(RectTransform));
        root.transform.SetParent(board.transform, false);
        var probe = board.CreateWidget<WindowChangeProbeWidget>(root);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包");
        try
        {
            yield return PressEscapeWhile(probe, () => ui.ShowWindow<WaitingUI>());
            Assert.That(ui.ContainsWindow<WaitingUI>(), Is.False, "Esc 关掉同一帧打开的等待窗");
            Assert.That(ui.ContainsWindow<MergeBackpackUI>(), Is.True, "同一帧打开窗口时 Esc 只关一层");

            ui.ShowWindow<WaitingUI>();
            yield return WaitFor(() => ui.GetTopWindow((int)UILayer.Tips) == typeof(WaitingUI).FullName, "等待窗打开");
            yield return PressEscapeWhile(probe, () => ui.CloseWindow<WaitingUI>());
            Assert.That(ui.ContainsWindow<MergeBackpackUI>(), Is.False, "等待窗同一帧关闭时 Esc 关掉背包");
            Assert.That(ui.ContainsWindow<GmMergeBoardUI>(), Is.True, "同一帧关闭窗口时 Esc 只关一层，GM 棋盘留着");
        }
        finally
        {
            ui.CloseWindow<WaitingUI>();
            ui.CloseWindow<MergeBackpackUI>();
        }
    }

    // 探针在 Esc 按下那一帧开关窗口；返回前多等一帧，确认下一帧没有补关。
    private static IEnumerator PressEscapeWhile(WindowChangeProbeWidget probe, System.Action change)
    {
        int frame = Time.frameCount;
        probe.Change = change;
        yield return PressBoardEscape();
        Assert.That(probe.ChangedFrame, Is.EqualTo(frame + 1), "窗口开关与 Esc 在同一帧");
        yield return null;
    }

    /// <summary>挂在棋盘页上的探针：下一次窗口更新时执行一次 <see cref="Change"/> 并记下帧号。</summary>
    private sealed class WindowChangeProbeWidget : UIWidget
    {
        public System.Action Change { get; set; }
        public int ChangedFrame { get; private set; } = -1;

        protected override void OnUpdate()
        {
            if (Change == null)
                return;
            var change = Change;
            Change = null;
            ChangedFrame = Time.frameCount;
            change();
        }
    }

    /// <summary>背包开着、提示显示时按一次返回键：关掉的是背包，提示还在，棋盘留着。</summary>
    [UnityTest]
    public IEnumerator BackKeyIgnoresTheTip() => Run(OnPointerBoard(BackKeyIgnoresTheTipSteps));

    private static IEnumerator BackKeyIgnoresTheTipSteps(IMergeBoardSession session)
    {
        const string tip = "提示显示时按返回键，关掉的是下面的窗口";
        // 显示得够久，断言时提示不会自己到点消失。
        using var duration = new TipsUITests.TipDurationScope(10000, 0, 10000);
        var ui = GameModule.UIModule;
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包");
        try
        {
            ui.ShowTipsUI(tip);
            yield return WaitFor(() => TipText() == tip, "显示提示");
            yield return PressBoardEscape();
            Assert.That(ui.ContainsWindow<MergeBackpackUI>(), Is.False, "背包关闭");
            Assert.That(TipText(), Is.EqualTo(tip), "提示还在");
            Assert.That(ui.ContainsWindow<GmMergeBoardUI>(), Is.True, "只关一层，棋盘留着");
        }
        finally
        {
            ui.CloseWindow<TipsUI>();
            ui.CloseWindow<MergeBackpackUI>();
        }
    }

    [UnityTest]
    public IEnumerator BackpackDetailReturnsLayerByLayer() => Run(OnDetailBoard(BackpackDetailNavigation, scrollableBag: true));

    private static IEnumerator BackpackDetailNavigation(IMergeBoardSession session, DetailCells cells)
    {
        yield return DragToBag(cells.Seafood);
        yield return DragToBag(cells.Product);
        var stored = new[] { 901, 504 };
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot1"), "打开背包");
        yield return WaitForIcons(session);
        var scroll = Find("m_scrollBagSlots").GetComponent<ScrollRect>();
        var first = BagSlot(0, "m_btnBagInfo");
        var body = BagSlot(0, "m_btnPiece");
        float scale = ScreenSize(body).y / ((RectTransform)body.transform).rect.height;
        foreach (var start in new[] { body, first })
        {
            float before = scroll.content.anchoredPosition.y;
            SwipeBag(start, 16f * scale);
            yield return null;
            Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(before), start.name);
            Assert.That(DetailShown(), Is.False);
            Assert.That(session.State.Backpack, Is.EqualTo(stored), "只滚动，不取出");
        }
        var position = scroll.content.anchoredPosition;
        Assert.That(position.y, Is.EqualTo(32f).Within(.1f), "两个触点各上滑 16 个设计单位");
        var button = body.GetComponent<Button>();
        yield return new WaitForSecondsRealtime(button.colors.fadeDuration);
        yield return CaptureSettled("bag-detail-before");
        scroll.velocity = Vector2.up * 80;
        yield return OpenBagDetail(0, 901);
        Assert.That(scroll.velocity, Is.EqualTo(Vector2.zero));
        Assert.That(scroll.content.anchoredPosition, Is.EqualTo(position));
        Assert.That(RaycastTop(ScreenCenter(body)).transform.IsChildOf(Find(nameof(MergePieceDetailUI)).transform),
            Is.True, "详情遮住本体");
        Assert.That(button.IsInteractable(), Is.False, "不接受底层提交");
        yield return ClickDetailButton(Find(ChainCard(902), "m_btnDetailCard"));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(902)));
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(405)));
        Assert.That(Exists("m_rectDetailProducts"), Is.True);
        yield return CaptureSettled("bag-detail-source");
        yield return PressBoardEscape();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(902)), "Esc 只退来源层");
        yield return PressBoardEscape();
        yield return WaitDetailClosed("第二次 Esc 回到背包");
        Assert.That(Exists("m_btnCloseBag"), Is.True);
        Assert.That(scroll.content.anchoredPosition, Is.EqualTo(position));
        Assert.That(session.State.Backpack, Is.EqualTo(stored));
        yield return WaitFor(() => button.IsInteractable() && button.image.canvasRenderer.GetColor().a >= .999f,
            "返回背包后棋子可操作，按钮颜色恢复");
        yield return CaptureSettled("bag-detail-return");

        yield return OpenBagDetail(1, 504);
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(604)));
        yield return CloseDetailOnce();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(504)));
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭键退回背包");
        Assert.That(scroll.content.anchoredPosition, Is.EqualTo(position));
        Assert.That(session.State.Backpack, Is.EqualTo(stored));
        yield return ClickDetailButton(body);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { 504 }));
        yield return WaitForIcons(session);
        AssertBag(session);
        yield return OpenBagDetail(0, 504);
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("复用后没有旧层");
        yield return PressBoardEscape();
        Assert.That(Exists("m_btnCloseBag"), Is.False, "只开背包时 Esc 只关背包");
        Assert.That(Exists("MergeCell0"), Is.True);
    }

    [UnityTest]
    public IEnumerator BackpackDetailResetsOnRestoreAndBoardClose() => Run(OnDetailBoard(BackpackDetailRecovery, scrollableBag: true));

    private static IEnumerator BackpackDetailRecovery(IMergeBoardSession session, DetailCells cells)
    {
        yield return DragToBag(cells.Seafood);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "背包已打开");
        yield return WaitForIcons(session);
        var scroll = Find("m_scrollBagSlots").GetComponent<ScrollRect>();
        SwipeBag(BagSlot(0, "m_btnBagInfo"), ScreenSize(BagSlot(0, "m_btnPiece")).y * .2f);
        yield return null;
        Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(0));
        yield return OpenBagDetail(0, 901);
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        SimulatePause(true);
        yield return null;
        SimulatePause(false);
        yield return null;
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(405)));
        Assert.That(Exists("m_btnCloseBag"), Is.True);

        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitDetailClosed("权威恢复清空全部详情层");
        AssertBag(session);
        yield return OpenBagDetail(0, 901);
        yield return PressBoardEscape();
        yield return WaitDetailClosed("恢复后只剩重新打开的一层");
        yield return OpenBagDetail(0, 901);
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0") && !Exists(nameof(MergeBackpackUI)) &&
            !Exists(nameof(MergePieceDetailUI)), "关闭棋盘同时释放背包与详情");
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session);
        yield return OpenDetailFromInfoBar(cells.Product);
        yield return PressBoardEscape();
        yield return WaitDetailClosed("信息栏详情按返回键关闭");
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), "重新打开背包");
        yield return null;
        Assert.That(Find("m_scrollBagSlots").GetComponent<ScrollRect>().content.anchoredPosition.y,
            Is.EqualTo(0).Within(.01f), "重新进入从柜顶开始");
        yield return OpenBagDetail(0, 901);
        yield return PressBoardEscape();
        yield return WaitDetailClosed("新背包只响应一次 Esc");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    internal static IEnumerator OpenBagDetail(int index, int piece)
    {
        yield return ClickDetailButton(BagSlot(index, "m_btnBagInfo"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "背包右上角打开详情");
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)));
        Assert.That(EnabledGraphic<Image>(Find("m_imgDetailIcon")).sprite.name,
            Is.EqualTo(TbMergePieceConfig.DataMap[piece].Icon));
        Assert.That(Find(ChainCard(piece), "m_imgDetailCardSelected").activeInHierarchy, Is.True);
    }

    [UnityTest]
    public IEnumerator BackpackCountHintsVisiblePiecesOnly() =>
        Run(OnPointerBoard(CheckBagCountHints, ArrangeBagCounts));

    // 901 在首排两格、末格与棋盘，903 只在末排，904 只在棋盘，905 没有。
    private static void ArrangeBagCounts(MergeRules production, MergeRuleSources tables)
    {
        tables.Settings = BagSettings(production.Settings, 32, 32, 0);
        tables.BackpackExpansions = new MergeBackpackExpansion[0];
        ArrangeCells(production, tables, i => i switch
        {
            0 or 2 or 31 or 32 => (901, CellState.Normal),
            1 => (902, CellState.Normal),
            3 => (401, CellState.Normal),
            30 => (903, CellState.Normal),
            33 => (904, CellState.Normal),
            < 32 => (504, CellState.Normal),
            _ => (0, CellState.Empty)
        });
    }

    private static IEnumerator OpenCountBag(IMergeBoardSession session)
    {
        for (int i = 0; i < 32; i++)
            Assert.That(session.TrySubmit(MergeCommand.StoreToBag(i), out var result) && result == MergeRejection.None,
                Is.True, $"准备第 {i} 格");
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot31"), "打开满包");
        yield return WaitForIcons(session);
        AssertBag(session);
    }

    private static GameObject CountBadge(GameObject card, int expected)
    {
        var badge = Find(card, "m_btnDetailCardCount");
        Assert.That(badge.activeInHierarchy, Is.EqualTo(expected > 0));
        if (expected > 0)
            Assert.That(EnabledGraphic<Text>(Find(badge, "m_textDetailCardCount")).text, Is.EqualTo(expected.ToString()));
        return badge;
    }

    private static Image BagIcon(int slot) => BagSlot(slot, "m_btnPiece").GetComponent<Image>();

    private static void AssertBagHints(params int[] expected)
    {
        for (int i = 0; i < 32; i++)
        {
            var icon = BagIcon(i);
            bool hinted = expected.Contains(i);
            if (hinted)
                Assert.That(icon.isActiveAndEnabled, Is.True, $"格 {i} 棋子可见");
            var normal = icon.sprite == null ? Color.clear : Color.white;
            Assert.That(icon.color != normal, Is.EqualTo(hinted), $"格 {i} 提示色");
            Assert.That(icon.transform.localScale != Vector3.one, Is.EqualTo(hinted), $"格 {i} 缩放");
        }
        foreach (int cell in new[] { 32, 33 })
            Assert.That(CellEffect(cell, "m_goOriginHint") is { activeInHierarchy: true }, Is.False, $"棋盘格 {cell} 不提示");
    }

    private static IEnumerator CheckBagCountHints(IMergeBoardSession session)
    {
        yield return OpenCountBag(session);
        var stored = session.State.Backpack.ToArray();
        var scroll = Find("m_scrollBagSlots").GetComponent<ScrollRect>();
        SwipeBag(BagSlot(1, "m_btnPiece"), 20f);
        yield return null;
        var position = scroll.content.anchoredPosition;
        Assert.That(position.y, Is.GreaterThan(0));
        var camera = scroll.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var viewport = ScreenRect(scroll.viewport.gameObject, camera);
        Assert.That(viewport.Overlaps(ScreenRect(BagIcon(31).gameObject, camera)), Is.False);
        IEnumerator ClickProductCount()
        {
            yield return DragDetailToBottom(Find("m_scrollDetail").GetComponent<ScrollRect>());
            var product = DetailCards("m_gridDetailProducts").Single(card =>
                EnabledGraphic<Image>(Find(card, "m_btnDetailCard")).sprite.name == TbMergePieceConfig.DataMap[901].Icon);
            yield return ClickDetailButton(CountBadge(product, 4));
        }

        yield return OpenBagDetail(1, 902);
        CountBadge(ChainCard(905), 0);
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        yield return ClickProductCount();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(902)), "产物角标只退一层");
        AssertBagHints();
        yield return ClickDetailButton(CountBadge(ChainCard(901), 4));
        AssertBagHints();
        yield return WaitDetailClosed("链卡角标回背包");
        yield return WaitFor(() => BagIcon(0).transform.localScale.x > 1.03f, "同 ID 棋子放大提示", 2);
        AssertBagHints(0, 2);
        yield return CaptureSequence("bag-count-hint", 6, .2f);
        yield return CaptureSettled("bag-count-end");
        AssertBagHints();
        Assert.That(scroll.content.anchoredPosition, Is.EqualTo(position));

        // 发射器本身不能入包，从同链前置物切到发射器，点产物也能直接回背包。
        yield return OpenBagDetail(3, 401);
        yield return ClickDetailButton(Find(ChainCard(405), "m_btnDetailCard"));
        yield return ClickProductCount();
        yield return WaitDetailClosed("栈底产物角标回背包");
        yield return WaitFor(() => BagIcon(2).transform.localScale.x > 1.03f, "提示所点产物", 2);
        AssertBagHints(0, 2);
        foreach (int piece in new[] { 903, 904 })
        {
            yield return OpenBagDetail(1, 902);
            yield return ClickDetailButton(CountBadge(ChainCard(piece), 1));
            yield return WaitDetailClosed($"仅屏外或棋盘有 {piece}，仍原地返回");
            yield return null;
            AssertBagHints();
            Assert.That(scroll.content.anchoredPosition, Is.EqualTo(position));
        }
        SwipeBag(scroll.gameObject, viewport.height * .55f);
        yield return null;
        Assert.That(viewport.Overlaps(ScreenRect(BagIcon(0).gameObject, camera)), Is.False);
        yield return OpenBagDetail(31, 901);
        yield return ClickDetailButton(CountBadge(ChainCard(901), 4));
        yield return WaitDetailClosed("从末排返回背包");
        yield return WaitFor(() => BagIcon(31).transform.localScale.x > 1.03f, "提示末排", 2);
        AssertBagHints(31);
        Assert.That(session.State.Backpack, Is.EqualTo(stored));
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    [UnityTest]
    public IEnumerator BackpackCountHintsStopOnReuseScrollRestoreAndClose() =>
        Run(OnPointerBoard(InterruptBagHints, ArrangeBagCounts));

    private static IEnumerator InterruptBagHints(IMergeBoardSession session)
    {
        yield return OpenCountBag(session);
        IEnumerator StartHint()
        {
            yield return OpenBagDetail(1, 902);
            AssertBagHints();
            yield return ClickDetailButton(CountBadge(ChainCard(901), 4));
            yield return WaitDetailClosed("点数量回背包");
            yield return WaitFor(() => BagIcon(0).transform.localScale.x > 1.03f, "放大提示开始", 2);
            AssertBagHints(0, 2);
        }

        yield return OpenBagDetail(1, 902);
        yield return ClickDetailButton(CountBadge(ChainCard(901), 4));
        var animation = Find("m_goDetailPage").GetComponent<Animation>();
        Assert.That(animation.IsPlaying("fx_Itemdetail_close"), Is.True, "在关窗动画中恢复");
        float closeDuration = animation["fx_Itemdetail_close"].length;
        AssertBagHints();
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitDetailClosed("快照恢复中断关窗");
        yield return new WaitForSeconds(closeDuration);
        AssertBagHints();

        yield return StartHint();
        yield return StartHint();
        var scroll = Find("m_scrollBagSlots").GetComponent<ScrollRect>();
        SwipeBag(BagIcon(0).gameObject, 20f);
        yield return null;
        Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(0));
        AssertBagHints();

        yield return StartHint();
        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        AssertBagHints();
        yield return StartHint();
        yield return ClickDetailButton(Find("m_btnCloseBag"));
        Assert.That(Exists("MergeBagSlot0"), Is.False);
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot31"), "重新打开无提示");
        yield return WaitForIcons(session);
        AssertBagHints();

        yield return StartHint();
        yield return ClickDetailButton(BagIcon(0).gameObject);
        Assert.That(session.State.Backpack[0], Is.EqualTo(902), "提示期间取出，下一格补位");
        AssertBagHints();
        yield return WaitForIcons(session);
        Assert.That(BagIcon(0).sprite.name, Is.EqualTo(TbMergePieceConfig.DataMap[902].Icon));
        yield return new WaitForSeconds(.15f);
        AssertBagHints();
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    [UnityTest]
    public IEnumerator BackpackJourneyFromStorageToShopUsesOneSave() =>
        Run(OnPointerBoard(BackpackJourney, ArrangeBackpackJourney));

    // 902 还缺一件，首格限购一件（低一级的 901 是 1 级，不上架）。重复的候选由兜底池先补 903，保证买完仍有同链商品。
    private static void ArrangeBackpackJourney(MergeRules production, MergeRuleSources tables)
    {
        tables.Settings = BagSettings(production.Settings, 31, 32, 1000);
        tables.BackpackExpansions = new[] { new MergeBackpackExpansion(32, 23) };
        tables.Shop = ShelfShop(production.Shop, 1, fallbackPool: new[] { 903 }.Concat(NonOrderPool()).Distinct().ToArray());
        tables.Orders = new[] { new MergeOrder(1, new[] { new PieceCount(902, 3) },
            System.Array.Empty<RewardEntry>()) };
        tables.Days = new[] { new MergeDay(1, System.Array.Empty<RewardEntry>(), new[] { 1 }) };
        ArrangeCells(production, tables, i => i switch
        {
            < 29 => (504, CellState.Normal),
            29 or 30 => (902, CellState.Normal),
            _ => (0, CellState.Empty)
        });
    }

    private static IEnumerator BackpackJourney(IMergeBoardSession session)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批货架已生成");
        var initial = session.State;
        Assert.That(initial.ShelfPieces.Take(2), Is.EqualTo(new[] { 902, 903 }));
        int price = MergeGame.ShelfSlotPrice(session.Rules, initial, 0).Price;
        int expandedBalance = initial.Diamond - session.Rules.BackpackExpandPrices[32];
        var stored = initial.Cells.Take(31).ToArray();
        for (int i = 0; i < 30; i++)
            Assert.That(session.TrySubmit(MergeCommand.StoreToBag(i), out var result) && result == MergeRejection.None,
                Is.True, $"预填背包格 {i}");
        yield return WaitForPresentation(session);

        IEnumerator StoreAndScroll(int cell)
        {
            yield return DragToBag(cell);
            Assert.That(session.State.Backpack, Is.EqualTo(stored));
            Assert.That(session.State.Cells, Is.All.Zero);
            yield return ClickDetailButton(Find("m_btnBag"));
            yield return WaitFor(() => Exists("MergeBagSlot31"), "打开背包");
            yield return WaitForIcons(session);
            AssertBag(session);
            var list = Find("m_scrollBagSlots");
            SwipeBag(list, ScreenSize(list).y * .55f);
            yield return null;
            Assert.That(list.GetComponent<ScrollRect>().content.anchoredPosition.y, Is.GreaterThan(0));
        }

        yield return StoreAndScroll(30);
        Assert.That(Shown("m_textBagCount"), Is.EqualTo("31/31"));
        var scroll = Find("m_scrollBagSlots").GetComponent<ScrollRect>();
        var position = scroll.content.anchoredPosition;
        yield return CaptureSettled("bag-journey-stored");
        yield return OpenBagDetail(30, 902);
        yield return ClickDetailButton(Find("m_btnDetailSource"));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(405)));
        yield return CaptureSettled("bag-journey-source");
        yield return PressBoardEscape();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(902)));
        yield return ClickDetailButton(CountBadge(ChainCard(902), 2));
        yield return WaitDetailClosed("点数量返回背包");
        yield return WaitFor(() => BagIcon(30).transform.localScale.x > 1.03f, "末排同类提示", 2);
        AssertBagHints(29, 30);
        Assert.That(scroll.content.anchoredPosition, Is.EqualTo(position));
        Assert.That(session.State.Backpack, Is.EqualTo(stored));
        Assert.That(session.State.Diamond, Is.EqualTo(initial.Diamond));
        yield return CaptureSequence("bag-journey-hint", 3, .1f);
        yield return ClickDetailButton(BagSlot(31, "m_btnExpand"));
        Assert.That(Shown("m_textBagCount"), Is.EqualTo("31/32"));
        Assert.That(session.State.BackpackCapacity, Is.EqualTo(32));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(expandedBalance.ToString()));
        AssertBag(session);
        yield return ClickDetailButton(BagSlot(30, "m_btnPiece"));
        yield return WaitForPresentation(session);
        Assert.That(Shown("m_textBagCount"), Is.EqualTo("30/32"));
        Assert.That(session.State.Cells[0], Is.EqualTo(902), "取到第一个空格");
        Assert.That(session.State.Backpack, Is.EqualTo(stored.Take(30)));
        Assert.That(session.State.Diamond, Is.EqualTo(expandedBalance));
        AssertBag(session);
        yield return CaptureSettled("bag-journey-taken");
        yield return ClickDetailButton(Find("m_btnCloseBag"));

        yield return StoreAndScroll(0);
        yield return OpenBagDetail(30, 902);
        var card = ChainCard(902);
        Assert.That(EnabledGraphic<Text>(Find(card, "m_textDetailCardPrice")).text, Is.EqualTo(price.ToString()));
        yield return ClickDetailButton(Find(card, "m_btnDetailCardBuy"));
        Assert.That(Shown("m_textDiamond"), Is.EqualTo((expandedBalance - price).ToString()));
        yield return WaitForPresentation(session);
        Assert.That(DepotCount(), Is.EqualTo(1));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(902)));
        Assert.That(Find(card, "m_btnDetailCardBuy").activeInHierarchy, Is.False);
        yield return ClickDetailButton(Find(ChainCard(903), "m_btnDetailCard"));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(903)));
        Assert.That(Find(ChainCard(903), "m_btnDetailCardBuy").activeInHierarchy, Is.True);
        yield return CaptureSettled("bag-journey-purchased");
        yield return ClickDetailButton(Find("m_btnDetailGoShop"));
        yield return WaitFor(() => !DetailShown() && Exists(nameof(MergeShopUI)), "详情退场并打开商城");
        yield return WaitForShelf(session);
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False);
        Assert.That(SlotText(0, "m_textShelfPrice"), Is.EqualTo(G.R(TEXT_SHELF_SOLD_OUT)));
        yield return CaptureSettled("bag-journey-shop");
        yield return CloseShop();
        Assert.That(GameModule.UIModule.GetTopWindow(), Is.EqualTo(typeof(GmMergeBoardUI).FullName));
        Assert.That(DetailShown() || Exists(nameof(MergeBackpackUI)), Is.False);
        Assert.That(session.State.Diamond, Is.EqualTo(expandedBalance - price));
        Assert.That(session.State.ShelfRemaining, Is.EqualTo(new[] { 0 }.Concat(initial.ShelfRemaining.Skip(1))));
        Assert.That(session.State.RewardDepot, Is.EqualTo(new[] { 902 }));
        Assert.That(session.State.Backpack, Is.EqualTo(stored));
        Assert.That(Shown("m_textBagCount"), Is.EqualTo("31/32"));
        Assert.That(DepotCount(), Is.EqualTo(1));
        yield return CaptureSettled("bag-journey-board");
    }

    [UnityTest]
    public IEnumerator BackpackRejectsFullBoardsFullBagsAndEmitters() =>
        Run(OnPointerBoard(CheckBagRejections, ArrangeFullBagBoard));

    /// <summary>三档屏幕滑到末排点末格扩容：只扣一次。短屏上柜子缩小后末排仍能点中（spec #513 V9）。</summary>
    [UnityTest]
    public IEnumerator BackpackLastOfferChargesOnceAtTheBottom() => Run(LastOfferScreens());

    private static IEnumerator LastOfferScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("bag-last-offer", target => OnPointerBoard(session => CheckLastOffer(session, target),
            (production, tables) =>
            {
                tables.Settings = BagSettings(production.Settings, 31, 32, 28);
                tables.BackpackExpansions = new[] { new MergeBackpackExpansion(32, 23) };
            }));
    }

    private static IEnumerator CheckLastOffer(IMergeBoardSession session, RenderTexture target)
    {
        yield return ClickDetailButton(Find("m_btnBag"));
        try
        {
            yield return WaitFor(() => Exists("MergeBagSlot31"), "末排两格");
            yield return null;
            var scroll = Find("m_scrollBagSlots").GetComponent<ScrollRect>();
            var last = BagSlot(31, "m_btnExpand");
            Assert.That(last.activeInHierarchy, Is.True);
            Assert.That(EnabledGraphic<Text>(BagSlot(31, "m_textExpandPrice")).text, Is.EqualTo("23"));
            SwipeBag(scroll.gameObject, ScreenSize(scroll.gameObject).y * .55f);
            yield return null;
            Assert.That(session.State.Diamond, Is.EqualTo(28), "滑到底不消费");
            yield return CaptureSettled(target.name, target: target);
            yield return ClickDetailButton(last);
            Assert.That(session.State.Diamond, Is.EqualTo(5));
            Assert.That(Shown("m_textDiamond"), Is.EqualTo("5"));
            Assert.That(Shown("m_textBagCount"), Is.EqualTo("0/32"));
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(32));
            AssertBag(session);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
        yield return null;
    }

    /// <summary>受控棋盘会换掉发射器的掉落袋和开局棋子，所以不带教学合成和首件固定。</summary>
    /// <param name="orderGold">订单金币单价，不传时照 <paramref name="defaults"/>。</param>
    /// <param name="popGold">戳破气泡得到的金币，不传时照 <paramref name="defaults"/>。</param>
    private static MergeSettings BagSettings(MergeSettings defaults, int initial, int max, int diamonds, int? orderGold = null,
        int? popGold = null) =>
        new(defaults.StaminaMax, defaults.StaminaRecoverSeconds, defaults.EmitterStaminaCost,
            defaults.AutoEmitterStaminaCost, defaults.InitialStamina, defaults.InitialGold, diamonds,
            defaults.SkipChargePrices, defaults.SkipChargeMinPrice, initial, max, defaults.CommandTimeToleranceSeconds, defaults.ActiveOrderLimit,
            orderGold ?? defaults.OrderGoldPerLevelOne, popGold ?? defaults.BubblePopGold, System.Array.Empty<OpeningMerge>(), firstEmission: null,
            defaults.PartyUnlockDay, defaults.PartyTriggerLevel, defaults.PartyTargetLevel);

    // 满盘、单格背包，钻石刚好够第一次扩容。
    private static void ArrangeFullBagBoard(MergeRules production, MergeRuleSources tables)
    {
        tables.Settings = BagSettings(production.Settings, 1, 3, 7);
        tables.BackpackExpansions = new[] { new MergeBackpackExpansion(2, 7), new MergeBackpackExpansion(3, 9) };
        int product = production.Pieces.Values.Where(p => p.Kind == PieceKind.Product).Min(p => p.Id);
        int emitter = production.Pieces.Values.Where(p => p.Emitter?.Mode == EmitMode.Manual).Min(p => p.Id);
        ArrangeCells(production, tables, i => (i == POINTER_EMITTER ? emitter : product, CellState.Normal));
    }

    private static IEnumerator CheckBagRejections(IMergeBoardSession session)
    {
        var start = session.State;
        yield return DragToBag(POINTER_EMITTER);
        Assert.That(TipText(), Is.EqualTo(G.R(Texts.CannotStore)));
        Assert.That(session.State.Cells, Is.EqualTo(start.Cells));
        Assert.That(session.State.Backpack, Is.Empty);
        int stored = start.Cells[POINTER_A];
        yield return DragToBag(POINTER_A);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { stored }));
        yield return DragToBag(POINTER_B);
        Assert.That(TipText(), Is.EqualTo(G.R(51000024)), "背包满");
        Assert.That(session.State.Cells[POINTER_B], Is.EqualTo(start.Cells[POINTER_B]));
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { stored }));
        yield return PutPiece(session, POINTER_A, stored);
        yield return ClickDetailButton(Find("m_btnBag"));
        try
        {
            yield return WaitFor(() => Exists("MergeBagSlot0"), "打开满包");
            yield return WaitForIcons(session);
            yield return ClickDetailButton(BagSlot(0, "m_btnPiece"));
            Assert.That(TipText(), Is.EqualTo(G.R(51000021)), "棋盘满");
            Assert.That(session.State.Cells, Is.EqualTo(start.Cells));
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { stored }));
            Assert.That(session.State.Diamond, Is.EqualTo(7));
            yield return ClickDetailButton(BagSlot(1, "m_btnExpand"));
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
            Assert.That(Shown("m_textDiamond"), Is.EqualTo("0"));
            Assert.That(EnabledGraphic<Text>(BagSlot(2, "m_textExpandPrice")).text, Is.EqualTo("9"));
            yield return ClickDetailButton(BagSlot(2, "m_btnExpand"));
            Assert.That(TipText(), Is.EqualTo(G.R(Texts.NoDiamond)));
            Assert.That(session.State.Diamond, Is.Zero);
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
            AssertBag(session);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
        yield return null;
        yield return ClickDetailButton(Find("m_btnSave"));
        Assert.That(session.Notice, Is.EqualTo(G.R(Texts.Saved)));
        // 再入一枚但不保存。经 GM 入口重新读档，必须回到扣钻后、第二次存入前。
        yield return DragToBag(POINTER_B);
        Assert.That(session.State.Backpack, Has.Count.EqualTo(2));
        yield return ClickDetailButton(Find("m_btnCloseBoard"));
        yield return OpenGmBoard(Find("m_btnGm"));
        Assert.That(session.Notice, Is.Null);
        Assert.That(session.State.Cells, Is.EqualTo(start.Cells));
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { stored }));
        Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
        Assert.That(session.State.Diamond, Is.Zero);
    }
}
