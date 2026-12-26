using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>第 1 天首演的画面和声音（spec #625，票 #629）。时刻、位置和颜色取自策划版首演脚本，从点亮算起的时刻是那边的时间减 16.5。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int SOUND_BACKBEAT = 1100201, SOUND_SPOTLIGHT = 1100202, SOUND_IGNITE = 1100203, SOUND_FANS = 1100204, SOUND_BURST = 1100205;
    private const int SOUND_FAR_FANS = 1100370;

    /// <summary>
    /// 从后台走到取景：道具按蓝色短袖、长袖、渔夫帽排，两句台词先后淡入上移；选中的颜色名放大变浅色；点亮后选色界面淡出；
    /// 片名随人物淡入，约 1.5 秒后淡出；合唱有彩带，主唱左右轻摇；取景的“换色重演”有底框。取图时三档屏幕各拍一组。约 25 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleConcertFollowsThePlanner() => Run(ConcertLookSteps());

    private static IEnumerator ConcertLookSteps()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-concert", target =>
        {
            bool full = target.width == 1080 && target.height == 2400;
            return full || Shooting ? OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), session => ConcertLook(session, target, full)) : null;
        }, () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    // 从淡入开始到完全露出，文字的不透明度过半的时刻。
    private static IEnumerator HalfShown(Func<float> alpha, float start, float expected, string what)
    {
        yield return WaitFor(() => alpha() > .5f, what);
        Assert.That(Time.unscaledTime - start, Is.EqualTo(expected).Within(.1f + Time.unscaledDeltaTime), $"{what}的时刻");
    }

    private static float Alpha(string name) => Exists(name) ? Find(name).GetComponent<Graphic>().color.a : 0;

    private static IEnumerator ConcertLook(IMergeBoardSession session, RenderTexture target, bool full)
    {
        using var film = new ConcertFilm(target);
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_btnStarSkip"), "后台");
        float start = Time.unscaledTime;
        yield return film.Shoot("back", start, .15f, .5f, 1);
        if (full)
        {
            var orders = session.Rules.Days[0].OrderIds;
            var pieces = orders.Select(id => MergeOrders.Needs(session.Rules, session.State, id)[0].PieceId).ToArray();
            Assert.That(Enumerable.Range(0, 3).Select(i => Find(STAR_LOOK + i).GetComponent<Image>().sprite.name),
                Is.EqualTo(new[] { pieces[1], pieces[2], pieces[0] }.Select(id => MergeIcons.Piece(id))), "道具依次是短袖、长袖、渔夫帽");
            Assert.That(Shown("m_textSceneTitle"), Is.EqualTo("上台前一分钟"));
            Assert.That(Find("m_textSceneCaption").GetComponent<Outline>().enabled, Is.False, "“第 1 天 · 偶像出道”没有描边");
        }
        yield return HalfShown(() => Alpha("m_textSceneNote"), start, 1.985f, "第二句台词");
        yield return film.Shoot("back", start, 2, 2.5f, 3.5f);
        if (full)
            yield return WaitFor(() => Alpha("m_textSceneNote") == 1, "第二句台词停好");
        if (Exists("m_textSceneNote") && full)
        {
            AssertDesignPoint("m_textSceneLine", new Vector2(540, 2010), "第一句台词");
            AssertDesignPoint("m_textSceneNote", new Vector2(540, 2152), "第二句台词");
        }

        yield return WaitFor(() => Exists(STAR_OPTION + 0) && FadeColor().a == 0, "选色");
        yield return WaitRealSeconds(.5f);
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 1);
        var faces = new HashSet<Texture>();
        foreach (int pick in new[] { 1, 2, 0 })
        {
            yield return PressStar(STAR_OPTION + pick);
            float picked = Time.unscaledTime;
            if (pick == 1)
                yield return film.Shoot("spread", picked, .1f, .25f, .45f);
            yield return WaitRealSeconds(Shooting ? .8f : .05f);
            film.Take("pick" + pick);
            faces.Add(Find("m_rimgJewel").GetComponent<RawImage>().texture);
            for (int i = 0; i < 3; i++)
            {
                var label = Find(STAR_OPTION_NAME + i).GetComponent<Text>();
                string hue = i == pick ? row.Lights[i] : "FFFFFF";
                Assert.That((label.resizeTextMaxSize, ColorUtility.ToHtmlStringRGB(label.color)), Is.EqualTo((i == pick ? 55 : 48, hue)), $"选中第 {pick} 色时第 {i} 个名称");
            }
        }
        Assert.That(faces.Count, Is.EqualTo(3), "三种颜色各有一张星星");

        yield return PressStar("m_btnStarAction");
        // 按下抬起之后又过了一帧。
        start = Time.unscaledTime - Time.unscaledDeltaTime;
        yield return film.Shoot("show", start, .15f);
        yield return HalfShown(() => 1 - Alpha("m_textSceneNote"), start, .17f, "选色界面淡出一半");
        yield return film.Shoot("show", start, .4f, .8f, 1.2f, 1.4f, 1.7f);
        if (full)
        {
            yield return WaitFor(() => !Exists("m_btnStarAction"), "选色按钮收掉", 1);
            yield return HalfShown(() => Exists("m_rimgVocal") ? Alpha("m_textSceneCaption") : 0, start, 1.915f, "片名淡入");
        }
        yield return film.Shoot("show", start, 2.1f, 2.6f);
        if (full)
            yield return HalfShown(() => 1 - Alpha("m_textSceneCaption"), start, 3.19f, "片名淡出");
        yield return film.Shoot("show", start, 3.2f, 3.7f, 4.2f, 4.9f, 5.4f, 6);
        string live = TbMergeShotConfig.DataMap[9].Image;
        yield return WaitFor(() => Find("m_imgCast").GetComponent<Image>().sprite?.name == live, "合唱");
        if (full)
        {
            float left = 0, right = 0;
            int confetti = 0;
            while (!Exists("m_btnShutter") && Time.unscaledTime - start < 7.2f)
            {
                float x = Find("m_imgCast").transform.localPosition.x;
                (left, right) = (Mathf.Min(left, x), Mathf.Max(right, x));
                confetti = Mathf.Max(confetti, ConfettiCount());
                if (Shooting && Time.unscaledTime - start > 6.6f)
                    film.TakeOnce("show6.60");
                yield return null;
            }
            Assert.That((left, right), Is.EqualTo((-15f, 15f)).Using<(float, float)>((a, b) => Mathf.Abs(a.Item1 - b.Item1) + Mathf.Abs(a.Item2 - b.Item2) < 4 ? 0 : 1), "主唱左右轻摇");
            Assert.That(confetti, Is.GreaterThan(60), "合唱的彩带");
        }
        else
            yield return film.Shoot("show", start, 6.6f);
        yield return film.Shoot("show", start, 7.2f);

        yield return WaitFor(() => Exists("m_btnShutter"), "取景");
        start = Time.unscaledTime;
        yield return film.Shoot("cam", start, .2f, .5f, 1.2f);
        yield return WaitFor(() => Find("m_btnStarAlt").GetComponent<CanvasGroup>().alpha == 1, "取景停好");
        yield return null;
        var hues = Find("m_goAudience").GetComponent<CanvasRenderer>().GetMesh().colors32.Select(Hex).ToHashSet();
        Assert.That(hues, Is.SupersetOf(new[] { 0x1d153d, 0xfffde3, 0x1b0e39 }), "换色重演的底框和渐隐到深紫的下沿");
        AssertDesignPoint("m_btnStarAlt", new Vector2(540, 2241), "换色重演");
        film.Save();
    }

    /// <summary>取图时在显存里留底，最后一起存盘；不取图时什么也不做。</summary>
    private sealed class ConcertFilm : IDisposable
    {
        private readonly RenderTexture m_target;
        private readonly List<RenderTexture> m_frames = new();

        public ConcertFilm(RenderTexture target) => m_target = target;

        public IEnumerator Shoot(string prefix, float start, params float[] seconds)
        {
            if (!Shooting)
                yield break;
            foreach (float at in seconds)
            {
                while (Time.unscaledTime - start < at - .008f)
                    yield return null;
                yield return new WaitForEndOfFrame();
                Take($"{prefix}{at:0.00}");
            }
        }

        public void Take(string name)
        {
            if (!Shooting)
                return;
            var copy = RenderTexture.GetTemporary(m_target.width, m_target.height, 0);
            Graphics.Blit(m_target, copy);
            copy.name = $"{m_target.name}-{name}";
            m_frames.Add(copy);
        }

        public void TakeOnce(string name)
        {
            if (m_frames.All(frame => frame.name != $"{m_target.name}-{name}"))
                Take(name);
        }

        public void Save()
        {
            foreach (var frame in m_frames)
            {
                var image = ReadTarget(frame);
                File.WriteAllBytes($"{SCREENSHOT_DIRECTORY}/{frame.name}.png", image.EncodeToPNG());
                UnityEngine.Object.Destroy(image);
            }
        }

        public void Dispose() => m_frames.ForEach(RenderTexture.ReleaseTemporary);
    }

    /// <summary>
    /// 第 1 天的声音照策划版：转场 pop、选色 chime、三种选色声、换色重演 retry；点亮后 1.22 秒远处欢呼、2.97 秒迸发、5.45 秒欢呼。
    /// 点亮的配乐只放一遍，合唱结束、跳过、重进取景或结算、从相册返回后都没有配乐，关窗后棋盘的大厅曲恢复（#629）。约 30 秒。
    /// 第 2 天见 <see cref="CafeSounds"/>（#630），第 3 天见 <see cref="SigningSounds"/>（#631）。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSoundsFollowThePlanner([Values(1, 2, 3)] int day) => Run(ShowSoundSteps(day));

    private static IEnumerator ShowSoundSteps(int day)
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, day, ForwardStop.AllOrders), session => day switch
        {
            1 => ConcertSounds(session),
            2 => CafeSounds(session),
            _ => SigningSounds(session)
        });
        if (day == 1)
            yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), _ => SkippedBackstageIsQuiet());
    }

    // 跳过后台的对白，进选色不响 chime（#625 评审 R4）。
    private static IEnumerator SkippedBackstageIsQuiet()
    {
        var log = new SoundLog(new[] { 1100221, SOUND_BACKBEAT });
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return log.Heard(PressStar("m_btnStarSkip"));
        yield return log.Until(() => Exists(STAR_OPTION + 0), "跳到选色");
        yield return log.Heard(WaitRealSeconds(.6f));
        Assert.That((log.Count(1100221), log.On(SOUND_BACKBEAT)), Is.EqualTo((0, true)), "跳过对白不响 chime，配乐照放");
    }

    /// <summary>逐帧记下 <paramref name="ids"/> 这些声音哪些在放、什么时候起播。</summary>
    private sealed class SoundLog
    {
        private readonly HashSet<string> m_playing = new();
        public readonly Dictionary<int, string> Names;
        /// <summary>每次起播的时刻和音量。</summary>
        public readonly List<(string Clip, float At, float Volume)> Starts = new();
        /// <summary>听的这段时间里最长的一帧。</summary>
        public float Frame;

        public SoundLog(IEnumerable<int> ids) => Names = ids.ToDictionary(id => id, id => SoundConfigMgr.Instance.GetOrDefault(id).Location);

        public void Listen()
        {
            Frame = Mathf.Max(Frame, Time.unscaledDeltaTime);
            var now = UnityEngine.Object.FindObjectsOfType<AudioSource>().Where(source => source.isPlaying && source.clip != null)
                .GroupBy(source => source.clip.name).ToDictionary(group => group.Key, group => group.First().volume);
            foreach (var (clip, volume) in now)
                if (!m_playing.Contains(clip))
                    Starts.Add((clip, Time.unscaledTime, volume));
            m_playing.Clear();
            m_playing.UnionWith(now.Keys);
        }

        public IEnumerator Heard(IEnumerator steps) => ObserveFrames(steps, Listen);
        public IEnumerator Until(Func<bool> ready, string what, float seconds = 10) => Heard(WaitFor(ready, what, seconds));
        public bool On(int id) => m_playing.Contains(Names[id]);
        public int Count(int id) => Starts.Count(item => item.Clip == Names[id]);
    }

    private static IEnumerator ConcertSounds(IMergeBoardSession session)
    {
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 1);
        var ids = new[]
        {
            row.LobbyMusic, SOUND_BACKBEAT, SOUND_SPOTLIGHT, SOUND_IGNITE, SOUND_FANS, SOUND_BURST, 1100221, 1100280, 1100282, 1100283, 1100284, 1100285
        }.Concat(row.Tunes).ToArray();
        var log = new SoundLog(ids);
        var (names, starts) = (log.Names, log.Starts);
        IEnumerator Heard(IEnumerator steps) => log.Heard(steps);
        IEnumerator Until(Func<bool> ready, string what, float seconds = 10) => log.Until(ready, what, seconds);
        bool On(int id) => log.On(id);
        int Count(int id) => log.Count(id);
        IEnumerator NoMusic(string at)
        {
            yield return Heard(Frames(2));
            void Quiet()
            {
                log.Listen();
                Assert.That(ids.Take(3).Where(On).Select(id => names[id]), Is.Empty, $"{at}没有配乐");
            }
            yield return ObserveFrames(WaitRealSeconds(.6f), Quiet);
        }

        yield return WaitForIdle();
        yield return Heard(PressStar("m_btnStarEntry"));
        yield return Until(() => On(1100280), "转场 pop");
        yield return Until(() => On(SOUND_BACKBEAT), "后台的配乐");
        yield return Until(() => On(1100221), "选色 chime");
        yield return Until(() => FadeColor().a == 0, "选色淡入");
        foreach (int pick in new[] { 1, 2, 0 })
        {
            yield return Heard(PressStar(STAR_OPTION + pick));
            yield return Until(() => On(row.Tunes[pick]), $"第 {pick} 种选色声");
        }
        yield return Until(() => !On(row.Tunes[0]), "选色声播完");

        log.Frame = 0;
        yield return Heard(PressStar("m_btnStarAction"));
        yield return Until(() => Exists("m_btnShutter"), "演到取景", 12);
        float ignited = starts.Single(item => item.Clip == names[SOUND_SPOTLIGHT]).At;
        void At(int id, int index, float expected, string what) => Assert.That(
            starts.Where(item => item.Clip == names[id]).ElementAt(index).At - ignited, Is.EqualTo(expected).Within(.1f + log.Frame), what);
        At(SOUND_IGNITE, 0, 0, "点亮");
        At(SOUND_FANS, 0, 1.22f, "远处的欢呼");
        At(SOUND_BURST, 0, 2.97f, "登台的迸发");
        At(SOUND_FANS, 1, 5.45f, "合唱前的欢呼");
        Assert.That((Count(SOUND_FANS), Count(SOUND_BURST), Count(SOUND_IGNITE), Count(SOUND_SPOTLIGHT)), Is.EqualTo((2, 1, 1, 1)), "每声只响一次");
        var fans = starts.Where(item => item.Clip == names[SOUND_FANS]).Select(item => item.Volume).ToArray();
        Assert.That(fans[0] / fans[1], Is.EqualTo(.8f).Within(.02f), "远处的欢呼轻两成");
        yield return NoMusic("合唱结束后");

        yield return Heard(PressStar("m_btnStarAlt"));
        yield return Until(() => On(1100285) && On(SOUND_BACKBEAT), "换色重演的 retry 和后台配乐");
        Assert.That(Count(1100221), Is.EqualTo(1), "换色重演不再响 chime");
        yield return Heard(PressStar("m_btnStarAction"));
        yield return Until(() => Exists("m_btnStarSkip"), "再次登台");
        yield return Heard(PressStar("m_btnStarSkip"));
        yield return Until(() => Exists("m_btnShutter"), "跳到取景");
        yield return NoMusic("跳过后");
        Assert.That(On(SOUND_FANS) || On(SOUND_BURST) || On(SOUND_IGNITE), Is.False, "跳过后演出的音效都停掉");
        yield return Heard(ReenterSchedule("取景"));
        yield return Until(() => Exists("m_btnShutter"), "重进取景");
        yield return NoMusic("重进取景后");

        int shutters = Count(1100282);
        yield return Heard(PressStar("m_btnShutter"));
        yield return Until(() => Count(1100282) == shutters + 1, "快门");
        yield return Heard(WaitForSettlement());
        yield return NoMusic("结算时");
        yield return Heard(PressStar("m_btnStarAlt"));
        yield return Until(() => On(row.LobbyMusic), "相册的曲子");
        yield return Heard(PressStar("m_btnStarAction"));
        yield return Heard(WaitForSettlement());
        yield return NoMusic("从相册返回后");
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return Until(() => On(row.LobbyMusic), "关窗后棋盘的大厅曲恢复");
        yield return Heard(PressStar("m_btnStarEntry"));
        yield return Heard(WaitForSettlement());
        yield return NoMusic("重进结算后");
        yield return Heard(PressStar("m_btnStarAction"));
        yield return Until(() => !Exists(nameof(StarScheduleUI)), "领取后关窗");
        int tomorrow = TbMergeScheduleConfig.DataList.Single(item => item.Day == 2).LobbyMusic;
        yield return Until(() => PlayingClip(tomorrow) || On(row.LobbyMusic), "回到棋盘后有大厅曲", 20);
        Assert.That(Count(SOUND_SPOTLIGHT), Is.EqualTo(2), "点亮的配乐每演一次只起一遍");
    }
}
