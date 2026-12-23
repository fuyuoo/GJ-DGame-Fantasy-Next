using Fantasy;
using GameplayCandidate;

namespace Hotfix;

/// <summary>
/// 规则切换时一个角色的结清判定：只读写存档对象，不碰数据库和批次状态。
/// 调用方持有玩家锁，返回 true 时把存档写一次，确认点、分支关闭和结清结果随同一次写入生效。
/// </summary>
public static class MergeSettlement
{
    /// <summary>客户端实际装载的发布号在有结清能力的名单里；没有记录的按没有能力处理。</summary>
    public static bool CanSettle(MergeSwitchBatch batch, MergeSaveData save) => batch.SettleReleases.Contains(save.LoadedRelease);

    /// <summary>这个角色在这一批的记录；没有参加过这一批时为空。</summary>
    public static MergeSwitchRecord? Of(MergeSwitchBatch? batch, MergeSaveData save)
        => batch != null && save.Switch?.Generation == batch.Id ? save.Switch : null;

    /// <summary>已通知、客户端也能处理：回包的目标带“先结清旧分支”。</summary>
    public static bool Announced(MergeSwitchBatch? batch, MergeSaveData save)
        => Of(batch, save) is { Stage: >= MergeSwitchStage.Notified } && CanSettle(batch!, save);

    /// <summary>
    /// 批次期间开局，在换分支之前调用，记录里的原分支才是积压所属的那一个。
    /// 没有结清能力的客户端只记到场，之前冻结的上界也撤掉：它看不懂结清，不能让它的新操作一直被拒，批次会因它暂停。
    /// </summary>
    public static bool Enter(MergeSwitchBatch batch, MergeSaveData save, GameplayVersion executing)
    {
        var stage = CanSettle(batch, save) && batch.State != MergeBatchState.Paused ? MergeSwitchStage.Notified : MergeSwitchStage.Present;
        var record = Of(batch, save);
        if (record != null && (record.Stage == stage || record.IsClosed() || CanSettle(batch, save) && record.Stage > stage))
            return false;
        save.Switch = Record(batch, save, executing, stage);
        return true;
    }

    /// <summary>批次推进时通知一个角色；已经通知过、已关闭或没有结清能力时不动。</summary>
    public static bool Notify(MergeSwitchBatch batch, MergeSaveData save, GameplayVersion executing)
    {
        if (!CanSettle(batch, save) || Of(batch, save) is { Stage: >= MergeSwitchStage.Notified })
            return false;
        save.Switch = Record(batch, save, executing, MergeSwitchStage.Notified);
        return true;
    }

    /// <summary>
    /// 处理一次结清声明，调用前已核对会话、当前分支、目标和装载版本。声明只用来冻结上界和说明队列还在不在，
    /// 确认点一律取存档；对不上存档的声明不改任何东西。
    /// </summary>
    /// <param name="digestAt">某个已确认序号的摘要；取不到时返回 null。</param>
    public static bool Declare(MergeSwitchRecord record, MergeSaveData save, InnerMergeSwitchState claim, Func<long, string?> digestAt,
        long maxSequence, long now)
    {
        long confirmed = claim.ConfirmedSequence, upper = claim.PendingUpperSequence;
        bool cold = claim.Entry == (int)MergeSwitchEntry.ColdLogin;
        if (record.Stage is not (MergeSwitchStage.Notified or MergeSwitchStage.Frozen) || !cold && claim.Entry != (int)MergeSwitchEntry.Resume ||
            confirmed < 0 || confirmed > save.ConfirmedSequence || upper < save.ConfirmedSequence || upper > maxSequence ||
            claim.HasPendingQueue != upper > confirmed || string.IsNullOrEmpty(claim.ConfirmedDigest) || digestAt(confirmed) is not { } digest)
            return false;

        if (digest != claim.ConfirmedDigest)
        {
            record.UpperSequence ??= upper;
            return Close(save, record, MergeSwitchStage.Recovered, digestAt(save.ConfirmedSequence)!, now, MergeRecoveryReason.DigestMismatch);
        }

        if (claim.HasPendingQueue)
        {
            // 已冻结：上界不变，等补交到上界。
            if (record.Stage == MergeSwitchStage.Frozen)
                return false;
            record.UpperSequence = upper;
            if (upper == save.ConfirmedSequence)
                return Close(save, record, MergeSwitchStage.Settled, digestAt(upper)!, now);
            record.Stage = MergeSwitchStage.Frozen;
            return true;
        }

        // 手里没有队列。声明过的上界还没到，或冷启动后说不清之前有没有未同步的操作，都不是正常结清。
        if (record.Stage == MergeSwitchStage.Frozen || cold)
            return Close(save, record, MergeSwitchStage.Recovered, digest, now, cold ? MergeRecoveryReason.ColdLogin : MergeRecoveryReason.QueueLost);
        record.UpperSequence = upper;
        return Close(save, record, MergeSwitchStage.Settled, digest, now);
    }

    /// <summary>补交之后调用：已冻结且连续确认到上界时正常结清。</summary>
    public static bool Complete(MergeSwitchRecord? record, MergeSaveData save, string digest, long now)
        => record is { Stage: MergeSwitchStage.Frozen } && record.UpperSequence == save.ConfirmedSequence &&
            Close(save, record, MergeSwitchStage.Settled, digest, now);

    /// <summary>邀请在批次中被撤销：不管结清到哪一步都改记撤销，确认点保持最后持久化的那一个。</summary>
    public static bool Revoke(MergeSwitchRecord record, MergeSaveData save, string digest, long now)
        => record.Stage != MergeSwitchStage.Revoked && Close(save, record, MergeSwitchStage.Revoked, digest, now);

    /// <summary>整批放行后把已结清的角色切到目标规则。调用前两套规则已核对过这份存档；玩法状态的字节、确认点和回执都不动。</summary>
    public static void Enact(MergeSwitchRecord record, MergeSaveData save, string targetPlayVersion, string targetDigest, long now)
    {
        save.PlayVersion = targetPlayVersion;
        record.TargetPlayVersion = targetPlayVersion;
        record.TargetDigest = targetDigest;
        record.SwitchedAt = now;
    }

    /// <summary>
    /// 放行时没登录的角色之后开局：关闭旧分支并切到目标规则，记作权威恢复（<see cref="MergeRecoveryReason.Absent"/>）。
    /// 只改内存，随这次开局同一次写入。
    /// </summary>
    /// <param name="batch">让当前规则生效的那一批。</param>
    /// <param name="release">存档原规则的发布号；存档可能比这一批的原规则还旧。</param>
    public static void Adopt(MergeSwitchBatch batch, MergeSaveData save, string release, string digest, string targetDigest, long now)
    {
        var record = new MergeSwitchRecord { Generation = batch.Id, Branch = save.Branch, PlayVersion = save.PlayVersion, Release = release };
        Close(save, record, MergeSwitchStage.Recovered, digest, now, MergeRecoveryReason.Absent);
        Enact(record, save, batch.TargetPlayVersion, targetDigest, now);
        save.Switch = record;
    }

    // 关闭旧分支：存档不再有可写的分支，下次开局才换新的。回执留着，关闭前那一批的重发还能取回原结果。
    private static bool Close(MergeSaveData save, MergeSwitchRecord record, MergeSwitchStage stage, string digest, long now,
        MergeRecoveryReason reason = MergeRecoveryReason.None)
    {
        record.Stage = stage;
        record.Reason = reason;
        record.ConfirmedSequence = save.ConfirmedSequence;
        record.ConfirmedDigest = digest;
        record.ClosedAt = now;
        if (save.Branch.Length > 0)
            record.ClosedBranch = save.Branch;
        save.Branch = string.Empty;
        save.PreviousBranch = string.Empty;
        return true;
    }

    private static MergeSwitchRecord Record(MergeSwitchBatch batch, MergeSaveData save, GameplayVersion executing, MergeSwitchStage stage) => new()
    {
        Generation = batch.Id,
        Stage = stage,
        Branch = save.Branch,
        PlayVersion = save.PlayVersion,
        Release = executing.Target.Release,
        ReleaseGeneration = executing.Generation
    };

    /// <summary>服务器给出的裁决；本人结清和权威恢复都要等整批放行，两者由 <see cref="State"/> 的 HasPendingQueue 区分。</summary>
    public static MergeSettleDisposition Disposition(MergeSwitchBatch batch, MergeSwitchRecord? record)
    {
        if (record?.Stage == MergeSwitchStage.Revoked)
            return MergeSettleDisposition.InviteRevoked;
        if (batch.State == MergeBatchState.Cancelled)
            return MergeSettleDisposition.BatchCancelled;
        if (batch.State == MergeBatchState.Effective)
            return MergeSettleDisposition.TargetEffective;
        return record?.IsClosed() == true ? MergeSettleDisposition.SettledAwaitBatch : MergeSettleDisposition.NotYet;
    }

    /// <summary>批次的目标，处置为先结清旧分支；已生效时为更新后重新登录。</summary>
    public static InnerMergeVersionTarget Target(MergeSwitchBatch batch)
        => Target(batch, batch.State == MergeBatchState.Effective ? MergeVersionAction.UpdateRelogin : MergeVersionAction.SettleOldBranch);

    public static InnerMergeVersionTarget Target(MergeSwitchBatch batch, MergeVersionAction action)
    {
        var target = InnerMergeVersionTarget.Create();
        target.PlayVersion = batch.TargetPlayVersion;
        target.ReleaseId = batch.TargetRelease;
        target.MinHostVersion = batch.TargetMinHost;
        target.Generation = batch.Id;
        target.Action = (int)action;
        return target;
    }

    /// <summary>
    /// 服务器记录的状态。Branch 是当前（或关闭的）分支，PreviousBranch 是积压所属的原分支。
    /// HasPendingQueue 为 true：未裁决时表示已冻结、还没补到 PendingUpperSequence；已裁决时表示走的是权威恢复，
    /// 确认点之后的操作作废，要告知玩家重做，PendingUpperSequence 为 0 表示不知道有几步。
    /// 本批没取消时，已关闭的角色一律取结清时的记录：放行之后再问，得到的仍是原规则下的最终确认点，不含新规则下的进度。
    /// </summary>
    public static InnerMergeSwitchState State(MergeSwitchBatch batch, MergeSaveData save, GameplayVersion executing, string digest)
    {
        var record = Of(batch, save);
        var state = InnerMergeSwitchState.Create();
        if (batch.State != MergeBatchState.Cancelled && record?.IsClosed() == true)
        {
            state.Branch = record.ClosedBranch;
            state.PreviousBranch = record.Branch;
            state.LoadedReleaseId = save.LoadedRelease;
            state.PlayVersion = record.PlayVersion;
            state.ReleaseId = record.Release;
            state.Target = Target(batch);
            state.CanSettle = batch.State != MergeBatchState.Effective && CanSettle(batch, save);
            state.HasPendingQueue = record.Stage == MergeSwitchStage.Recovered;
            state.ConfirmedSequence = record.ConfirmedSequence;
            state.ConfirmedDigest = record.ConfirmedDigest;
            state.PendingUpperSequence = record.UpperSequence ?? 0;
            return state;
        }

        // 取消后还没有重新开局的，仍报关闭的那个分支。
        state.Branch = save.Branch.Length > 0 ? save.Branch : record?.ClosedBranch ?? string.Empty;
        state.PreviousBranch = record?.Branch ?? save.PreviousBranch;
        state.LoadedReleaseId = save.LoadedRelease;
        state.PlayVersion = save.PlayVersion;
        state.ReleaseId = executing.Target.Release;
        state.Target = Target(batch);
        state.CanSettle = batch.State is not (MergeBatchState.Cancelled or MergeBatchState.Effective) && CanSettle(batch, save);
        state.HasPendingQueue = record?.Stage is MergeSwitchStage.Frozen or MergeSwitchStage.Recovered;
        state.ConfirmedSequence = save.ConfirmedSequence;
        state.ConfirmedDigest = digest;
        state.PendingUpperSequence = record?.UpperSequence ?? 0;
        return state;
    }
}
