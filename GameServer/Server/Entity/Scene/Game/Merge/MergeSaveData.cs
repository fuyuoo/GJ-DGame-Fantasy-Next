using Fantasy.Entitas;
using GameplayContract;

namespace Fantasy;

[EntitySerialize(Database = true)]
public sealed class MergeSaveData : Entity
{
    /// <summary>能执行这份存档的玩法版本。规则切换时只有核对过两套规则读写结果相同，才改成目标版本。</summary>
    public string PlayVersion { get; set; } = string.Empty;
    /// <summary>完整玩家玩法状态，IMergeGame.SaveState 的字节；规则切换不改它。</summary>
    public byte[] State { get; set; } = [];
    public long ConfirmedSequence { get; set; }
    public UInt128 SessionPeerId { get; set; }
    public string AuthorityInstance { get; set; } = string.Empty;
    /// <summary>唯一可写的分支；为空表示已在规则切换中关闭，下次开局换新的。</summary>
    public string Branch { get; set; } = string.Empty;
    public string PreviousBranch { get; set; } = string.Empty;
    /// <summary>最近一次开局时客户端报告的实际装载发布号；这个字段加入之前的存档为空，表示不知道。</summary>
    public string LoadedRelease { get; set; } = string.Empty;
    /// <summary>最近一批规则切换里这个角色的记录；没有参加过为空。</summary>
    public MergeSwitchRecord? Switch { get; set; }

    /// <summary>
    /// 当前分支最近 IMergePlay.MaxCommandsPerBatch 条确认，供重发去重取回原结果。
    /// 窗口大小来自协议单批上限：客户端同一时刻只有一批在途，重发最多落后一批；更早的序号返回 BranchClosed。
    /// </summary>
    public List<MergeCommandReceipt> Receipts { get; set; } = [];
}
