using System.Collections.Generic;
using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    public class FuncOpenNetMgr : DataCenterModule<FuncOpenNetMgr>
    {
        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_FuncOpenNotify>(OnFuncOpenNotify);
            GameEvent.AddEventListener(ILoginUI_Event.OnLoginGateSuccess, OnLoginGateSuccess);
            GameEvent.AddEventListener(IPlayerLogicEvent_Event.OnMainPlayerLevelChange, OnMainPlayerLevelChange);
        }

        public override void OnRoleLogout()
        {
            FuncOpenMgr.Instance.Clear();
        }

        private void OnLoginGateSuccess()
        {
            RequestFuncOpenList().Coroutine();
        }

        private void OnMainPlayerLevelChange()
        {
            // 首次装载等级时，紧接着的登录成功事件会查询一次。
            if (DataCenterSys.Instance.CurPlayerData is { IsInit: true })
                RequestFuncOpenList().Coroutine();
        }

        private void OnFuncOpenNotify(G2C_FuncOpenNotify message)
        {
            FuncOpenMgr.Instance.SyncOpenFuncList(message.NewOpenFuncList, true);
        }

        public async FTask RequestFuncOpenList()
        {
            using var request = C2G_QueryFuncOpenListRequest.Create(autoReturn: false);
            var (result, _) = await GameClient.Instance.CallWithDeadlineAsync(request, disconnectOnTimeout: false);
            using var response = result;
            if (response is not G2C_QueryFuncOpenListResponse funcOpenResponse)
            {
                return;
            }

            if (funcOpenResponse.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(funcOpenResponse.ErrorCode);
                return;
            }

            FuncOpenMgr.Instance.SyncOpenFuncList(funcOpenResponse.OpenFuncList ?? new List<int>(), true);
        }
    }
}
