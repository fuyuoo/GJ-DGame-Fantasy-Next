using System;
using System.IO;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    internal sealed partial class OnlineMergeBoardSession : IMergeBoardSession, IDisposable
    {
        private readonly GameClient m_client;
        private readonly MergeClock m_clock = new();
        private string PlayVersion => Rules.PlayVersion;
        // 与 GM 面板的入口（GmCmdHandler）同一条件 ClientGM.OnlineAllowed：开发环境且非内测时本地照常预测 GM 指令；
        // 内测和正式包在预测前拒绝，不进待确认。服务器不在开发环境时也会拒绝，重放对不上，按数据不一致恢复快照。
        private readonly MergeConfirmationLedger m_ledger = new(ClientGM.OnlineAllowed);
        private readonly MergeSyncWait m_syncWait = new();
        private string m_branch;
        // 服务器已不认 m_branch（离线期间别的设备开局过两次以上，或规则切换时已结清关闭）：换上新分支前都以空分支开局，仍是局内恢复。
        private bool m_branchClosed;
        // 没同步完的操作的本机文件。
        private readonly MergeBacklogStore m_store;
        private bool m_commandTimedOut;
        private bool m_openTimedOut;
        private bool m_sending;
        private readonly MergeResendBackoff m_backoff = new();
        // 第几次退避等待：等待期间已经重发过（玩家点重试、重连后又失败）时，旧的等待到点作废。
        private int m_resendWait;
        private bool m_reconnecting;
        // 正在进行或等着间隔的一轮作废，要立即重来。
        private bool m_restart;
        // 下一轮重连的时刻（真实秒）。
        private double m_nextRoundAt;
        // 断线后还没恢复；这次断线已经提示过。
        private bool m_lost;
        private bool m_lostShown;
        private readonly MergeNetworkWatch m_network = new(MergeDevice.NetworkKind());
        private bool m_disposed;

        /// <summary>多久看一次网络类型、存一次变过的积压。</summary>
        private const int WATCH_INTERVAL = 500;
        /// <summary>登录时本机文件读不出，隔多久再读；共等约 1 秒。</summary>
        private const int READ_INTERVAL = 250;

        /// <param name="backlogPath">本次登录的账号在本机存没同步完的操作的文件。</param>
        public OnlineMergeBoardSession(GameClient client, string backlogPath)
        {
            m_client = client;
            m_store = new MergeBacklogStore(backlogPath);
            GameEventHelper.AddEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
            DGame.Utility.UnityUtil.AddOnApplicationPauseListener(OnApplicationPause);
            Watch().Coroutine();
        }

        public MergeRules Rules { get; } = MergeBoardTables.Rules;
        public EMergeSessionStatus Status { get; private set; }
        public ESessionFailure Failure { get; private set; }
        public int PendingCount => m_ledger.PendingCount;
        public bool SyncDelayed => Status == EMergeSessionStatus.Ready &&
            m_syncWait.Exceeds(TbFuncParamConfig.SyncHintDelay / 1000.0, UnityEngine.Time.realtimeSinceStartupAsDouble);
        public bool? NeedsReplay { get; private set; } = false;
        public bool DroppedPending { get; private set; }
        public MergeSavedProgress? SavedProgress { get; private set; }
        public string Notice => null;
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanSubmit => !m_disposed && !SwitchPaused && m_ledger.CanSubmit &&
            Status is EMergeSessionStatus.Ready or EMergeSessionStatus.Disconnected or EMergeSessionStatus.Recovering
                or EMergeSessionStatus.RecoveryFailed or EMergeSessionStatus.AwaitingCommandRetry;
        public bool CanRetry => Status is EMergeSessionStatus.OpenFailed or EMergeSessionStatus.RecoveryFailed
            or EMergeSessionStatus.AwaitingCommandRetry or EMergeSessionStatus.VersionUnknown or EMergeSessionStatus.ReconnectRequired;
        public IMergeQuery State => m_ledger.State;

        /// <summary>开局报告的实际装载发布号：当前生效的资源清单版本，已下载的候选不算。</summary>
        internal static string LoadedReleaseId => GameModule.ResourceModule.GetPackageVersion();

        public long LogicalTime => m_clock.Now;

        public IMergeQuery Project() => m_ledger.Project(LogicalTime);

        public async FTask<bool> OpenForLoginAsync()
        {
            if (Status == EMergeSessionStatus.Idle)
                await OpenAsync();
            // 上次没同步完的操作接上后立即接着发，不等玩家操作。
            SendPending().Coroutine();
            return Status == EMergeSessionStatus.Ready;
        }

        public void Retry()
        {
            if (m_disposed || !CanRetry)
                return;

            if (Status == EMergeSessionStatus.AwaitingCommandRetry)
            {
                m_backoff.Reset();
                Resend();
                return;
            }

            // 版本暂停与提示重连：重新开局协商（未连接时先进 Gate），待确认操作按原序号在协商通过后补发。
            if (Status is EMergeSessionStatus.OpenFailed or EMergeSessionStatus.VersionUnknown or EMergeSessionStatus.ReconnectRequired)
                ResumeAsync().Coroutine();
            else
                m_nextRoundAt = 0;
        }

        private async FTask ResumeAsync()
        {
            await OpenAsync();
            if (Status == EMergeSessionStatus.Ready)
                await SendPending();
        }

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            rejection = default;
            if (!CanSubmit)
                return false;

            var outcome = m_ledger.Submit(command, m_clock.Now);
            rejection = outcome.Rejection;
            if (outcome.Accepted)
            {
                OnBacklogChanged();
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardCommitted(this,
                    new MergeCommitted(command, outcome.Events, m_ledger.State));
            }
            SendPending().Coroutine();
            return true;
        }

        private void OnBacklogChanged()
        {
            m_syncWait.Track(m_ledger.PendingCount, UnityEngine.Time.realtimeSinceStartupAsDouble);
            m_store.MarkChanged(m_ledger);
            // 全部确认后立即删文件，免得这时被杀，下次误报没同步；还有积压时由 Watch 合并着写。
            if (m_ledger.PendingCount == 0)
            {
                SaveInBackground().Forget();
                m_receiptDue = true;
            }
        }

        /// <summary>积压变过才写；写失败只记日志，下次变化再写。</summary>
        private async UniTaskVoid SaveInBackground()
        {
            var write = m_store.TakeWrite(m_ledger);
            if (write == null)
                return;

            await UniTask.SwitchToThreadPool();
            Save(write);
        }

        /// <summary>切后台、会话释放时在主线程写完最新的积压。</summary>
        private void SaveNow() => Save(() => m_store.SaveNow(m_ledger));

        private static void Save(Action write)
        {
            try
            {
                write();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // 可能在后台线程，DLogger 只能在主线程用。
                UnityEngine.Debug.LogError($"没同步完的操作写不到本机：{error.Message}");
            }
        }

        /// <summary>首次开局：读本机存下的积压，没有文件时为空。重试后仍读不出时按步数未知返回，文件留着，下次登录再读。</summary>
        private async FTask<MergeSavedBacklog?> ReadSavedAsync()
        {
            try
            {
                return await m_store.ReadAsync(Rules, () => UniTask.Delay(READ_INTERVAL, DelayType.Realtime).AsTask());
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DLogger.Error("没同步完的操作读不出：{0}", error.Message);
                return default(MergeSavedBacklog);
            }
        }

        private async FTask SendPending()
        {
            if (m_sending)
                return;

            m_sending = true;
            try
            {
                while (!m_disposed && m_client.IsStatusEnter && Status == EMergeSessionStatus.Ready &&
                       m_ledger.PendingCount > 0)
                {
                    string branch = m_branch;
                    var batch = m_ledger.TakeBatch();
                    long sequence = batch[^1].Sequence;
                    using var request = C2G_MergeCommandRequest.Create(autoReturn: false);
                    request.PlayVersion = PlayVersion;
                    request.Branch = branch;
                    foreach (var (number, time, command) in batch)
                        request.Commands.Add(MergeCommandEncoder.Encode(number, time, command));
                    var (result, timedOut) = await m_client.CallWithDeadlineAsync(request,
                        disconnectOnTimeout: m_commandTimedOut);
                    using var message = result;
                    if (m_disposed || Status != EMergeSessionStatus.Ready)
                        return;
                    // 等待期间已换上新分支：余下的在新分支上接着发。
                    if (branch != m_branch)
                        continue;

                    m_commandTimedOut = timedOut;
                    // 第一次超时立即在原连接上重发；第二次超时时连接已断开，由重连补发（上面已返回）。
                    if (timedOut)
                        continue;

                    // 途中断线时空结果先到、断开通知随后才到：让出一帧，断线由重连补发，不计入退避。
                    if (message == null)
                    {
                        await UniTask.Yield();
                        if (m_disposed || Status != EMergeSessionStatus.Ready || branch != m_branch)
                            return;
                    }

                    if (message is not G2C_MergeCommandResponse { ErrorCode: 0 } response)
                    {
                        ResendAfterBackoff().Coroutine();
                        return;
                    }

                    if (response.Status == MergePlayStatus.VersionMismatch)
                    {
                        var refused = Verdict(response.Status, response.Target);
                        // 整批放行的那一小段服务器不收操作，不是错版。
                        if (refused == EMergeVersionVerdict.Reconnect)
                        {
                            ResendAfterBackoff().Coroutine();
                            return;
                        }
                        StopForVersion(refused);
                        if (refused == EMergeVersionVerdict.UpdateRelogin && response.Target.Generation > 0)
                            AskKeptAsync(TargetOf(response.Target)).Coroutine();
                        return;
                    }

                    if (response.Status == MergePlayStatus.NotAuthenticated)
                    {
                        m_client.Disconnect();
                        return;
                    }

                    // 有缺号时先取服务器快照，补交仍属于当前棋盘的指令。
                    if (response.Status is MergePlayStatus.BranchClosed or MergePlayStatus.SequenceGap)
                    {
                        await OpenAsync();
                        continue;
                    }

                    // 永久失败，重发也不会成功：放弃积压，按服务器快照恢复并提示重做。
                    if (response.Status is MergePlayStatus.UnsupportedCommand or MergePlayStatus.InvalidSequence)
                    {
                        m_ledger.Abandon();
                        await OpenAsync();
                        continue;
                    }

                    if (response.Status != MergePlayStatus.Success || response.Sequence != sequence ||
                        response.Snapshot?.ConfirmedSequence != sequence || response.Rejections.Count != batch.Length)
                    {
                        ResendAfterBackoff().Coroutine();
                        return;
                    }

                    // 确认属于另一套规则，不能记入本账本。
                    if (response.PlayVersion != PlayVersion)
                    {
                        StopForVersion(Verdict(MergePlayStatus.VersionMismatch, response.Target));
                        return;
                    }

                    // 服务端因逻辑时间倒退或超前拒绝时，账本的重放结果对不上，同样按数据不一致恢复快照。
                    if (!m_ledger.Confirm(response.Rejections, response.Snapshot.Digest))
                    {
                        await OpenAsync();
                        continue;
                    }

                    OnBacklogChanged();
                    m_backoff.Reset();
                    GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
                    // 先记下这一批的原确认，再看同一回包里的目标：不能继续就停下，剩余的待确认操作留在账本里。
                    var verdict = Verdict(response.Status, response.Target);
                    if (verdict == EMergeVersionVerdict.Settle)
                    {
                        BeginSwitch(TargetOf(response.Target), login: false);
                    }
                    else if (verdict != EMergeVersionVerdict.Continue)
                    {
                        StopForVersion(verdict);
                        return;
                    }
                }
            }
            finally
            {
                m_sending = false;
            }
        }

        /// <summary>存档失败、回错误或确认不完整：等一段逐次加长的间隔后自动重发，等待期间新指令照常排队。</summary>
        private async FTask ResendAfterBackoff()
        {
            int wait = ++m_resendWait;
            SetStatus(EMergeSessionStatus.AwaitingCommandRetry);
            await UniTask.Delay(m_backoff.Next(), DelayType.Realtime);
            if (wait == m_resendWait)
                Resend();
        }

        /// <summary>结束退避等待并立即重发；等待期间已断线、恢复或释放时不做事。</summary>
        private void Resend()
        {
            m_resendWait++;
            if (m_disposed || Status != EMergeSessionStatus.AwaitingCommandRetry)
                return;

            SetStatus(EMergeSessionStatus.Ready);
            SendPending().Coroutine();
        }

        private async FTask OpenAsync()
        {
            m_opening++;
            try
            {
                await OpenOnceAsync();
            }
            finally
            {
                m_opening--;
            }
            if (m_opening == 0 && m_heldNotice is { } notice)
            {
                m_heldNotice = null;
                if (!m_disposed)
                    OnNotice(notice);
            }
        }

        private async FTask OpenOnceAsync()
        {
            bool recovering = !string.IsNullOrEmpty(m_branch);
            Failure = ESessionFailure.None;
            // 断线后的各轮重连保持断开时的状态，界面文字只在第一轮失败时换一次。
            if (!m_reconnecting)
                SetStatus(recovering ? EMergeSessionStatus.Recovering : EMergeSessionStatus.Opening);
            if (!m_client.IsStatusEnter)
            {
                // 首次开局紧跟在 Gate 回包后面，不重进 Gate；连接已不在就按失败处理。
                if (!recovering)
                {
                    FailOpen(recovering, SessionFailure.OfOpenDrop(timedOut: false, m_client.DropReason));
                    return;
                }

                m_commandTimedOut = false;
                m_openTimedOut = false;
                var entry = await LoginNetMgr.Instance.AuthenticateGateAsync(abandoned: () => m_restart || m_disposed);
                // 授权被明确拒绝（邀请撤销等）：回登录页，会话随之释放，不再重连、不再预测，积压连同本机文件一并丢弃。
                if (entry == GateEntry.Rejected && !m_disposed)
                {
                    m_ledger.ClearPending();
                    m_store.MarkChanged(m_ledger);
                    LoginNetMgr.Instance.ExpireLogin();
                    return;
                }
                if (entry != GateEntry.Entered)
                {
                    FailOpen(recovering, ESessionFailure.None);
                    return;
                }
            }

            if (m_disposed)
                return;

            using var request = C2G_OpenMergeRequest.Create(autoReturn: false);
            request.PlayVersion = PlayVersion;
            request.PreviousBranch = m_branchClosed || m_branch == null ? string.Empty : m_branch;
            request.ReleaseId = LoadedReleaseId;
            request.HostVersion = UnityEngine.Application.version;
            request.ProtocolVersion = MergeVersionCheck.ProtocolVersion;
            var (result, timedOut) = await m_client.CallWithDeadlineAsync(request, disconnectOnTimeout: m_openTimedOut);
            using var message = result;
            if (m_disposed)
                return;

            m_openTimedOut = timedOut;
            var response = message as G2C_OpenMergeResponse;
            if (!m_client.IsStatusEnter || response == null)
            {
                // 断开的原因比空回包晚到，让出一帧再读；局内重连不看原因，不等。
                if (!recovering && !timedOut)
                {
                    await UniTask.Yield();
                    if (m_disposed)
                        return;
                }
                FailOpen(recovering, SessionFailure.OfOpenDrop(timedOut, m_client.DropReason));
                return;
            }

            if (response.ErrorCode != 0)
            {
                FailOpen(recovering, SessionFailure.OfOpen(response.ErrorCode, response.Status));
                return;
            }

            // 目标与实际装载版本匹配才读快照；错版、目标缺失时不换分支、不采用快照。
            MergeSwitchTarget? settle = null;
            if (response.Status is MergePlayStatus.Success or MergePlayStatus.VersionMismatch)
            {
                var verdict = Verdict(response.Status, response.Target);
                if (verdict == EMergeVersionVerdict.Settle && response.Status == MergePlayStatus.Success)
                {
                    settle = TargetOf(response.Target);
                }
                else if (verdict == EMergeVersionVerdict.Settle ||
                         verdict == EMergeVersionVerdict.UpdateRelogin && response.Target.Generation > 0)
                {
                    await ResolveClosedAsync(verdict, TargetOf(response.Target), recovering);
                    return;
                }
                // 服务器暂时不能处理：局内保留积压、稍后再来；登录时停下，由登录页提示。
                else if (verdict == EMergeVersionVerdict.Reconnect && recovering)
                {
                    FailOpen(recovering, ESessionFailure.None);
                    return;
                }
                else if (verdict != EMergeVersionVerdict.Continue)
                {
                    StopForVersion(verdict);
                    return;
                }
            }

            // 旧分支已被别的设备挤掉：立即以空分支再开一次局，积压照样和快照核对。
            if (response.Status == MergePlayStatus.BranchClosed && recovering && !m_branchClosed)
            {
                m_branchClosed = true;
                await OpenAsync();
                return;
            }

            // 授权失效：断开，下一轮重连时重新认证。
            if (response.Status == MergePlayStatus.NotAuthenticated)
                m_client.Disconnect();

            if (response.Status != MergePlayStatus.Success || string.IsNullOrWhiteSpace(response.Branch) ||
                response.Branch == m_branch || !TryReadSnapshot(response, out var confirmed))
            {
                FailOpen(recovering, SessionFailure.OfOpen(0, response.Status));
                return;
            }

            MergeSavedBacklog? saved = null;
            if (!recovering)
            {
                saved = await ReadSavedAsync();
                // 重试读文件期间可能已释放或断线。
                if (m_disposed)
                    return;
                if (!m_client.IsStatusEnter)
                {
                    FailOpen(recovering, ESessionFailure.TimedOut);
                    return;
                }
                // 换上本机存下的积压，和快照核对。
                if (saved?.Backlog != null)
                    m_ledger.Resume(saved.Value.Backlog);
            }
            var (replaced, needsReplay, latest) = m_ledger.Adopt(confirmed, response.Snapshot.ConfirmedSequence,
                response.Snapshot.Digest);
            if (saved is { } file)
            {
                needsReplay |= file.Backlog == null;
                m_savedResumed = !needsReplay;
                if (needsReplay)
                    SavedProgress = new MergeSavedProgress(resumed: false, file.Steps);
                else if (m_ledger.PendingCount > 0)
                    SavedProgress = new MergeSavedProgress(resumed: true, m_ledger.PendingCount);
            }
            OnBacklogChanged();
            NeedsReplay = DroppedPending = needsReplay;
            // 每次打开玩法都用服务器时间重新对时，之后的指令时间从这里按本机单调时钟前进。
            m_clock.Anchor(response.ServerTime, latest);
            m_branch = response.Branch;
            m_branchClosed = false;
            m_commandTimedOut = false;
            m_lost = m_lostShown = false;
            // 接上了原来的预测就什么都不打断；玩法状态被整体替换时才让界面重建。
            if (recovering && replaced)
            {
                Status = EMergeSessionStatus.Ready;
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
            }
            else
            {
                SetStatus(EMergeSessionStatus.Ready);
            }

            // 已关闭的分支能重新开局：这一批取消了，通知没收到。
            if (m_switch.Phase == EMergeSwitchPhase.Settled)
                Decide(new Ruling(m_switch.Target, MergeSettleDisposition.BatchCancelled, null));
            if (settle is { } target)
                BeginSwitch(target, login: !recovering);
            m_receiptDue = true;
        }

        /// <summary>首次开局失败由登录流程处理；局内重新开局失败时继续自动重连，不管连接是否还在。</summary>
        /// <param name="failure">首次开局失败的原因，局内不用。</param>
        private void FailOpen(bool recovering, ESessionFailure failure)
        {
            if (!recovering)
            {
                Failure = failure;
                SetStatus(EMergeSessionStatus.OpenFailed);
                return;
            }

            if (!m_reconnecting)
            {
                SetStatus(m_client.IsStatusEnter ? EMergeSessionStatus.RecoveryFailed : EMergeSessionStatus.Disconnected);
                RecoverConnection().Coroutine();
                return;
            }

            // 作废的一轮不算失败。
            if (m_restart || m_disposed)
                return;

            SetStatus(EMergeSessionStatus.RecoveryFailed);
            if (m_lost && !m_lostShown)
            {
                m_lostShown = true;
                GameModule.UIModule.ShowTipsUI(G.R(SessionFailure.CONNECTION_LOST));
            }
        }

        private bool TryReadSnapshot(G2C_OpenMergeResponse response, out MergeGame game)
        {
            game = null;
            var snapshot = response.Snapshot;
            if (response.PlayVersion != PlayVersion || snapshot?.State == null ||
                snapshot.ConfirmedSequence < m_ledger.ConfirmedSequence || snapshot.ConfirmedSequence > MergeGame.MaxSequence)
                return false;

            try
            {
                game = MergeGame.Restore(Rules, snapshot.State);
            }
            catch (InvalidDataException error)
            {
                DLogger.Error("服务器下发的二合快照无法读取：{0}", error.Message);
                return false;
            }
            return game.ComputeStateDigest(snapshot.ConfirmedSequence) == snapshot.Digest;
        }

        private string PlayVersionFor(MergePlayStatus status) => status == MergePlayStatus.VersionMismatch ? null : PlayVersion;

        /// <summary>错版回包里的“继续”自相矛盾，按目标未知处理。</summary>
        private EMergeVersionVerdict Verdict(MergePlayStatus status, CSMergeVersionTarget target)
            => MergeVersionCheck.Read(PlayVersionFor(status), target, RequiresReleaseTarget);

        /// <summary>本进程的启动版本由补丁入口选定（Host 模式且配置了补丁入口）：服务器目标须带发布号与代次。</summary>
        private static bool RequiresReleaseTarget => PatchRuntime.Enabled && PatchRuntime.Boot != null;

        /// <summary>
        /// 版本处置不允许继续：停止发送，账本原样保留（不清空、不换序号、不交给新版本）。
        /// 局内仍有待确认操作时一律提示重连，由玩家重连后再协商；否则按处置提示更新、换包或稍后重试。
        /// </summary>
        private void StopForVersion(EMergeVersionVerdict verdict)
        {
            SetStatus(m_ledger.PendingCount > 0 && m_branch != null ? EMergeSessionStatus.ReconnectRequired : verdict switch
            {
                EMergeVersionVerdict.UpdateRelogin => EMergeSessionStatus.UpdateRequired,
                EMergeVersionVerdict.UpgradeHost => EMergeSessionStatus.HostUpgradeRequired,
                EMergeVersionVerdict.Reconnect => EMergeSessionStatus.ReconnectRequired,
                _ => EMergeSessionStatus.VersionUnknown
            });
        }

        private void SetStatus(EMergeSessionStatus status)
        {
            if (m_disposed)
                return;

            Status = status;
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        private void OnConnectionClosed()
        {
            bool justLost = !m_lost;
            m_lost = true;
            if (Status is EMergeSessionStatus.Ready or EMergeSessionStatus.AwaitingCommandRetry or EMergeSessionStatus.SwitchSettled)
            {
                SetStatus(EMergeSessionStatus.Disconnected);
                RecoverConnection().Coroutine();
            }
            // 在原连接上重新开局失败后才断线（在途的开局先以空结果返回，之后才有这个通知）：从断线后的第一轮算起。
            else if (justLost && Status == EMergeSessionStatus.RecoveryFailed)
            {
                m_restart = true;
                SetStatus(EMergeSessionStatus.Disconnected);
            }
        }

        /// <summary>
        /// 一轮接一轮重新开局，直到恢复或改由别的流程处理。断线后的第一轮立即开始；
        /// 之后每轮、以及连接还在但重新开局失败时，隔 <see cref="GameClient.HeartBeatInterval"/> 再来。
        /// </summary>
        private async FTask RecoverConnection()
        {
            m_reconnecting = true;
            try
            {
                m_nextRoundAt = m_client.IsStatusEnter ? NextRoundTime() : 0;
                while (!m_disposed && (Status is EMergeSessionStatus.Disconnected or EMergeSessionStatus.RecoveryFailed))
                {
                    // 至少让出一帧：断开的通知和在途发送先收尾。
                    do
                        await UniTask.Yield();
                    while (!m_disposed && (m_sending || !m_restart && UnityEngine.Time.realtimeSinceStartupAsDouble < m_nextRoundAt));
                    if (m_disposed)
                        return;

                    m_restart = false;
                    await OpenAsync();
                    m_nextRoundAt = NextRoundTime();
                }
            }
            finally
            {
                m_reconnecting = false;
            }

            if (Status == EMergeSessionStatus.Ready)
                await SendPending();
        }

        private static double NextRoundTime() =>
            UnityEngine.Time.realtimeSinceStartupAsDouble + GameClient.HeartBeatInterval / 1000.0;

        /// <summary>网络已换或离开太久：旧连接和进行中的重连都作废，立即重来。首次开局和停在版本处置上时不处理。</summary>
        private void ReconnectNow()
        {
            if (!m_reconnecting && Status is not (EMergeSessionStatus.Ready or EMergeSessionStatus.AwaitingCommandRetry
                    or EMergeSessionStatus.Recovering or EMergeSessionStatus.SwitchSettled))
                return;

            m_restart = true;
            m_client.Disconnect();
        }

        private async FTask Watch()
        {
            while (true)
            {
                await UniTask.Delay(WATCH_INTERVAL, DelayType.Realtime);
                if (m_disposed)
                    return;
                SaveInBackground().Forget();
                if (m_network.Sample(MergeDevice.NetworkKind()))
                    ReconnectNow();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                // 切后台后随时可能被系统杀掉。
                SaveNow();
                m_network.Pause(MergeDevice.UtcNow());
            }
            else if (m_network.Resume(MergeDevice.UtcNow(), MergeDevice.NetworkKind()))
                ReconnectNow();
        }

        /// <summary>退出登录、换号、顶号：积压留在本机文件里，下次登录这个账号时再核对。</summary>
        public void Dispose()
        {
            m_disposed = true;
            SaveNow();
            m_ledger.ClearPending();
            DGame.Utility.UnityUtil.RemoveOnApplicationPauseListener(OnApplicationPause);
            GameEventHelper.RemoveEvent.GameClientEvent.OnGameConnectionClosed(OnConnectionClosed);
        }
    }
}
