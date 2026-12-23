namespace GameplayContract;

/// <summary>宿主与玩法模块之间的版本约定。常量会编译进模块，所以模块报出的是它自己编译时的值。</summary>
public static class GameplayHost
{
    /// <summary>二合外网协议版本。Outer 二合消息不兼容改动时与客户端 MergeVersionCheck.ProtocolVersion 一起加一。</summary>
    public const int ProtocolVersion = 1;

    /// <summary>
    /// 本宿主的契约版本（GameplayContract 的 AssemblyVersion）。模块要求的最低宿主是它编译时引用的契约版本：
    /// 主版本相同且不高于本宿主才能装载。契约加成员时加次版本，改或删成员时加主版本。
    /// </summary>
    public static Version Contract { get; } = typeof(IMergePlay).Assembly.GetName().Version!;
}

/// <summary>
/// 一个装载好的玩法版本：一份玩法程序集加一份配置。实例和它给出的 <see cref="IMergeGame"/> 都来自可回收上下文，
/// 宿主一次请求只取一次、用到底，不放进实体、缓存或订阅；能留下的只有本契约里的值和状态字节。
/// </summary>
public interface IMergePlay
{
    /// <summary>规则、配置和指令版本合成的玩法版本。</summary>
    string PlayVersion { get; }

    /// <summary>模块编译时的 <see cref="GameplayHost.ProtocolVersion"/>。</summary>
    int ProtocolVersion { get; }

    /// <summary>
    /// 执行诊断：实现的标识，正式构建为 release，测试变体见 Gameplay.csproj。
    /// 同 PlayVersion 的两个实现靠它和模块 MVID 区分，不影响结算。
    /// </summary>
    string Diagnostic { get; }

    /// <summary>一批最多几条指令，也是回执窗口的条数。</summary>
    int MaxCommandsPerBatch { get; }

    /// <summary>指令序号上限。</summary>
    long MaxSequence { get; }

    /// <summary>一批指令的笔迹能否提交：每条的字节数和带笔迹的条数都在上限内。</summary>
    bool FitsBatch(IEnumerable<byte[]?> inks);

    /// <summary>新开一局，体力恢复等从 <paramref name="openingTime"/>（Unix 秒）起算。</summary>
    IMergeGame Create(long openingTime);

    /// <summary>从本版存档的状态字节恢复；损坏或与规则对不上时抛 InvalidDataException，不改 <paramref name="state"/>。</summary>
    IMergeGame Restore(byte[] state);
}

/// <summary>一个玩家的一局，只在一次请求内使用。</summary>
public interface IMergeGame
{
    byte[] SaveState();

    /// <summary>当前状态在某个确认序号上的摘要。</summary>
    string Digest(long sequence);

    /// <summary>
    /// 按指令自带的序号和逻辑时间结算一条，返回回执；规则拒绝也有回执，状态不变。
    /// 指令类型未知或带了多余参数时返回 null，什么都不改。序号是否连续由调用方先判定。
    /// </summary>
    /// <param name="receivedAt">服务器收到时间，Unix 秒。</param>
    MergeCommandReceipt? Execute(in MergeOperation operation, long receivedAt, bool allowGm);
}

/// <summary>一条待结算的指令，字段含义同协议的二合指令。</summary>
public readonly record struct MergeOperation(long Sequence, long LogicalTime, int Kind, int A, int B, int C, byte[]? Ink);

/// <summary>一条指令的确认，随存档持久化。#535 之前的存档在这里多一个完整状态 State 字段，读档时跳过。</summary>
public sealed class MergeCommandReceipt
{
    /// <summary>这条指令结算后，玩法状态在它的序号上的摘要（<see cref="IMergeGame.Digest"/>）。</summary>
    public string Digest { get; set; } = string.Empty;
    public int Rejection { get; set; }
    public MergeCommandEvent[] Events { get; set; } = [];
}

/// <summary>共享规则 MergeEvent 的存档形态。</summary>
public sealed class MergeCommandEvent
{
    public int Kind { get; set; }
    public int Source { get; set; }
    public int Target { get; set; }
    public int Piece { get; set; }
    public int Value { get; set; }
}
