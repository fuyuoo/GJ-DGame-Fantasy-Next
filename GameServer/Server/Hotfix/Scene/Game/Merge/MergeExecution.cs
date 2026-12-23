using DGame.SharedGameplay;
using Fantasy;
using GameProto;

namespace Hotfix;

/// <summary>
/// 本版玩法的执行：开局、从存档状态恢复、结算一条指令、算摘要和存出状态。服务端只有这里使用共享规则和 <see cref="MergeGame"/> 实例，
/// 请求处理器只管锁、授权、分支、序号、回执窗口、写档和回包。
/// </summary>
public sealed class MergeExecution
{
    private static readonly Lazy<MergeRules> s_rules = new(() => MergeRuleTables.Load(ConfigSystem.Instance.Tables));

    private readonly MergeGame m_game;

    private MergeExecution(MergeGame game) => m_game = game;

    /// <summary>服务端执行的玩法版本。</summary>
    public static string PlayVersion => s_rules.Value.PlayVersion;

    /// <summary>新开一局，体力恢复等从 <paramref name="openingTime"/>（Unix 秒）起算。</summary>
    public static MergeExecution Create(long openingTime) => new(MergeGame.Create(s_rules.Value, openingTime));

    /// <summary>从本版存档的状态字节恢复；损坏或与规则对不上时抛 InvalidDataException。</summary>
    public static MergeExecution Restore(byte[] state) => new(MergeGame.Restore(s_rules.Value, state));

    public byte[] SaveState() => m_game.SaveState();

    /// <summary>当前状态在某个确认序号上的摘要。</summary>
    public string Digest(long sequence) => m_game.ComputeStateDigest(sequence);

    /// <summary>
    /// 按指令自带的序号和逻辑时间结算一条，返回回执；规则拒绝也有回执，状态不变。
    /// 指令类型未知或带了多余参数时返回 null，什么都不改。序号是否连续由调用方先判定。
    /// </summary>
    /// <param name="receivedAt">服务器收到时间，Unix 秒。</param>
    public MergeCommandReceipt? Execute(InnerMergeOperation operation, long receivedAt, bool allowGm)
    {
        // 协议的指令类型取值与共享规则相同。
        if (!MergeCommand.TryCreate((MergeCommandType)operation.Kind, operation.A, operation.B, operation.C, out var command, operation.Ink))
            return null;

        // 逻辑时间不得晚于收到时间加容差；早于上一条已生效指令由共享规则拒绝。
        // 两种拒绝都照常确认序号，客户端预测不到这个结果，会按数据不一致走快照恢复。
        bool ahead = operation.LogicalTime > receivedAt + s_rules.Value.Settings.CommandTimeToleranceSeconds;
        var outcome = ahead
            ? default
            : m_game.Submit(command, operation.Sequence, operation.LogicalTime, allowGm);
        return new MergeCommandReceipt
        {
            Digest = Digest(operation.Sequence),
            Rejection = (int)(ahead ? MergeRejection.LogicalTimeAhead : outcome.Rejection),
            Events = ahead ? [] : Array.ConvertAll(outcome.Events, item => new MergeCommandEvent
            {
                Kind = (int)item.Kind,
                Source = item.Source,
                Target = item.Target,
                Piece = item.Piece,
                Value = item.Value
            })
        };
    }
}
