using Fantasy;
using Fantasy.Tasks;
using Fantasy.Helper;
using Fantasy.Network;
using GameProto;

// ReSharper disable NotAccessedVariable
// ReSharper disable InconsistentNaming
#pragma warning disable CS8625 // 无法将 null 字面量转换为非 null 的引用类型。

namespace Hotfix;

[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        if (string.IsNullOrWhiteSpace(request.Token) || request.ServerID == 0)
        {
            // 1.客户端逻辑问题
            // 2.恶意攻击
            session.Dispose();
            return;
        }
        var scene = session.Scene;

        if (!TbServerConfig.IsExist(request.ServerID))
        {
            session.Dispose();
            return;
        }

        if (!scene.ValidationToken(request.Token, out var accountId, out var accountName))
        {
            // Token验证不通过
            session.Dispose();
            response.ErrorCode = ErrorCode.RLOGIN_TOKEN_ERROR;
            return;
        }

        // 邀请已撤销：撤销前签发的旧授权不得再进入 Gate。回复明确拒绝供客户端返回登录，会话稍后关闭。
        if (await AccountAccess.IsRevoked(scene.World.Database, accountId))
        {
            response.ErrorCode = ErrorCode.RLOGIN_TOKEN_ERROR;
            session.SetLifeTime(TbFuncParamConfig.OldSessionLifeTime);
            return;
        }

        // 内存里没有就从数据库载入，库里也没有就创建。
        var playerData = await scene.GetComponent<PlayerManagerComponent>().Create(accountId, request.ServerID);
        if (session.IsDisposed)
        {
            // 载入期间连接已断开：没有会话来触发下线，在这里安排；期间已有别的会话登录时到点不会下线。
            await playerData.Offline(TbFuncParamConfig.DelayOfflineTime);
            return;
        }

        playerData.CancelOfflineTimeout();
        var oldSession = playerData.Session.Value;
        if (oldSession == session)
        {
            // 同一个客户端发送重复登录请求
            response.ErrorCode = ErrorCode.LOGIN_ACCOUNT_ALREADY_ONLINE;
            return;
        }

        if (oldSession != null)
        {
            // 断线重连或顶号：通知旧客户端，旧会话关闭时不再触发下线。
            oldSession.GetComponent<PlayerDataFlagComponent>()?.SetPlayerData(null);
            oldSession.Send(G2C_RepeatLogin.Create());
            // 稍后再关闭旧连接，给重复登录通知留出发送的时间。
            scene.TimerScheduler.OnceTimer(TbFuncParamConfig.OldSessionLifeTime, () =>
            {
                if (!oldSession.IsDisposed)
                {
                    oldSession.Dispose();
                }
            });
        }

        // 载入之后先绑定会话再写库：正在进行的下线写完后看到会话有效就不移除，写库期间断线也会触发下线。
        playerData.RecordSession(session);
        session.AddComponent<PlayerDataFlagComponent>().SetPlayerData(playerData);

        var newOpenFuncList = playerData.RefreshOpenFuncState();
        response.ErrorCode = ErrorCode.SUCCESS;
        response.PlayerData = playerData.ToCSPlayerData();
        // 记录玩家上线时间
        playerData.LastLoginTime = TimeHelper.Now;
        if (newOpenFuncList.Count > 0)
        {
            await playerData.SaveDatabase();
        }
    }
}
