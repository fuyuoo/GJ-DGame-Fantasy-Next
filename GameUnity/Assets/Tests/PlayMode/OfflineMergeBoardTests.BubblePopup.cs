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

public sealed partial class OfflineMergeBoardTests
{
    internal static IEnumerator PutBubble(IMergeBoardSession session, int cell)
    {
        int piece = TbGmConfig.DataList.First(row => row.GmOrder == "merge_put" && row.Num > 0).OrderID;
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 1), out var result)
                    && result == MergeRejection.None, Is.True);
        yield return WaitForIdle();
        Assert.That(BubbleActive(cell), Is.True);
        yield return Tap(cell);
    }

    internal static IEnumerator RequestCheckedBubble()
    {
        yield return ClickDetailButton(Find("m_btnPopBubble"));
        Assert.That(Exists("m_goBubbleCheck"), Is.False);
        yield return ClickDetailButton(Find("m_toggleBubbleSkip"));
        Assert.That(Exists("m_goBubbleCheck"), Is.True);
    }

    internal static IEnumerator PopGmBubbleOverOnlineBoard(IMergeBoardSession online)
    {
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{System.Guid.NewGuid():N}.save");
        var ui = GameModule.UIModule;
        try
        {
            var config = ProductionRules(online.Rules);
            var gm = (IMergeBoardSession)System.Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, gm);
            // 与开发环境 F9 相同的入口。在线棋盘仍在窗口栈中，格子和按钮按 GM 窗口查找。
            ui.ShowWindowAsync<GMPanel>();
            yield return SelectGmBoard();
            yield return WaitFor(() => ui.GetWindow<GmMergeBoardUI>() is GmMergeBoardUI { Idle: true }, "GM 棋盘已打开");
            var board = Find(nameof(GmMergeBoardUI));
            int cell = config.Emitter - 1;
            Assert.That(gm.TrySubmit(MergeCommand.GmPutPiece(cell, config.Produced, 1), out var result)
                        && result == MergeRejection.None, Is.True);
            yield return WaitFor(() => ui.GetWindow<GmMergeBoardUI>() is GmMergeBoardUI { Idle: true }, "GM 气泡已落地");
            var target = Find(board, $"MergeCell{cell}");
            ScreenPointer.Press(ScreenCenter(target), target).Release();
            yield return null;
            var pop = Find(board, "m_btnPopBubble");
            yield return ClickDetailButton(pop);
            var icon = EnabledGraphic<Image>(Find(target, "m_imgPiece")).sprite;
            Assert.That(EnabledGraphic<Image>(Find("m_imgBubbleTarget")).sprite, Is.SameAs(icon), "只预览 GM 棋子");
            Assert.That(Exists("m_goBubbleCheck"), Is.False, "不继承在线勾选");
            yield return ClickDetailButton(Find("m_btnCancelBubble"));
            Assert.That(gm.State.States[cell], Is.EqualTo(CellState.Bubble));
            yield return ClickDetailButton(pop);
            yield return ClickDetailButton(Find("m_toggleBubbleSkip"));
            yield return ClickDetailButton(Find("m_btnConfirmBubble"));
            yield return WaitFor(() => ui.GetWindow<GmMergeBoardUI>() is GmMergeBoardUI { Idle: true }, "GM 确认后恢复操作");
            Assert.That(gm.State.States[cell], Is.EqualTo(CellState.Empty));
            Assert.That(gm.SkipBubbleConfirmation, Is.True);
            yield return ClickDetailButton(Find(board, "m_btnCloseBoard"));
        }
        finally
        {
            ui.CloseWindow<GMPanel>();
            ui.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationCancelsAnEarlierDrag() =>
        Run(OnStaminaBoard(shop => shop, 0, InterruptBubbleDrag));

    private static IEnumerator InterruptBubbleDrag(IMergeBoardSession session, int emitter)
    {
        int left = emitter - 1, right = emitter + 1;
        yield return PutBubble(session, left);
        var source = Find($"MergeCell{left}");
        var target = Find($"MergeCell{right}");
        var item = Find(source, "m_rectItem").transform;
        var pointer = ScreenPointer.Press(ScreenCenter(source), source, 1);
        pointer.MoveTo(ScreenCenter(source) + Vector2.down * 30);
        Assert.That(item.parent.name, Is.EqualTo("m_tfFly"));
        yield return ClickDetailButton(Find("m_btnPopBubble"));
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.True);
        pointer.MoveTo(ScreenCenter(target));
        Assert.That(item.parent, Is.SameAs(Find(source, "ItemRoot").transform), "弹窗期间原手指不能再移动棋子");
        yield return ClickDetailButton(Find("m_btnCancelBubble"));
        pointer.Release();
        Assert.That(session.State.States[left], Is.EqualTo(CellState.Bubble), "取消后迟到的松手不能移动气泡");
        yield return Drag(left, right);
        yield return WaitForIdle();
        Assert.That(session.State.States[right], Is.EqualTo(CellState.Bubble), "重新拖动生效");
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationBlocksBoardNavigation() =>
        Run(OnStaminaBoard(shop => shop, 0, NavigateDuringConfirmation));

    private static IEnumerator NavigateDuringConfirmation(IMergeBoardSession session, int emitter)
    {
        yield return PutBubble(session, emitter - 1);
        var events = EventSystem.current;
        var pop = Find("m_btnPopBubble");
        var pointer = new PointerEventData(events) { position = ScreenCenter(pop) };
        var hit = RaycastTop(pointer.position);
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerDownHandler);
        Assert.That(events.currentSelectedGameObject, Is.SameAs(pop));
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerUpHandler);
        yield return ClickDetailButton(pop);
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.True);

        // 导航与提交只发给当前焦点，不经过遮罩射线。
        var move = new AxisEventData(events) { moveDir = MoveDirection.Left, moveVector = Vector2.left };
        ExecuteEvents.Execute(events.currentSelectedGameObject, move, ExecuteEvents.moveHandler);
        ExecuteEvents.Execute(events.currentSelectedGameObject, move, ExecuteEvents.moveHandler);
        var selected = events.currentSelectedGameObject;
        ExecuteEvents.Execute(selected, new BaseEventData(events), ExecuteEvents.submitHandler);
        yield return null;
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False, $"导航穿透到 {selected?.name}");
        Assert.That(Exists(nameof(MergePieceDetailUI)), Is.False);

        var cancel = Find("m_btnCancelBubble").GetComponent<Button>();
        cancel.Select();
        Assert.That(events.currentSelectedGameObject, Is.SameAs(cancel.gameObject));
        ExecuteEvents.Execute(events.currentSelectedGameObject, move, ExecuteEvents.moveHandler);
        ExecuteEvents.Execute(events.currentSelectedGameObject, new BaseEventData(events), ExecuteEvents.submitHandler);
        yield return null;
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False, "取消按钮获得焦点后，方向键与提交只触发取消");
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False);
        Assert.That(session.State.States[emitter - 1], Is.EqualTo(CellState.Bubble));

        yield return ClickDetailButton(pop);
        Assert.That(GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System), Is.True);
        yield return null;
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
        Find("m_btnBag").GetComponent<Button>().Select();
        ExecuteEvents.Execute(events.currentSelectedGameObject, new BaseEventData(events), ExecuteEvents.submitHandler);
        yield return WaitFor(() => Exists("m_btnCloseBag"), "Esc 关窗后可以用提交键打开背包");
        yield return Click(Find("m_btnCloseBag"));
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationEndsOnPauseMoveAndBoardClose() =>
        Run(OnStaminaBoard(shop => shop, 0, InvalidateBubble));

    private static IEnumerator InvalidateBubble(IMergeBoardSession session, int emitter)
    {
        int left = emitter - 1, right = emitter + 1;
        yield return PutBubble(session, left);
        yield return RequestCheckedBubble();
        SimulatePause(true);
        SimulatePause(false);
        yield return null;
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
        Assert.That(BubbleActive(left), Is.True);

        yield return RequestCheckedBubble();
        Assert.That(session.TrySubmit(MergeCommand.Drag(left, right), out var move)
                    && move == MergeRejection.None, Is.True);
        yield return WaitForIdle();
        Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
        Assert.That(BubbleActive(right), Is.True);

        int commits = 0;
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session)
                commits++;
        }

        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            yield return Tap(right);
            yield return RequestCheckedBubble();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return null;
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            Assert.That(commits, Is.Zero, "关闭棋盘不提交新指令");
            Assert.That(session.State.States[right], Is.EqualTo(CellState.Bubble));
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        }
    }

    [UnityTest]
    public IEnumerator BubbleConfirmationReturnsAfterGmClearAndReentry() =>
        Run(OnStaminaBoard(shop => shop, 0, GmBubbleReminder));

    private static IEnumerator GmBubbleReminder(IMergeBoardSession session, int emitter)
    {
        int left = emitter - 1, right = emitter + 1;
        IEnumerator SkipAndPopTwice()
        {
            yield return PutBubble(session, left);
            yield return RequestCheckedBubble();
            yield return ClickDetailButton(Find("m_btnConfirmBubble"));
            yield return WaitForIdle();
            yield return PutBubble(session, right);
            yield return ClickDetailButton(Find("m_btnPopBubble"));
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            yield return WaitForIdle();
            foreach (int cell in new[] { left, right })
                Assert.That(session.State.States[cell], Is.EqualTo(CellState.Empty));
        }

        yield return SkipAndPopTwice();
        yield return ClickDetailButton(Find("m_btnClear"));
        yield return ClickDetailButton(Find("m_btnClear"));
        yield return SkipAndPopTwice();
        yield return ClickDetailButton(Find("m_btnSave"));
        yield return Click(Find("m_btnCloseBoard"));
        yield return OpenGmBoard(Find("m_btnGm"));
        Assert.That(session.State.States[right], Is.EqualTo(CellState.Empty), "重进读到已保存的棋盘");
        yield return PutBubble(session, right);
        yield return RequestCheckedBubble();
        yield return CaptureSettled("gm-bubble-after-load");
        yield return ClickDetailButton(Find("m_btnCancelBubble"));
        Assert.That(BubbleActive(right), Is.True);
    }

    /// <summary>
    /// 受控配置戳破得 7 金币：选中气泡时的底部说明和确认弹窗都写 7，弹窗另有金币图标、不压住气泡，中英文都不截断；
    /// 确认后格子为空、金币加 7。
    /// </summary>
    [UnityTest]
    public IEnumerator BubblePopupShowsTheGoldResult() => Run(OnPointerBoard(BubbleGoldResult, (production, tables) =>
    {
        ArrangePointerBoard(production, tables);
        var defaults = production.Settings;
        tables.Settings = BagSettings(defaults, defaults.BackpackInitialSlots, defaults.BackpackMaxSlots, defaults.InitialDiamond,
            popGold: POPUP_GOLD);
    }));

    private const int POPUP_GOLD = 7;

    private static IEnumerator BubbleGoldResult(IMergeBoardSession session)
    {
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        yield return PutBubble(session, cell);
        int gold = session.State.Gold;
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                // 换语言不重算信息栏：重新选中。
                yield return Tap(session.State.States.ToList().IndexOf(CellState.Empty));
                yield return Tap(cell);
                var feedback = Find("m_textFeedback").GetComponent<Text>();
                Assert.That(feedback.text, Is.EqualTo(G.R(Texts.Bubble, POPUP_GOLD)).And.Contains("7"), "底部说明写明金币数");
                yield return CaptureSettled($"bubble-info-{locale}");
                Assert.That(feedback.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(feedback.text.Length), $"底部说明截断 {locale}");

                yield return ClickDetailButton(Find("m_btnPopBubble"));
                yield return CaptureSettled($"bubble-gold-{locale}");
                var icon = Find("m_imgBubbleGold");
                Assert.That(EnabledGraphic<Image>(icon).sprite.name, Is.EqualTo(TbMergeResourceConfig.DataMap[MergeRewardType.Gold].Icon));
                Assert.That(EnabledGraphic<Text>(Find("m_textBubbleGold")).text, Is.EqualTo("+7"));
                Assert.That(LoginControlBounds(icon).xMin, Is.GreaterThanOrEqualTo(LoginControlBounds(Find("i_s_BubbleReward01")).xMax), "金币不压住气泡");
                if (locale == LocalAreaType.CN)
                    yield return ClickDetailButton(Find("m_btnCancelBubble"));
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
        yield return ClickDetailButton(Find("m_btnConfirmBubble"));
        yield return WaitForPresentation(session);
        Assert.That(session.State.States[cell], Is.EqualTo(CellState.Empty));
        Assert.That(session.State.Gold, Is.EqualTo(gold + POPUP_GOLD));
        Assert.That(IconName(cell), Is.Null, "格子腾空");
        AssertTopBar(session.State);
    }

    // 独立打开弹窗，用真实棋盘提供两种预览图。确认是否提交及目标失效由棋盘页另验。
    [UnityTest]
    public IEnumerator BubblePopupShowsTheTargetAndCancels() => Run(OnDetailBoard(BubblePopupPreview));

    private static IEnumerator BubblePopupPreview(IMergeBoardSession session, DetailCells cells)
    {
        var language = GameModule.LocalizationModule.CurrentLanguage;
        int cancelled = 0;
        try
        {
            foreach (var (locale, cell) in new[] { (LocalAreaType.CN, cells.Product), (LocalAreaType.EN, cells.Juice) })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                var icon = CellNode(cell, "m_imgPiece").GetComponent<Image>().sprite;
                Assert.That(icon, Is.Not.Null);
                MergeBubblePopupUI.Open(icon, icon, 1, _ => Assert.Fail("取消时不能确认"), () => cancelled++);
                yield return WaitFor(() => Exists("m_btnCancelBubble"), "弹出气泡确认");
                yield return CaptureSettled($"bubble-popup-{locale}");

                var popup = Find(nameof(MergeBubblePopupUI));
                Assert.That(EnabledGraphic<Image>(Find(popup, "m_imgBubbleTarget")).sprite, Is.SameAs(icon));
                Assert.That(EnabledGraphic<Image>(Find(popup, "i_s_BubbleReward01")).sprite.name,
                    Is.EqualTo("MelodyBubbleShell"));
                Assert.That(Exists("m_goBubbleCheck"), Is.False);
                var labels = popup.GetComponentsInChildren<UITextIDBinder>();
                Assert.That(labels.Length, Is.EqualTo(6));
                for (int id = 51000240; id <= 51000245; id++)
                {
                    var label = labels.Single(item => item.TextID == id);
                    var text = EnabledGraphic<Text>(label.gameObject);
                    Assert.That(text.text, Is.Not.Empty.And.EqualTo(G.R(id)));
                    Assert.That(text.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(text.text.Length),
                        $"文案截断 {id} {locale}");
                }

                yield return ClickDetailButton(Find("m_toggleBubbleSkip"));
                Assert.That(EnabledGraphic<Image>(Find(popup, "m_goBubbleCheck")).sprite, Is.Not.Null);
                yield return CaptureSettled($"bubble-popup-checked-{locale}");
                yield return ClickDetailButton(Find("m_btnCancelBubble"));
                Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            }
            Assert.That(cancelled, Is.EqualTo(2));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBubblePopupUI>();
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    [UnityTest]
    public IEnumerator BubblePopupCompletesEachRequestOnce() => Run(OnDetailBoard(BubblePopupActions));

    private static IEnumerator BubblePopupActions(IMergeBoardSession session, DetailCells cells)
    {
        int cancelled = 0;
        var confirmations = new List<bool>();
        var icon = CellNode(cells.Product, "m_imgPiece").GetComponent<Image>().sprite;
        var ui = GameModule.UIModule;
        IEnumerator Open()
        {
            MergeBubblePopupUI.Open(icon, icon, 1, confirmations.Add, () => cancelled++);
            yield return WaitFor(() => Exists("m_btnConfirmBubble"), "打开弹窗");
            Assert.That(Exists("m_goBubbleCheck"), Is.False, "不继承上一次的勾选");
            yield return ClickDetailButton(Find("m_toggleBubbleSkip"));
        }

        try
        {
            yield return Open();
            yield return ClickDetailButton(Find("m_btnCloseBubble"));
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            Assert.That(cancelled, Is.EqualTo(1));

            yield return Open();
            Assert.That(ui.GetAndCloseTopWindow((int)UILayer.System), Is.True);
            yield return null;
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            Assert.That(Exists(nameof(GmMergeBoardUI)), Is.True);
            Assert.That(cancelled, Is.EqualTo(2));

            yield return Open();
            ui.CloseWindow<MergeBubblePopupUI>();
            yield return null;
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            Assert.That(cancelled, Is.EqualTo(3));
            Assert.That(confirmations, Is.Empty);

            foreach (bool skip in new[] { true, false })
            {
                yield return Open();
                if (!skip)
                    yield return ClickDetailButton(Find("m_toggleBubbleSkip"));
                Assert.That(Exists("m_goBubbleCheck"), Is.EqualTo(skip));

                var button = Find("m_btnConfirmBubble");
                var point = LoginControlBounds(button).center;
                var hit = RaycastTop(point);
                Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit), Is.SameAs(button));
                var pointer = new PointerEventData(EventSystem.current) { position = point };
                ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerClickHandler);
                ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerClickHandler);
                yield return null;
                Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            }
            Assert.That(cancelled, Is.EqualTo(3));
            Assert.That(confirmations, Is.EqualTo(new[] { true, false }));
        }
        finally
        {
            ui.CloseWindow<MergeBubblePopupUI>();
        }
    }

    [UnityTest]
    public IEnumerator BubblePopupBlocksBoardInputButKeepsTheTimerRunning() =>
        Run(OnStaminaBoard(shop => shop, 0, BubblePopupModal));

    private static IEnumerator BubblePopupModal(IMergeBoardSession session, int emitter)
    {
        var bag = Find("m_btnBag");
        var position = LoginControlBounds(bag).center;
        var cell = Find($"MergeCell{emitter}");
        var cellPosition = RectTransformUtility.WorldToScreenPoint(
            cell.GetComponentInParent<GraphicRaycaster>().eventCamera, cell.transform.position);
        try
        {
            var icon = CellNode(emitter, "m_imgPiece").GetComponent<Image>().sprite;
            MergeBubblePopupUI.Open(icon, icon, 1, _ => Assert.Fail("遮罩不能确认"), () => { });
            yield return WaitFor(() => Exists("m_btnCancelBubble"), "弹窗开启");
            var popup = Find(nameof(MergeBubblePopupUI));
            var countdown = Shown("m_textStaminaCountdown");
            long start = session.LogicalTime;
            var hit = RaycastTop(position);
            Assert.That(hit.transform.IsChildOf(popup.transform), Is.True, "遮罩挡住背包");
            ExecuteEvents.ExecuteHierarchy(hit, new PointerEventData(EventSystem.current) { position = position },
                ExecuteEvents.pointerClickHandler);
            yield return WaitFor(() => session.LogicalTime > start && Shown("m_textStaminaCountdown") != countdown,
                "遮罩下棋盘逻辑时间与体力倒计时继续推进", 5);
            Assert.That(Exists(nameof(MergeBackpackUI)), Is.False);
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.True);
            Assert.That(RaycastTop(cellPosition).transform.IsChildOf(popup.transform), Is.True, "弹窗挡住棋盘格");
            yield return ClickDetailButton(Find("m_btnCancelBubble"));
            yield return ClickDetailButton(bag);
            yield return WaitFor(() => Exists("m_btnCloseBag"), "关窗后能从原位置打开背包");
            yield return Click(Find("m_btnCloseBag"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBubblePopupUI>();
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
        }
    }
}
