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

    /// <summary>
    /// 当前分支最近 MergeGame.MaxCommandsPerBatch 条确认，供重发去重取回原结果。
    /// 窗口大小来自协议单批上限：客户端同一时刻只有一批在途，重发最多落后一批；更早的序号返回 BranchClosed。
    /// </summary>
    public List<MergeCommandReceipt> Receipts { get; set; } = [];
}

/// <summary>一条指令的确认。#535 之前的存档在这里多一个完整状态 State 字段，读档时跳过。</summary>
public sealed class MergeCommandReceipt
{
    /// <summary>这条指令结算后，玩法状态在它的序号上的摘要（MergeGame.ComputeStateDigest）。</summary>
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
