namespace Fantasy;

/// <summary>一个角色在一批规则切换里走到哪一步。数值写进存档，不改含义、不重排。</summary>
public enum MergeSwitchStage
{
    None = 0,
    /// <summary>批次期间开过局，还没有通知结清（客户端没有结清能力，或批次正暂停）。</summary>
    Present = 1,
    /// <summary>已通知结清，还没有收到有效声明；照常按原规则提交。</summary>
    Notified = 2,
    /// <summary>已按首次声明冻结上界，只处理上界以内的补交。</summary>
    Frozen = 3,
    /// <summary>正常结清：连续确认到冻结上界，旧分支已关闭。</summary>
    Settled = 4,
    /// <summary>权威恢复：以最后确认点为准，未确认部分作废，旧分支已关闭。不是正常结清。</summary>
    Recovered = 5,
    /// <summary>邀请在批次中被撤销：保留最终确认点，旧分支已关闭，不能恢复。</summary>
    Revoked = 6
}

/// <summary>权威恢复的原因。数值写进存档。</summary>
public enum MergeRecoveryReason
{
    None = 0,
    /// <summary>冷启动登录且手里没有旧队列。换设备登录也是这一种：开局请求里没有能分辨两者的内容。</summary>
    ColdLogin = 1,
    /// <summary>同一进程续接，但已声明的队列没有了（客户端发现分歧后放弃）。</summary>
    QueueLost = 2,
    /// <summary>客户端在同一确认点上的摘要与服务器不同。</summary>
    DigestMismatch = 3,
    /// <summary>整批放行时没有登录（运维标记不必等），之后开局才切到目标规则：本机若还有旧队列，那部分作废。</summary>
    Absent = 4
}

/// <summary>
/// 一个角色最近一批规则切换的记录，随存档同一次写入：确认点、分支关闭和结清结果不会各写一半。
/// 只对 <see cref="Generation"/> 那一批有效；那一批取消后不再起作用，已关闭的分支仍然关闭。
/// </summary>
public sealed class MergeSwitchRecord
{
    /// <summary>批次代次，即 <see cref="MergeSwitchBatch.Id"/>。</summary>
    public long Generation { get; set; }
    public MergeSwitchStage Stage { get; set; }

    /// <summary>通知时的分支，积压属于它；之后重连换出的恢复分支在 MergeSaveData.Branch。</summary>
    public string Branch { get; set; } = string.Empty;
    /// <summary>通知时实际执行的玩法版本、发布号和发布代次。</summary>
    public string PlayVersion { get; set; } = string.Empty;
    public string Release { get; set; } = string.Empty;
    public long ReleaseGeneration { get; set; }

    /// <summary>首次声明冻结的序号上界，之后不再扩大；没有声明过为空。</summary>
    public long? UpperSequence { get; set; }

    /// <summary>以下在关闭旧分支时写下：关闭的分支、最终确认点和原因。</summary>
    public string ClosedBranch { get; set; } = string.Empty;
    public long ConfirmedSequence { get; set; }
    public string ConfirmedDigest { get; set; } = string.Empty;
    public MergeRecoveryReason Reason { get; set; }
    /// <summary>关闭时刻，Unix 毫秒。</summary>
    public long ClosedAt { get; set; }

    /// <summary>
    /// 以下在存档切到目标规则时写下，和 MergeSaveData.PlayVersion 同一次写入；没有切换为空。
    /// 玩法状态的字节不变，上面的原规则版本、确认点和摘要就是切换前的状态。
    /// </summary>
    public string TargetPlayVersion { get; set; } = string.Empty;
    /// <summary>同一确认点按目标规则重算的摘要。</summary>
    public string TargetDigest { get; set; } = string.Empty;
    /// <summary>切换时刻，Unix 毫秒。</summary>
    public long SwitchedAt { get; set; }

    /// <summary>旧分支已关闭，不再接受新操作。</summary>
    public bool IsClosed() => Stage >= MergeSwitchStage.Settled;
}

/// <summary>一批规则切换的状态。数值写进数据库。</summary>
public enum MergeBatchState
{
    /// <summary>有角色的客户端没有结清能力，或目标候选不可用：不发新的结清通知，已通知的照常结清。</summary>
    Paused = 0,
    /// <summary>逐角色通知、冻结、结清。</summary>
    Settling = 1,
    /// <summary>要等的角色都已结清或权威恢复，等待整批放行。</summary>
    AllSettled = 2,
    /// <summary>已取消，终态。</summary>
    Cancelled = 3,
    /// <summary>
    /// 已放行。写下它的那一次写入就是整批切换的唯一提交点：之后只能向前补完各角色存档、激活指针和路由，不能取消。
    /// 补完之前谁都不能开局或提交。
    /// </summary>
    Committed = 4,
    /// <summary>目标规则已生效，终态。最新的一批就是当前规则的来历，激活指针丢了从它补回。</summary>
    Effective = 5
}

/// <summary>
/// 一批规则切换（普通对象，集合名 MergeSwitchBatch），和存档在同一个数据库。同一时刻最多一批没有结束，
/// 由玩法运维入口发起、放行和取消；逐角色的进度在各自存档的 <see cref="MergeSwitchRecord"/>，这里不重复记。
/// 已生效的批次一直保留：撤回和之后才上线的旧存档靠它找到原规则。
/// </summary>
public sealed record MergeSwitchBatch
{
    /// <summary>切换代次，随通知下发；每批都比之前的高，取消后重来也要换新的。</summary>
    public long Id { get; init; }
    public MergeBatchState State { get; init; }
    /// <summary>暂停或取消的原因，给运维看。</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>原规则：结清期间一直由它处理。</summary>
    public string PlayVersion { get; init; } = string.Empty;
    /// <summary>原规则的发布号和候选；候选名为空表示随程序的玩法。生效后撤回、旧存档切换都从这里装回。</summary>
    public string SourceRelease { get; init; } = string.Empty;
    public string SourceCandidate { get; init; } = string.Empty;
    public string SourceManifestSha256 { get; init; } = string.Empty;

    /// <summary>目标候选，已在发起时准入并核对过现有存档；撤回到随程序的玩法时候选名为空。</summary>
    public string TargetPlayVersion { get; init; } = string.Empty;
    public string TargetRelease { get; init; } = string.Empty;
    public string TargetCandidate { get; init; } = string.Empty;
    public string TargetManifestSha256 { get; init; } = string.Empty;
    public string TargetMinHost { get; init; } = string.Empty;
    /// <summary>放行时核对过签名清单的客户端发布号；还没放行为空。</summary>
    public string ClientRelease { get; init; } = string.Empty;

    /// <summary>有结清能力的客户端发布号；名单外和没有记录的一律按没有能力处理。</summary>
    public List<string> SettleReleases { get; init; } = [];
    /// <summary>运维确认没有登录、不必等的角色；批次期间开过局就照样要等。</summary>
    public List<long> Absent { get; init; } = [];

    /// <summary>最近一次状态变化，Unix 毫秒。</summary>
    public long ChangedAt { get; init; }
}
