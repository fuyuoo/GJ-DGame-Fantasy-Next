using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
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
                MergeBubblePopupUI.Open(icon, _ => Assert.Fail("取消时不能确认"), () => cancelled++);
                yield return WaitFor(() => Exists("m_btnCancelBubble"), "弹出气泡确认");
                yield return CaptureSettled($"bubble-popup-{locale}");

                var popup = Find(nameof(MergeBubblePopupUI));
                Assert.That(Find("m_imgBubbleTarget").GetComponent<Image>().sprite, Is.SameAs(icon));
                Assert.That(Find(popup, "i_s_BubbleReward01").GetComponent<Image>().sprite.name,
                    Is.EqualTo("MelodyBubbleShell"));
                Assert.That(Exists("m_goBubbleCheck"), Is.False);
                var labels = popup.GetComponentsInChildren<UITextIDBinder>();
                Assert.That(labels.Length, Is.EqualTo(6));
                for (int id = 51000240; id <= 51000245; id++)
                {
                    var label = labels.Single(item => item.TextID == id);
                    var text = label.GetComponent<Text>();
                    Assert.That(text.text, Is.Not.Empty.And.EqualTo(G.R(id)));
                    Assert.That(text.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(text.text.Length),
                        $"文案截断 {id} {locale}");
                }

                yield return ClickDetailButton(Find("m_toggleBubbleSkip"));
                Assert.That(Exists("m_goBubbleCheck"), Is.True);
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
            MergeBubblePopupUI.Open(icon, confirmations.Add, () => cancelled++);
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
            MergeBubblePopupUI.Open(icon, _ => Assert.Fail("遮罩不能确认"), () => { });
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
