using Fantasy;
using Fantasy.Tasks;
using Fantasy.Network;
// ReSharper disable InconsistentNaming

namespace Hotfix;

[Message("Authentication")]
public sealed class C2A_RecordRecentServerHandler : Message<C2A_RecordRecentServer>
{
    protected override async FTask Run(Session session, C2A_RecordRecentServer message)
    {
        // 只记录本会话认证过的账号，其他账号 ID 一律忽略。
        var account = session.GetComponent<AuthenticatedAccountComponent>();
        if (account == null || account.AccountId != message.RoleID)
        {
            return;
        }

        await session.Scene.RecordRecentServer(account.AccountId, message.ServerID);
    }
}
