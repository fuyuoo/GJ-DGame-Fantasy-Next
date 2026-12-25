using DGame.SharedGameplay;
using GameplayContract;

namespace Gameplay;

/// <summary>规则与正式模块相同、读不出存档的玩法模块。准入只看版本信息，切换前的存档核对必须拦下它。</summary>
public sealed class MergePlay(string configRoot) : IMergePlay
{
    private readonly MergeRules m_rules = MergeRuleTables.Load(configRoot);

    public string PlayVersion => m_rules.PlayVersion;
    public int ProtocolVersion => GameplayHost.ProtocolVersion;
    public string Diagnostic => "unrestorable";
    public int MaxCommandsPerBatch => MergeGame.MaxCommandsPerBatch;
    public long MaxSequence => MergeGame.MaxSequence;
    public bool FitsBatch(IEnumerable<byte[]?> inks) => throw new NotSupportedException();
    public IMergeGame Create(long openingTime) => throw new NotSupportedException();
    public IMergeGame Restore(byte[] state) => throw new InvalidDataException("测试模块读不出存档");
}
