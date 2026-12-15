using Fantasy;
using Fantasy.Entitas;

namespace Hotfix;

public sealed class AccountComponentDestroySystem : DestroySystem<Account>
{
    protected override void Destroy(Account self)
    {
        self.Username = string.Empty;
        self.PasswordHash = string.Empty;
        self.Invited = false;
        self.CreateTime = 0;
        self.LastLoginTime = 0;
        self.RecentServerList.Clear();
    }
}