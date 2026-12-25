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
    public IEnumerator AssistEntryClaimsOnEveryScreen() => Run(AssistOnEveryScreen("assist", ForwardStop.DayStart, AssistClaimSteps));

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
    /// 没满和待领时，入口和气泡都不压商城、GM 按钮、临时奖励仓、日程和订单按钮，这些按钮都点得到。
    /// 三档屏幕分别点礼盒、领取按钮和气泡，都直接领取。
    /// </summary>
    private static IEnumerator AssistClaimSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        var rules = session.Rules;
        Submit(session, MergeCommand.GmStoreReward(rules.Assist.FixedTools[0]), "临时奖励仓放一件");
        yield return WaitForIdle();
        AssertAssistClear(name, "m_btnAssistIdle", "m_btnShop", "m_btnBoardGm", "m_btnDepot", "m_btnDay");
        yield return CaptureSettled($"{name}-idle", target: target);

        Submit(session, MergeCommand.GmAddAssistStars(rules.Assist.FirstTarget), "加到满星");
        var entry = GiftBoard().Assist;
        yield return WaitFor(() => Exists("m_canvasGroupAssistNotice"), "气泡露出来");
        foreach (float age in Shooting ? new[] { 0.1f, 0.3f, 0.6f } : Array.Empty<float>())
        {
            yield return WaitFor(() => entry.ReadyAge >= age, "刚满星的光圈");
            Debug.Log($"[Assist] {name}-full-{age:0.0} age={entry.ReadyAge:0.000}");
            yield return CaptureTarget(target, $"{name}-full-{age:0.0}");
        }
        var notice = Find("m_canvasGroupAssistNotice").transform;
        yield return WaitFor(() => entry.ReadyAge > 0f && Mathf.Abs(notice.localScale.x - 1f) < 1e-3f, "气泡弹完");
        AssertAssistClear(name, "m_btnAssistReady", "m_btnShop", "m_btnBoardGm", "m_btnDepot", "m_btnDay");
        AssertAssistClear(name, "m_btnAssistNotice", "m_btnShop", "m_btnBoardGm", "m_btnDepot", "m_btnDay", "m_btnStaminaAdd");
        yield return CaptureTarget(target, $"{name}-notice");

        int screen = Array.IndexOf(s_boardScreens, new Vector2Int(target.width, target.height));
        var hit = Find(screen == 2 ? "m_btnAssistNotice" : "m_btnAssistReady");
        var point = screen == 1 ? ScreenCenter(Find("m_textAssistClaim")) : ScreenCenter(hit);
        ScreenPointer.Press(point, hit).Release();
        Assert.That(session.State.AssistBoxes, Is.EqualTo(1), $"{name}：点一次就领取");
        yield return null;
        Assert.That(Exists("m_btnAssistReady") || Exists("m_btnAssistNotice"), Is.False, "领取按钮和气泡收起");
    }

    /// <summary>交单后星星从订单卡飞到礼盒，落地前进度不变，落地才加 1。</summary>
    [UnityTest]
    public IEnumerator AssistStarFliesToTheGift()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Flies(session));
        }

        static IEnumerator Flies(IMergeBoardSession session)
        {
            int goal = session.Rules.Assist.FirstTarget;
            yield return DeliverFirstOrder(session);
            yield return WaitFor(() => Exists("m_itemAssistStarFly(Clone)"), "星星起飞");
            Assert.That(AssistCount(), Is.EqualTo($"0/{goal}"), "星星落地前进度不变");
            yield return WaitFor(() => !Exists("m_itemAssistStarFly(Clone)"), "星星落地");
            Assert.That(AssistCount(), Is.EqualTo($"1/{goal}"), "落地后加 1");
        }
    }

    /// <summary>摆好第一张在场订单要的棋子，点它的交付按钮。</summary>
    internal static IEnumerator DeliverFirstOrder(IMergeBoardSession session)
    {
        int index = MergeOrders.Active(session.Rules, session.State)[0];
        var order = CurrentOrder(session, session.Rules.Days[session.State.Day - 1].OrderIds[index]);
        MakeRoom(session, order);
        PutOrderPieces(session, order);
        yield return WaitForIdle();
        var deliver = Find(Find($"MergeOrder{index}"), "m_btnDeliver");
        ScreenPointer.Press(ScreenCenter(deliver), deliver).Release();
    }

    /// <summary>待领提醒：气泡停留配置的时长；礼盒每个周期只在开头晃一次，时长和高度取动效参数。</summary>
    [UnityTest]
    public IEnumerator AssistReminderFollowsTheSettings()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Reminds(session));
        }

        static IEnumerator Reminds(IMergeBoardSession session)
        {
            Submit(session, MergeCommand.GmAddAssistStars(session.Rules.Assist.FirstTarget), "加到满星");
            var entry = GiftBoard().Assist;
            var config = TbMergeAssistConfig.Instance.Data;
            yield return WaitFor(() => Exists("m_canvasGroupAssistNotice"), "气泡露出来");
            while (Exists("m_canvasGroupAssistNotice"))
            {
                Assert.That(entry.ReadyAge, Is.LessThan(config.NoticeSeconds), "停留时长取配置");
                yield return null;
            }
            // 收起的那一帧刚过停留时长。
            Assert.That(entry.ReadyAge, Is.InRange(config.NoticeSeconds, config.NoticeSeconds + Time.unscaledDeltaTime + 1e-3f), "到时长就收起");

            var settings = GameModule.ResourceModule.LoadAsset<MergeAssistTweenSettings>(nameof(MergeAssistTweenSettings));
            try
            {
                yield return AssistShakes(entry, config.ShakeCycleSeconds, settings);
            }
            finally
            {
                GameModule.ResourceModule.UnloadAsset(settings);
            }
        }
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
            yield return DeliverFirstOrder(session);
        }
        var board = (MergeBoardUI)GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        yield return WaitFor(() => Exists(nameof(MergeAssistPopupUI)), "攒满后自动弹出", 30);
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
            Assert.That(board.Assist.ReadyAge, Is.Negative, "弹窗开着时提醒没有计时");
            float closed = Time.unscaledTime;
            yield return ClickPointer("m_btnCloseAssist");
            Assert.That(Exists(nameof(MergeAssistPopupUI)), Is.False, "关闭按钮：关窗");
            yield return WaitFor(() => Exists("m_canvasGroupAssistNotice"), "关掉后露出气泡", 3);
            Assert.That(board.Assist.ReadyAge, Is.InRange(0f, Time.unscaledTime - closed + 1e-3f), "提醒从头计时");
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

    /// <summary>各种说明在三档屏幕上都是一行、不超出说明框，说明框在画面里。什么时候显示哪一句由 GameClientTests 验证。</summary>
    [UnityTest]
    public IEnumerator AssistPopupTextsFitOnEveryScreen() => Run(AssistOnEveryScreen("assist-texts", ForwardStop.DayStart, AssistTextSteps));

    private static IEnumerator AssistTextSteps(IMergeBoardSession session, RenderTexture target)
    {
        yield return ClickPointer("m_btnAssistIdle");
        yield return CaptureSettled($"{target.name}-open", target: target);
        var intro = Find("m_textAssistIntro").GetComponent<Text>();
        var camera = intro.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var rect = ScreenRect(intro.gameObject, camera);
        Assert.That(rect.xMin >= 0 && rect.xMax <= camera.pixelWidth, Is.True, $"{target.name}：说明框 {rect} 在画面内");
        foreach (string text in new[]
        {
            G.R(MergeAssistPopupView.TEXT_FIRST_READY, session.Rules.Assist.FirstMaterialCount), G.R(MergeAssistPopupView.TEXT_LATER_READY),
            G.R(MergeAssistPopupView.TEXT_CLAIMED_TODAY), G.R(MergeAssistPopupView.TEXT_ORDERS_SET)
        })
        {
            intro.text = text;
            Assert.That(intro.preferredWidth, Is.LessThanOrEqualTo(intro.rectTransform.rect.width), $"{target.name}：“{text}”不超出说明框");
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
    private static IEnumerator AssistShakes(MergeAssistEntry entry, float cycle, MergeAssistTweenSettings settings)
    {
        var gift = (RectTransform)Find("m_rectAssistReadyGift").transform;
        yield return WaitFor(() => entry.ReadyAge % cycle > settings.ShakeSeconds, "这一周期晃完");
        Assert.That(gift.localScale.x, Is.EqualTo(1f).Within(1e-3f), "晃完停在原大小");
        float rest = gift.anchoredPosition.y, highest = rest, start = entry.ReadyAge;
        while (entry.ReadyAge < start + cycle)
        {
            yield return null;
            float phase = entry.ReadyAge % cycle;
            highest = Mathf.Max(highest, gift.anchoredPosition.y);
            if (phase > settings.ShakeSeconds)
                Assert.That(gift.anchoredPosition.y, Is.EqualTo(rest).Within(1e-3f), $"相位 {phase:0.00} 停在原处");
        }
        // 按帧取样，不一定正好取到最高点。
        Assert.That(highest - rest, Is.InRange(settings.ShakeRise * 0.6f, settings.ShakeRise + 1e-2f), "下一周期开头又晃一次");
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

    internal static string AssistCount() => Find("m_textAssistCount").GetComponent<Text>().text;
}
