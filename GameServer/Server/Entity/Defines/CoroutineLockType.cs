namespace Fantasy;

/// <summary>
/// 协程锁常量表
/// </summary>
public static class CoroutineLockType
{
    /// <summary>
    /// 注册账号协程锁类型
    /// </summary>
    public const long AccountRegisterLock = 1;

    /// <summary>
    /// 玩家数据加载/创建协程锁类型
    /// </summary>
    public const long PlayerDataCreateLock = 2;

    /// <summary>
    /// 角色名生成/创建协程锁类型
    /// </summary>
    public const long PlayerRoleNameLock = 3;

    /// <summary>同一角色的二合开局、恢复与持久化确认。</summary>
    public const long MergeCommandLock = 5;

    /// <summary>规则切换批次的发起、推进和取消。拿着它可以再取 MergeCommandLock，反过来不行。</summary>
    public const long MergeSwitchBatchLock = 6;
}
