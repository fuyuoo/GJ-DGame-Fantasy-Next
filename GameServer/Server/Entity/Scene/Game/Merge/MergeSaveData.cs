using Fantasy.Entitas;
using GameplayContract;

namespace Fantasy;

[EntitySerialize(Database = true)]
public sealed class MergeSaveData : Entity
{
    public string PlayVersion { get; set; } = string.Empty;
    /// <summary>完整玩家玩法状态，写下它的玩法版本 IMergeGame.SaveState 的字节。</summary>
    public byte[] State { get; set; } = [];
    public long ConfirmedSequence { get; set; }
    public UInt128 SessionPeerId { get; set; }
    public string AuthorityInstance { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string PreviousBranch { get; set; } = string.Empty;

    /// <summary>
    /// 当前分支最近 IMergePlay.MaxCommandsPerBatch 条确认，供重发去重取回原结果。
    /// 窗口大小来自协议单批上限：客户端同一时刻只有一批在途，重发最多落后一批；更早的序号返回 BranchClosed。
    /// </summary>
    public List<MergeCommandReceipt> Receipts { get; set; } = [];
}
