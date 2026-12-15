using Fantasy.Entitas;

namespace Fantasy;

/// <summary>
/// Gate 上的撤销收尾：按间隔查在线账号里 Game 已确认撤销的，关闭其客户端会话，终止该账号的现有访问。
/// </summary>
public sealed class AccountRevocationGateComponent : Entity
{
    public long TimerId;

    /// <summary>上一轮还在读库时，本轮跳过。</summary>
    public bool Checking;
}
