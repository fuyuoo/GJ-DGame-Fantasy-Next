using System.Collections.Concurrent;
using Fantasy;
using Fantasy.Database;
using Fantasy.Tasks;

namespace Hotfix;

/// <summary>
/// 邀请撤销的读取入口。撤销记录（<see cref="AccountRevocation"/>）由邀请工具写入，
/// 认证读账号库的一份，Gate 与 Game 读玩家库的一份。
/// </summary>
public static class AccountAccess
{
    // 角色归属的账号不会变；Develop 下多个 Game Scene 同进程，用并发字典。
    private static readonly ConcurrentDictionary<long, long> AccountOfRole = new();

    public static async FTask<bool> IsRevoked(IDatabase database, long accountId)
        => await database.QueryObject<AccountRevocation>(accountId) != null;

    /// <summary>角色是否仍可写档：角色存在且所属账号未被撤销。</summary>
    public static async FTask<bool> RoleAllowed(IDatabase database, long roleId)
    {
        if (!AccountOfRole.TryGetValue(roleId, out var accountId))
        {
            var role = await database.Query<PlayerData>(roleId);
            if (role == null)
            {
                return false;
            }

            accountId = AccountOfRole.GetOrAdd(roleId, role.AccountID);
        }

        return !await IsRevoked(database, accountId);
    }
}
