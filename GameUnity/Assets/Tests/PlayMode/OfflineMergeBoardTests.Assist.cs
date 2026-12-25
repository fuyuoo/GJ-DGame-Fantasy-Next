using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 应援礼盒入口、订单星标与应援弹窗的画面（spec #588，票 #591、#592），三档屏幕各开一局 GM 离线棋盘。显示什么、点了做什么由 GameClientTests 的 AssistCases 验证，
/// 这里只看位置与遮挡、星星飞行、待领提醒、弹窗开关和真实点击。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    [UnityTest]
    public IEnumerator AssistEntryCollectsStarsAndClaimsOnEveryScreen() => Run(AssistOnEveryScreen("assist", ForwardStop.DayStart, AssistCollectSteps));

    [UnityTest]
    public IEnumerator AssistEntryStepsAsideForTheSchedule() => Run(AssistOnEveryScreen("assist-schedule", ForwardStop.LastOrder, AssistScheduleSteps));

    private static IEnumerator AssistOnEveryScreen(string prefix, ForwardStop stop, Func<IMergeBoardSession, RenderTexture, IEnumerator> steps)
    {
        yield return LoadLogin();
        yield return OnEveryScreen(prefix, target => AssistScreen(target, stop, steps), () => { });
    }

    /// <param name="arrange">开棋盘前摆好的局面，不传时快进到应援解锁那天的 <paramref name="stop"/>。</param>
    private static IEnumerator AssistScreen(RenderTexture target, ForwardStop stop, Func<IMergeBoardSession, RenderTexture, IEnumerator> steps,
        Action<IMergeBoardSession> arrange = null)
    {
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"assist-{Guid.NewGuid():N}");
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, null);
            if (arrange == null)
                FastForwardTo(session, session.Rules.Assist.UnlockDay, stop);
            else
                arrange(session);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return steps(session, target);
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(saves);
        }
    }

    /// <summary>
    /// 攒星到领取：入口不压商城、GM 按钮、临时奖励仓和订单按钮；星星飞到前进度不变；满星后出现领取按钮和气泡。
    /// 三档屏幕分别点礼盒、领取按钮和气泡，连点两次都只领一盒；点礼盒的那档先等气泡收起，再看轻晃。
    /// </summary>
    private static IEnumerator AssistCollectSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        var rules = session.Rules;
        int goal = rules.Assist.FirstTarget;
        Submit(session, MergeCommand.GmStoreReward(rules.Assist.FixedTools[0]), "临时奖励仓放一件");
        yield return WaitForIdle();
        Assert.That(AssistCount(), Is.EqualTo($"0/{goal}"));
        AssertAssistClear(name, "m_btnAssistIdle", "m_btnShop", "m_btnBoardGm", "m_btnDepot", "m_btnDay");
        yield return CaptureSettled($"{name}-idle", target: target);

        int first = MergeOrders.Active(rules, session.State)[0];
        var order = CurrentOrder(session, rules.Days[session.State.Day - 1].OrderIds[first]);
        MakeRoom(session, order);
        PutOrderPieces(session, order);
        yield return WaitForIdle();
        Assert.That(OrderStars(), Is.EqualTo(MergeOrders.Active(rules, session.State).Count), "在场订单都有星标");
        yield return CaptureSettled($"{name}-ready-order", target: target);
        if (Shooting)
            Time.timeScale = 0.1f;
        var deliver = Find(Find($"MergeOrder{first}"), "m_btnDeliver");
        ScreenPointer.Press(ScreenCenter(deliver), deliver).Release();
        Assert.That(session.State.AssistStars, Is.EqualTo(1), "逻辑立即加星");
        yield return WaitFor(() => Exists("m_goAssistStarFly(Clone)"), "星星起飞");
        Assert.That(AssistCount(), Is.EqualTo($"0/{goal}"), "星星落地前进度不变");
        if (Shooting)
            yield return CaptureSequence($"{name}-fly", 7, 1f, target);
        yield return WaitFor(() => !Exists("m_goAssistStarFly(Clone)"), "星星落地");
        Assert.That(AssistCount(), Is.EqualTo($"1/{goal}"), "落地后加 1");
        Time.timeScale = 1;
        yield return WaitForIdle();
        yield return CaptureSettled($"{name}-one", target: target);

        Submit(session, MergeCommand.GmAddAssistStars(goal - 1), "加到满星");
        var entry = ((MergeBoardUI)GameModule.UIModule.GetWindow<GmMergeBoardUI>()).Assist;
        yield return WaitFor(() => Exists("m_canvasGroupAssistNotice"), "气泡露出来");
        foreach (float age in Shooting ? new[] { 0.1f, 0.3f, 0.6f } : Array.Empty<float>())
        {
            yield return WaitFor(() => entry.ReadyAge >= age, "刚满星的光圈");
            Debug.Log($"[Assist] {name}-full-{age:0.0} age={entry.ReadyAge:0.000}");
            yield return CaptureTarget(target, $"{name}-full-{age:0.0}");
        }
        yield return WaitFor(() => entry.ReadyAge > 0.8f, "气泡弹完");
        Assert.That(OrderStars(), Is.Zero, "满星后订单没有星标");
        Assert.That(Exists("m_btnAssistIdle"), Is.False, "进度条换成领取按钮");
        AssertAssistClear(name, "m_btnAssistReady", "m_btnShop", "m_btnBoardGm", "m_btnDepot", "m_btnDay");
        AssertAssistClear(name, "m_btnAssistNotice", "m_btnShop", "m_btnBoardGm", "m_btnDepot", "m_btnDay", "m_btnStaminaAdd");
        yield return CaptureTarget(target, $"{name}-notice");

        int screen = Array.IndexOf(s_boardScreens, new Vector2Int(target.width, target.height));
        var config = TbMergeAssistConfig.Instance.Data;
        if (screen == 0)
        {
            yield return WaitFor(() => !Exists("m_canvasGroupAssistNotice"), "气泡收起");
            Assert.That(entry.ReadyAge, Is.InRange(config.NoticeSeconds, config.NoticeSeconds + 1), "停留时长取配置");
            yield return AssistShakes(entry, config.ShakeCycleSeconds);
            yield return CaptureTarget(target, $"{name}-ready");
        }

        var hit = Find(screen == 2 ? "m_btnAssistNotice" : "m_btnAssistReady");
        var point = screen == 1 ? ScreenCenter(Find("m_textAssistClaim")) : ScreenCenter(hit);
        ScreenPointer.Press(point, hit).Release();
        Assert.That(session.State.AssistBoxes, Is.EqualTo(1), $"{name}：点一次就领取");
        yield return null;
        // 气泡和领取按钮都已收起；发奖播完后入口换成后续目标，再点不会再提交。
        Assert.That(Exists("m_btnAssistReady") || Exists("m_btnAssistNotice"), Is.False, "领取后不再待领");
        yield return WaitForIdle();
        Assert.That(AssistCount(), Is.EqualTo($"0/{rules.Assist.LaterTarget}"), "领取后换成后续目标");
        ScreenPointer.Press(ScreenCenter(Find("m_btnAssistIdle")), Find("m_btnAssistIdle")).Release();
        Assert.That(session.State.AssistBoxes, Is.EqualTo(1), "再点不会多领");
        Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.True, "没满时点礼盒打开弹窗");
        yield return CloseAssistPopup();
        yield return WaitForIdle();
        AssertBoard(session.State);

        // GM 按钮挪开后照样能点。
        yield return Click(Find("m_btnBoardGm"));
        yield return WaitFor(() => GameModule.UIModule.GetWindow<GMPanel>() != null, "GM 按钮打开面板");
        GameModule.UIModule.CloseWindow<GMPanel>();
    }

    /// <summary>
    /// 三档屏幕各交两单攒满：奖励飞完弹出弹窗，面板弹到原大小，关闭按钮、主按钮和礼物图标都在画面里、点得到。
    /// 点礼物图标展开、收起奖励预览。第一档关掉后气泡从头再露一次、弹窗不再自动弹；其余两档点主按钮领取，弹窗关闭。
    /// 关闭按钮、返回键、点弹窗外都能关。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistPopupOpensWhenTheStarsAreFull() => Run(AssistOnEveryScreen("assist-popup", ForwardStop.DayStart, AssistPopupSteps));

    private static IEnumerator AssistPopupSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        var rules = session.Rules;
        yield return ClickPointer("m_btnAssistIdle");
        yield return CaptureSettled($"{name}-need2", target: target);
        AssertAssistPopup(name);
        yield return ClickPointer("m_btnAssistMain");
        Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "知道了：关窗");
        yield return ClickPointer("m_btnAssistIdle");
        Assert.That(GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System), Is.True, "返回键可关");
        yield return null;
        Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "返回键：关窗");
        yield return ClickPointer("m_btnAssistIdle");
        var outside = Find("m_btnAssistDismiss");
        ScreenPointer.Press(new Vector2(target.width / 2f, target.height * 0.02f), outside).Release();
        yield return null;
        Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "点弹窗外：关窗");

        for (int i = 0; i < rules.Assist.FirstTarget; i++)
        {
            int index = MergeOrders.Active(rules, session.State)[0];
            var order = CurrentOrder(session, rules.Days[session.State.Day - 1].OrderIds[index]);
            MakeRoom(session, order);
            PutOrderPieces(session, order);
            yield return WaitForIdle();
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "没满不弹");
            var deliver = Find(Find($"MergeOrder{index}"), "m_btnDeliver");
            ScreenPointer.Press(ScreenCenter(deliver), deliver).Release();
        }
        var board = (MergeBoardUI)GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        yield return WaitFor(() =>
        {
            Assert.That(board.Idle || !Exists(nameof(MergeAssistPopupUI)), Is.True, "表现播完才弹");
            return Exists(nameof(MergeAssistPopupUI));
        }, "攒满后自动弹出", 30);
        var panel = Find("m_canvasGroupAssistPanel");
        Assert.That(panel.transform.localScale.x, Is.LessThan(1f), "从略小弹出");
        yield return CaptureSettled($"{name}-first", target: target);
        Assert.That(panel.transform.localScale.x, Is.EqualTo(1f).Within(1e-3f), "弹到原大小");
        Assert.That(panel.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f).Within(1e-3f), "完全显示");
        AssertAssistPopup(name);

        yield return ClickPointer("m_btnAssistRewards");
        yield return CaptureSettled($"{name}-first-rewards", target: target);
        AssertAssistPreview(name);
        yield return ClickPointer("m_btnAssistRewards");
        Assert.That(Exists("m_canvasGroupAssistPreview"), Is.False, "再点收起");

        if (target.width == s_boardScreens[0].x)
        {
            yield return ClickPointer("m_btnCloseAssist");
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "关闭按钮：关窗");
            yield return WaitFor(() => Exists("m_canvasGroupAssistNotice"), "关掉后露出气泡", 3);
            Assert.That(board.Assist.ReadyAge, Is.LessThan(1f), "提醒从头计时");
            yield return WaitFor(() => !Exists("m_canvasGroupAssistNotice"), "气泡收起");
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "不再自动弹");
            Assert.That(session.State.AssistBoxes, Is.Zero, "关掉不算领取");
            yield break;
        }
        yield return ClickPointer("m_btnAssistMain");
        Assert.That(session.State.AssistBoxes, Is.EqualTo(1), "主按钮领取");
        Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "领取后关窗");
        if (!Shooting)
            yield break;

        // 取图：后续礼盒可领取，以及三选一的道具。
        yield return WaitForIdle();
        foreach (string state in new[] { "later", "later3" })
        {
            Submit(session, MergeCommand.GmAddAssistStars(rules.Assist.LaterTarget), "加到满星");
            yield return WaitForIdle();
            ((IMergeBoardView)board).OpenAssistPopup();
            yield return CaptureSettled($"{name}-{state}", target: target);
            yield return ClickPointer("m_btnAssistRewards");
            yield return CaptureSettled($"{name}-{state}-rewards", target: target);
            AssertAssistPreview(name);
            yield return ClickPointer("m_btnAssistMain");
            yield return WaitForIdle();
        }
    }

    /// <summary>不能领取的两种说明：到了当日上限、委托已备齐。主按钮只关窗，不提交领取。</summary>
    [UnityTest]
    public IEnumerator AssistPopupOnlyExplainsWhenTheGiftIsHeld()
    {
        yield return Run(Held());

        static IEnumerator Held()
        {
            yield return LoadLogin();
            foreach (string state in new[] { "limited", "held" })
                yield return OnEveryScreen("assist-popup", target => AssistScreen(target, ForwardStop.DayStart,
                    (session, screen) => HeldSteps(session, screen, state), state == "limited" ? ReachTheLimit : SetTheOrders), () => { });
        }

        // 前几天已经攒满首盒，第 5 天领掉就到了当日上限。
        static void ReachTheLimit(IMergeBoardSession session)
        {
            FastForwardTo(session, 5);
            Submit(session, MergeCommand.ClaimAssistBox(), "领首盒");
            Submit(session, MergeCommand.GmAddAssistStars(1), "加一颗星");
        }

        // 第 4 天领掉首盒，到第 6 天又攒满；第 6 天只剩一单、它要的棋子已经摆好。
        static void SetTheOrders(IMergeBoardSession session)
        {
            FastForwardTo(session, 4);
            Submit(session, MergeCommand.ClaimAssistBox(), "领首盒");
            FastForwardTo(session, 6, ForwardStop.LastOrder);
            Assert.That(session.State.AssistStars, Is.EqualTo(session.Rules.Assist.LaterTarget), "满星");
        }

        static IEnumerator HeldSteps(IMergeBoardSession session, RenderTexture target, string state)
        {
            yield return ClickPointer("m_btnAssistIdle");
            Assert.That(Find("m_textAssistIntro").GetComponent<Text>().text,
                Is.EqualTo(G.R(state == "limited" ? MergeAssistPopupView.TEXT_CLAIMED_TODAY : MergeAssistPopupView.TEXT_ORDERS_SET)));
            yield return CaptureSettled($"{target.name}-{state}", target: target);
            yield return ClickPointer("m_btnAssistMain");
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "知道了：关窗");
            Assert.That(session.State.AssistBoxes, Is.EqualTo(1), "没有领取");
        }
    }

    /// <summary>快照恢复、关闭棋盘时弹窗一并关闭；切后台不关。</summary>
    [UnityTest]
    public IEnumerator AssistPopupClosesOnRestoreAndBoardClose() => Run(AssistPopupCloses());

    private static IEnumerator AssistPopupCloses()
    {
        yield return LoadLogin();
        yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Steps(session));

        static IEnumerator Steps(IMergeBoardSession session)
        {
            yield return ClickPointer("m_btnAssistIdle");
            SimulatePause(true);
            SimulatePause(false);
            yield return null;
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.True, "切后台不关");
            DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
            yield return null;
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "快照恢复时关闭");
            yield return WaitForIdle();
            yield return ClickPointer("m_btnAssistIdle");
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.True, "恢复后还能打开");
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return null;
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "关闭棋盘时一并关闭");
        }
    }

    /// <summary>按节点的屏幕中心按下再抬起；按下点须命中它。</summary>
    private static IEnumerator ClickPointer(string name)
    {
        // 刚激活的按钮在画布首帧重建前还没有可射线命中的绘制深度。
        yield return WaitFor(() => PlayingAnimations().Length == 0, $"{name} 前的动效结束");
        yield return null;
        var node = Find(name);
        ScreenPointer.Press(ScreenCenter(node), node).Release();
        yield return null;
    }

    /// <summary>弹窗的三个按钮整个在画面里，中心最上层就是它自己。</summary>
    private static void AssertAssistPopup(string screen)
    {
        foreach (string button in new[] { "m_btnCloseAssist", "m_btnAssistMain", "m_btnAssistRewards" })
        {
            var node = Find(button);
            var camera = node.GetComponentInParent<GraphicRaycaster>().eventCamera;
            var rect = ScreenRect(node, camera);
            Assert.That(Contains(new Rect(0, 0, camera.pixelWidth, camera.pixelHeight), rect), Is.True, $"{screen}：{button} {rect} 在画面内");
            Assert.That(RaycastTop(rect.center).transform.IsChildOf(node.transform), Is.True, $"{screen}：{button} 可命中");
        }
    }

    /// <summary>奖励预览的图标和文字都在气泡里，左右两组不重叠。</summary>
    private static void AssertAssistPreview(string screen)
    {
        var preview = Find("m_canvasGroupAssistPreview");
        var camera = preview.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var area = ScreenRect(preview, camera);
        Assert.That(preview.GetComponentsInChildren<Image>().Count(image => image.name == "AssistToolIcon"), Is.GreaterThan(0), "有道具图标");
        Rect left = new(), right = new();
        foreach (var graphic in preview.GetComponentsInChildren<Graphic>())
        {
            bool tool = graphic.name is "AssistToolIcon" or "m_textAssistTools";
            if (!tool && graphic.name is not ("AssistMaterialIcon" or "m_textAssistMaterials"))
                continue;
            var rect = ScreenRect(graphic.gameObject, camera);
            if (graphic is Text label)
            {
                // 文字框比文字宽，按实际宽度算。
                float width = rect.width * Mathf.Min(1f, label.preferredWidth / label.rectTransform.rect.width);
                rect = new Rect(label.alignment == TextAnchor.MiddleLeft ? rect.xMin : rect.center.x - width / 2, rect.yMin, width, rect.height);
            }
            else
            {
                // 棋子图四周留有至少 7% 的透明边。
                rect.xMin += rect.width * 0.07f;
                rect.xMax -= rect.width * 0.07f;
            }
            Assert.That(rect.xMin >= area.xMin && rect.xMax <= area.xMax, Is.True, $"{screen}：{graphic.name} {rect} 在气泡 {area} 里");
            ref var group = ref tool ? ref left : ref right;
            group = group.width == 0 ? rect : Rect.MinMaxRect(Mathf.Min(group.xMin, rect.xMin), rect.yMin, Mathf.Max(group.xMax, rect.xMax), rect.yMax);
        }
        Assert.That(left.xMax, Is.LessThan(right.xMin), $"{screen}：道具在左、材料在右");
    }

    /// <summary>攒满后自动弹出的弹窗会盖住棋盘：表现播完后等两帧，弹出来就关掉。不验弹窗的用例在交单后调用。</summary>
    internal static IEnumerator CloseAssistPopup()
    {
        yield return null;
        yield return null;
        GameModule.UIModule.CloseWindow<MergeAssistPopupUI>();
        yield return null;
    }

    /// <summary>一个周期里只在开头晃一次：开头礼盒抬起、放大，之后停在原处。</summary>
    private static IEnumerator AssistShakes(MergeAssistEntry entry, float cycle)
    {
        var gift = (RectTransform)Find("m_rectAssistReadyGift").transform;
        yield return WaitFor(() => entry.ReadyAge % cycle > 1f, "这一周期晃完");
        Assert.That(gift.localScale.x, Is.EqualTo(1f).Within(1e-3f), "晃完停在原大小");
        float rest = gift.anchoredPosition.y, highest = rest, start = entry.ReadyAge;
        while (entry.ReadyAge < start + cycle)
        {
            yield return null;
            float phase = entry.ReadyAge % cycle;
            highest = Mathf.Max(highest, gift.anchoredPosition.y);
            if (phase > 0.6f)
                Assert.That(gift.anchoredPosition.y, Is.EqualTo(rest).Within(1e-3f), $"相位 {phase:0.00} 停在原处");
        }
        Assert.That(highest - rest, Is.InRange(3f, 5.01f), "下一周期开头又晃一次");
    }

    /// <summary>交完最后一单，日程入口展开：礼盒让到主按钮旁边，两个都能点。</summary>
    private static IEnumerator AssistScheduleSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        var camera = Find("m_btnAssistReady").GetComponentInParent<GraphicRaycaster>().eventCamera;
        float before = ScreenRect(Find("m_btnAssistReady"), camera).center.y;
        yield return CaptureSettled($"{name}-before", target: target);
        var ids = session.Rules.Days[session.State.Day - 1].OrderIds;
        yield return PlayStep(session, MergeCommand.DeliverOrder(ids[ids.Count - 1]));
        yield return WaitFor(() => Exists("m_btnStarEntry"), "日程入口展开");
        yield return WaitForIdle();
        yield return CaptureSettled($"{name}-open", target: target);
        Assert.That(ScreenRect(Find("m_btnAssistReady"), camera).center.y, Is.LessThan(before - 100), $"{name}：礼盒下移");
        Assert.That(Exists("m_canvasGroupAssistNotice"), Is.False, "日程入口展开时没有气泡");
        AssertAssistClear(name, "m_btnAssistReady", "m_btnStarEntry", "m_btnDay", "m_btnShop", "m_btnBoardGm");
        Rect gift = ScreenRect(Find("m_rectAssistReadyGift"), camera), paper = ScreenRect(Find("m_imgDiaryPaper"), camera);
        Assert.That(gift.Overlaps(paper), Is.False, $"{name}：礼盒 {gift} 不压入口卡片 {paper}");
    }

    /// <summary>
    /// 入口的触区整体在画面里，中心最上层就是它；和 <paramref name="others"/> 里显示着的按钮都不重叠，那些按钮的中心也没被它盖住。订单的交付按钮和需求图标一并核对。
    /// </summary>
    private static void AssertAssistClear(string screen, string button, params string[] others)
    {
        var node = Find(button);
        var camera = node.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var rect = ScreenRect(node, camera);
        Assert.That(Contains(new Rect(0, 0, camera.pixelWidth, camera.pixelHeight), rect), Is.True, $"{screen}：{button} {rect} 在画面内");
        Assert.That(RaycastTop(rect.center).transform.IsChildOf(node.transform), Is.True, $"{screen}：{button} 可命中");
        foreach (string other in others.Where(item => Exists(item)))
        {
            var target = Find(other);
            var area = ScreenRect(target, camera);
            Assert.That(rect.Overlaps(area), Is.False, $"{screen}：{button} {rect} 不压 {other} {area}");
            Assert.That(RaycastTop(area.center).transform.IsChildOf(target.transform), Is.True, $"{screen}：{other} 可命中");
        }
        foreach (var part in UnityEngine.Object.FindObjectsOfType<Button>().Where(item => item.name is "m_btnDeliver" or "m_btnIcon"))
            Assert.That(rect.Overlaps(ScreenRect(part.gameObject, camera)), Is.False, $"{screen}：{button} 不压订单的 {part.name}");
    }

    private static string AssistCount() => Find("m_textAssistCount").GetComponent<Text>().text;

    /// <summary>订单栏里显示着的应援星标数。</summary>
    private static int OrderStars() =>
        UnityEngine.Object.FindObjectsOfType<Image>().Count(image => image.name == "m_imgOrderAssistStar" && image.isActiveAndEnabled);
}
