using Fantasy.Entitas;

namespace Fantasy;

/// <summary>
/// 认证会话上的已登录账号：认证成功后挂到该 Session，最近区服等后续写入只接受这个账号。
/// </summary>
public sealed class AuthenticatedAccountComponent : Entity
{
    public long AccountId { get; set; }
}
