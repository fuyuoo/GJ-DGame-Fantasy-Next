using Fantasy;
using Fantasy.Entitas;
using Fantasy.Helper;
using Fantasy.Tasks;
using GameProto;
using MongoDB.Driver;

namespace Hotfix;

[Entity("Game")]
public sealed class AccountRevocationComponentAwakeSystem : AwakeSystem<AccountRevocationComponent>
{
    protected override void Awake(AccountRevocationComponent self)
    {
        self.TimerId = self.Scene.TimerScheduler.RepeatedTimer(TbFuncParamConfig.AccountRevokeCheckInterval,
            () => self.Confirm().Coroutine());
    }
}

[Entity("Game")]
public sealed class AccountRevocationComponentDestroySystem : DestroySystem<AccountRevocationComponent>
{
    protected override void Destroy(AccountRevocationComponent self)
    {
        self.Scene.TimerScheduler.Remove(ref self.TimerId);
        self.Confirming = false;
    }
}

public static class AccountRevocationComponentSystem
{
    /// <summary>
    /// 撤销确认：撤销记录写入后，Gate 不再转发，Game 取得玩家锁的批次也会被拒；
    /// 这里再依次取得该账号每个角色的玩家锁，等已在锁内的批次按原规则结清，之后写确认时间。
    /// </summary>
    public static async FTask Confirm(this AccountRevocationComponent self)
    {
        if (self.Confirming)
        {
            return;
        }

        self.Confirming = true;
        var scene = self.Scene;
        try
        {
            var database = scene.World.Database;
            foreach (var revocation in await database.QueryObjects<AccountRevocation>(d => d.ConfirmedAt == 0))
            {
                var roles = await database.Query<PlayerData>(d => d.AccountID == revocation.Id);
                var gameplay = scene.GetComponent<GameplayRouteComponent>();
                long generation = 0;
                foreach (var role in roles)
                    generation = Math.Max(generation, await gameplay.TerminateRevoked(role.Id));
                // 正在结清的角色被撤销，整批取消；之后才写确认，中断后重来仍会先取消。
                if (generation > 0)
                    await gameplay.Cancel(generation, $"账号 {revocation.Id} 的邀请被撤销");

                revocation.ConfirmedAt = TimeHelper.Now;
                await database.SaveObject(revocation);
                Log.Info($"邀请撤销已确认：账号 {revocation.Id}，角色 {roles.Count} 个");
            }
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            Log.Warning($"邀请撤销确认读写失败（{error.GetType().Name}），下一轮重试");
        }
        finally
        {
            if (!self.IsDisposed)
            {
                self.Confirming = false;
            }
        }
    }
}
