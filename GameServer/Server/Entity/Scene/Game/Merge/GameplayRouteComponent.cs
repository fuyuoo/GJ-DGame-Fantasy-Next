using Fantasy.Entitas;
using GameplayCandidate;

namespace Fantasy;

/// <summary>二合权威 Game 上的玩法路由和本机运维入口，二合请求都从这里取执行版本。</summary>
public sealed class GameplayRouteComponent : Entity
{
    public GameplayRoute Route = null!;

    /// <summary>本机玩法目录；没有绑定时为空，不接受切换。</summary>
    public GameplayHome? Home;

    public long TimerId;

    /// <summary>上一轮命令还在执行时，本轮跳过：同一时刻只有一次切换。</summary>
    public bool Busy;

    /// <summary>为回收已卸载的版本还能请求几次 GC；用完仍没回收就是有引用没放手，不再反复请求。</summary>
    public int CollectionsLeft;

    /// <summary>还没结束的规则切换批次，数据库里那一份的只读副本；没有时为空。只由 MergeSwitchBatchSystem 换。</summary>
    public MergeSwitchBatch? Batch;

    /// <summary>最近一批已生效的规则切换，当前规则由它而来；没有切换过规则为空。</summary>
    public MergeSwitchBatch? Effective;

    /// <summary>
    /// 整批放行中：处理器取得玩家锁后先看它，为 true 时不取版本、不写档，回“稍后重连”。
    /// 从放行复检前设上，到批次取消或目标规则生效才放开；写库结果不明时一直设着，直到核对过库里的批次。
    /// </summary>
    public bool Frozen;

    /// <summary>不为空时到这个时刻（Unix 毫秒）重新核对批次：角色的切换阶段变过、上次读写库失败，或到了再推通知的时候。</summary>
    public long? RecheckAt;

    /// <summary>到这个时刻（Unix 毫秒）之后，核对批次时给通知过却没有回应的角色再推一次。</summary>
    public long RenotifyAt;

    /// <summary>本进程启动时目标候选已不可用的原因；不为空时批次保持暂停。</summary>
    public string? TargetProblem;
}
