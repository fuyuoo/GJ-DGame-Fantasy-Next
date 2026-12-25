using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>
/// 道具表现的样片（#583）：离线棋盘页摆成 <see cref="MergeToolSampleData"/> 的固定局面，不经道具规则，借一条 GM 指令的整段表现播双风和双磁铁。
/// <c>Library/DGame.ToolSample</c> 存在时按固定帧率逐帧录画面和声音，另跑一遍记帧耗；不存在时加速播完，只核对收尾。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string TOOL_SAMPLE_DIRECTORY = "Library/DGame.ToolSample";
    private const int TOOL_SAMPLE_FPS = 60;

    // 起播前后各留半秒静止画面，与策划版的录法相同。
    private const float TOOL_SAMPLE_PAUSE = 0.5f;

    /// <summary>播完后整段结束、整盘解锁，表现节点全部收起、没有残留粒子，中间棋盘停在最后一步。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleTwinWind() => Run(ToolSample("twin", MergeToolSampleData.Dryer, (show, run) =>
        show.PlayWind(MergeToolSampleData.TwinWind(), MergeToolSampleData.Dryer, ShowOn(run), run.Token)));

    /// <inheritdoc cref="ToolPlaySampleTwinWind"/>
    [UnityTest]
    public IEnumerator ToolPlaySampleTwinMagnet() => Run(ToolSample("double", MergeToolSampleData.Magnet, (show, run) =>
        show.PlayMagnet(MergeToolSampleData.TwinMagnet(), MergeToolSampleData.Magnet, MergeToolSampleData.Magnet, ShowOn(run), run.Token)));

    private static Action<int, int> ShowOn(IMergeStageRun run) => (cell, piece) =>
        run.Show(piece == 0 ? MergeStageCell.Empty(cell) : new MergeStageCell(cell, piece));

    private static IEnumerator ToolSample(string name, int tool, Func<MergeToolShow, IMergeStageRun, UniTask> play)
    {
        yield return LoadLogin();
        bool recording = Directory.Exists(TOOL_SAMPLE_DIRECTORY);
        var target = new RenderTexture(1080, 2400, 24) { name = $"tool-{name}" };
        var cameras = Camera.allCameras;
        var previous = s_sessionField.GetValue(null);
        string slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            foreach (var camera in cameras)
                camera.targetTexture = target;
            yield return null;
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, ToolSampleRules(production, tool));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();

            if (recording)
            {
                yield return MeasureToolSample(session, name, play);
                yield return RecordToolSample(session, target, Path.Combine(TOOL_SAMPLE_DIRECTORY, name), play);
            }
            else
            {
                Time.timeScale = 4;
                yield return PlayToolSample(session, play, null);
            }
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
            target.Release();
            Object.Destroy(target);
        }
    }

    /// <summary>正式规则，开局就是样片的棋盘，第 1 天的订单换成策划版取样那天的。</summary>
    private static MergeRules ToolSampleRules(MergeRules production, int tool)
    {
        var tables = ControlledTables(production, "tool-sample");
        tables.InitialCells = production.InitialBoard.Select((cell, index) =>
        {
            int piece = MergeToolSampleData.Board[index] < 0 ? tool : MergeToolSampleData.Board[index];
            return new MergeInitialCell(cell.Id, cell.X, cell.Y, piece, piece == 0 ? CellState.Empty : CellState.Normal, 0, cell.Rewards);
        }).ToArray();
        tables.Days = new[] { new MergeDay(1, production.Days[0].Rewards, production.Days[MergeToolSampleData.Day - 1].OrderIds) };
        return MergeRules.FromTables(tables);
    }

    /// <summary>给界面发一条受控的提交，逻辑棋盘不变，整段表现换成样片；<paramref name="onFrame"/> 每帧调用，表现结束后再停半秒才结束整段。</summary>
    private static IEnumerator PlayToolSample(IMergeBoardSession session, Func<MergeToolShow, IMergeStageRun, UniTask> play, Action onFrame)
    {
        var board = IntroBoard();
        bool ended = false;
        var stage = new ProbeStage(async run =>
        {
            run.Show(MergeStageCell.Empty(MergeToolSampleData.Target), MergeStageCell.Empty(MergeToolSampleData.Source));
            try
            {
                await play(board.ToolShow, run);
                await UniTask.Delay(TimeSpan.FromSeconds(TOOL_SAMPLE_PAUSE), cancellationToken: run.Token);
            }
            finally
            {
                ended = true;
            }
        });
        board.StageSource = _ => stage;
        // 中间棋盘只对这条指令涉及的格子有效：道具事件要到 #580 才有，先借“棋子处置”把每格都列上。
        var events = Enumerable.Range(0, session.State.Cells.Count)
            .Select(cell => new MergeEvent(MergeEventKind.PieceDisposed, cell, -1, session.State.Cells[cell], 0)).ToArray();
        GameEvent.Get<IMergeBoardEvent>().OnMergeBoardCommitted(session,
            new MergeCommitted(MergeCommand.GmStoreReward(session.Rules.Pieces.Keys.Min()), events, session.State));
        board.StageSource = _ => null;
        Assert.That(board.Idle, Is.False, "表现期间整盘锁定");
        float deadline = Time.time + 20;
        while (!ended && Time.time < deadline)
        {
            onFrame?.Invoke();
            yield return null;
        }
        Assert.That(ended, Is.True, "样片在期限内播完");
        yield return WaitForIdle();
    }

    // 不录像时的帧耗：先量静止棋盘，再量表现期间，差值就是表现的开销。
    private static IEnumerator MeasureToolSample(IMergeBoardSession session, string name, Func<MergeToolShow, IMergeStageRun, UniTask> play)
    {
        int vsync = QualitySettings.vSyncCount, rate = Application.targetFrameRate;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        try
        {
            // 第一次用到时创建节点、加载音频，不算进来。
            _ = IntroBoard().ToolShow;
            yield return new WaitForSecondsRealtime(1);
            var idle = new List<float>();
            for (float end = Time.realtimeSinceStartup + 2; Time.realtimeSinceStartup < end;)
            {
                yield return null;
                idle.Add(Time.unscaledDeltaTime * 1000);
            }
            var busy = new List<float>();
            int vertices = 0, particles = 0, batches = 0, idleBatches = Batches();
            yield return PlayToolSample(session, play, () =>
            {
                busy.Add(Time.unscaledDeltaTime * 1000);
                var load = IntroBoard().ToolShow.Load;
                vertices = Mathf.Max(vertices, load.Vertices);
                particles = Mathf.Max(particles, load.Particles);
                batches = Mathf.Max(batches, Batches());
            });
            idle.Sort();
            busy.Sort();
            string report = $"{name}: 静止 平均 {idle.Average():0.00} 95% {At(idle):0.00} ms；表现 平均 {busy.Average():0.00} 95% {At(busy):0.00} " +
                            $"最大 {busy[^1]:0.00} ms（{busy.Count} 帧）；顶点峰值 {vertices}；粒子峰值 {particles}；批次 静止 {idleBatches} 峰值 {batches}";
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
        Func<MergeToolShow, IMergeStageRun, UniTask> play)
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
            for (int i = 0; i < TOOL_SAMPLE_PAUSE * TOOL_SAMPLE_FPS; i++)
                yield return null;
            Debug.Log($"[ToolSample] 起播前已录 {number} 帧");
            File.WriteAllText(folder + ".start", number.ToString());
            yield return PlayToolSample(session, play, null);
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
