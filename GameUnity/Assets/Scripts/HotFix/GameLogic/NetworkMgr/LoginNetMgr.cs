using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    public class LoginNetMgr : DataCenterModule<LoginNetMgr>
    {
        private bool m_loggingIntoGame;
        private (string Username, string Password) m_authCredentials;

        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RepeatLogin>(OnRepeatLoginNotify);
        }

        #region 服务器下发消息

        private void OnRepeatLoginNotify(G2C_RepeatLogin message)
        {
            m_authCredentials = default;
            var auth = QuickAuthSaveData.Get;
            if (auth != null)
                auth.Token = null;

            GameModule.ResetOnlineMergeBoard();
            GameClient.Instance.Disconnect();

            var data = DataCenterSys.Instance;
            var ui = GameModule.UIModule;
            if (data.CurPlayerData == null)
                ui.CloseAllWindows();
            data.ClearClientData();
            LoginDataMgr.Instance.CurServerInfo = new CSServerInfo();
            ui.ShowWindowAsync<MainLoginUI>();
            ui.ShowErrorTipsUI(G.R("账号在别处登录"));
        }

        #endregion

        #region RegisterRequest

        public async FTask RegisterRequest(string username, string password)
        {
            GameClient.Instance.Disconnect();
            if (!await GameClient.Instance.ConnectAsync(TbFuncParamConfig.AuthenticationAddress, TbFuncParamConfig.AuthenticationPort))
            {
                return;
            }

            GameClient.Instance.Status = GameClientStatus.StatusRegister;
            var request = C2A_RegisterRequest.Create();
            request.UserName = username;
            request.Password = password;
            using var response = await GameClient.Instance.Call(request);
            OnRegisterResponse(response);
        }

        private void OnRegisterResponse(IResponse message)
        {
            if (message is not A2C_RegisterResponse response)
            {
                return;
            }

            GameClient.Instance.Disconnect();
            if (response.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(response.ErrorCode);
                return;
            }

            GameModule.UIModule.ShowTipsUI(G.R("注册成功"));
        }

        #endregion

        #region LoginAuthRequest

        public async FTask LoginAuthRequest(string username, string password)
        {
            if (!await GameClient.Instance.ConnectAsync(TbFuncParamConfig.AuthenticationAddress, TbFuncParamConfig.AuthenticationPort))
            {
                return;
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            var request = C2A_LoginRequest.Create();
            request.UserName = username;
            request.Password = password;
            using var response = await GameClient.Instance.Call(request);
            OnLoginAuthResponse(response, username, password);
        }

        private void OnLoginAuthResponse(IResponse message, string username, string password)
        {
            if (message is not A2C_LoginResponse response)
            {
                return;
            }

            GameClient.Instance.Disconnect();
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
            if (m_loggingIntoGame)
                return;
            m_loggingIntoGame = true;
            try
            {
                if (!await AuthenticateGateAsync())
                    return;

                GameModule.ResetOnlineMergeBoard();
                if (await GameModule.OnlineMergeBoard.OpenForLoginAsync())
                    GameEvent.Get<ILoginUI>().OnLoginGateSuccess();
                else
                {
                    GameModule.ResetOnlineMergeBoard();
                    GameClient.Instance.Disconnect();
                    GameModule.UIModule.ShowTipsUI(G.R("无法同步棋盘，请检查网络或玩法版本"));
                }
            }
            finally
            {
                m_loggingIntoGame = false;
            }
        }

        internal async FTask<bool> AuthenticateGateAsync(bool reconnecting = false, bool quiet = false)
        {
            quiet |= reconnecting;
            var quickAuthSaveData = QuickAuthSaveData.Get;
            if (quickAuthSaveData == null)
            {
                return false;
            }

            if (quickAuthSaveData.Token == null)
            {
                if (!quiet)
                    GameModule.UIModule.ShowTipsUI(G.R("登录异常，请重新登录"));
                return false;
            }

            var curSveInfo = LoginDataMgr.Instance.CurServerInfo;
            if (curSveInfo == null)
            {
                if (!quiet)
                    GameModule.UIModule.ShowTipsUI(G.R("请先选择服务器"));
                return false;
            }

            if (!await GameClient.Instance.ConnectAsync(curSveInfo.Address, curSveInfo.Port,
                    showProgress: !quiet))
            {
                return false;
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            using var request = C2G_LoginRequest.Create(autoReturn: false);
            request.Token = quickAuthSaveData.Token;
            request.ServerID = curSveInfo.ServerID;

            var (result, _) = await GameClient.Instance.CallWithDeadlineAsync(request, disconnectOnTimeout: true);
            using var response = result;
            if (response is G2C_LoginResponse { ErrorCode: 0 } login)
            {
                GameClient.Instance.Status = GameClientStatus.StatusEnter;
                DataCenterSys.Instance.SetCurPlayerData(login.PlayerData);
                return true;
            }

            GameClient.Instance.Disconnect();
            if (reconnecting && await RefreshAuthTokenAsync())
                return await AuthenticateGateAsync(quiet: true);
            if (!quiet && response is G2C_LoginResponse failure)
                GameModule.UIModule.ShowTipsUI(failure.ErrorCode);
            return false;
        }

        private async FTask<bool> RefreshAuthTokenAsync()
        {
            var (username, password) = m_authCredentials;
            if (string.IsNullOrEmpty(username) || !await GameClient.Instance.ConnectAsync(
                    TbFuncParamConfig.AuthenticationAddress, TbFuncParamConfig.AuthenticationPort, showProgress: false))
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
