namespace Fantasy;

/// <summary>
/// 邀请撤销记录（普通对象，集合名 AccountRevocation），由邀请工具 GameServer/Tools/InviteAccess 写入账号库和玩家库各一份。
/// 账号库的一份让认证拒绝再登录；玩家库的一份让 Gate 拒绝旧授权、Game 在玩家锁内拒绝写档，
/// Game 在锁内排过该账号全部角色的在途批次后写 <see cref="ConfirmedAt"/>，即撤销确认。
/// 邀请工具链接同一份源码，字段两端一致。
/// </summary>
public sealed class AccountRevocation
{
    /// <summary>账号 Id（Account.Id，PlayerData.AccountID）。</summary>
    public long Id { get; set; }

    /// <summary>写入撤销的 Unix 毫秒。</summary>
    public long RevokedAt { get; set; }

    /// <summary>Game 确认撤销的 Unix 毫秒；0 表示尚未确认。只在玩家库的一份上写。</summary>
    public long ConfirmedAt { get; set; }
}
