using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>
/// 道具表现的样片（#583、#585、#586）：离线棋盘页摆成 <see cref="MergeToolSampleData"/> 的固定局面，提交真实指令。
/// <c>Library/DGame.ToolSample</c> 存在时先记两遍帧耗（第一次打开棋盘、关掉重开后再一次），再按固定帧率逐帧录画面和声音；
/// 不存在时加速播完，只核对收尾。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string TOOL_SAMPLE_DIRECTORY = "Library/DGame.ToolSample";
    private const int TOOL_SAMPLE_FPS = 60;
    private const int MAGNET_FILLER = 301;

    // 起播前留半秒静止画面，播完后多录一段，看得到订单栏滑回最前后的反馈；与策划版的录法相同。
    private const float TOOL_SAMPLE_PAUSE = 0.5f, TOOL_SAMPLE_TAIL = 2.5f;

    /// <summary>
    /// 规则在样片局面上算出的卷入与产物就是策划版取样的那一份；播完后整盘解锁，表现节点全部收起、没有残留粒子，棋盘停在最终状态。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleTwinWind() => Run(ToolSample("twin", MergeToolSampleData.Dryer, MergeToolSampleData.Dryer,
        session => UseSampleStyler(session, MergeToolSampleData.TwinWind(),
            MergeCommand.UseStyler(MergeToolSampleData.Source, MergeToolSampleData.Target, MergeToolSampleData.Target))));

    /// <inheritdoc cref="ToolPlaySampleTwinWind"/>
    [UnityTest]
    public IEnumerator ToolPlaySampleWind() => Run(ToolSample("wind", MergeToolSampleData.Dryer, MergeToolSampleData.SinglePiece,
        session => UseSampleStyler(session, MergeToolSampleData.SingleWind(),
            MergeCommand.UseStyler(MergeToolSampleData.Source, MergeToolSampleData.SingleTarget))));

    /// <summary>同 <see cref="ToolPlaySampleTwinWind"/>，规则算出的各对与策划版取样一致。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleMagnet() => Run(ToolSample("single", MergeToolSampleData.Magnet, MergeToolSampleData.SinglePiece,
        session => UseSampleMagnet(session, MergeToolSampleData.SingleMagnet())));

    /// <inheritdoc cref="ToolPlaySampleMagnet"/>
    [UnityTest]
    public IEnumerator ToolPlaySampleTwinMagnet() => Run(ToolSample("double", MergeToolSampleData.Magnet, MergeToolSampleData.Magnet,
        session => UseSampleMagnet(session, MergeToolSampleData.TwinMagnet())));

    /// <inheritdoc cref="ToolPlaySampleMagnet"/>
    [UnityTest]
    public IEnumerator ToolPlaySampleStorm() => Run(ToolSample("storm", MergeToolSampleData.Magnet, MergeToolSampleData.Dryer,
        session => UseSampleMagnet(session, MergeToolSampleData.Storm())));

    /// <summary>极端局面：满盘同一种棋子，双磁铁第一轮三十对、连合多轮，量帧耗；整盘照样播完。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleTwinMagnetFullBoard() => Run(ToolSample("double-full", MergeToolSampleData.Magnet, MergeToolSampleData.Magnet,
        session => Assert.That(UseMagnetOnFullBoard(session).Rounds.Count, Is.GreaterThanOrEqualTo(4), "连合多轮"), MAGNET_FILLER));

    /// <summary>极端局面：满盘同一种棋子，磁力龙卷一轮合三十对，再把三十一件都卷起。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleStormFullBoard() => Run(ToolSample("storm-full", MergeToolSampleData.Magnet, MergeToolSampleData.Dryer,
        session => Assert.That(UseMagnetOnFullBoard(session).Wind.SweptCells.Count, Is.GreaterThanOrEqualTo(30), "剩下的几乎都卷起"), MAGNET_FILLER));

    private static MergeToolPlan UseMagnetOnFullBoard(IMergeBoardSession session)
    {
        var plan = MergeTools.PlanMagnet(session.Rules, session.State, MergeToolSampleData.Source, MergeToolSampleData.Target);
        Assert.That(plan.Rounds[0].Count, Is.EqualTo(30), "第一轮三十对");
        Submit(session, MergeCommand.UseMagnet(MergeToolSampleData.Source, MergeToolSampleData.Target), "用磁铁");
        return plan;
    }

    private static void UseSampleMagnet(IMergeBoardSession session, MergeToolMagnetPlan plan)
    {
        Submit(session, MergeCommand.UseMagnet(MergeToolSampleData.Source, plan.Target), "用磁铁");
        Assert.That(session.State.Cells, Is.EqualTo(MergeToolSampleData.Apply(plan)), "结果与策划版相同");
        Assert.That(session.State.RewardDepot, Is.Empty, "样片没有入仓");
    }

    private static void UseSampleStyler(IMergeBoardSession session, MergeToolWindPlan plan, MergeCommand command)
    {
        Submit(session, command, "用造型机");
        foreach (var item in plan.Items)
            Assert.That(session.State.Cells[item.Cell], Is.EqualTo(item.To), $"第 {item.Cell} 格的结果与策划版相同");
        Assert.That(session.State.RewardDepot, Is.Empty, "样片没有入仓");
    }

    /// <param name="source">放在 <see cref="MergeToolSampleData.Source"/> 格的棋子。</param>
    /// <param name="target">放在 <see cref="MergeToolSampleData.Target"/> 格的棋子。</param>
    /// <param name="use">用掉道具，表现随之起播。</param>
    /// <param name="fill">其余各格都放这种棋子，0 为样片的棋盘。</param>
    private static IEnumerator ToolSample(string name, int source, int target, Action<IMergeBoardSession> use, int fill = 0) =>
        ToolSample(name, production => ToolSampleRules(production, source, target, fill), use);

    /// <param name="rules">由正式规则换成样片局面的规则。</param>
    /// <param name="use">用掉道具，表现随之起播。</param>
    private static IEnumerator ToolSample(string name, Func<MergeRules, MergeRules> rules, Action<IMergeBoardSession> use)
    {
        yield return LoadLogin();
        if (!Directory.Exists(TOOL_SAMPLE_DIRECTORY))
        {
            yield return OnToolSampleBoard(name, rules, (session, _) => Quick(session));
            yield break;
        }
        foreach (string pass in new[] { "first", "again" })
            yield return OnToolSampleBoard(name, rules, (session, _) => MeasureToolSample(session, $"{name}-{pass}", use));
        yield return OnToolSampleBoard(name, rules, (session, screen) =>
            RecordToolSample(session, screen, Path.Combine(TOOL_SAMPLE_DIRECTORY, name), use));

        IEnumerator Quick(IMergeBoardSession session)
        {
            Time.timeScale = 4;
            yield return PlayToolSample(session, use, null);
        }
    }

    private static IEnumerator OnToolSampleBoard(string name, int source, int target, int fill,
        Func<IMergeBoardSession, RenderTexture, IEnumerator> steps) =>
        OnToolSampleBoard(name, production => ToolSampleRules(production, source, target, fill), steps);

    private static IEnumerator OnToolSampleBoard(string name, Func<MergeRules, MergeRules> rules,
        Func<IMergeBoardSession, RenderTexture, IEnumerator> steps)
    {
        var screen = new RenderTexture(1080, 2400, 24) { name = $"tool-{name}" };
        var cameras = Camera.allCameras;
        var previous = s_sessionField.GetValue(null);
        string slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            foreach (var camera in cameras)
                camera.targetTexture = screen;
            yield return null;
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules(production));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return steps(session, screen);
            var show = IntroBoard().ToolShow;
            Assert.That(show.Playing, Is.False, "播完后表现收起");
            Assert.That(show.Load.Particles, Is.Zero, "没有残留粒子");
            AssertBoard(session.State);
        }
        finally
        {
            Time.timeScale = 1;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            foreach (var camera in cameras.Where(camera => camera != null))
                camera.targetTexture = null;
            screen.Release();
            Object.Destroy(screen);
        }
    }

    /// <summary>开局就是样片的棋盘，道具规则和第 1 天的订单用策划版取样时的，其余照正式规则。</summary>
    private static MergeRules ToolSampleRules(MergeRules production, int source, int target, int fill = 0)
    {
        var tables = ControlledTables(production, "tool-sample");
        ArrangeCells(production, tables, index =>
        {
            int piece = index switch
            {
                MergeToolSampleData.Source => source,
                MergeToolSampleData.Target => target,
                _ => fill != 0 ? fill : MergeToolSampleData.Board[index]
            };
            return (piece, piece == 0 ? CellState.Empty : CellState.Normal);
        });
        ArrangeSampleDay(tables);
        return MergeRules.FromTables(tables);
    }

    /// <summary>道具规则和第 1 天的订单换成策划版取样时的，不随正式表调数变化。</summary>
    private static void ArrangeSampleDay(MergeRuleSources tables, MergeOrder[] orders = null)
    {
        tables.Tools = MergeToolSampleData.Tools;
        tables.Orders = orders ?? MergeToolSampleData.Orders;
        tables.Days = new[] { new MergeDay(1, new[] { new RewardEntry(RewardType.Diamond, 0, 1) }, tables.Orders.Select(order => order.Id).ToArray()) };
    }

    /// <summary>用掉道具并等整段播完；<paramref name="onFrame"/> 在表现期间每帧调用。</summary>
    private static IEnumerator PlayToolSample(IMergeBoardSession session, Action<IMergeBoardSession> use, Action onFrame)
    {
        var board = IntroBoard();
        use(session);
        Assert.That(board.Idle, Is.False, "表现期间整盘锁定");
        for (float deadline = Time.time + 20; !board.Idle && Time.time < deadline;)
        {
            onFrame?.Invoke();
            yield return null;
        }
        Assert.That(board.Idle, Is.True, "在期限内播完");
    }

    // 不录像时的帧耗：先量静止棋盘，再量表现期间，差值就是表现的开销。
    private static IEnumerator MeasureToolSample(IMergeBoardSession session, string name, Action<IMergeBoardSession> use)
    {
        int vsync = QualitySettings.vSyncCount, rate = Application.targetFrameRate;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        try
        {
            yield return new WaitForSecondsRealtime(1);
            var idle = new List<float>();
            for (float end = Time.realtimeSinceStartup + 2; Time.realtimeSinceStartup < end;)
            {
                yield return null;
                idle.Add(Time.unscaledDeltaTime * 1000);
            }
            var busy = new List<float>();
            int vertices = 0, particles = 0, batches = 0, idleBatches = Batches();
            yield return PlayToolSample(session, use, () =>
            {
                busy.Add(Time.unscaledDeltaTime * 1000);
                var load = IntroBoard().ToolShow.Load;
                vertices = Mathf.Max(vertices, load.Vertices);
                particles = Mathf.Max(particles, load.Particles);
                batches = Mathf.Max(batches, Batches());
            });
            // 第 0 帧还没起播，第 1 帧量到的是提交指令和起播那一帧。
            string slowest = string.Join("、", busy.Select((time, frame) => (time, frame)).OrderByDescending(item => item.time).Take(5)
                .Select(item => $"第 {item.frame} 帧 {item.time:0.00}"));
            idle.Sort();
            busy.Sort();
            string report = $"{name}: 静止 平均 {idle.Average():0.00} 95% {At(idle):0.00} ms；表现 平均 {busy.Average():0.00} 95% {At(busy):0.00} " +
                            $"最大 {busy[^1]:0.00} ms（{busy.Count} 帧）；顶点峰值 {vertices}；粒子峰值 {particles}；批次 静止 {idleBatches} 峰值 {batches}；" +
                            $"最慢 {slowest}";
            Debug.Log("[ToolSample] " + report);
            File.WriteAllText(Path.Combine(TOOL_SAMPLE_DIRECTORY, name + ".txt"), report);
        }
        finally
        {
            QualitySettings.vSyncCount = vsync;
            Application.targetFrameRate = rate;
        }

        static float At(List<float> sorted) => sorted[(int)(sorted.Count * 0.95f)];
#if UNITY_EDITOR
        static int Batches() => UnityEditor.UnityStats.batches;
#else
        static int Batches() => 0;
#endif
    }

    // 固定帧长逐帧录：画面存成编号的图，声音按同样的帧长离线混出，两者天然对齐。
    private static IEnumerator RecordToolSample(IMergeBoardSession session, RenderTexture target, string folder,
        Action<IMergeBoardSession> use)
    {
        Directory.CreateDirectory(folder);
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        var host = new GameObject("ToolSampleRecorder").AddComponent<ToolSampleRecorder>();
        using var sound = File.Create(folder + ".f32");
        int channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : 2, number = 0;
        Time.captureFramerate = TOOL_SAMPLE_FPS;
        AudioRenderer.Start();
        try
        {
            host.OnFrame = () =>
            {
                var old = RenderTexture.active;
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                RenderTexture.active = old;
                File.WriteAllBytes($"{folder}/{number++:D4}.jpg", pixels.EncodeToJPG(92));
                using var samples = new NativeArray<float>(AudioRenderer.GetSampleCountForCaptureFrame() * channels, Allocator.Temp);
                AudioRenderer.Render(samples);
                var bytes = samples.Reinterpret<byte>(sizeof(float)).ToArray();
                sound.Write(bytes, 0, bytes.Length);
            };
            yield return Still(TOOL_SAMPLE_PAUSE);
            Debug.Log($"[ToolSample] 起播前已录 {number} 帧");
            File.WriteAllText(folder + ".start", number.ToString());
            yield return PlayToolSample(session, use, null);
            yield return Still(TOOL_SAMPLE_TAIL);
            host.OnFrame = null;
            File.WriteAllText(folder + ".audio", $"{AudioSettings.outputSampleRate} {channels}");
        }
        finally
        {
            AudioRenderer.Stop();
            Time.captureFramerate = 0;
            Object.Destroy(host.gameObject);
            Object.Destroy(pixels);
        }

        static IEnumerator Still(float seconds)
        {
            for (int i = 0; i < seconds * TOOL_SAMPLE_FPS; i++)
                yield return null;
        }
    }

    private sealed class ToolSampleRecorder : MonoBehaviour
    {
        public Action OnFrame;

        private IEnumerator Start()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                OnFrame?.Invoke();
            }
        }
    }
}
