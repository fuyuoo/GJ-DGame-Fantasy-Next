#nullable enable
using System.Runtime.Loader;
using GameplayContract;

namespace GameplayCandidate;

/// <summary>
/// 权威 Game 的玩法路由：当前版本、可撤回到的上一版本，以及已换下、还没回收的版本。替换是一次赋值，没有中间状态。
/// 只在权威 Game 的 Scene 线程上使用。装载的版本只由这里持有。
/// </summary>
public sealed class GameplayRoute(GameplayVersion current, GameplayTarget? previous)
{
    private readonly List<GameplayVersion> m_retired = [];

    public GameplayVersion Current { get; private set; } = current;

    /// <summary>撤回的去向；没有激活过，或刚撤回过时为空。</summary>
    public GameplayTarget? Previous { get; private set; } = previous;

    /// <summary>已换下的版本，<see cref="Reclaim"/> 确认回收后移除。</summary>
    public IReadOnlyList<GameplayVersion> Retired => m_retired;

    /// <summary>已确认回收的版本数。</summary>
    public int Reclaimed { get; private set; }

    /// <summary>取当前版本执行一批，在玩家锁内调用；用完 Dispose。期间换版不影响这一批。</summary>
    public GameplayLease Take() => new(Current);

    /// <summary>换上 <paramref name="next"/>；换下的版本等在途批次用完再卸载。</summary>
    public void Switch(GameplayVersion next, GameplayTarget? previous)
    {
        var old = Current;
        Current = next;
        Previous = previous;
        m_retired.Add(old);
        old.Retire();
    }

    /// <summary>放掉一个临时装载的版本（读旧规则的存档用过），和换下的版本一样卸载并等待回收。</summary>
    public void Discard(GameplayVersion version)
    {
        m_retired.Add(version);
        version.Retire();
    }

    /// <summary>移除并返回已经回收的版本。</summary>
    public IReadOnlyList<GameplayVersion> Reclaim()
    {
        var gone = m_retired.Where(version => version.Collected).ToArray();
        m_retired.RemoveAll(gone.Contains);
        Reclaimed += gone.Length;
        return gone;
    }
}

/// <summary>一个装载好的玩法版本和它对外的发布身份。</summary>
public sealed class GameplayVersion
{
    private readonly WeakReference m_context;
    private IMergePlay? m_play;
    private bool m_retired;

    /// <param name="generation">这次激活（或部署）的代次，随开局和批次的目标下发。</param>
    /// <param name="minHost">最低客户端宿主版本，空为不检查。</param>
    public GameplayVersion(GameplayTarget target, long generation, IMergePlay play, Version? minHost)
    {
        m_play = play;
        m_context = new WeakReference(AssemblyLoadContext.GetLoadContext(play.GetType().Assembly));
        Target = target;
        Generation = generation;
        MinHost = minHost;
        PlayVersion = play.PlayVersion;
        Diagnostic = play.Diagnostic;
        ModuleVersionId = play.GetType().Module.ModuleVersionId.ToString("N");
    }

    public GameplayTarget Target { get; }
    public long Generation { get; }
    public Version? MinHost { get; }
    public string PlayVersion { get; }
    public string Diagnostic { get; }
    public string ModuleVersionId { get; }

    /// <summary>正在用这一版的请求数。</summary>
    public int InUse { get; private set; }

    /// <summary>累计用这一版处理的请求数，含开局与结清回执。</summary>
    public long Requests { get; private set; }

    /// <summary>已换下且在途请求用完，上下文已请求卸载。</summary>
    public bool Unloaded => m_play == null;

    /// <summary>卸载后上下文已被回收。</summary>
    public bool Collected => Unloaded && !m_context.IsAlive;

    /// <summary>换下之后不能再取。</summary>
    public IMergePlay Play => m_play ?? throw new InvalidOperationException($"玩法版本 {Target.Release}（代次 {Generation}）已卸载");

    internal void Enter()
    {
        InUse++;
        Requests++;
    }

    internal void Leave()
    {
        InUse--;
        UnloadWhenIdle();
    }

    internal void Retire()
    {
        m_retired = true;
        UnloadWhenIdle();
    }

    private void UnloadWhenIdle()
    {
        if (!m_retired || InUse > 0 || m_play == null)
            return;
        MergePlayLoader.Unload(m_play);
        m_play = null;
    }
}

/// <summary>一次请求对一个版本的占用。</summary>
public sealed class GameplayLease : IDisposable
{
    private bool m_disposed;

    internal GameplayLease(GameplayVersion version)
    {
        Version = version;
        version.Enter();
    }

    public GameplayVersion Version { get; }

    public void Dispose()
    {
        if (m_disposed)
            return;
        m_disposed = true;
        Version.Leave();
    }
}
