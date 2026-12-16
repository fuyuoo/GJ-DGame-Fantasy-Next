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
    /// 与触感请求（<see cref="DeviceHaptics"/>），音效与触感各有独立使能；正式配置有误时（装配时已报过错）不出声震。
    /// 棋盘反馈每条声音请求的去向（发起、实际起播、通道拒播、静音、取消、失败）和每次触感请求的结果都写一条 Info 日志，
    /// 并发给 <see cref="SoundRecorded"/> / <see cref="HapticRecorded"/>。
    /// 音频首次用到时异步加载，加载绑定本页：<see cref="Cancel"/>（跳到终态）或关页后加载完也不播；加载过的留到关页再卸载，
    /// 之后同帧起播。不抢其他界面的声道、不排队补播。
    /// 棋盘页各窗口经 <see cref="MergeSounds"/> 播的其余音效也在 <see cref="SoundRecorded"/> 里记一条发起（<see cref="MergeSoundCause.Window"/>），不写日志。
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

        /// <summary>受控测试换一份反馈配置（null 为正式配置），返回的作用域释放时换回之前的；用例写 <c>using</c>。</summary>
        internal static IDisposable OverrideForTests(BoardFeedbackSettings settings)
        {
            var scope = new SettingsScope(s_testSettings);
            s_testSettings = settings;
            return scope;
        }

        // 正式配置有误时为 null。
        private static BoardFeedbackSettings Settings => s_testSettings ?? BoardFeedbackConfigMgr.Instance.Settings;

        /// <summary>
        /// 界面反馈入口的兜底：调用发生在会话提交与表现落地的回调里，声音、设备或特效出错只记日志、不抛出，
        /// 兑现、解锁和之后的提交照常。音频加载失败、设备异常和配置错误在下层已转成记录或报过错，这里只兜编程错误。
        /// </summary>
        public static void Guard(object what, Action body)
        {
            try
            {
                body();
            }
            catch (Exception error)
            {
                DLogger.Error($"棋盘反馈出错（{what}）：{error}");
            }
        }

        // 本页加载过的音频，关页时卸载。
        private readonly Dictionary<int, AudioClip> m_clips = new();
        // 交给音频模块、还没起播的请求（声道被低优先级声音占着、在渐出时排在它后面）。
        private readonly List<(SoundRequest Request, AudioSourceAgent Agent, AudioClip Clip)> m_waiting = new();
        // 首次加载的取消只绑定本页，不单独绑定操作：操作失效的路径（快照恢复、服务器纠正、切后台、关页）都经界面逻辑跳到终态，
        // 再由界面调 Cancel。以后若有不经跳到终态的单条撤销，须在这里补按操作取消。
        private CancellationTokenSource m_cancel = new();
        private bool m_disposed;

        /// <summary>
        /// 成功发射：每枚起飞播发射音效，主产物按点击或自动补位的档位震一次；合成：按源等级播合成音效并震一次。
        /// </summary>
        public void Play(MergeFeedback feedback)
        {
            if (Settings is not { } settings)
                return;
            var cause = feedback.Kind == MergeFeedbackKind.Merge ? MergeSoundCause.Merge : MergeSoundCause.Emit;
            PlaySound(settings, new SoundRequest(cause, feedback.Operation, SoundOf(settings, cause, feedback.SourceLevel)));
            if (feedback.First)
                Vibrate(settings, HapticOf(settings.Config, feedback), feedback.Operation);
        }

        /// <summary>
        /// 发射产物落地（<see cref="MergeFeedbackKind.Land"/>）：按起飞时的发射器与产物查特殊落地组合，命中时播特殊落地音效一次（不震），
        /// 返回档位交给界面显示高档粒子与飘字；未命中返回 null。每次落地写一条 Info 日志并发给 <see cref="LandingRecorded"/>（档位 0 为未命中）。
        /// </summary>
        public BoardLandingTierConfig Land(MergeFeedback feedback)
        {
            if (Settings is not { } settings)
                return null;
            bool hit = settings.TryGetLanding(feedback.EmitterId, feedback.Piece, out var tier);
            DLogger.Info($"[BoardLanding] op={feedback.Operation} emitter={feedback.EmitterId} piece={feedback.Piece} " +
                         $"cell={feedback.Cell} tier={(hit ? tier.Tier : 0)} frame={Time.frameCount}");
            LandingRecorded?.Invoke(feedback, hit ? tier.Tier : 0);
            if (!hit)
                return null;
            PlaySound(settings, new SoundRequest(MergeSoundCause.SpecialLanding, feedback.Operation,
                SoundOf(settings, MergeSoundCause.SpecialLanding)));
            return tier;
        }

        /// <summary>拒绝（充能中、满盘、满包）、前台自然恢复、跳过充能：按配置的音效引用播一次，不震。</summary>
        public void Cue(MergeSoundCause cause, long operation)
        {
            if (Settings is { } settings)
                PlaySound(settings, new SoundRequest(cause, operation, SoundOf(settings, cause)));
        }

        /// <summary>棋盘页其他界面音效的发起（<see cref="MergeSounds.Play"/>）：只记一条 <see cref="MergeSoundOutcome.Requested"/>。</summary>
        internal static void RecordWindow(int soundId) =>
            Record(new SoundRequest(MergeSoundCause.Window, 0, soundId), MergeSoundOutcome.Requested);

        /// <summary>每帧：交给音频模块后还没起播的请求，起播时记下。</summary>
        public void Tick()
        {
            for (int i = 0; i < m_waiting.Count; i++)
            {
                var (request, agent, clip) = m_waiting[i];
                if (Playing(agent, clip))
                    Record(request, MergeSoundOutcome.Started);
                else if (agent.IsFree)
                    Record(request, MergeSoundOutcome.Rejected);
                else
                    continue;
                m_waiting.RemoveAt(i--);
            }
        }

        /// <summary>跳到终态：还在加载、还没起播的请求都取消，已在播的照常播完。</summary>
        public void Cancel()
        {
            if (m_disposed)
                return;
            m_cancel.Cancel();
            m_cancel.Dispose();
            m_cancel = new CancellationTokenSource();
            CancelWaiting();
        }

        public void Dispose()
        {
            if (m_disposed)
                return;
            m_disposed = true;
            m_cancel.Cancel();
            m_cancel.Dispose();
            CancelWaiting();
            foreach (var clip in m_clips.Values)
                GameModule.ResourceModule.UnloadAsset(clip);
            m_clips.Clear();
        }

        // 起因 → 音效：合成按源等级取，其余各取配置的一条。
        private static int SoundOf(BoardFeedbackSettings settings, MergeSoundCause cause, int sourceLevel = 0)
        {
            var config = settings.Config;
            return cause switch
            {
                MergeSoundCause.Emit => config.EmitSound,
                MergeSoundCause.Merge => settings.MergeSound(sourceLevel),
                MergeSoundCause.SpecialLanding => config.SpecialLandingSound,
                MergeSoundCause.ChargingRejected => config.ChargingRejectSound,
                MergeSoundCause.BoardFullRejected => config.BoardFullRejectSound,
                MergeSoundCause.BagFullRejected => config.BagFullRejectSound,
                MergeSoundCause.ChargeRecovered => config.ChargeRecoveredSound,
                MergeSoundCause.ChargeSkipped => config.ChargeSkippedSound,
                _ => throw new ArgumentOutOfRangeException(nameof(cause), cause, "不是棋盘反馈的声音起因")
            };
        }

        // 一次成功操作的触感档位：合成一档，发射按点击或自动补位。
        private static BoardHapticLevel HapticOf(BoardFeedbackConfig config, MergeFeedback feedback) =>
            feedback.Kind == MergeFeedbackKind.Merge ? config.MergeHaptic
            : feedback.Command == MergeCommandType.TapEmitter ? config.TapEmitHaptic
            : config.AutoEmitHaptic;

        // 按界面音效播一条音效；音效配置关着或已关页时不发起。
        private void PlaySound(BoardFeedbackSettings settings, SoundRequest request)
        {
            if (m_disposed || !settings.Config.SoundEnabled)
                return;
            Record(request, MergeSoundOutcome.Requested);
            if (m_clips.TryGetValue(request.SoundId, out var clip))
                Start(request, clip);
            else
                LoadAndStart(request, m_cancel.Token).Forget();
        }

        // 按档位请求一次触感；档位为关时不请求，触感配置关着时请求结果为 Disabled、不碰设备。
        private static void Vibrate(BoardFeedbackSettings settings, BoardHapticLevel level, long operation)
        {
            var preset = settings.Haptic(level);
            if (preset == null)
                return;
            var report = DeviceHaptics.Request(operation, level.ToString(), settings.Config.HapticsEnabled, preset.DurationMs,
                preset.Amplitude);
            HapticRecorded?.Invoke(report);
        }

        private void CancelWaiting()
        {
            foreach (var (request, agent, _) in m_waiting)
            {
                agent.Stop();
                Record(request, MergeSoundOutcome.Cancelled);
            }
            m_waiting.Clear();
        }

        // 正式配置的音效引用由 Luban 核对；音效表里没有（受控配置）按加载失败记。
        private async UniTaskVoid LoadAndStart(SoundRequest request, CancellationToken token)
        {
            if (!SoundConfigMgr.Instance.TryGetValue(request.SoundId, out var sound))
            {
                Record(request, MergeSoundOutcome.Failed);
                return;
            }
            var clip = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(sound.Location, token);
            if (token.IsCancellationRequested || m_disposed)
            {
                if (clip != null)
                    GameModule.ResourceModule.UnloadAsset(clip);
                Record(request, MergeSoundOutcome.Cancelled);
                return;
            }
            if (clip == null)
            {
                Record(request, MergeSoundOutcome.Failed);
                return;
            }
            // 同一条音效同时加载了两次：留先到的那份。
            if (!m_clips.TryAdd(request.SoundId, clip))
            {
                GameModule.ResourceModule.UnloadAsset(clip);
                clip = m_clips[request.SoundId];
            }
            Start(request, clip);
        }

        // 音频已加载：同步交给音频模块，声道满载时由它拒绝。
        private void Start(SoundRequest request, AudioClip clip)
        {
            var agent = SoundConfigMgr.Instance.Play(request.SoundId, AudioType.UISound, isAsync: false);
            if (agent == null)
            {
                // 音频已在本页缓存，音效开着时返回 null 按声道满载记拒播；音频模块内部的其他失败也会记成拒播，只影响诊断。
                Record(request, GameModule.AudioModule.UISoundEnable ? MergeSoundOutcome.Rejected : MergeSoundOutcome.Muted);
                return;
            }
            if (Playing(agent, clip))
                Record(request, MergeSoundOutcome.Started);
            else
                m_waiting.Add((request, agent, clip));
        }

        private static bool Playing(AudioSourceAgent agent, AudioClip clip) =>
            agent.AudioSource != null && agent.AudioSource.isPlaying && agent.AudioSource.clip == clip;

        private static void Record(SoundRequest request, MergeSoundOutcome outcome)
        {
            var record = new MergeSoundRecord(request.Cause, request.Operation, request.SoundId, outcome, ++s_sequence, Time.frameCount,
                Time.unscaledTimeAsDouble);
            // 其他界面音效只给记录端，不逐次写日志。
            if (request.Cause != MergeSoundCause.Window)
                DLogger.Info(record.ToString());
            SoundRecorded?.Invoke(record);
        }

        /// <summary>一条声音请求：起因、操作序号与音效 ID。</summary>
        private readonly struct SoundRequest
        {
            public SoundRequest(MergeSoundCause cause, long operation, int soundId)
            {
                Cause = cause;
                Operation = operation;
                SoundId = soundId;
            }

            public MergeSoundCause Cause { get; }
            public long Operation { get; }
            public int SoundId { get; }
        }

        private sealed class SettingsScope : IDisposable
        {
            private readonly BoardFeedbackSettings m_previous;

            public SettingsScope(BoardFeedbackSettings previous) => m_previous = previous;

            public void Dispose() => s_testSettings = m_previous;
        }
    }
}
