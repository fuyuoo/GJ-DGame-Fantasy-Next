using System.Collections;
using System.Linq;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>音频池：每条 PlayMode 用例都从没有声音、空音频池开始（spec #673，票 #677）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    [SetUp]
    public void StartSilentTest() => StartSilent();

    /// <summary>
    /// 各测试类 SetUp 共用：停掉全部声音（还在加载的不再起播），清空音频池。只做同步的部分；
    /// 要让音频回到“本页第一次加载”，用例自己再调 <see cref="ForgetLoadedSounds"/>。
    /// 还没进过 GameStart 时音频模块没建好，去取会提前把它建出来，所以跳过。
    /// </summary>
    internal static void StartSilent()
    {
        if (SceneManager.GetActiveScene().name != "GameStart")
            return;
        GameModule.AudioModule.StopAll(false);
        GameModule.AudioModule.ClearSoundPool();
    }

    /// <summary>
    /// 让前面播过的音效回到“未加载”：公共 SetUp 清了音频池，资源仍可能留在内存里，页面再加载同一条音频就会当帧完成，
    /// “本页第一次用到、加载中”不成立。这里再清一次本条用例自己播过的，卸载未用资源，等若干帧让卸载推进
    /// （<c>UnloadUnusedAssets()</c> 返回 void，没有完成信号）。
    /// </summary>
    internal static IEnumerator ForgetLoadedSounds()
    {
        StartSilent();
        GameModule.ResourceModule.UnloadUnusedAssets();
        yield return Frames(10);
    }

    // 离开用例时仍在循环播的一条，和刚发起加载的一条。
    private const int SOUND_LEFT_LOOPING = 1100042, SOUND_LEFT_LOADING = 1100046;
    private static bool s_soundsLeft;

    /// <summary>
    /// 第一轮故意留下正在循环的和刚发起加载的两条音效，第二轮开头查现场干净，过几帧再查一次。
    /// 两轮之间只有公共 SetUp，漏清就失败，不取决于前面跑过哪些用例。第二轮单跑时自己先留下声音，再调一次公共 SetUp 用的
    /// <see cref="StartSilent"/>，照样查。
    /// </summary>
    [UnityTest]
    public IEnumerator EveryTestStartsWithAnEmptySoundPool([Values(1, 2)] int round) => Run(EveryTestStartsSilentSteps(round));

    private static IEnumerator EveryTestStartsSilentSteps(int round)
    {
        if (round == 1)
        {
            yield return LeaveSounds();
            yield break;
        }
        if (!s_soundsLeft)
        {
            yield return LeaveSounds();
            StartSilent();
        }
        s_soundsLeft = false;
        AssertSilent("用例开始");
        yield return Frames(10);
        AssertSilent("过几帧");
    }

    private static IEnumerator LeaveSounds()
    {
        yield return LoadLogin();
        SoundConfigMgr.Instance.Play(SOUND_LEFT_LOOPING, DGame.AudioType.UISound).IsLoop = true;
        yield return WaitFor(() => PlayingClip(SOUND_LEFT_LOOPING), "音效循环播放", 5);
        Assert.That(GameModule.AudioModule.AudioClipPool, Is.Not.Empty, "播过的音效进了音频池");
        SoundConfigMgr.Instance.Play(SOUND_LEFT_LOADING, DGame.AudioType.UISound);
        s_soundsLeft = true;
    }

    private static void AssertSilent(string when)
    {
        Assert.That(PlayingSources(), Is.Empty, $"{when}：没有声音在播");
        Assert.That(GameModule.AudioModule.AudioClipPool.Keys, Is.Empty, $"{when}：音频池是空的");
    }

    private static string[] PlayingSources() => UnityEngine.Object.FindObjectsOfType<AudioSource>()
        .Where(source => source.isPlaying).Select(source => source.clip != null ? source.clip.name : source.name).ToArray();
}
