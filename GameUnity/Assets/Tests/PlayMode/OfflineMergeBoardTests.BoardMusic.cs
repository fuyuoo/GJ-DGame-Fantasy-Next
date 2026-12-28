using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>整段表现期间暂停棋盘音乐（#579，<see cref="MergeBoardUI.PauseMusic"/>）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>两处同时持有：放开一处（重复放开也只算一次）仍停着，全部放开才从停下的地方接着播。</summary>
    [UnityTest]
    public IEnumerator BoardMusicResumesAfterTheLastHold() => Run(OnMusicBoard(session => LastHoldSteps(session)));

    private static IEnumerator LastHoldSteps(IMergeBoardSession session)
    {
        var music = Lobby(session);
        yield return WaitFor(() => music.timeSamples > 0, "音乐播出一段");
        var first = IntroBoard().PauseMusic();
        var second = IntroBoard().PauseMusic();
        int stopped = music.timeSamples;
        yield return StaysPaused(music, "两处持有");
        first.Dispose();
        first.Dispose();
        yield return StaysPaused(music, "只放开一处");
        second.Dispose();
        yield return WaitFor(() => music.isPlaying, "全部放开后恢复", 3);
        Assert.That(music.timeSamples, Is.GreaterThanOrEqualTo(stopped), "从停下的地方接着播，不从头开始");
        Assert.That(music.loop, Is.True, "仍然循环");
    }

    /// <summary>整段表现里 using 持有：正常播完、抛异常、切后台取消，期间都停着，结束后都恢复。</summary>
    [UnityTest]
    public IEnumerator BoardMusicResumesOnEveryStageExit() => Run(OnMusicBoard(EveryStageExitSteps, EmptyCells));

    private static IEnumerator EveryStageExitSteps(IMergeBoardSession session)
    {
        const string error = "受控的带音乐暂停的整段表现出错";
        yield return Exit("正常播完", async _ => await UniTask.DelayFrame(5), () => { });
        // 报错窗口异步弹出：等它出现再关，中途失败时不再抛，免得盖住后面的用例（同 AsyncStageEndsItselfSteps）。
        bool abandoned = false;
        try
        {
            yield return Exit("抛异常", async _ =>
            {
                await UniTask.DelayFrame(5);
                if (!abandoned)
                    throw new InvalidOperationException(error);
            }, () => LogAssert.Expect(LogType.Exception, new Regex(error)));
            yield return WaitFor(() => Exists("m_textError"), "弹出报错窗口");
        }
        finally
        {
            abandoned = true;
            GameModule.UIModule.CloseWindow<LogUI>();
        }
        yield return null;
        yield return Exit("切后台", run => UniTask.Delay(TimeSpan.FromMinutes(1), cancellationToken: run.Token), () =>
        {
            SimulatePause(true);
            SimulatePause(false);
        });

        IEnumerator Exit(string what, Func<IMergeStageRun, UniTask> play, Action exit)
        {
            var music = Lobby(session);
            Assert.That(music.isPlaying, Is.True, $"{what}：播放前音乐在响");
            PutPiece(session, MusicStage(play), what);
            Assert.That(music.isPlaying, Is.False, $"{what}：整段一开始就停下");
            exit();
            yield return WaitFor(() => IntroBoard().Idle && music.isPlaying, $"{what}：结束后恢复", 3);
        }
    }

    /// <summary>两段排队接连播放：后一段在前一段放开的同一次调用里开始，那一刻和之后都没有恢复，最后一段播完才响。</summary>
    [UnityTest]
    public IEnumerator BoardMusicStaysPausedBetweenStages() => Run(OnMusicBoard(BetweenStagesSteps, EmptyCells));

    private static IEnumerator BetweenStagesSteps(IMergeBoardSession session)
    {
        var music = Lobby(session);
        bool secondDone = false, playingAtSecond = true;
        int cell = PutPiece(session, MusicStage(async _ => await UniTask.DelayFrame(5)), "第一段");
        var second = new ProbeStage(async _ =>
        {
            playingAtSecond = music.isPlaying;
            using var hold = IntroBoard().PauseMusic();
            await UniTask.DelayFrame(5);
            secondDone = true;
        });
        // 同一格的下一条指令排在第一段后面。
        IntroBoard().StageSource = _ => second;
        Submit(session, MergeCommand.StoreToBag(cell), "第二段");
        IntroBoard().StageSource = _ => null;
        Assert.That(second.Run, Is.Null, "第二段在等第一段");
        for (int frame = 0; !secondDone; frame++)
        {
            Assert.That(frame, Is.LessThan(300), "两段都播完");
            Assert.That(music.isPlaying, Is.False, $"第 {frame} 帧音乐停着");
            yield return null;
        }
        Assert.That(playingAtSecond, Is.False, "第二段开始前没有恢复过");
        yield return WaitFor(() => music.isPlaying, "两段都播完后恢复", 3);
    }

    /// <summary>暂停期间换天：换上的新音乐也停着，放开后才响。</summary>
    [UnityTest]
    public IEnumerator BoardMusicOfTheNewDayStaysPaused() => Run(OnMusicBoard(NewDaySteps));

    private static IEnumerator NewDaySteps(IMergeBoardSession session)
    {
        string before = LobbyClip(session);
        var hold = IntroBoard().PauseMusic();
        FastForwardTo(session, 2);
        Assert.That(LobbyClip(session), Is.Not.EqualTo(before), "第 2 天换了音乐");
        yield return SkipForwardedPresentation();
        yield return WaitFor(() => Lobby(session) != null, "换上第 2 天的音乐");
        var music = Lobby(session);
        yield return StaysPaused(music, "新的一首");
        Assert.That(music.timeSamples, Is.Zero, "新的一首没有漏响");
        hold.Dispose();
        yield return WaitFor(() => music.isPlaying, "放开后新的一首响起", 3);
    }

    /// <summary>暂停期间关页：音乐停掉；之后别处用同一声道并自己暂停，放开旧的持有不报错，也不动它。</summary>
    [UnityTest]
    public IEnumerator BoardMusicHoldOutlivingTheBoardTouchesNothing() => Run(OnMusicBoard(OutlivingSteps));

    private static IEnumerator OutlivingSteps(IMergeBoardSession session)
    {
        var music = Lobby(session);
        string clip = music.clip.name;
        var hold = IntroBoard().PauseMusic();
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        Assert.That(music.clip, Is.Null, "关页后音乐停掉");
        var other = GameModule.AudioModule.Play(DGame.AudioType.Music, clip, isLoop: true);
        try
        {
            Assert.That(other.AudioSource, Is.SameAs(music), "别处用的是同一声道");
            other.Pause();
            hold.Dispose();
            yield return StaysPaused(music, "别处自己暂停的");
            other.UnPause();
            Assert.That(music.isPlaying, Is.True, "别处照常恢复");
        }
        finally
        {
            other.Stop();
        }
    }

    /// <summary>暂停期间玩家关掉音乐：放开后不会把它打开。</summary>
    [UnityTest]
    public IEnumerator BoardMusicTurnedOffStaysOff() => Run(OnMusicBoard(TurnedOffSteps));

    private static IEnumerator TurnedOffSteps(IMergeBoardSession session)
    {
        var music = Lobby(session);
        var hold = IntroBoard().PauseMusic();
        GameModule.AudioModule.MusicEnable = false;
        hold.Dispose();
        yield return StaysPaused(music, "关掉的音乐");
        Assert.That(GameModule.AudioModule.MusicEnable, Is.False, "音乐仍是关的");
    }

    /// <summary>暂停期间打开明星日程：日程自己的音乐照常响，放开棋盘音乐的持有不影响它。</summary>
    [UnityTest]
    public IEnumerator BoardMusicHoldLeavesTheScheduleMusicAlone() =>
        Run(OnMusicBoard(ScheduleMusicSteps, session => FastForwardTo(session, 1, ForwardStop.AllOrders)));

    private static IEnumerator ScheduleMusicSteps(IMergeBoardSession session)
    {
        var music = Lobby(session);
        var hold = IntroBoard().PauseMusic();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => music.isPlaying, "日程音乐响起");
        var clip = music.clip;
        hold.Dispose();
        for (int frame = 0; frame < 5; frame++)
        {
            yield return null;
            Assert.That(music.isPlaying && music.clip == clip, Is.True, "日程音乐不受影响");
        }
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return WaitFor(() => Lobby(session) is { isPlaying: true }, "关掉日程后棋盘音乐重新响起");
    }

    /// <summary>第 6 天的大厅曲是流式的，相册放的也是这一首：开相册时大厅曲停下、相册从头放；关相册后大厅曲又从头响起（#768）。</summary>
    [UnityTest]
    public IEnumerator BoardMusicRestartsAroundTheEncoreAlbum() => Run(OnMusicBoard(EncoreAlbumSteps, session =>
    {
        FastForwardTo(session, 6, ForwardStop.AllOrders);
        Submit(session, MergeCommand.RecordSchedulePhoto(6, session.Rules.Schedules[6].Choices[0], PhotoInk(session.Rules.Schedules[6])), "第 6 天拍照");
        Submit(session, MergeCommand.ClaimDayReward(), "领取第 6 天日奖励");
    }));

    private static IEnumerator EncoreAlbumSteps(IMergeBoardSession session)
    {
        float mixedAhead = MixedAheadSeconds();
        float length = Lobby(session).clip.length, last = Lobby(session).time;
        double listened = Time.realtimeSinceStartupAsDouble;
        // 每次重新起播后第一次看到的位置，和从头放起这时最多能放到哪里。
        var starts = new List<(float Time, float Limit)>();
        void Listen()
        {
            // 从上次采样到现在最多放了这么久；同一帧里可能采样两次，所以不短于这一帧的间隔。
            double now = Time.realtimeSinceStartupAsDouble;
            float limit = Mathf.Max((float)(now - listened), Time.unscaledDeltaTime) + mixedAhead;
            listened = now;
            var music = Lobby(session);
            if (music == null || !music.isPlaying) return;
            float time = music.time;
            // 接着上次的位置放（包括放到结尾循环回开头）也到得了这里，就不是重新起播。
            if (Mathf.Repeat(time - last, length) > limit) starts.Add((time, limit));
            last = time;
        }

        // 停在前半首再往下走：离结尾还远，重新起播不会和循环回开头混在一起。
        IEnumerator PlaysASecond(string what) =>
            ObserveFrames(() => last > 1 && last < length / 2, Listen, $"{what}放了 1 秒");

        yield return ObserveFrames(PressStar("m_btnDay"), Listen);
        yield return PlaysASecond("大厅曲");
        Assert.That(starts, Is.Empty, "开相册前大厅曲一直接着放");
        yield return ObserveFrames(PressStar("m_btnStarAlbum"), Listen);
        yield return ObserveFrames(() => AlbumShows(), Listen, "相册网格");
        yield return PlaysASecond("相册的曲子");
        Assert.That(starts, Has.Count.EqualTo(1), "开相册时大厅曲停下，相册从头放同一首");
        yield return ObserveFrames(PressStar("m_btnStarAction"), Listen);
        yield return ObserveFrames(() => !Exists(nameof(StarScheduleUI)) && starts.Count > 1, Listen, "关相册后大厅曲重新响起");
        yield return PlaysASecond("关相册后的大厅曲");
        Assert.That(starts, Has.Count.EqualTo(2), "关相册后只重新起播一次");
        foreach (var (time, limit) in starts)
            Assert.That(time, Is.LessThanOrEqualTo(limit), "从头响起");
    }

    /// <summary>入口依赖的声道行为：音乐还在异步加载时暂停，加载完也不响，恢复后才响。</summary>
    [UnityTest]
    public IEnumerator MusicPausedWhileLoadingStaysSilent() => Run(OnMusicBoard(LoadingSteps));

    private static IEnumerator LoadingSteps(IMergeBoardSession session)
    {
        string clip = LobbyClip(session);
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        var agent = GameModule.AudioModule.Play(DGame.AudioType.Music, clip, isLoop: true, isAsync: true);
        try
        {
            Assert.That(agent.AudioSource.clip, Is.Null, "还在加载");
            agent.Pause();
            yield return WaitFor(() => agent.AudioSource.clip != null, "加载完成");
            yield return StaysPaused(agent.AudioSource, "加载完的音乐");
            agent.UnPause();
            Assert.That(agent.AudioSource.isPlaying, Is.True, "恢复后响起");
        }
        finally
        {
            agent.Stop();
        }
    }

    /// <summary>正式规则的第 1 天棋盘，音乐开着、已在响；音乐开关用完还原。</summary>
    private static IEnumerator OnMusicBoard(Func<IMergeBoardSession, IEnumerator> steps, Action<IMergeBoardSession> prepare = null)
    {
        yield return LoadLogin();
        bool enabled = GameModule.AudioModule.MusicEnable;
        try
        {
            GameModule.AudioModule.MusicEnable = true;
            yield return OnStarBoard(null, prepare ?? (_ => { }), Ready);
        }
        finally
        {
            GameModule.AudioModule.MusicEnable = enabled;
        }

        IEnumerator Ready(IMergeBoardSession session)
        {
            yield return WaitForIdle();
            yield return WaitFor(() => Lobby(session) is { isPlaying: true }, "棋盘音乐响起");
            yield return steps(session);
        }
    }

    /// <summary>当天棋盘音乐的资源名（日程表的大厅曲）。</summary>
    private static string LobbyClip(IMergeBoardSession session) => SoundConfigMgr.Instance
        .GetOrDefault(TbMergeScheduleConfig.DataMap[session.Rules.Schedules[session.State.Day].Id].LobbyMusic).Location;

    /// <summary>装着当天棋盘音乐的音源，暂停时也找得到；没有时为 null。</summary>
    internal static AudioSource Lobby(IMergeBoardSession session)
    {
        string clip = LobbyClip(session);
        return UnityEngine.Object.FindObjectsOfType<AudioSource>().SingleOrDefault(source => source.clip != null && source.clip.name == clip);
    }

    /// <summary>混音线程比播出最多提前多久：整条混音队列（缓冲长度 × 个数）的时长，读到的播放位置会快这些。</summary>
    private static float MixedAheadSeconds()
    {
        AudioSettings.GetDSPBufferSize(out int bufferLength, out int buffers);
        return (float)bufferLength * buffers / AudioSettings.outputSampleRate;
    }

    /// <summary>
    /// 立刻停下；混音线程可能还有没混完的缓冲，停稳前位置最多再走一条混音队列（<see cref="MixedAheadSeconds"/>），之后 10 帧一点不动。
    /// </summary>
    private static IEnumerator StaysPaused(AudioSource music, string what)
    {
        float mixedAhead = MixedAheadSeconds();
        int queue = music.clip == null ? 0 : Mathf.CeilToInt(mixedAhead * music.clip.frequency);
        int paused = music.timeSamples;
        for (float end = Time.realtimeSinceStartup + mixedAhead; Time.realtimeSinceStartup < end;)
        {
            Assert.That(music.isPlaying, Is.False, $"{what}：立刻停下");
            yield return null;
        }
        int settled = music.timeSamples;
        Assert.That(settled, Is.InRange(paused, paused + queue), $"{what}：最多放完混音队列");
        for (int frame = 0; frame < 10; frame++)
        {
            Assert.That(music.isPlaying, Is.False, $"{what}：第 {frame} 帧停着");
            Assert.That(music.timeSamples, Is.EqualTo(settled), $"{what}：第 {frame} 帧没有往前播");
            yield return null;
        }
        Assert.That(music.timeSamples, Is.EqualTo(settled), $"{what}：没有往前播");
    }

    /// <summary>开页前腾出空格：三种结束方式各放一个棋子。</summary>
    private static void EmptyCells(IMergeBoardSession session)
    {
        for (int i = 0; session.State.States.Count(state => state == CellState.Empty) < 3; i++)
        {
            Assert.That(i, Is.LessThan(100), "腾不出空格");
            var step = ProductionStepPicker.Next(session.Rules, session.Project());
            Assert.That(step.HasValue, Is.True, "没有能腾出空格的操作");
            Submit(session, step.Value, "腾空格");
        }
    }

    private static ProbeStage MusicStage(Func<IMergeStageRun, UniTask> play) => new(async run =>
    {
        using var music = IntroBoard().PauseMusic();
        await play(run);
    });

    /// <summary>GM 放一个棋子，全部事件交给 <paramref name="stage"/>；返回放的格子。</summary>
    private static int PutPiece(IMergeBoardSession session, MergeAsyncStage stage, string what)
    {
        int cell = session.State.States.ToList().IndexOf(CellState.Empty);
        int piece = session.Rules.Pieces.Values.Where(item => item.Kind == PieceKind.Product).Min(item => item.Id);
        IntroBoard().StageSource = _ => stage;
        Submit(session, MergeCommand.GmPutPiece(cell, piece, 0), $"{what}：放棋子");
        IntroBoard().StageSource = _ => null;
        return cell;
    }
}
