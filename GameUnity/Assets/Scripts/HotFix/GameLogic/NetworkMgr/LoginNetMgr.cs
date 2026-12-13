using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    public class LoginNetMgr : DataCenterModule<LoginNetMgr>
    {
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

        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RepeatLogin>(OnRepeatLoginNotify);
        }

        #region 服务器下发消息

        private void OnRepeatLoginNotify(G2C_RepeatLogin message)
        {
            ReturnToLogin();
            GameModule.UIModule.ShowErrorTipsUI(51000234);
        }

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

        public async FTask RegisterRequest(string username, string password)
        {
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
                GameModule.UIModule.ShowTipsUI(response.ErrorCode);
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
                using var login = await RequestGateLoginAsync();
                if (login == null)
                    return;

                GameModule.ResetOnlineMergeBoard();
                if (await GameModule.OnlineMergeBoard.OpenForLoginAsync())
                {
                    // 首次快照通过后才激活角色，失败时只保留认证和选服供重试。
                    DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
                    GameEvent.Get<ILoginUI>().OnLoginGateSuccess();
                }
                else
                {
                    GameModule.ResetOnlineMergeBoard();
                    GameClient.Instance.Disconnect();
                    GameModule.UIModule.ShowTipsUI(51000236);
                }
            }
            finally
            {
                LoggingIntoGame = false;
            }
        }

        internal async FTask<bool> AuthenticateGateAsync(bool reconnecting)
        {
            using var login = await RequestGateLoginAsync(reconnecting);
            if (login == null)
                return false;
            DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
            return true;
        }

        private async FTask<G2C_LoginResponse> RequestGateLoginAsync(bool reconnecting = false, bool quiet = false)
        {
            quiet |= reconnecting;
            var quickAuthSaveData = QuickAuthSaveData.Get;
            if (quickAuthSaveData == null)
            {
                return null;
            }

            if (quickAuthSaveData.Token == null)
            {
                if (!quiet)
                    GameModule.UIModule.ShowTipsUI(51000235);
                return null;
            }

            var curSveInfo = LoginDataMgr.Instance.CurServerInfo;
            if (curSveInfo == null || curSveInfo.ServerID <= 0)
            {
                if (!quiet)
                    GameModule.UIModule.ShowTipsUI(51000228);
                return null;
            }

            if (!await GameClient.Instance.ConnectAsync(curSveInfo.Address, curSveInfo.Port,
                    showProgress: !quiet))
            {
                return null;
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            using var request = C2G_LoginRequest.Create(autoReturn: false);
            request.Token = quickAuthSaveData.Token;
            request.ServerID = curSveInfo.ServerID;

            var (result, _) = await GameClient.Instance.CallWithDeadlineAsync(request, disconnectOnTimeout: true);
            if (result is G2C_LoginResponse { ErrorCode: 0 } login)
            {
                GameClient.Instance.Status = GameClientStatus.StatusEnter;
                return login;
            }

            using var response = result;
            GameClient.Instance.Disconnect();
            if (reconnecting && await RefreshAuthTokenAsync())
                return await RequestGateLoginAsync(quiet: true);
            if (!quiet && response is G2C_LoginResponse failure)
                GameModule.UIModule.ShowTipsUI(failure.ErrorCode);
            return null;
        }

        private async FTask<bool> RefreshAuthTokenAsync()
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
            if (response is not A2C_LoginResponse { ErrorCode: 0 } login)
                return false;
            QuickAuthSaveData.Get.Token = login.Token;
            return true;
        }

        #endregion
    }
}
