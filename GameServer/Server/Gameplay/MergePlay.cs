using DGame.SharedGameplay;
using GameplayContract;

namespace Gameplay;

/// <summary>
/// 本版玩法：用一个配置目录装配共享规则，开局、恢复并逐条结算。由 <see cref="MergePlayLoader"/> 按类型名创建。
/// 服务端只有这里使用共享规则和 <see cref="MergeGame"/>，请求处理器只管锁、授权、分支、序号、回执窗口、写档和回包。
/// </summary>
public sealed class MergePlay(string configRoot) : IMergePlay
{
    private readonly MergeRules m_rules = MergeRuleTables.Load(configRoot);

    public string PlayVersion => m_rules.PlayVersion;
    public int ProtocolVersion => GameplayHost.ProtocolVersion;
#if GAMEPLAY_TEST_VARIANT
    public string Diagnostic => "test-variant";
#else
    public string Diagnostic => "release";
#endif
    public int MaxCommandsPerBatch => MergeGame.MaxCommandsPerBatch;
    public long MaxSequence => MergeGame.MaxSequence;

    public bool FitsBatch(IEnumerable<byte[]?> inks) => ScheduleInk.FitsBatch(inks);

    public IMergeGame Create(long openingTime) => new Game(m_rules, MergeGame.Create(m_rules, openingTime));

    public IMergeGame Restore(byte[] state) => new Game(m_rules, MergeGame.Restore(m_rules, state));

    private sealed class Game(MergeRules rules, MergeGame game) : IMergeGame
    {
        public byte[] SaveState() => game.SaveState();

        public string Digest(long sequence) => game.ComputeStateDigest(sequence);

        public MergeCommandReceipt? Execute(in MergeOperation operation, long receivedAt, bool allowGm)
        {
            // 协议的指令类型取值与共享规则相同。
            if (!MergeCommand.TryCreate((MergeCommandType)operation.Kind, operation.A, operation.B, operation.C, out var command, operation.Ink))
                return null;

            // 逻辑时间不得晚于收到时间加容差；早于上一条已生效指令由共享规则拒绝。
            // 两种拒绝都照常确认序号，客户端预测不到这个结果，会按数据不一致走快照恢复。
            bool ahead = operation.LogicalTime > receivedAt + rules.Settings.CommandTimeToleranceSeconds;
            var outcome = ahead
                ? default
                : game.Submit(command, operation.Sequence, operation.LogicalTime, allowGm);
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
}
