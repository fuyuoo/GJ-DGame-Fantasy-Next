using Fantasy.Entitas;

namespace Fantasy;

[EntitySerialize(Database = true)]
public sealed class MergeSaveData : Entity
{
    public string PlayVersion { get; set; } = string.Empty;
    /// <summary>完整玩家玩法状态，共享规则 MergeGame.SaveState 的字节。</summary>
    public byte[] State { get; set; } = [];
    public long ConfirmedSequence { get; set; }
    public UInt128 SessionPeerId { get; set; }
    public string AuthorityInstance { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string PreviousBranch { get; set; } = string.Empty;

    // shortcut: 单文档保留当前分支确认，长会话接近 MongoDB 文档上限前改用分段日志。
    public List<MergeCommandReceipt> Receipts { get; set; } = [];
}

public sealed class MergeCommandReceipt
{
    /// <summary>这条指令结算后的完整玩法状态。</summary>
    public byte[] State { get; set; } = [];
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
