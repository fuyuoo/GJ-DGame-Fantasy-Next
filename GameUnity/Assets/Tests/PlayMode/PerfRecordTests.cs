using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DGame;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using UnityEngine.UI;
using static OfflineMergeBoardTests;
using Debug = UnityEngine.Debug;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

/// <summary>
/// 性能记录按钮的端到端（spec #530，票 #534）：从 GM 命令走到结果页，中途退出，量得准，自身开销。
/// 统计与步骤推进的规则由 GameClientTests 的 <c>PerfRecordCases</c> 验证。各段时长缩短，离线棋盘用独立存档槽。
/// </summary>
public sealed class PerfRecordTests
{
    private const int RESTING_FRAME_RATE = 97;

    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();

    private static PerfRecordTimings Short(double idle = 0.6, double popup = 5) => new()
    {
        Countdown = 0.3, Closed = 0.1, Open = 0.8, Idle = idle, Drag = 0.6, Operate = 0.6, Popup = popup, PopupTail = 0.1, Times = 3
    };

    /// <summary>走完全部步骤：结果页每项有数值或“不可用”；帧率、棋盘、没存盘的进度都还原，离线存档逐字节不变，没有播开场视频。</summary>
    [UnityTest]
    public IEnumerator PerfRecordRunsAllSegments() => Run(OnBoard(Short(), AllSegments));

    private static IEnumerator AllSegments(OfflineMergeBoardSession session, string slot)
    {
        session.Save();
        var saved = Files(slot);
        Assert.That(saved, Is.Not.Empty, "开始前已有离线存档");
        // 存盘后再走一步，不保存：记录结束后这一步还在。
        var merge = FirstMergeablePair(session);
        yield return Drag(merge.Source, merge.Target);
        yield return WaitForPresentation(session);
        var state = session.State;
        LoginSaveData.Get.OpeningVideoPlayed = 0;
        string records = Path.Combine(Application.persistentDataPath, "PerfRecord");
        var before = Files(records).Keys.ToArray();

        yield return OpenIntro();
        yield return CaptureSettled("perf-intro");
        yield return Click(Find("m_btnPerfStart"));
        Assert.That(Application.targetFrameRate, Is.EqualTo(PerfRecordRun.FRAME_RATE), "记录期间固定帧率");
        Assert.That(Exists(nameof(GmMergeBoardUI)), Is.False, "原棋盘已换下");
        yield return WaitFor(() => Exists("MergeCell0"), "临时棋盘已打开");
        foreach (string name in new[] { "m_btnSave", "m_btnClear", "m_btnBoardGm", "m_btnCloseBoard" })
            Assert.That(Exists(name), Is.False, name + "：临时棋盘没有存档、GM 和关闭入口");
        yield return Capture("perf-countdown");

        yield return WaitForPrompt(51000410, "静置");
        yield return Capture("perf-idle");
        yield return WaitForPrompt(51000413, "背包");
        yield return OpenAndClose("m_btnBag", "m_btnCloseBag", nameof(MergeBackpackUI), "perf-backpack");
        yield return WaitForPrompt(51000414, "商店");
        yield return OpenAndClose("m_btnShop", "m_btnCloseShop", nameof(MergeShopUI), "perf-shop");

        yield return WaitFor(() => Exists("m_rectResultPage"), "出结果页", 10);
        // 临时棋盘的节点到帧末才真正销毁。
        yield return null;
        AssertRestored(session);
        Assert.That(session.State, Is.SameAs(state), "没存盘的进度还在");
        AssertBoard(session.State);
        Assert.That(Files(slot), Is.EqualTo(saved), "离线存档逐字节不变");
        Assert.That(LoginSaveData.Get.OpeningVideoPlayed, Is.Zero, "没有改“已播放”标记");
        Assert.That(Exists(nameof(OpeningVideoUI)), Is.False, "没有播开场视频");
        Assert.That(Directory.Exists(Path.Combine(Application.temporaryCachePath, "PerfRecordBoard")), Is.False, "临时棋盘不写存档");

        var segments = Segments();
        Assert.That(segments, Has.Length.EqualTo(PerfRecordFlow.StepCount));
        for (int i = 0; i < segments.Length; i++)
        {
            Assert.That(segments[i], Does.StartWith(PerfRecordReport.StepName((PerfRecordStep)i) + "\n"), $"第 {i} 段的名字");
            Assert.That(Regex.Matches(segments[i], @"\d+\.\d (ms)").Count, Is.EqualTo(4), $"主线程三项与最长停顿都有数值：{segments[i]}");
            Assert.That(segments[i], Does.Match(@"\d+\.\d%"), "慢帧占比有数值");
        }
        Assert.That(Shown("m_textPerfDevice"), Is.EqualTo(G.R(51000419, SystemInfo.deviceModel, SystemInfo.operatingSystem)));
        Assert.That(Shown("m_textPerfDisplay"), Does.Contain($"{Screen.width}×{Screen.height}").And.Contain(Application.version));
        Assert.That(Shown("m_textPerfMemory"), Is.EqualTo(G.R(51000421, G.R(51000428))), "Editor 没有 Android 内存接口，显示不可用");
        Debug.Log("[PerfRecord] " + string.Join(" | ", segments).Replace("\n", " "));
        yield return CaptureSettled("perf-result");

        // 本机存了一份，内容与结果页相同；用例自己删掉。
        string file = Files(records).Keys.Except(before).Single();
        Assert.That(File.ReadAllText(file).Replace("\r\n", "\n"), Is.EqualTo(string.Join("\n",
            new[] { Shown("m_textPerfDevice"), Shown("m_textPerfDisplay"), Shown("m_textPerfMemory") }.Concat(segments)) + "\n"));
        File.Delete(file);
        yield return Click(Find("m_btnPerfBack"));
        Assert.That(Exists(nameof(PerfRecordUI)), Is.False, "返回棋盘");
        var next = FirstMergeablePair(session);
        yield return Drag(next.Source, next.Target);
        Assert.That(session.State, Is.Not.SameAs(state), "回到的棋盘可以继续玩");
    }

    /// <summary>中途点“停止记录”：没有结果，帧率、棋盘与存档还原；之后可以再开始。棋盘关着的那一刻停止也一样。</summary>
    [UnityTest]
    public IEnumerator PerfRecordStopRestoresTheBoard() => Run(OnBoard(Short(), StopRestores));

    private static IEnumerator StopRestores(OfflineMergeBoardSession session, string slot)
    {
        session.Save();
        var saved = Files(slot);
        foreach (int prompt in new[] { 51000408, 51000409, 51000410 })
        {
            yield return OpenIntro();
            yield return Click(Find("m_btnPerfStart"));
            yield return WaitForPrompt(prompt, $"文本 {prompt}");
            Assert.That(GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System), Is.False, "返回键不关闭记录");
            yield return Click(Find("m_btnPerfStop"));
            Assert.That(Exists(nameof(PerfRecordUI)), Is.False, "停止后窗口关闭，没有结果页");
            yield return ExpectTip(51000416, "停止记录");
            yield return WaitFor(() => Exists("MergeCell0"), "回到原棋盘");
            AssertRestored(session);
            Assert.That(Files(slot), Is.EqualTo(saved), "存档不变");
        }

        // 不经“停止记录”，窗口被别的流程直接关掉（如回登录页时关闭全部窗口）：帧率与取样同样还原。
        yield return OpenIntro();
        yield return Click(Find("m_btnPerfStart"));
        yield return WaitForPrompt(51000410, "静置");
        GameModule.UIModule.CloseWindow<PerfRecordUI>();
        Assert.That(Application.targetFrameRate, Is.EqualTo(RESTING_FRAME_RATE), "窗口被关掉时帧率也还原");
        Assert.That(PerfRecordFrameMarks.Target, Is.Null, "窗口被关掉时不再取样");
    }

    /// <summary>没有离线棋盘、在线棋盘开着（包括离线棋盘盖在它上面）时都不能开始，只提示。</summary>
    [UnityTest]
    public IEnumerator PerfRecordStartsOnlyOnTheOfflineBoard() => Run(OnBoard(Short(), OnlyOffline));

    private static IEnumerator OnlyOffline(OfflineMergeBoardSession session, string slot)
    {
        var ui = GameModule.UIModule;
        IEnumerator ExpectRefused(string where)
        {
            ClientGM.Instance.HandleClientGm("perf_record");
            Assert.That(ui.GetWindow<PerfRecordUI>(), Is.Null, where);
            yield return ExpectTip(51000417, where);
        }

        // 在线棋盘是同一页面的另一个窗口类；用离线会话打开它，不需要服务器。
        ui.ShowWindow<MergeBoardUI>(new OfflineMergeBoardSession(slot + "-online"));
        try
        {
            yield return ExpectRefused("在线与离线棋盘都开着");
            ui.CloseWindow<GmMergeBoardUI>();
            yield return ExpectRefused("只有在线棋盘");
        }
        finally
        {
            ui.CloseWindow<MergeBoardUI>();
        }
        yield return ExpectRefused("登录页");
    }

    /// <summary>出现指定文本的提示条，再关掉它。</summary>
    private static IEnumerator ExpectTip(int id, string where)
    {
        yield return WaitFor(() => Exists("m_textTipsContent") && Shown("m_textTipsContent") == G.R(id), $"{where}：提示 {id}");
        GameModule.UIModule.CloseWindow<TipsUI>();
        yield return null;
    }

    /// <summary>
    /// 静置段里人为停住主线程一段已知时长：结果页的最长停顿与它相差不超过一帧。
    /// 同时核对取不到的项：没打开过背包和商店的两段、读内存抛错，都显示“不可用”，其余照常。
    /// </summary>
    [UnityTest]
    public IEnumerator PerfRecordMeasuresAKnownStall() => Run(OnBoard(Short(idle: 2, popup: 0.3), KnownStall));

    private static IEnumerator KnownStall(OfflineMergeBoardSession session, string slot)
    {
        PerfRecordRun.MemoryReader = () => throw new MissingMethodException("内存接口被裁剪");
        string records = Path.Combine(Application.persistentDataPath, "PerfRecord");
        var before = Files(records).Keys.ToArray();
        yield return OpenIntro();
        yield return Click(Find("m_btnPerfStart"));
        yield return WaitForPrompt(51000410, "静置");
        // 停顿前几帧里最长的一帧，就是这台机器此刻的“一帧”。
        double frame = 1000.0 / PerfRecordRun.FRAME_RATE;
        for (int i = 0; i < 10; i++)
        {
            yield return null;
            frame = Math.Max(frame, Time.unscaledDeltaTime * 1000);
        }
        var watch = Stopwatch.StartNew();
        System.Threading.Thread.Sleep(400);
        double stall = watch.Elapsed.TotalMilliseconds;
        yield return null;
        // 引擎自己量的、含停顿的那一帧；机器忙时它会比停顿长不止一帧，所以拿它对照。
        double engine = Time.unscaledDeltaTime * 1000;
        yield return WaitFor(() => Exists("m_rectResultPage"), "出结果页", 20);
        AssertRestored(session);
        foreach (string file in Files(records).Keys.Except(before))
            File.Delete(file);

        var segments = Segments();
        string idle = segments[(int)PerfRecordStep.Idle];
        double longest = double.Parse(Regex.Matches(idle, @"(\d+\.\d) ms").Last().Groups[1].Value, CultureInfo.InvariantCulture);
        Debug.Log($"[PerfRecord] 停顿 {stall:0.0} ms，一帧 {frame:0.0} ms，引擎 {engine:0.0} ms，量到 {longest:0.0} ms");
        Assert.That(longest, Is.GreaterThanOrEqualTo(stall - 0.1), "最长停顿包含人为停顿");
        Assert.That(longest, Is.EqualTo(engine).Within(frame), "最长停顿与引擎量到的那一帧相差不超过一帧");
        string none = G.R(51000428);
        foreach (var step in new[] { PerfRecordStep.Backpack, PerfRecordStep.Shop })
            Assert.That(Regex.Matches(segments[(int)step], Regex.Escape(none)).Count, Is.EqualTo(5), $"{step} 没打开过，五项都不可用");
        Assert.That(Shown("m_textPerfMemory"), Is.EqualTo(G.R(51000421, none)), "读内存抛错只影响这一项");
    }

    /// <summary>主线程耗时包含画布重建：棋盘根画布上的图形每帧全部重建时，数值明显高于静置。</summary>
    [UnityTest]
    public IEnumerator PerfRecordMainThreadIncludesCanvasRebuild() => Run(OnBoard(Short(), CanvasRebuild));

    private static IEnumerator CanvasRebuild(OfflineMergeBoardSession session, string slot)
    {
        yield return WaitForPresentation(session);
        var board = Find(nameof(GmMergeBoardUI));
        var root = board.GetComponent<Canvas>();
        var graphics = board.GetComponentsInChildren<Graphic>().Where(graphic => graphic.canvas == root).ToArray();
        Assert.That(graphics, Is.Not.Empty);
        PerfRecordFrameMarks.Install();
        try
        {
            var idle = new PerfRecordSeries();
            var rebuilt = new PerfRecordSeries();
            // 交替取样，机器负载变化对两边影响相同。
            for (int round = 0; round < 4; round++)
            {
                foreach (var series in new[] { idle, rebuilt })
                {
                    for (int frame = 0; frame < 30; frame++)
                    {
                        if (series == rebuilt)
                            foreach (var graphic in graphics)
                                graphic.SetVerticesDirty();
                        // 协程在本帧 Update 之后执行，打点在同一帧的画布阶段。
                        PerfRecordFrameMarks.Target = series;
                        yield return null;
                    }
                }
            }
            PerfRecordFrameMarks.Target = null;
            double before = idle.Stats(PerfRecordRun.SLOW_MILLISECONDS).MainP95.Value;
            double after = rebuilt.Stats(PerfRecordRun.SLOW_MILLISECONDS).MainP95.Value;
            Debug.Log($"[PerfRecord] 根画布 {graphics.Length} 个图形，主线程 95 分位：静置 {before:0.00} ms，每帧重建 {after:0.00} ms");
            Assert.That(after, Is.GreaterThan(before * 1.3), "每帧重建根画布时主线程耗时明显上升");
        }
        finally
        {
            PerfRecordFrameMarks.Uninstall();
        }
    }

    /// <summary>记录本身的开销：每帧推进加两个打点平均不超过 0.2 毫秒，不分配内存。提示条每秒换一次字，不算每帧。</summary>
    [UnityTest]
    public IEnumerator PerfRecordItselfIsCheapAndAllocationFree() => Run(OnBoard(Short(idle: 30), Cheap));

    private static IEnumerator Cheap(OfflineMergeBoardSession session, string slot)
    {
        var run = new PerfRecordRun(session, _ => { }, _ => { });
        try
        {
            yield return WaitFor(() => run.Flow.Step == PerfRecordStep.Idle && !run.Flow.CountingDown, "静置段开始记录", 20);
            void Frame()
            {
                PerfRecordFrameMarks.OnFrameBegin();
                run.Tick();
                PerfRecordFrameMarks.OnCanvasEnd();
            }
            Frame();
            const int frames = 1000;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++)
                Frame();
            double cost = watch.Elapsed.TotalMilliseconds / frames;
            Debug.Log($"[PerfRecord] 记录每帧新增 {cost:0.0000} ms");
            Assert.That(cost, Is.LessThan(0.2));
            TestDelegate frame = Frame;
            Assert.That(frame, Is.Not.AllocatingGCMemory());
        }
        finally
        {
            run.Stop();
        }
        yield return null;
        AssertRestored(session);
    }

    /// <summary>
    /// 三档屏幕、中英文：结果页在长机型名和全部“不可用”时一屏放得下，文字不截断、不压到返回按钮；
    /// 提示条放得下最长的提示，不盖住背包、商店的入口和关闭按钮。
    /// </summary>
    [UnityTest]
    public IEnumerator PerfRecordFitsEveryScreen() => Run(FitsEveryScreen());

    private static IEnumerator FitsEveryScreen()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var size in s_boardScreens)
            {
                var target = new RenderTexture(size.x, size.y, 24) { name = $"perf-{size.x}x{size.y}" };
                var cameras = Camera.allCameras;
                try
                {
                    foreach (var camera in cameras)
                        camera.targetTexture = target;
                    yield return null;
                    foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
                    {
                        GameModule.LocalizationModule.SetLanguage(locale);
                        yield return OnBoard(Short(idle: 30), (session, _) => Fits(session, target, $"{target.name}-{locale}"));
                    }
                }
                finally
                {
                    foreach (var camera in cameras.Where(camera => camera != null))
                        camera.targetTexture = null;
                    target.Release();
                    Object.Destroy(target);
                }
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    private static IEnumerator Fits(OfflineMergeBoardSession session, RenderTexture target, string name)
    {
        yield return OpenIntro();
        yield return CaptureTarget(target, name + "-intro");
        yield return Click(Find("m_btnPerfStart"));
        yield return WaitForPrompt(51000410, "静置");
        var prompt = Find("m_rectPrompt");
        var camera = prompt.GetComponentInParent<GraphicRaycaster>().eventCamera;
        foreach (string text in new[]
                 {
                     G.R(51000408, 7, 7, PerfRecordReport.StepName(PerfRecordStep.Reopen), 3), G.R(51000409, 3, 3, 5),
                     G.R(51000412, 60), G.R(51000413, 3, 3, 30), G.R(51000414, 3, 3, 30)
                 })
        {
            var label = Find("m_textPerfPrompt").GetComponent<Text>();
            label.text = text;
            Canvas.ForceUpdateCanvases();
            Assert.That(label.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(text.Length), $"{name} 提示完整：{text}");
        }
        void AssertClear(string node) => Assert.That(ScreenRect(prompt, camera).Overlaps(ScreenRect(Find(node), camera)), Is.False,
            $"{name}：提示条不盖住 {node}");
        AssertClear("m_btnBag");
        AssertClear("m_btnShop");
        yield return CaptureTarget(target, name + "-prompt");
        yield return Click(Find("m_btnBag"));
        yield return WaitFor(() => Exists("m_btnCloseBag"), "打开背包");
        yield return CaptureTarget(target, name + "-prompt-bag");
        AssertClear("m_btnCloseBag");
        yield return Click(Find("m_btnCloseBag"));
        yield return Click(Find("m_btnShop"));
        yield return WaitFor(() => Exists("m_btnCloseShop"), "打开商店");
        yield return CaptureTarget(target, name + "-prompt-shop");
        AssertClear("m_btnCloseShop");
        yield return Click(Find("m_btnCloseShop"));
        yield return Click(Find("m_btnPerfStop"));
        yield return ExpectTip(51000416, "停止记录");

        yield return OpenIntro();
        var window = (PerfRecordUI)GameModule.UIModule.GetWindow<PerfRecordUI>();
        var wide = new PerfRecordStats(1234.5, 2345.6, 12345.6, 100, 12345.6);
        foreach (var (label, stats) in new[] { ("wide", wide), ("none", default(PerfRecordStats)) })
        {
            window.ShowResult(new PerfRecordReport(Enumerable.Repeat(stats, PerfRecordFlow.StepCount).ToArray(),
                PerfRecordRun.SLOW_MILLISECONDS, () => throw new MissingMethodException("内存接口被裁剪")));
            Find("m_textPerfDevice").GetComponent<Text>().text = G.R(51000419, "Xiaomi Redmi Note 13 Pro+ 5G Global Limited Edition 23090RA98G",
                "Android OS 14 / API-34 (UP1A.230905.011/V816.0.12.0.UNOCNXM)");
            yield return CaptureTarget(target, $"{name}-result-{label}");
            var back = ScreenRect(Find("m_btnPerfBack"), camera);
            var page = ScreenRect(Find("m_rectResultPage"), camera);
            Assert.That(page.yMin >= 0 && page.yMax <= target.height, Is.True, $"{name}：结果页在画面内");
            foreach (var text in Find("m_rectResultPage").GetComponentsInChildren<Text>())
            {
                if (text.name == "m_textPerfBack")
                    continue;
                Assert.That(text.preferredHeight, Is.LessThanOrEqualTo(text.rectTransform.rect.height + 0.5f), $"{name}：{text.text} 不截断");
                Assert.That(ScreenRect(text.gameObject, camera).yMin, Is.GreaterThan(back.yMax), $"{name}：{text.text} 在返回按钮之上");
            }
        }
        yield return Click(Find("m_btnPerfBack"));
    }

    private static IEnumerator OpenIntro()
    {
        ClientGM.Instance.HandleClientGm("perf_record");
        yield return WaitFor(() => Exists("m_btnPerfStart"), "开始前的说明");
    }

    private static IEnumerator OpenAndClose(string open, string close, string window, string shot)
    {
        for (int i = 0; i < 3; i++)
        {
            yield return Click(Find(open));
            yield return WaitFor(() => Exists(window) && Exists(close), $"打开 {window}");
            if (i == 0)
                yield return Capture(shot);
            yield return Click(Find(close));
            yield return WaitFor(() => !Exists(window), $"关闭 {window}");
        }
    }

    private static string[] Segments() => Find("m_vlayPerfSegments").GetComponentsInChildren<Text>().Select(text => text.text).ToArray();

    /// <summary>等提示条换成某条文字：取文本里第一个占位之前的部分比较。</summary>
    private static IEnumerator WaitForPrompt(int id, string expected)
    {
        var slots = Enumerable.Repeat<object>("§", TbTextConfig.GetOrDefault(id).ArgNum).ToArray();
        string head = Regex.Split(G.R(id, slots), "§")[0];
        yield return WaitFor(() => Exists("m_textPerfPrompt") && Shown("m_textPerfPrompt").StartsWith(head), $"提示：{expected}", 20);
    }

    private static void AssertRestored(OfflineMergeBoardSession session)
    {
        Assert.That(Application.targetFrameRate, Is.EqualTo(RESTING_FRAME_RATE), "帧率上限还原");
        Assert.That(PerfRecordFrameMarks.Target, Is.Null, "不再取样");
        Assert.That(GameModule.UIModule.GetWindow<PerfRecordBoardUI>(), Is.Null, "临时棋盘已关闭");
        Assert.That(GameModule.UIModule.GetWindow<GmMergeBoardUI>()?.UserData, Is.SameAs(session), "回到原来的离线棋盘会话");
    }

    private static Dictionary<string, string> Files(string directory) => Directory.Exists(directory)
        ? Directory.GetFiles(directory, "*", SearchOption.AllDirectories).ToDictionary(path => path, path => Convert.ToBase64String(File.ReadAllBytes(path)))
        : new Dictionary<string, string>();

    /// <summary>用独立存档槽打开离线棋盘跑用例，帧率上限先换成一个特别的值以便核对还原；结束时关窗并还原单例、标记与时长。</summary>
    private static IEnumerator OnBoard(PerfRecordTimings timings, Func<OfflineMergeBoardSession, string, IEnumerator> steps)
    {
        yield return LoadLogin();
        string slot = Path.Combine(Application.temporaryCachePath, $"perf-{Guid.NewGuid():N}");
        var previous = s_sessionField.GetValue(null);
        var formal = PerfRecordRun.Timings;
        var memory = PerfRecordRun.MemoryReader;
        var save = LoginSaveData.Get;
        int marker = save.OpeningVideoPlayed;
        int rate = Application.targetFrameRate;
        try
        {
            var session = new OfflineMergeBoardSession(slot);
            s_sessionField.SetValue(null, session);
            PerfRecordRun.Timings = timings;
            Application.targetFrameRate = RESTING_FRAME_RATE;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session, slot);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<PerfRecordUI>();
            GameModule.UIModule.CloseWindow<PerfRecordBoardUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            PerfRecordRun.Timings = formal;
            PerfRecordRun.MemoryReader = memory;
            Application.targetFrameRate = rate;
            save.OpeningVideoPlayed = marker;
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }
}
