using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>
/// 开场视频到棋盘的转场取证（spec #481 V6，票 #486）：截图目录存在时，从窗口开始淡出到关闭用 <see cref="OfflineMergeBoardTests.CaptureSequence"/>
/// 连拍无损图，再算每帧平均亮度；另在淡出开始前与关闭后各取一张，与直接进入的首帧由 <c>compare_shots.py diff</c> 比较。
/// 断言本身只有结构：窗口最终关闭、棋盘各节点回到终值。
/// </summary>
public sealed partial class OpeningVideoTests
{
    /// <summary>无黑帧与白闪：每帧平均亮度的下限与上限。</summary>
    private const float MIN_BRIGHTNESS = 20f, MAX_BRIGHTNESS = 235f;

    /// <summary>转场连拍：从淡出开始取多久，以及取帧的目标间隔（秒）。</summary>
    private const float SEAM_SECONDS = 1.1f, SEAM_STEP = 0.05f;

    /// <summary>
    /// 受控棋盘（不含发射器与满级棋子）先以“已播放”直接进入取首帧，再用 GM 命令 opening_video_reset 重置，播放视频并拨到片尾：
    /// 窗口开始淡出后连拍到窗口关闭；有截图目录时写出 <c>seam-frames.txt</c> 并断言每帧亮度。
    /// </summary>
    [UnityTest]
    public IEnumerator OpeningVideoSeamFramesHaveNoBlackOrWhiteFlash() => Run(SeamFramesSteps());

    private static IEnumerator SeamFramesSteps()
    {
        yield return LoadLogin();
        var save = LoginSaveData.Get;
        int marker = save.OpeningVideoPlayed;
        var audio = GameModule.AudioModule;
        float volume = audio.MusicVolume;
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var frames = new List<(string Name, float Time)>();
        // 相机临时画到 1080×2400 的纹理，不改 Game 视图分辨率；取图都存这张纹理。
        var target = new RenderTexture(1080, 2400, 24) { name = "opening-seam-1080x2400" };
        var cameras = Camera.allCameras;
        try
        {
            foreach (var camera in cameras)
                camera.targetTexture = target;
            yield return null;
            var session = ShotsSession(slot, "seam-shots");
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var board = IntroBoard();
            yield return WaitForPlacement();
            var rest = IntroPose(board, session.State);
            save.OpeningVideoPlayed = 1;
            yield return CaptureSettled("seam-direct", target: target);

            ClientGM.Instance.HandleClientGm("opening_video_reset");
            Assert.That(OpeningVideo.Played, Is.False, "GM 命令重置了开场视频");
            Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True, "重置后进入棋盘播视频");
            yield return WaitFor(Playing, "开场视频出画面并开始播放", 20);
            var player = Player();
            player.time = player.length - 1.0;
            yield return WaitFor(() => player.time >= player.length - 0.6, "视频走到片尾前", 5);
            yield return CaptureTarget(target, "seam-before");

            // 从淡出开始，按真实时间每 0.05 秒在内存里取一帧（写盘会拖慢帧率、让补间失真），关窗后再写成 PNG。
            yield return WaitFor(Fading, "视频播完后窗口开始淡出", 10);
            var shots = new List<(float Time, Texture2D Image)>();
            float begin = Time.realtimeSinceStartup;
            float next = 0f;
            while (Time.realtimeSinceStartup - begin < SEAM_SECONDS)
            {
                yield return new WaitForEndOfFrame();
                float now = Time.realtimeSinceStartup - begin;
                if (now < next)
                    continue;
                shots.Add((now, ReadTarget(target)));
                next = (Mathf.Floor(now / SEAM_STEP) + 1) * SEAM_STEP;
            }
            Assert.That(Present(), Is.False, "窗口关闭");
            Assert.That(shots, Is.Not.Empty, "连拍到了帧");
            for (int i = 0; i < shots.Count; i++)
            {
                string name = $"seam-{i + 1:00}";
                if (Shooting)
                    File.WriteAllBytes($"{SCREENSHOT_DIRECTORY}/{name}.png", shots[i].Image.EncodeToPNG());
                frames.Add((name, shots[i].Time));
                UnityEngine.Object.Destroy(shots[i].Image);
            }

            yield return WaitForPlacement();
            AssertSettledWithinRounding(board, session.State, rest);
            yield return CaptureSettled("seam-closed", target: target);
            if (Shooting)
                ReportSeamFrames(frames);
        }
        finally
        {
            foreach (var camera in cameras.Where(camera => camera != null))
                camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            GameModule.UIModule.CloseWindow<OpeningVideoUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            audio.MusicVolume = volume;
            save.OpeningVideoPlayed = marker;
        }
    }

    /// <summary>
    /// 同 <see cref="AssertBoardSettled"/>，位置容许 1e-3 个画布单位：固定分辨率纹理下 <c>anchoredPosition</c> 写入再读回会差约 1e-5，
    /// 与入场无关，也远小于一个像素。
    /// </summary>
    private static void AssertSettledWithinRounding(MergeBoardUI board, IMergeQuery state, (string Name, Vector3 Scale, Vector2 Position)[] rest)
    {
        Assert.That(board.Intro.State, Is.EqualTo(MergeBoardIntro.Phase.Off), "转场结束后：入场部件未启用");
        Assert.That(board.Idle, Is.True, "转场结束后：棋盘页空闲");
        var now = IntroPose(board, state);
        Assert.That(now.Select(node => node.Name), Is.EqualTo(rest.Select(node => node.Name)));
        for (int i = 0; i < rest.Length; i++)
        {
            Assert.That(now[i].Scale, Is.EqualTo(rest[i].Scale), $"转场结束后：{rest[i].Name} 的缩放是终值");
            Assert.That(Vector2.Distance(now[i].Position, rest[i].Position), Is.LessThan(1e-3f), $"转场结束后：{rest[i].Name} 的位置是终值");
        }
    }

    /// <summary>写出帧数、帧间隔与每帧平均亮度，并断言亮度在 <see cref="MIN_BRIGHTNESS"/> 与 <see cref="MAX_BRIGHTNESS"/> 之间。</summary>
    private static void ReportSeamFrames(List<(string Name, float Time)> frames)
    {
        var lines = new List<string>();
        var dark = new List<string>();
        for (int i = 0; i < frames.Count; i++)
        {
            var image = new Texture2D(2, 2);
            image.LoadImage(File.ReadAllBytes($"{SCREENSHOT_DIRECTORY}/{frames[i].Name}.png"));
            float brightness = AverageBrightness(image);
            UnityEngine.Object.Destroy(image);
            float gap = i == 0 ? 0 : frames[i].Time - frames[i - 1].Time;
            lines.Add($"{frames[i].Name} t={frames[i].Time:0.000}s gap={gap:0.000}s brightness={brightness:0.0}");
            if (brightness < MIN_BRIGHTNESS || brightness > MAX_BRIGHTNESS)
                dark.Add(lines[^1]);
        }
        lines.Add($"frames={frames.Count} maxGap={Enumerable.Range(1, Math.Max(0, frames.Count - 1)).Select(i => frames[i].Time - frames[i - 1].Time).DefaultIfEmpty(0).Max():0.000}s");
        File.WriteAllLines($"{SCREENSHOT_DIRECTORY}/seam-frames.txt", lines);
        Assert.That(dark, Is.Empty, "每帧平均亮度都在 20–235：" + string.Join(" | ", dark));
    }

    private static float AverageBrightness(Texture2D image)
    {
        double sum = 0;
        var pixels = image.GetPixels32();
        foreach (var pixel in pixels)
            sum += 0.299 * pixel.r + 0.587 * pixel.g + 0.114 * pixel.b;
        return (float)(sum / pixels.Length);
    }
}
