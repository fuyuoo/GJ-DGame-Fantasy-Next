using Fantasy;
using Fantasy.Entitas;
using Fantasy.Tasks;
using GameProto;
using MongoDB.Driver;

namespace Hotfix;

[Entity("Gate")]
public sealed class AccountRevocationGateComponentAwakeSystem : AwakeSystem<AccountRevocationGateComponent>
{
    protected override void Awake(AccountRevocationGateComponent self)
    {
        self.TimerId = self.Scene.TimerScheduler.RepeatedTimer(TbFuncParamConfig.AccountRevokeCheckInterval,
            () => self.CloseRevoked().Coroutine());
    }
}

[Entity("Gate")]
public sealed class AccountRevocationGateComponentDestroySystem : DestroySystem<AccountRevocationGateComponent>
{
    protected override void Destroy(AccountRevocationGateComponent self)
    {
        self.Scene.TimerScheduler.Remove(ref self.TimerId);
        self.Checking = false;
    }
}

public static class AccountRevocationGateComponentSystem
{
    /// <summary>
    /// 关闭已确认撤销账号的会话。等 Game 确认（在途批次已在玩家锁内结清）后再关，已受理批次的回复不被截断；
    /// 会话关闭后按原有下线流程处理，客户端重连时旧授权被拒，返回登录。
    /// </summary>
    public static async FTask CloseRevoked(this AccountRevocationGateComponent self)
    {
        var players = self.Scene.GetComponent<PlayerManagerComponent>();
        var online = players.PlayerDataDict.Values
            .Where(player => player.Session.Value is { IsDisposed: false })
            .Select(player => player.AccountID).Distinct().ToList();
        if (self.Checking || online.Count == 0)
        {
            return;
        }

        self.Checking = true;
        try
        {
            var revoked = (await self.Scene.World.Database.QueryObjects<AccountRevocation>(
                    revocation => online.Contains(revocation.Id) && revocation.ConfirmedAt > 0))
                .Select(revocation => revocation.Id).ToHashSet();
            if (self.IsDisposed || revoked.Count == 0)
            {
                return;
            }

            foreach (var player in players.PlayerDataDict.Values.Where(player => revoked.Contains(player.AccountID)).ToList())
            {
                var session = player.Session.Value;
                if (session is { IsDisposed: false })
                {
                    session.Dispose();
                    Log.Info($"邀请撤销：关闭账号 {player.AccountID} 的 Gate 会话");
                }
            }
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            Log.Warning($"Gate 撤销检查读库失败（{error.GetType().Name}），下一轮重试");
        }
        finally
        {
            if (!self.IsDisposed)
            {
                self.Checking = false;
            }
        }
    }
}
