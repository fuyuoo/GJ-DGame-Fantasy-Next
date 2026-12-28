using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GameLogic;
using GameProto;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>流式循环音乐的接缝（#768）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int SEAM_FPS = 60;
    // 接缝前后各录 1 秒。
    private const float SEAM_SECONDS = 1;
    // spec #765 的验收阈值：幅度不超过 33/32768 算静音，最多比源 wav 长 5 毫秒；相邻采样差不超过源 wav 曲内最大值的 1.1 倍。
    private const float SEAM_SILENCE = 33f / 32768, SEAM_EXTRA_SILENCE_MS = 5, SEAM_JUMP_RATIO = 1.1f;

    /// <summary>
    /// 每首循环音乐经音乐声道播放，录下接缝前后的声音，和源 wav 首尾相接比：没有多出静音，也没有爆音。
    /// 引擎按固定帧长离线混音，每帧不快于真实时间，给流式解码留出和实际播放一样的时间；9 首各录约 3 秒，全程约 35 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator StreamingMusicLoopsWithoutGap() => Run(MusicSeamSteps());

    private static IEnumerator MusicSeamSteps()
    {
        yield return LoadLogin();
        bool enabled = GameModule.AudioModule.MusicEnable;
        var problems = new List<string>();
        try
        {
            GameModule.AudioModule.MusicEnable = true;
            // 点亮和副歌的配乐只放一遍，见 StarScheduleUI.Music；同一首在别的镜头或大厅也用到时，那里是循环的，照样要测。
            var looping = TbMergeShotConfig.DataList
                .Where(shot => shot.Stage is not (MergeShotStage.Ignite or MergeShotStage.LightUp or MergeShotStage.Chorus)).Select(shot => shot.Music);
            var loops = TbMergeScheduleConfig.DataList.Select(row => row.LobbyMusic).Concat(looping).Where(id => id != 0).Distinct().ToArray();
            Assert.That(loops, Is.Not.Empty, "没有循环播放的音乐");
            foreach (int id in loops)
                yield return MusicSeam(id, problems);
        }
        finally
        {
            GameModule.AudioModule.MusicEnable = enabled;
        }
        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    private static IEnumerator MusicSeam(int id, List<string> problems)
    {
        var agent = SoundConfigMgr.Instance.Play(id, DGame.AudioType.Music, false, false);
        int captureFramerate = Time.captureFramerate;
        bool rendering = false;
        try
        {
            Assert.That(agent, Is.Not.Null, $"音效 {id} 起播");
            agent.IsLoop = true;
            var music = agent.AudioSource;
            string name = music.clip.name;
            Assert.That(music.clip.loadType, Is.EqualTo(AudioClipLoadType.Streaming), $"{name} 是流式");
            var recorded = new List<float>();
            int seam = -1;
            Time.captureFramerate = SEAM_FPS;
            rendering = true;
            AudioRenderer.Start();
            int channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : 2;
            int rate = AudioSettings.outputSampleRate, kept = (int)(SEAM_SECONDS * rate) * channels;
            // 跳到结尾前 2 秒：跳转后的第一秒留给流式重新填满缓冲，不算在内。
            music.time = music.clip.length - 2 * SEAM_SECONDS;
            float last = music.time;
            double next = Time.realtimeSinceStartupAsDouble;
            for (int frame = 0; seam < 0 || recorded.Count < seam + kept; frame++)
            {
                Assert.That(frame, Is.LessThan(5 * SEAM_FPS), $"{name} 5 秒内循环回开头");
                yield return null;
                double early = next - Time.realtimeSinceStartupAsDouble;
                if (early > 0) Thread.Sleep((int)Math.Ceiling(early * 1000));
                next = Time.realtimeSinceStartupAsDouble + 1.0 / SEAM_FPS;
                using var samples = new NativeArray<float>(AudioRenderer.GetSampleCountForCaptureFrame() * channels, Allocator.Temp);
                AudioRenderer.Render(samples);
                recorded.AddRange(samples);
                if (seam < 0 && music.time < last) seam = recorded.Count;
                last = music.time;
            }
            Assert.That(seam, Is.GreaterThan(kept), $"{name} 接缝前录满 1 秒");
            recorded.RemoveRange(0, seam - kept);

            var (source, sourceRate, sourceChannels) = ReadWav($"Assets/BundleAssets/Audios/{name}.wav");
            float gain = music.volume * GameModule.AudioModule.MusicVolume;
            int side = (int)(SEAM_SECONDS * sourceRate) * sourceChannels;
            float silence = LongestSilence(recorded, channels, rate, SEAM_SILENCE * gain),
                sourceSilence = LongestSilence(source.Skip(source.Length - side).Concat(source.Take(side)).ToArray(), sourceChannels, sourceRate, SEAM_SILENCE),
                jump = LargestJump(recorded, channels) / gain, sourceJump = LargestJump(source, sourceChannels);
            string measured = $"{name}：静音最长 {silence:0.00} 毫秒（源 wav {sourceSilence:0.00}），相邻采样差最大 {jump:0.0000}（源 wav {sourceJump:0.0000}），" +
                              $"最大幅度 {recorded.Max(Mathf.Abs) / gain:0.000}，{rate} Hz，音量 {gain:0.000}";
            Debug.Log("[MusicSeam] " + measured);
            if (silence > sourceSilence + SEAM_EXTRA_SILENCE_MS || jump > sourceJump * SEAM_JUMP_RATIO)
                problems.Add(measured);
        }
        finally
        {
            if (rendering) AudioRenderer.Stop();
            Time.captureFramerate = captureFramerate;
            agent?.Stop();
        }
    }

    /// <summary>各声道同时不超过 <paramref name="threshold"/> 的最长一段，毫秒。</summary>
    private static float LongestSilence(IReadOnlyList<float> samples, int channels, int rate, float threshold)
    {
        int longest = 0, run = 0;
        for (int i = 0; i + channels <= samples.Count; i += channels)
        {
            bool silent = true;
            for (int channel = 0; channel < channels; channel++)
                silent &= Mathf.Abs(samples[i + channel]) <= threshold;
            run = silent ? run + 1 : 0;
            longest = Mathf.Max(longest, run);
        }
        return longest * 1000f / rate;
    }

    /// <summary>同一声道相邻两个采样的最大差。</summary>
    private static float LargestJump(IReadOnlyList<float> samples, int channels)
    {
        float largest = 0;
        for (int i = channels; i < samples.Count; i++)
            largest = Mathf.Max(largest, Mathf.Abs(samples[i] - samples[i - channels]));
        return largest;
    }

    /// <summary>读 16 位 PCM 的 wav。</summary>
    private static (float[] Samples, int Rate, int Channels) ReadWav(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path), Encoding.ASCII);
        reader.BaseStream.Position = 12;
        int rate = 0, channels = 0;
        while (true)
        {
            string chunk = new string(reader.ReadChars(4));
            int size = reader.ReadInt32();
            long next = reader.BaseStream.Position + size + size % 2;
            if (chunk == "fmt ")
            {
                Assert.That(reader.ReadInt16(), Is.EqualTo(1), $"{path} 是 PCM");
                channels = reader.ReadInt16();
                rate = reader.ReadInt32();
                reader.BaseStream.Position += 6;
                Assert.That(reader.ReadInt16(), Is.EqualTo(16), $"{path} 是 16 位");
            }
            else if (chunk == "data")
                return (Enumerable.Range(0, size / 2).Select(_ => reader.ReadInt16() / 32768f).ToArray(), rate, channels);
            reader.BaseStream.Position = next;
        }
    }
}
