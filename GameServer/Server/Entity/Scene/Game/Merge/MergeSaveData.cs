using Fantasy.Entitas;

namespace Fantasy;

[EntitySerialize(Database = true)]
public sealed class MergeSaveData : Entity
{
    public string PlayVersion { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public int Seed { get; set; }
    public int[] Cells { get; set; } = [];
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
    public int[] Cells { get; set; } = [];
    public int Rejection { get; set; }
    public MergeCommandEvent[] Events { get; set; } = [];
}

public sealed class MergeCommandEvent
{
    public long LogicalTick { get; set; }
    public int Source { get; set; }
    public int Target { get; set; }
    public int Item { get; set; }
}
