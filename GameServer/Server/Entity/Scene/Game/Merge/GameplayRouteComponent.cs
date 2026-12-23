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
}
