using Fantasy;
using Fantasy.Tasks;
using Fantasy.Network;
using GameProto;
// ReSharper disable InconsistentNaming

namespace Hotfix;

[Message("Authentication")]
public sealed class C2A_LoginRequestHandler : MessageRPC<C2A_LoginRequest, A2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2A_LoginRequest request, A2C_LoginResponse response, Action reply)
    {
        var scene = session.Scene;
        var result = await scene.Login(request.UserName, request.Password);

        if (result.ErrorCode == ErrorCode.SUCCESS)
        {
            response.Token = result.Token;
            response.RoleID = result.AccountId;
            response.ServerInfoList = TbServerConfig.ServerInfoList;
            response.RecentServerList = new List<int>();
            response.RecentServerList.AddRange(result.RecentServerList);
            response.RecentServerRoleInfoList = await scene.GetComponent<AccountManagerComponent>().GetRecentServerRoleInfos(result.AccountId, result.RecentServerList);
            if (session.IsDisposed)
            {
                // 查询期间连接已断开，没有会话可以记账号。
                return;
            }
            (session.GetComponent<AuthenticatedAccountComponent>() ?? session.AddComponent<AuthenticatedAccountComponent>())
                .AccountId = result.AccountId;
        }
        response.ErrorCode = result.ErrorCode;
        session.SetLifeTime(TbFuncParamConfig.AccountRegisterSessionLifeTime);
    }
}
