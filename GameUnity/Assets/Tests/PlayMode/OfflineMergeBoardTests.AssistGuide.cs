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
        Assert.That(Exists("m_imgAssistHand"), Is.True, $"{name}：按钮上有手指");
        yield return CaptureTarget(target, $"{name}-popup");

        using var log = new FeedbackLog();
        using var record = AssistRecord.Begin(target, "guide");
        yield return ClickNode("m_btnAssistMain");
        record?.Mark("look");
        Assert.That(Exists("m_canvasGroupAssistPanel"), Is.False, $"{name}：弹窗关掉");
        Assert.That(Exists("m_btnAssistIdle"), Is.False, $"{name}：入口先藏起来");
        Assert.That(Exists("m_btnBag") || Exists("m_textGuideNote"), Is.False, $"{name}：底部收起");
        AssertSkipOnTop();
        // 教学按真实时间走，取图会拖慢：记下每张实际拍在第几秒，策划版照同样的时刻拍。
        float start = Time.unscaledTime - Time.unscaledDeltaTime;
        var ages = new System.Collections.Generic.List<string>();
        foreach (float shot in Shooting ? s_unlockShots : System.Array.Empty<float>())
        {
            yield return WaitFor(() => Time.unscaledTime - start >= shot, "取图时刻");
            ages.Add($"\"{shot:0.00}\":{Time.unscaledTime - start:0.000}");
            yield return CaptureTarget(target, $"{name}-{shot:0.00}");
        }
        if (Shooting)
            System.IO.File.WriteAllText($"{SCREENSHOT_DIRECTORY}/{name}.json", $"{{\"at\":{{{string.Join(",", ages)}}},\"cells\":[{string.Join(",", session.State.Cells)}]," +
                $"\"states\":[{string.Join(",", session.State.States.Select(item => (int)item))}],\"depot\":[{string.Join(",", session.State.RewardDepot)}]}}");
        yield return WaitSays(SAY_ENTRY, $"{name} 第一句");
        Assert.That(Exists("m_btnAssistIdle"), Is.True, $"{name}：入口出现");
        yield return CheckSaid(target, "1-entry", G.R(SAY_ENTRY), 1, Find("m_btnAssistIdle"));
        AssertMarks(hand: true, next: false);

        var before = session.State;
        foreach (string button in new[] { "m_btnShop", "m_btnStaminaAdd", "m_btnDay", "m_btnBoardGm", "m_btnAssistIdle" })
            Assert.That(TopmostAt(Find(button)), Is.EqualTo("m_btnAssistNext"), $"{name}：{button} 被挡住");
        yield return ClickNode("m_btnAssistNext");
        record?.Mark("order");
        yield return CheckSaid(target, "2-order", G.R(SAY_STAR), 1, OrderCards().First().gameObject);
        AssertMarks(hand: false, next: true);
        // 玩家最自然的点法：按在高亮的订单卡上。按着时画面不变，松手才换句。
        using (var touch = new VirtualTouch())
        {
            yield return touch.Press(1, ScreenCenter(Find(OrderCards().First().gameObject, "m_rectCard")));
            for (int i = 0; i < 5; i++)
            {
                yield return null;
                Assert.That(Exists("m_canvasGroupGuide") && Says(SAY_STAR), Is.True, $"{name}：按着订单卡时压暗、高亮和对话都在");
            }
            yield return touch.Release(1);
            yield return null;
        }
        record?.Mark("gift");
        yield return CheckSaid(target, "3-gift", G.R(SAY_GIFT), 1, Find("m_btnAssistIdle"));
        AssertMarks(hand: true, next: false);
        Assert.That(TopmostAt(Find("m_btnAssistIdle")), Is.EqualTo("m_btnAssistGift"), $"{name}：礼盒点得到");
        yield return ClickNode("m_btnAssistNext");
        Assert.That(Says(SAY_GIFT), Is.True, $"{name}：第三句点别处没有反应");
        Assert.That(session.State, Is.SameAs(before), $"{name}：教学期间没有提交指令");
        yield return ClickNode("m_btnAssistGift");
        record?.Mark("tap");
        yield return WaitFor(() => Exists("m_canvasGroupAssistPanel"), $"{name}：打开应援弹窗");
        Assert.That(Shown("m_textAssistTitle"), Is.EqualTo(G.R(51000820)), $"{name}：是平时的弹窗");
        Assert.That(log.AllSounds.Select(sound => sound.SoundId).Where(id => id is 1100207 or 1100057 or 1100061 or 1100209),
            Is.EqualTo(new[] { 1100207, 1100057, 1100061, 1100057, 1100209 }), $"{name}：五处声音");
        yield return CloseAssistPopup();
        yield return WaitForIdle();
        Assert.That(GiftGraphics(), Is.Empty, $"{name}：画面收起");
        Assert.That(Exists("m_btnBag"), Is.True, $"{name}：底部回来");

        void AssertMarks(bool hand, bool next)
        {
            Assert.That((Exists("m_imgGuideHand"), Exists("m_textGuideNext")), Is.EqualTo((hand, next)), $"{name}：手指和“▼”");
            AssertSkipOnTop();
        }

        void AssertSkipOnTop()
        {
            var skip = Find("m_btnAssistSkip");
            Assert.That(TopmostAt(skip), Is.EqualTo("m_btnAssistSkip"), $"{name}：“跳过”点得到");
            Assert.That(Contains(new Rect(0, 0, target.width, target.height),
                ScreenRect(skip, skip.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>().eventCamera)), Is.True, $"{name}：“跳过”在画面内");
        }
    }

    /// <summary>演出的真实画面：各订单卡的星标、礼盒入口和三处声音都在排定的时刻出现，前后差不超过两帧；离屏的卡照样出现星标。</summary>
    [UnityTest]
    public IEnumerator AssistGuideStarsLandOnTheCards()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (_, _) => Lands());
        }

        static IEnumerator Lands()
        {
            yield return OpenAssistGuide();
            using var log = new FeedbackLog();
            yield return ClickNode("m_btnAssistMain");
            float start = Time.time - Time.deltaTime, longest = Time.deltaTime;
            var times = GiftBoard().Assist.RevealTimes();
            var stars = OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x)
                .Select(card => Find(card.gameObject, "m_imgOrderAssistStar").GetComponent<CanvasRenderer>()).ToArray();
            Assert.That(stars.Length, Is.GreaterThan(1), "不止一张订单卡");
            var shown = new float[stars.Length];
            float entry = 0f;
            var sounds = new System.Collections.Generic.List<(int Id, float At)>();
            int heard = 0;
            while (!Says(SAY_ENTRY))
            {
                float at = Time.time - start;
                Assert.That(at, Is.LessThan(8f), "演出按时结束");
                longest = Mathf.Max(longest, Time.deltaTime);
                for (int i = 0; i < stars.Length; i++)
                {
                    bool visible = stars[i].GetAlpha() > 0.5f;
                    if (visible && shown[i] == 0f)
                        shown[i] = at;
                    Assert.That(visible, Is.EqualTo(shown[i] > 0f), $"第 {i} 张的星标出现后不再收起");
                }
                if (entry == 0f && Exists("m_btnAssistIdle"))
                    entry = at;
                for (; heard < log.AllSounds.Count; heard++)
                    sounds.Add((log.AllSounds[heard].SoundId, at));
                yield return null;
            }
            float slack = 2 * longest + 1e-3f;
            for (int i = 0; i < stars.Length; i++)
                Assert.That(shown[i], Is.EqualTo(times.FirstStar + i * times.StarInterval).Within(slack), $"第 {i} 张的星标");
            Assert.That(entry, Is.EqualTo(times.EntryShown).Within(slack), "入口");
            foreach (var (id, due) in new[] { (1100207, 0f), (1100057, times.StarSound), (1100061, times.GiftSound) })
                Assert.That(sounds.Single(sound => sound.Id == id).At, Is.EqualTo(due).Within(slack), $"声音 {id}");
            yield return ClickNode("m_btnAssistSkip");
            Assert.That(stars.All(star => star.GetAlpha() > 0.99f), Is.True, "跳过后星标都在");
        }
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
                    yield return WaitFor(() => PlayingSounds(1100057).Length > 0, "星星落下的声音在播", 1);
                    SimulatePause(true);
                    SimulatePause(false);
                    Assert.That(PlayingSounds(1100207, 1100057, 1100061, 1100209), Is.Empty, "声音停下");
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

    /// <summary>目录 <c>Library/DGame.AssistCapture</c> 存在时，按 1080×2400 录画面和声音（音乐关掉），并记下各次操作在第几秒，供与策划版并排；平时不录。</summary>
    private sealed class AssistRecord : System.IDisposable
    {
        private const string FOLDER = "Library/DGame.AssistCapture";
        private readonly System.Collections.Generic.List<string> m_marks = new();
        private readonly string m_folder;
        private readonly StarCapture m_capture;
        private readonly double m_start;
        private readonly bool m_music = GameModule.AudioModule.MusicEnable;

        /// <returns>不录时为空。</returns>
        public static AssistRecord Begin(RenderTexture target, string name) =>
            System.IO.Directory.Exists(FOLDER) && target.height == 2400 ? new AssistRecord(target, $"{FOLDER}/{name}") : null;

        private AssistRecord(RenderTexture target, string folder)
        {
            m_folder = folder;
            System.IO.Directory.CreateDirectory(folder);
            GameModule.AudioModule.MusicEnable = false;
            m_capture = Object.FindObjectOfType<AudioListener>().gameObject.AddComponent<StarCapture>();
            m_capture.Begin(target, folder);
            m_start = Time.realtimeSinceStartupAsDouble;
        }

        /// <param name="lastFrame">操作是上一帧做的（<see cref="ClickNode"/> 点完等了一帧），不是这一帧。</param>
        public void Mark(string name, bool lastFrame = true) =>
            m_marks.Add($"{name},{(Time.realtimeSinceStartupAsDouble - m_start - (lastFrame ? Time.unscaledDeltaTime : 0f)).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}");

        public void Dispose()
        {
            GameModule.AudioModule.MusicEnable = m_music;
            m_capture.Finish();
            System.IO.File.WriteAllLines($"{m_folder}/marks.csv", m_marks);
        }
    }

    // 点一个节点的中心：真的走射线，被挡住就点不到。
    internal static IEnumerator ClickNode(string node)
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
