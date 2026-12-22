using System;
using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    /// <summary>断线后重新进入 Gate 的结果。</summary>
    internal enum GateEntry
    {
        Entered,
        /// <summary>连不上或暂时失败，按原有续玩路径继续重试。</summary>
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
        private const uint TEXT_LOGIN_EXPIRED = 51000235;
        private const uint TEXT_BOARD_SYNC_FAILED = 51000236;

        // 本次登录的口令只留在内存里供断线重连时静默重新认证；退出、取消、换号或被拒时清掉。
        private (string Username, string Password) m_authCredentials;
        private IRequest m_accountRequest;
        internal bool CanSubmitAccount => m_accountRequest == null && !LoggingIntoGame;
        public bool LoggingIntoGame { get; private set; }

        public void CancelLogin()
        {
            m_accountRequest = null;
            m_authCredentials = default;
            GameModule.ResetOnlineMergeBoard();
            GameClient.Instance.Disconnect();
            DataCenterSys.Instance.ClearClientData();
        }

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
            GameModule.UIModule.ShowErrorTipsUI(TEXT_LOGIN_EXPIRED);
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

        #region 账号注册与认证

        /// <summary>认证入口只取功能参数表；不合法时记错误并按连接失败处理。</summary>
        private static bool TryGetAuthEntry(out AuthEntry entry)
        {
            if (AuthEntry.TryResolve(TbFuncParamConfig.EnvironmentId, TbFuncParamConfig.AuthenticationAddress,
                    TbFuncParamConfig.AuthenticationPort, out entry, out var error))
                return true;
            DLogger.Error($"认证入口配置无效：{error}");
            return false;
        }

        private async FTask<IResponse> SubmitAccountAsync<T>(T request, GameClientStatus status) where T : IRequest
        {
            if (!CanSubmitAccount)
                return null;

            m_accountRequest = request;
            var client = GameClient.Instance;
            try
            {
                if (!TryGetAuthEntry(out var entry) || !await client.ConnectAsync(entry.Address, entry.Port))
                    return null;

                client.Status = status;
                var (response, _) = await client.CallWithDeadlineAsync(request, disconnectOnTimeout: true);
                return response;
            }
            finally
            {
                // 取消后可立即重新提交，迟到的请求不能断开新连接或解除新请求的防重。
                if (ReferenceEquals(m_accountRequest, request))
                {
                    m_accountRequest = null;
                    client.Disconnect();
                }
            }
        }

        /// <summary>内测只接纳预置的受邀账号，客户端不发注册（服务端也拒绝）。</summary>
        public async FTask RegisterRequest(string username, string password)
        {
            if (TbFuncParamConfig.InviteOnly)
                return;
            using var request = C2A_RegisterRequest.Create(autoReturn: false);
            request.UserName = username;
            request.Password = password;
            using var result = await SubmitAccountAsync(request, GameClientStatus.StatusRegister);
            if (result is A2C_RegisterResponse response)
                GameModule.UIModule.ShowTipsUI(response.ErrorCode == 0 ? 1014u : response.ErrorCode);
        }

        public async FTask LoginAuthRequest(string username, string password)
        {
            using var request = C2A_LoginRequest.Create(autoReturn: false);
            request.UserName = username;
            request.Password = password;
            using var result = await SubmitAccountAsync(request, GameClientStatus.StatusLogin);
            if (result is not A2C_LoginResponse response)
            {
                return;
            }

            if (response.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(response.ErrorCode is ACCOUNT_NOT_EXIST or WRONG_PASSWORD
                    ? TEXT_WRONG_ACCOUNT : response.ErrorCode);
                return;
            }

            m_authCredentials = (username, password);
            LoginDataMgr.Instance.UpdateServerInfos(response);
            GameEvent.Get<ILoginUI>().OnLoginAuthSuccess();
        }

        #endregion

        #region LoginGateRequest

        public async FTask LoginGateRequest()
        {
            if (!CanSubmitAccount)
                return;
            LoggingIntoGame = true;
            try
            {
                var (gateLogin, _) = await RequestGateLoginAsync();
                using var login = gateLogin;
                if (login == null)
                    return;

                GameModule.ResetOnlineMergeBoard();
                var board = GameModule.OnlineMergeBoard;
                if (await board.OpenForLoginAsync())
                {
                    // 首次快照通过后才激活角色，失败时只保留认证和选服供重试。
                    DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
                    GameEvent.Get<ILoginUI>().OnLoginGateSuccess();
                }
                else
                {
                    // 先取失败原因再释放会话：版本处置各有提示，其余按同步失败。
                    uint reason = board.Status switch
                    {
                        EMergeSessionStatus.UpdateRequired => PatchTexts.UPDATE_RELOGIN,
                        EMergeSessionStatus.HostUpgradeRequired => PatchTexts.UPGRADE_HOST,
                        EMergeSessionStatus.VersionUnknown => PatchTexts.VERSION_UNKNOWN,
                        _ => TEXT_BOARD_SYNC_FAILED
                    };
                    GameModule.ResetOnlineMergeBoard();
                    GameClient.Instance.Disconnect();
                    GameModule.UIModule.ShowTipsUI(reason);
                }
            }
            finally
            {
                LoggingIntoGame = false;
            }
        }

        /// <param name="abandoned">会话已经放弃这次重连（断开后要立即重来或已释放）：不再重新认证。</param>
        internal async FTask<GateEntry> AuthenticateGateAsync(bool reconnecting, Func<bool> abandoned)
        {
            var (gateLogin, rejected) = await RequestGateLoginAsync(reconnecting, abandoned: abandoned);
            using var login = gateLogin;
            if (login == null)
                return rejected ? GateEntry.Rejected : GateEntry.Failed;
            DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
            return GateEntry.Entered;
        }

        /// <returns>Gate 登录成功时的响应；重连时授权和重新认证都被明确拒绝则 Rejected 为 true。</returns>
        private async FTask<(G2C_LoginResponse Login, bool Rejected)> RequestGateLoginAsync(bool reconnecting = false,
            bool quiet = false, Func<bool> abandoned = null)
        {
            quiet |= reconnecting;
            string token = LoginDataMgr.Instance.Token;
            if (token == null)
            {
                if (!quiet)
                    GameModule.UIModule.ShowTipsUI(51000235);
                return (null, false);
            }

            var curSveInfo = LoginDataMgr.Instance.CurServerInfo;
            if (curSveInfo == null || curSveInfo.ServerID <= 0)
            {
                if (!quiet)
                    GameModule.UIModule.ShowTipsUI(51000228);
                return (null, false);
            }

            if (!await GameClient.Instance.ConnectAsync(curSveInfo.Address, curSveInfo.Port,
                    showProgress: !quiet))
            {
                return (null, false);
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            using var request = C2G_LoginRequest.Create(autoReturn: false);
            request.Token = token;
            request.ServerID = curSveInfo.ServerID;

            var (result, _) = await GameClient.Instance.CallWithDeadlineAsync(request, disconnectOnTimeout: true);
            if (result is G2C_LoginResponse { ErrorCode: 0 } login)
            {
                GameClient.Instance.Status = GameClientStatus.StatusEnter;
                return (login, false);
            }

            using var response = result;
            GameClient.Instance.Disconnect();
            if (abandoned?.Invoke() == true)
                return (null, false);
            // 授权失效时 Gate 可能直接断开而不回包，重连时一律用本次登录的口令重新认证一次。
            if (reconnecting)
            {
                bool? refreshed = await RefreshAuthTokenAsync();
                if (refreshed == true)
                    return await RequestGateLoginAsync(quiet: true);
                return (null, refreshed == null);
            }
            if (!quiet && response is G2C_LoginResponse failure)
                GameModule.UIModule.ShowTipsUI(failure.ErrorCode);
            return (null, false);
        }

        /// <returns>取得新授权为 true；连不上或暂时失败为 false；账号被明确拒绝为 null（同时清掉本次登录的口令和授权）。</returns>
        private async FTask<bool?> RefreshAuthTokenAsync()
        {
            var (username, password) = m_authCredentials;
            if (string.IsNullOrEmpty(username) || !TryGetAuthEntry(out var entry) ||
                !await GameClient.Instance.ConnectAsync(entry.Address, entry.Port, showProgress: false))
            {
                return false;
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            using var request = C2A_LoginRequest.Create(autoReturn: false);
            request.UserName = username;
            request.Password = password;
            var (result, _) = await GameClient.Instance.CallWithDeadlineAsync(request, disconnectOnTimeout: true);
            using var response = result;
            GameClient.Instance.Disconnect();
            if (response is A2C_LoginResponse { ErrorCode: 0 } login)
            {
                LoginDataMgr.Instance.Token = login.Token;
                return true;
            }

            if (response is A2C_LoginResponse { ErrorCode: ACCOUNT_NOT_EXIST or WRONG_PASSWORD })
            {
                m_authCredentials = default;
                LoginDataMgr.Instance.Token = null;
                return null;
            }
            return false;
        }

        #endregion
    }
}
