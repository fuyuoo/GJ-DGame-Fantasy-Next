using System;
using System.IO;
using Cysharp.Threading.Tasks;
using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    /// <summary>进入 Gate 的结果。</summary>
    internal enum GateEntry
    {
        Entered,
        /// <summary>连不上或暂时失败：登录时提示原因，重连时按原有续玩路径继续重试。</summary>
        Failed,
        /// <summary>Gate 不认授权，用本次登录的口令重新认证也被明确拒绝（邀请撤销、账号失效）：不再重试。</summary>
        Rejected
    }

    public class LoginNetMgr : DataCenterModule<LoginNetMgr>
    {
        // 认证服务的账号错误码：账号不存在（内测下未受邀、已撤销、口令错误也回它）、口令错误。
        private const uint ACCOUNT_NOT_EXIST = 1005;
        private const uint WRONG_PASSWORD = 1006;
        // 登录页对账号错误只给一句提示，不区分原因。
        private const uint TEXT_WRONG_ACCOUNT = 51000400;

        /// <summary>登录一步（连接、发一次请求、等回包）的结果。</summary>
        private enum LoginStep
        {
            Replied,
            Unreachable,
            /// <summary>等满期限。</summary>
            TimedOut,
            /// <summary>拿到回包前连接断开。</summary>
            Dropped,
            /// <summary>登录已取消，或重连已作废。</summary>
            Abandoned
        }

        /// <summary>登录没成的原因：服务器回了错误码时带错误码，其余只有原因。由登录的两个入口提示，没有原因时不提示。</summary>
        private readonly struct LoginFailure
        {
            private readonly ESessionFailure m_reason;
            private readonly uint m_errorCode;

            private LoginFailure(ESessionFailure reason, uint errorCode)
            {
                m_reason = reason;
                m_errorCode = errorCode;
            }

            public static implicit operator LoginFailure(ESessionFailure reason) => new(reason, 0);

            /// <summary>服务器回的错误；没有错误码（直接断开）时为进入服务器失败。错误码就是文本编号。</summary>
            public static LoginFailure Refused(uint errorCode) => new(ESessionFailure.EnterFailed, errorCode);

            /// <summary>要提示的文字；没有原因时为空。</summary>
            public string Text => m_errorCode != 0 ? G.R(m_errorCode)
                : m_reason == ESessionFailure.None ? null
                : G.R(SessionFailure.TextOf(m_reason));
        }

        // 本次登录的口令只留在内存里供授权过期时重新认证；退出、取消、换号或被拒时清掉。
        private (string Username, string Password) m_authCredentials;
        /// <summary>本次登录的账号在所选区服没同步完的操作存在哪个文件。</summary>
        internal string BacklogPath => MergeBacklogStore.PathOf(MergeDevice.SaveRoot(), TbFuncParamConfig.EnvironmentId,
            m_authCredentials.Username, LoginDataMgr.Instance.CurServerInfo.ServerID);

        private IRequest m_accountRequest;
        // 取消过几次登录：进入游戏途中变了就不再往下走。
        private int m_cancels;
        internal bool CanSubmitAccount => m_accountRequest == null && !LoggingIntoGame;
        public bool LoggingIntoGame { get; private set; }

        public void CancelLogin()
        {
            m_cancels++;
            m_accountRequest = null;
            m_authCredentials = default;
            GameModule.ResetOnlineMergeBoard();
            GameClient.Instance.Disconnect();
            DataCenterSys.Instance.ClearClientData();
            FinishWaiting();
        }

        // 登录的等待提示从点击开始，到认证完成、棋盘打开（CommonUIController）或失败提示出现为止。
        private static void ShowWaiting() => GameEvent.Get<ICommonUI>().ShowWaitingUI(WaitingUISeq.LOGINWORLD_SEQID);

        private static void FinishWaiting() => GameEvent.Get<ICommonUI>().FinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);

        public void ReturnToLogin()
        {
            if (DataCenterSys.Instance.CurPlayerData == null)
                GameModule.UIModule.CloseAllWindows();
            CancelLogin();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }

        /// <summary>授权被服务器明确拒绝：停止重连、清掉授权和待确认指令，回到登录页并提示重新登录。</summary>
        internal void ExpireLogin()
        {
            ReturnToLogin();
            GameModule.UIModule.ShowErrorTipsUI(G.R(SessionFailure.TextOf(ESessionFailure.LoginExpired)));
        }

        /// <summary>规则切换途中邀请被撤销：回到登录页，没同步完的操作不再提交。</summary>
        internal void EndRevokedLogin()
        {
            string username = m_authCredentials.Username;
            ReturnToLogin();
            if (!string.IsNullOrEmpty(username))
                DeleteBacklog(username);
            GameModule.UIModule.ShowTipsUI(PatchTexts.SWITCH_INVITE_REVOKED);
        }

        private static void DeleteBacklog(string username)
        {
            try
            {
                MergeBacklogStore.DeleteAccount(MergeDevice.SaveRoot(), TbFuncParamConfig.EnvironmentId, username);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DLogger.Error("没同步完的操作删不掉：{0}", error.Message);
            }
        }

        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RepeatLogin>(OnRepeatLoginNotify);
            GameClient.Instance.RegisterMsgHandler<G2C_MergeSwitchNotify>(OnMergeSwitchNotify);
        }

        #region 服务器下发消息

        private void OnRepeatLoginNotify(G2C_RepeatLogin message)
        {
            ReturnToLogin();
            GameModule.UIModule.ShowErrorTipsUI(51000234);
        }

        /// <summary>切换通知只交给本次登录的联机会话；还没有会话时丢弃，重连开局时服务器会再发。</summary>
        private void OnMergeSwitchNotify(G2C_MergeSwitchNotify message)
            => GameModule.ActiveOnlineMergeBoard?.OnSwitchNotify(message);

        #endregion

        #region 登录的一步

        /// <summary>
        /// 连上服务器、发一次请求、等回包，合计不超过 <see cref="GameClient.RPC_TIMEOUT"/>。拿到回包前连接断开时，在期限内最多试 <paramref name="attempts"/> 次。
        /// 没有拿到回包时连接已断开；已放弃时由放弃的一方断开，这里不碰连接，免得断掉新的一次。
        /// </summary>
        /// <param name="readDropReason">最后一次途中断开时让出一帧读断开原因，分清断网和服务器断开；局内重连不看原因，不等。</param>
        /// <returns>没有拿到回包时带失败原因；已放弃、正在连接时重复调用、连接被本地断开时没有原因。</returns>
        private static async FTask<(IResponse Response, LoginStep Step, ESessionFailure Failure)> RequestAsync<T>(string address, int port,
            T request, GameClientStatus status, bool readDropReason, int attempts, Func<bool> abandoned) where T : IRequest
        {
            var client = GameClient.Instance;
            double deadline = UnityEngine.Time.realtimeSinceStartupAsDouble + GameClient.RPC_TIMEOUT / 1000.0;
            while (true)
            {
                bool timedOut = false;
                long timer = Client.TimerScheduler.OnceTimer(Remaining(), () =>
                {
                    if (abandoned())
                        return;
                    timedOut = true;
                    client.Disconnect();
                });
                bool connected = await client.ConnectAsync(address, port);
                Client.TimerScheduler.Remove(timer);
                if (abandoned())
                    return (null, LoginStep.Abandoned, ESessionFailure.None);
                if (!connected && !timedOut)
                    return (null, LoginStep.Unreachable, client.ConnectFailure);

                IResponse response = null;
                if (connected)
                {
                    client.Status = status;
                    (response, timedOut) = await client.CallWithDeadlineAsync(request, disconnectOnTimeout: true, Remaining());
                    if (abandoned())
                    {
                        response?.Dispose();
                        return (null, LoginStep.Abandoned, ESessionFailure.None);
                    }
                    if (response != null)
                        return (response, LoginStep.Replied, ESessionFailure.None);
                }

                if (timedOut)
                    return (null, LoginStep.TimedOut, ESessionFailure.TimedOut);

                // 断开的原因比空回包晚到，让出一帧再读。
                var failure = ESessionFailure.EnterFailed;
                if (readDropReason && attempts <= 1)
                {
                    await UniTask.Yield();
                    if (abandoned())
                        return (null, LoginStep.Abandoned, ESessionFailure.None);
                    if (SessionFailure.IsOutage(client.DropReason))
                        failure = ESessionFailure.TimedOut;
                }

                client.Disconnect();
                if (--attempts <= 0)
                    return (null, LoginStep.Dropped, failure);
            }

            long Remaining() => Math.Max(1, (long)((deadline - UnityEngine.Time.realtimeSinceStartupAsDouble) * 1000));
        }

        #endregion

        #region 账号注册与认证

        // 认证服务答复后约 2 秒就断开，丢包时补发可能赶不上：没拿到结果就断开时重新认证一次。
        private const int LOGIN_ATTEMPTS = 2;
        // 注册结果丢失时账号可能已经建好，重发会回“账号已存在”，所以不自动重来。
        private const int REGISTER_ATTEMPTS = 1;

        /// <summary>认证入口只取功能参数表；不合法时记错误并按连接失败处理。</summary>
        private static bool TryGetAuthEntry(out AuthEntry entry)
        {
            if (AuthEntry.TryResolve(TbFuncParamConfig.EnvironmentId, TbFuncParamConfig.AuthenticationAddress,
                    TbFuncParamConfig.AuthenticationPort, out entry, out var error))
                return true;
            DLogger.Error($"认证入口配置无效：{error}");
            return false;
        }

        /// <summary>提交账号的入口：注册和登录没成时在这里提示一次。</summary>
        /// <returns>没有拿到回包时为空；取消后也为空，不提示。</returns>
        private async FTask<IResponse> SubmitAccountAsync<T>(T request, GameClientStatus status, int attempts) where T : IRequest
        {
            if (!CanSubmitAccount)
                return null;

            m_accountRequest = request;
            ShowWaiting();
            try
            {
                IResponse response = null;
                LoginFailure failure = ESessionFailure.EnterFailed;
                if (TryGetAuthEntry(out var entry))
                    (response, _, failure) = await RequestAsync(entry.Address, entry.Port, request, status, readDropReason: true, attempts, Cancelled);
                if (response is { ErrorCode: not 0 })
                    failure = LoginFailure.Refused(response is A2C_LoginResponse { ErrorCode: ACCOUNT_NOT_EXIST or WRONG_PASSWORD }
                        ? TEXT_WRONG_ACCOUNT : response.ErrorCode);
                GameModule.UIModule.ShowTipsUI(failure.Text);
                return response;
            }
            finally
            {
                if (!Cancelled())
                {
                    m_accountRequest = null;
                    GameClient.Instance.Disconnect();
                    FinishWaiting();
                }
            }

            // 取消后可立即重新提交，迟到的请求不能断开新连接、解除新请求的防重或关掉它的等待提示。
            bool Cancelled() => !ReferenceEquals(m_accountRequest, request);
        }

        /// <summary>内测只接纳预置的受邀账号，客户端不发注册（服务端也拒绝）。</summary>
        public async FTask RegisterRequest(string username, string password)
        {
            if (TbFuncParamConfig.InviteOnly)
                return;
            using var request = C2A_RegisterRequest.Create(autoReturn: false);
            request.UserName = username;
            request.Password = password;
            using var result = await SubmitAccountAsync(request, GameClientStatus.StatusRegister, REGISTER_ATTEMPTS);
            if (result is A2C_RegisterResponse { ErrorCode: 0 })
                GameModule.UIModule.ShowTipsUI(1014);
        }

        public async FTask LoginAuthRequest(string username, string password)
        {
            using var request = C2A_LoginRequest.Create(autoReturn: false);
            request.UserName = username;
            request.Password = password;
            using var result = await SubmitAccountAsync(request, GameClientStatus.StatusLogin, LOGIN_ATTEMPTS);
            if (result is not A2C_LoginResponse { ErrorCode: 0 } response)
                return;

            m_authCredentials = (username, password);
            LoginDataMgr.Instance.UpdateServerInfos(response);
            GameEvent.Get<ILoginUI>().OnLoginAuthSuccess();
        }

        #endregion

        #region LoginGateRequest

        /// <summary>进入游戏的入口：进 Gate 或打开棋盘没成时在这里提示一次。</summary>
        public async FTask LoginGateRequest()
        {
            if (!CanSubmitAccount)
                return;
            LoggingIntoGame = true;
            int cancels = m_cancels;
            bool opened = false;
            ShowWaiting();
            try
            {
                var (gateLogin, entry, failure) = await RequestGateLoginAsync(reconnecting: false, Cancelled);
                using var login = gateLogin;
                if (entry == GateEntry.Rejected)
                    ReturnToLogin();
                if (login == null)
                {
                    GameModule.UIModule.ShowTipsUI(failure.Text);
                    return;
                }

                GameModule.ResetOnlineMergeBoard();
                var board = GameModule.OnlineMergeBoard;
                bool synced = await board.OpenForLoginAsync();
                // 等快照时被顶号或取消：会话已释放，原因已由那边提示。
                if (Cancelled())
                    return;
                if (synced)
                {
                    // 首次快照通过后才激活角色，失败时只保留认证和选服供重试。
                    DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
                    opened = true;
                    GameEvent.Get<ILoginUI>().OnLoginGateSuccess();
                }
                else
                {
                    // 先取文字再释放会话。会话没有停在失败上，是刚打开就断线。
                    string reason = SessionFailure.Describe(board, G.R)
                        ?? G.R(SessionFailure.TextOf(ESessionFailure.TimedOut));
                    GameModule.ResetOnlineMergeBoard();
                    GameClient.Instance.Disconnect();
                    GameModule.UIModule.ShowTipsUI(reason);
                }
            }
            finally
            {
                LoggingIntoGame = false;
                if (!opened && !Cancelled())
                    FinishWaiting();
            }

            bool Cancelled() => cancels != m_cancels;
        }

        /// <summary>局内断线后重新进入 Gate。不弹提示，由会话处理。</summary>
        /// <param name="abandoned">会话已经放弃这次重连（断开后要立即重来或已释放）：不再重新认证。</param>
        internal async FTask<GateEntry> AuthenticateGateAsync(Func<bool> abandoned)
        {
            var (gateLogin, entry, _) = await RequestGateLoginAsync(reconnecting: true, abandoned);
            using var login = gateLogin;
            if (login != null)
                DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
            return entry;
        }

        /// <summary>登录 Gate。授权不被接受时用本次登录的口令重新认证一次，再登录一次。</summary>
        /// <param name="reconnecting">局内重连：不读断开原因，超时和断开都再认证一次。</param>
        /// <returns>进入时带 Gate 的响应，没进入时带失败原因。</returns>
        private async FTask<(G2C_LoginResponse Login, GateEntry Entry, LoginFailure Failure)> RequestGateLoginAsync(bool reconnecting,
            Func<bool> abandoned)
        {
            var client = GameClient.Instance;
            bool refreshed = false;
            while (true)
            {
                string token = LoginDataMgr.Instance.Token;
                if (token == null)
                    return (null, GateEntry.Failed, ESessionFailure.LoginExpired);

                var server = LoginDataMgr.Instance.CurServerInfo;
                if (server == null || server.ServerID <= 0)
                    return (null, GateEntry.Failed, ESessionFailure.NoServer);

                using var request = C2G_LoginRequest.Create(autoReturn: false);
                request.Token = token;
                request.ServerID = server.ServerID;
                var (response, step, failure) = await RequestAsync(server.Address, server.Port, request, GameClientStatus.StatusLogin,
                    readDropReason: !reconnecting, attempts: 1, abandoned);
                if (response is G2C_LoginResponse { ErrorCode: 0 } login)
                {
                    client.Status = GameClientStatus.StatusEnter;
                    return (login, GateEntry.Entered, ESessionFailure.None);
                }

                using var refusal = response;
                if (step == LoginStep.Replied)
                    client.Disconnect();
                // 首次登录超时或途中断网就停下；重连时超时也再认证一次，断开通知可能丢了。
                if (step is LoginStep.Unreachable or LoginStep.Abandoned || !reconnecting && failure == ESessionFailure.TimedOut)
                    return (null, GateEntry.Failed, failure);

                // 授权失效时 Gate 可能直接断开而不回包，断开和回错误一样处理。
                if (!refreshed)
                {
                    refreshed = true;
                    var (entry, refreshFailure) = await RefreshAuthTokenAsync(readDropReason: !reconnecting, abandoned);
                    if (entry == GateEntry.Entered)
                        continue;
                    return (null, entry, refreshFailure);
                }

                return (null, GateEntry.Failed, LoginFailure.Refused(refusal?.ErrorCode ?? 0));
            }
        }

        /// <returns>取得新授权为 Entered；账号被明确拒绝为 Rejected，同时清掉本次登录的口令和授权；其余为 Failed。没取得时带失败原因。</returns>
        private async FTask<(GateEntry Entry, LoginFailure Failure)> RefreshAuthTokenAsync(bool readDropReason, Func<bool> abandoned)
        {
            var (username, password) = m_authCredentials;
            if (string.IsNullOrEmpty(username) || !TryGetAuthEntry(out var entry))
                return (GateEntry.Failed, ESessionFailure.LoginExpired);

            using var request = C2A_LoginRequest.Create(autoReturn: false);
            request.UserName = username;
            request.Password = password;
            var (result, step, failure) = await RequestAsync(entry.Address, entry.Port, request, GameClientStatus.StatusLogin,
                readDropReason, LOGIN_ATTEMPTS, abandoned);
            using var response = result;
            if (step == LoginStep.Replied)
                GameClient.Instance.Disconnect();
            if (response is A2C_LoginResponse { ErrorCode: 0 } login)
            {
                LoginDataMgr.Instance.Token = login.Token;
                return (GateEntry.Entered, ESessionFailure.None);
            }

            if (response is A2C_LoginResponse { ErrorCode: ACCOUNT_NOT_EXIST or WRONG_PASSWORD })
            {
                m_authCredentials = default;
                LoginDataMgr.Instance.Token = null;
                // 这个口令本次登录成功过，现在被拒就是账号被撤销：没同步完的操作不再提交。登录页手动输入被拒不走这里，文件保留。
                DeleteBacklog(username);
                return (GateEntry.Rejected, LoginFailure.Refused(TEXT_WRONG_ACCOUNT));
            }

            return (GateEntry.Failed, response == null ? failure : LoginFailure.Refused(response.ErrorCode));
        }

        #endregion
    }
}
