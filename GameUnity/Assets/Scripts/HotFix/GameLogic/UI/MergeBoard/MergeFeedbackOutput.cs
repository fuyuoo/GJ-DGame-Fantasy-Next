using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using AudioType = DGame.AudioType;

namespace GameLogic
{
    /// <summary>一条棋盘声音请求的去向。</summary>
    internal enum MergeSoundOutcome
    {
        /// <summary>发起：音效配置开着，开始加载或播放。</summary>
        Requested,

        /// <summary>实际起播：音源正在播这条音效。</summary>
        Started,

        /// <summary>通道拒播：界面音效声道被等优先级（或更高）的声音占满，按音频模块策略失声，不排队补播。</summary>
        Rejected,

        /// <summary>界面音效开关关着。</summary>
        Muted,

        /// <summary>首次加载期间页面或操作失效（关页、切后台、快照恢复），加载完也不播。</summary>
        Cancelled,

        /// <summary>音频加载失败；不影响兑现、解锁和下一次操作。</summary>
        Failed
    }

    /// <summary>
    /// 一条声音请求的一个去向：起因、操作序号、音效 ID、去向，以及发生的先后（全局序号）、帧和时刻。
    /// 测试订阅 <see cref="MergeFeedbackOutput.SoundRecorded"/> 核对“何时请求播放了哪条音效”。
    /// </summary>
    internal readonly struct MergeSoundRecord
    {
        public MergeSoundRecord(MergeSoundCause cause, long operation, int soundId, MergeSoundOutcome outcome, long sequence,
            int frame, double time)
        {
            Cause = cause;
            Operation = operation;
            SoundId = soundId;
            Outcome = outcome;
            Sequence = sequence;
            Frame = frame;
            Time = time;
        }

        /// <summary>起因：按它区分棋盘反馈的各类操作与其他界面音效（<see cref="MergeSoundCause.Window"/>）。</summary>
        public MergeSoundCause Cause { get; }

        /// <summary>本页被接受的操作序号；拒绝、自然恢复与其他界面音效为 0。</summary>
        public long Operation { get; }

        public int SoundId { get; }
        public MergeSoundOutcome Outcome { get; }

        /// <summary>本进程里所有声音记录的序号，从 1 起递增，同帧也能分先后。</summary>
        public long Sequence { get; }

        public int Frame { get; }

        /// <summary>记录时的 <see cref="UnityEngine.Time.unscaledTimeAsDouble"/>（秒）。</summary>
        public double Time { get; }

        public override string ToString() =>
            $"[BoardSound] cause={Cause} op={Operation} id={SoundId} outcome={Outcome} seq={Sequence} frame={Frame} t={Time:0.000}";
    }

    /// <summary>
    /// 棋盘页声音与触感的统一出口：按客户端配置（<see cref="BoardFeedbackConfigMgr"/>）把反馈意图换成界面音效（遵循界面音效开关）
    /// 与触感请求（<see cref="DeviceHaptics"/>），音效与触感各有独立使能。每条声音请求的去向（发起、实际起播、通道拒播、静音、取消、失败）
    /// 和每次触感请求的结果都写一条 Info 日志，并发给 <see cref="SoundRecorded"/> / <see cref="HapticRecorded"/>。
    /// 音频首次用到时异步加载，加载绑定本页：<see cref="Cancel"/>（跳到终态）或关页后加载完也不播；加载过的留到关页再卸载，
    /// 之后同帧起播。不抢其他界面的声道、不排队补播。
    /// 棋盘页各窗口经 <see cref="MergeSounds"/> 播的其余音效也在 <see cref="SoundRecorded"/> 里记一条发起（<see cref="MergeSoundCause.Window"/>）。
    /// </summary>
    internal sealed class MergeFeedbackOutput : IDisposable
    {
        private static BoardFeedbackSettings s_testSettings;
        private static long s_sequence;

        /// <summary>
        /// 每条声音请求的去向，按发生顺序（<see cref="MergeSoundRecord.Sequence"/> 递增）：棋盘反馈的发起与各去向，
        /// 以及其他界面音效的发起。测试的播放记录端订阅它，按 <see cref="MergeSoundRecord.Cause"/> 分类。
        /// </summary>
        internal static event Action<MergeSoundRecord> SoundRecorded;

        /// <summary>每次触感请求的结果（含关闭时的 Disabled）。</summary>
        internal static event Action<HapticReport> HapticRecorded;

        /// <summary>每次发射产物落地查到的档位（0 为未命中），按发生顺序。</summary>
        internal static event Action<MergeFeedback, int> LandingRecorded;

        /// <summary>受控测试换一份反馈配置；传 null 恢复正式配置。</summary>
        internal static void OverrideForTests(BoardFeedbackSettings settings) => s_testSettings = settings;

        private static BoardFeedbackSettings Settings => s_testSettings ?? BoardFeedbackConfigMgr.Instance.Settings;

        // 本页加载过的音频，关页时卸载。
        private readonly Dictionary<int, AudioClip> m_clips = new();
        // 交给音频模块、还没起播的请求（声道被低优先级声音占着、在渐出时排在它后面）。
        private readonly List<(MergeSoundCause Cause, long Operation, int SoundId, AudioSourceAgent Agent, AudioClip Clip)> m_waiting =
            new();
        private CancellationTokenSource m_cancel = new();
        private bool m_disposed;

        /// <summary>
        /// 成功发射：每枚起飞播发射音效，主产物按点击或自动补位的档位震一次；合成：按源等级播合成音效并震一次。
        /// 在会话提交的回调里调用：出错只记日志、不抛出，表现、兑现和之后的提交照常。
        /// </summary>
        public void Play(MergeFeedback feedback)
        {
            try
            {
                var settings = Settings;
                var config = settings.Config;
                bool merge = feedback.Kind == MergeFeedbackKind.Merge;
                PlaySound(merge ? MergeSoundCause.Merge : MergeSoundCause.Emit,
                    merge ? settings.MergeSound(feedback.SourceLevel) : config.EmitSound, feedback.Operation);
                if (feedback.First)
                    Vibrate(merge ? config.MergeHaptic
                        : feedback.Command == MergeCommandType.TapEmitter ? config.TapEmitHaptic : config.AutoEmitHaptic,
                        feedback.Operation);
            }
            catch (Exception error)
            {
                DLogger.Error($"棋盘反馈出错（{feedback}）：{error}");
            }
        }

        /// <summary>
        /// 发射产物落地（<see cref="MergeFeedbackKind.Land"/>）：按起飞时的发射器与产物查特殊落地组合，命中时播特殊落地音效一次（不震），
        /// 返回档位交给界面显示高档粒子与飘字；未命中返回 null。每次落地写一条 Info 日志并发给 <see cref="LandingRecorded"/>（档位 0 为未命中）。
        /// 出错只记日志、返回 null，落地与解锁照常。
        /// </summary>
        public BoardLandingTierConfig Land(MergeFeedback feedback)
        {
            try
            {
                var settings = Settings;
                bool hit = settings.TryGetLanding(feedback.EmitterId, feedback.Piece, out var tier);
                DLogger.Info($"[BoardLanding] op={feedback.Operation} emitter={feedback.EmitterId} piece={feedback.Piece} " +
                             $"cell={feedback.Cell} tier={(hit ? tier.Tier : 0)} frame={Time.frameCount}");
                LandingRecorded?.Invoke(feedback, hit ? tier.Tier : 0);
                if (!hit)
                    return null;
                PlaySound(MergeSoundCause.SpecialLanding, settings.Config.SpecialLandingSound, feedback.Operation);
                return tier;
            }
            catch (Exception error)
            {
                DLogger.Error($"棋盘特殊落地反馈出错（{feedback}）：{error}");
                return null;
            }
        }

        /// <summary>
        /// 拒绝（充能中、满盘、满包）、前台自然恢复、跳过充能：按配置的音效引用播一次，不震。出错只记日志、不抛出。
        /// </summary>
        public void Cue(MergeSoundCause cause, long operation)
        {
            try
            {
                var config = Settings.Config;
                int soundId = cause switch
                {
                    MergeSoundCause.ChargingRejected => config.ChargingRejectSound,
                    MergeSoundCause.BoardFullRejected => config.BoardFullRejectSound,
                    MergeSoundCause.BagFullRejected => config.BagFullRejectSound,
                    MergeSoundCause.ChargeRecovered => config.ChargeRecoveredSound,
                    MergeSoundCause.ChargeSkipped => config.ChargeSkippedSound,
                    _ => throw new ArgumentOutOfRangeException(nameof(cause), cause, "不是界面逻辑给出的声音意图")
                };
                PlaySound(cause, soundId, operation);
            }
            catch (Exception error)
            {
                DLogger.Error($"棋盘声音意图出错（{cause} op={operation}）：{error}");
            }
        }

        /// <summary>按界面音效播一条音效；音效配置关着时不发起。</summary>
        public void PlaySound(MergeSoundCause cause, int soundId, long operation)
        {
            if (!Settings.Config.SoundEnabled)
                return;
            Record(cause, operation, soundId, MergeSoundOutcome.Requested);
            if (m_clips.TryGetValue(soundId, out var clip))
                Start(cause, operation, soundId, clip);
            else
                LoadAndStart(cause, operation, soundId, m_cancel.Token).Forget();
        }

        /// <summary>棋盘页其他界面音效的发起（<see cref="MergeSounds.Play"/>）：只记一条 <see cref="MergeSoundOutcome.Requested"/>。</summary>
        internal static void RecordWindow(int soundId) => Record(MergeSoundCause.Window, 0, soundId, MergeSoundOutcome.Requested);

        /// <summary>按档位请求一次触感；档位为关时不请求，触感配置关着时请求结果为 Disabled、不碰设备。</summary>
        public void Vibrate(BoardHapticLevel level, long operation)
        {
            var settings = Settings;
            var preset = settings.Haptic(level);
            if (preset == null)
                return;
            var report = DeviceHaptics.Request(operation, level.ToString(), settings.Config.HapticsEnabled, preset.DurationMs,
                preset.Amplitude);
            HapticRecorded?.Invoke(report);
        }

        /// <summary>每帧：交给音频模块后还没起播的请求，起播时记下。</summary>
        public void Tick()
        {
            for (int i = 0; i < m_waiting.Count; i++)
            {
                var (cause, operation, soundId, agent, clip) = m_waiting[i];
                if (Playing(agent, clip))
                    Record(cause, operation, soundId, MergeSoundOutcome.Started);
                else if (agent.IsFree)
                    Record(cause, operation, soundId, MergeSoundOutcome.Rejected);
                else
                    continue;
                m_waiting.RemoveAt(i--);
            }
        }

        /// <summary>跳到终态：还在加载、还没起播的请求都取消，已在播的照常播完。</summary>
        public void Cancel()
        {
            m_cancel.Cancel();
            m_cancel.Dispose();
            m_cancel = new CancellationTokenSource();
            foreach (var (cause, operation, soundId, agent, _) in m_waiting)
            {
                agent.Stop();
                Record(cause, operation, soundId, MergeSoundOutcome.Cancelled);
            }
            m_waiting.Clear();
        }

        public void Dispose()
        {
            Cancel();
            m_disposed = true;
            foreach (var clip in m_clips.Values)
                GameModule.ResourceModule.UnloadAsset(clip);
            m_clips.Clear();
        }

        // 正式配置的音效引用由 Luban 核对；音效表里没有（受控配置）按加载失败记。
        private async UniTaskVoid LoadAndStart(MergeSoundCause cause, long operation, int soundId, CancellationToken token)
        {
            if (!SoundConfigMgr.Instance.TryGetValue(soundId, out var sound))
            {
                Record(cause, operation, soundId, MergeSoundOutcome.Failed);
                return;
            }
            var clip = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(sound.Location, token);
            if (token.IsCancellationRequested || m_disposed)
            {
                if (clip != null)
                    GameModule.ResourceModule.UnloadAsset(clip);
                Record(cause, operation, soundId, MergeSoundOutcome.Cancelled);
                return;
            }
            if (clip == null)
            {
                Record(cause, operation, soundId, MergeSoundOutcome.Failed);
                return;
            }
            // 同一条音效同时加载了两次：留先到的那份。
            if (!m_clips.TryAdd(soundId, clip))
            {
                GameModule.ResourceModule.UnloadAsset(clip);
                clip = m_clips[soundId];
            }
            Start(cause, operation, soundId, clip);
        }

        // 音频已加载：同步交给音频模块，声道满载时由它拒绝。
        private void Start(MergeSoundCause cause, long operation, int soundId, AudioClip clip)
        {
            var agent = SoundConfigMgr.Instance.Play(soundId, AudioType.UISound, isAsync: false);
            if (agent == null)
            {
                Record(cause, operation, soundId,
                    GameModule.AudioModule.UISoundEnable ? MergeSoundOutcome.Rejected : MergeSoundOutcome.Muted);
                return;
            }
            if (Playing(agent, clip))
                Record(cause, operation, soundId, MergeSoundOutcome.Started);
            else
                m_waiting.Add((cause, operation, soundId, agent, clip));
        }

        private static bool Playing(AudioSourceAgent agent, AudioClip clip) =>
            agent.AudioSource != null && agent.AudioSource.isPlaying && agent.AudioSource.clip == clip;

        private static void Record(MergeSoundCause cause, long operation, int soundId, MergeSoundOutcome outcome)
        {
            var record = new MergeSoundRecord(cause, operation, soundId, outcome, ++s_sequence, Time.frameCount,
                Time.unscaledTimeAsDouble);
            DLogger.Info(record.ToString());
            SoundRecorded?.Invoke(record);
        }
    }
}
