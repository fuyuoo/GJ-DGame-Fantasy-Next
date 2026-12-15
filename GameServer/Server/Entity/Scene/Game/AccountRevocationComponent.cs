using Fantasy.Entitas;

namespace Fantasy;

/// <summary>
/// 二合权威 Game 上的撤销确认：按间隔取未确认的撤销记录，在玩家锁内排过该账号各角色的在途批次后写确认时间。
/// </summary>
public sealed class AccountRevocationComponent : Entity
{
    public long TimerId;

    /// <summary>上一轮确认还在等锁或读写库时，本轮跳过。</summary>
    public bool Confirming;
}
