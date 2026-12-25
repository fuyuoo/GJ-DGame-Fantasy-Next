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
/// 应援礼盒入口与订单星标的画面（spec #588，票 #591），三档屏幕各开一局 GM 离线棋盘。显示什么、点了做什么由 GameClientTests 的 AssistCases 验证，
/// 这里只看位置与遮挡、星星飞行、待领提醒和真实点击。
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

    private static IEnumerator AssistScreen(RenderTexture target, ForwardStop stop, Func<IMergeBoardSession, RenderTexture, IEnumerator> steps)
    {
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"assist-{Guid.NewGuid():N}");
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, null);
            FastForwardTo(session, session.Rules.Assist.UnlockDay, stop);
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
        // 气泡和领取按钮都已收起，再点同一处不会再提交。
        Assert.That(Exists("m_btnAssistReady") || Exists("m_btnAssistNotice"), Is.False, "领取后不再待领");
        Assert.That(AssistCount(), Is.EqualTo($"0/{rules.Assist.LaterTarget}"), "领取后换成后续目标");
        ScreenPointer.Press(ScreenCenter(Find("m_btnAssistIdle")), Find("m_btnAssistIdle")).Release();
        Assert.That(session.State.AssistBoxes, Is.EqualTo(1), "再点不会多领");
        yield return WaitFor(() => TipText() == G.R(TEXT_ASSIST_NEED, rules.Assist.LaterTarget), "没满时提示还差几单", 3);
        yield return CaptureTarget(target, $"{name}-tip");
        yield return WaitForIdle();
        AssertBoard(session.State);

        // GM 按钮挪开后照样能点。
        yield return Click(Find("m_btnBoardGm"));
        yield return WaitFor(() => GameModule.UIModule.GetWindow<GMPanel>() != null, "GM 按钮打开面板");
        GameModule.UIModule.CloseWindow<GMPanel>();
    }

    private const int TEXT_ASSIST_NEED = 51000822;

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
