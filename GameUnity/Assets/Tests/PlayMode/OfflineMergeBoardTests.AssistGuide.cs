using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 应援教学在真实棋盘页上的画面与点击（spec #615，票 #620）：解锁弹窗、演出、三句话、遮挡和收尾。
/// 出现条件、点击延迟、不提交指令和打断由 GameClientTests 的 AssistGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int SAY_ENTRY = 51000896, SAY_STAR = 51000898, SAY_GIFT = 51000900;
    // 取图的时刻（点“看看吧”后的秒数），与策划版并排。
    private static readonly float[] s_unlockShots = { 0.1f, 0.3f, 0.6f, 1.1f, 1.3f, 1.6f, 2f, 2.3f, 2.6f, 3.2f, 3.5f, 3.8f, 4f };

    /// <summary>
    /// 三档屏幕：弹窗 → 演出（星标逐张出现，结尾入口出现）→ 三句话，对话不出屏、不盖高亮，教学期间底部收起、点不到别的按钮；
    /// 第三句点礼盒后打开应援弹窗，关掉后棋盘能操作、没有残留。三档各约 7 秒，都是演出的真实时间，单条超过 20 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistGuideRunsOnEveryScreen() => Run(AssistOnEveryScreen("assist-guide", ForwardStop.DayStart, AssistGuideSteps));

    /// <summary>重看教学：棋盘下一帧弹出解锁弹窗，画面备好后点“看看吧”。</summary>
    private static IEnumerator OpenAssistGuide()
    {
        GuideOn();
        GiftBoard().ReplayGuide();
        yield return WaitFor(() => Exists("m_canvasGroupAssistPanel"), "解锁弹窗", 5);
        yield return WaitFor(() => GiftBoard().AssistGift is { Prepared: true }, "演出画面备好");
    }

    private static IEnumerator AssistGuideSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        yield return OpenAssistGuide();
        yield return new WaitForSecondsRealtime(0.4f);
        Assert.That(Shown("m_textAssistTitle"), Is.EqualTo(G.R(51000890)), $"{name}：标题");
        Assert.That(Shown("m_textAssistMain"), Is.EqualTo(G.R(51000892)), $"{name}：按钮");
        yield return CaptureTarget(target, $"{name}-popup");

        using var log = new FeedbackLog();
        yield return ClickNode("m_btnAssistMain");
        Assert.That(Exists("m_canvasGroupAssistPanel"), Is.False, $"{name}：弹窗关掉");
        Assert.That(Exists("m_btnAssistIdle"), Is.False, $"{name}：入口先藏起来");
        Assert.That(Exists("m_btnBag") || Exists("m_textGuideNote"), Is.False, $"{name}：底部收起");
        float start = Time.unscaledTime;
        foreach (float shot in Shooting ? s_unlockShots : System.Array.Empty<float>())
        {
            yield return WaitFor(() => Time.unscaledTime - start >= shot, "取图时刻");
            yield return CaptureTarget(target, $"{name}-{shot:0.00}");
        }
        yield return WaitSays(SAY_ENTRY, $"{name} 第一句");
        Assert.That(Exists("m_btnAssistIdle"), Is.True, $"{name}：入口出现");
        yield return CheckSaid(target, "1-entry", G.R(SAY_ENTRY), 1, Find("m_btnAssistIdle"));

        var before = session.State;
        foreach (string button in new[] { "m_btnShop", "m_btnStaminaAdd", "m_btnDay", "m_btnBoardGm" })
            Assert.That(TopmostAt(Find(button)), Is.Not.EqualTo(button), $"{name}：{button} 被挡住");
        yield return ClickNode("m_btnAssistNext");
        yield return CheckSaid(target, "2-order", G.R(SAY_STAR), 1, OrderCards().First().gameObject);
        yield return ClickNode("m_btnAssistNext");
        yield return CheckSaid(target, "3-gift", G.R(SAY_GIFT), 1, Find("m_btnAssistIdle"));
        yield return ClickNode("m_btnAssistNext");
        Assert.That(Says(SAY_GIFT), Is.True, $"{name}：第三句点别处没有反应");
        Assert.That(session.State, Is.SameAs(before), $"{name}：教学期间没有提交指令");
        yield return ClickNode("m_btnAssistGift");
        yield return WaitFor(() => Exists("m_canvasGroupAssistPanel"), $"{name}：打开应援弹窗");
        Assert.That(Shown("m_textAssistTitle"), Is.EqualTo(G.R(51000820)), $"{name}：是平时的弹窗");
        Assert.That(log.AllSounds.Select(sound => sound.SoundId).Where(id => id is 1100207 or 1100057 or 1100061 or 1100209),
            Is.EqualTo(new[] { 1100207, 1100057, 1100061, 1100057, 1100209 }), $"{name}：五处声音");
        yield return CloseAssistPopup();
        yield return WaitForIdle();
        Assert.That(GiftGraphics(), Is.Empty, $"{name}：画面收起");
        Assert.That(Exists("m_btnBag"), Is.True, $"{name}：底部回来");
    }

    /// <summary>演出中跳过、返回键跳过、切后台：画面和声音收起，入口、星标和底部回来；跳过后不再弹，切后台后从弹窗重来。</summary>
    [UnityTest]
    public IEnumerator AssistGuideLeavesNothingBehind()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (_, _) => Leaves());
        }

        static IEnumerator Leaves()
        {
            foreach (string way in new[] { "跳过", "返回键", "切后台" })
            {
                yield return OpenAssistGuide();
                yield return ClickNode("m_btnAssistMain");
                yield return new WaitForSecondsRealtime(1.5f);
                if (way == "跳过")
                    yield return ClickNode("m_btnAssistSkip");
                else if (way == "返回键")
                {
                    GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System);
                    Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>(), Is.Not.Null, "返回键没有关掉棋盘");
                }
                else
                {
                    SimulatePause(true);
                    SimulatePause(false);
                    Assert.That(GiftSounds(), Is.Empty, "声音停下");
                }
                Assert.That(GiftGraphics(), Is.Empty, $"{way}：画面当场收起");
                Assert.That(Exists("m_btnAssistIdle") && Exists("m_btnBag"), Is.True, $"{way}：入口和底部回来");
                yield return new WaitForSecondsRealtime(0.5f);
                Assert.That(Exists("m_canvasGroupAssistPanel"), Is.EqualTo(way == "切后台"), $"{way}：切后台后从弹窗重来，其余不再弹");
                yield return CloseAssistPopup();
                yield return WaitForIdle();
            }
        }
    }

    // 点一个节点的中心：真的走射线，被挡住就点不到。
    private static IEnumerator ClickNode(string node)
    {
        yield return new WaitForSecondsRealtime(TbBoardGuideConfig.Instance.Data.AssistTapDelaySeconds + 0.1f);
        var button = Find(node);
        ScreenPointer.Press(ScreenCenter(button), button).Release();
        yield return null;
    }

    // 节点中心最上面接到点击的东西。
    private static string TopmostAt(GameObject node)
    {
        var data = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { position = ScreenCenter(node) };
        var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
        UnityEngine.EventSystems.EventSystem.current.RaycastAll(data, hits);
        return hits.Count == 0 ? null : hits[0].gameObject.name;
    }
}
