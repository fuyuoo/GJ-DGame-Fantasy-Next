using Fantasy;
using GameplayCandidate;
using GameplayContract;
using Hotfix;
using static MergeContractFixture;

/// <summary>结清声明（#306）和放行后答复（#308）的判定，不起 Fantasy 和数据库：哪些声明有效、冻结到哪、走哪一种结果。经 KCP 的整条流程见 MergeAuthority 的 SettleCheck、ReleaseCheck。</summary>
static class MergeSettlementCases
{
    private const long Confirmed = 10;
    private const long Now = 1_700_000_000_000;
    private const long MaxSequence = 1000;

    public static void Run(IMergePlay play)
    {
        Rejected();
        Outcomes();
        Upper();
        var executing = new GameplayVersion(new GameplayTarget("source"), 4, play, null);
        Opening(executing);
        Released(executing);
    }

    // 放行前后同一个角色再问（#308）：裁决随批次变，状态一直是结清时的那一份，不含之后的新进度。
    private static void Released(GameplayVersion executing)
    {
        foreach (var (state, stage, expected) in new[]
        {
            (MergeBatchState.AllSettled, MergeSwitchStage.Settled, MergeSettleDisposition.SettledAwaitBatch),
            (MergeBatchState.Committed, MergeSwitchStage.Settled, MergeSettleDisposition.SettledAwaitBatch),
            (MergeBatchState.Effective, MergeSwitchStage.Settled, MergeSettleDisposition.TargetEffective),
            (MergeBatchState.Effective, MergeSwitchStage.Recovered, MergeSettleDisposition.TargetEffective),
            (MergeBatchState.Effective, MergeSwitchStage.Revoked, MergeSettleDisposition.InviteRevoked),
            (MergeBatchState.Cancelled, MergeSwitchStage.Settled, MergeSettleDisposition.BatchCancelled)
        })
        {
            var batch = Batch(state);
            var (save, record) = Save(stage, 10);
            (save.PlayVersion, record.PlayVersion, record.ClosedBranch) = ("source-play", "source-play", "closed");
            (record.ConfirmedSequence, record.ConfirmedDigest) = (Confirmed, "digest-10");
            save.Branch = save.PreviousBranch = "";
            if (state == MergeBatchState.Effective && stage != MergeSwitchStage.Revoked)
                MergeSettlement.Enact(record, save, batch.TargetPlayVersion, "target-10", Now);
            // 重新开局之后又确认了几条。
            (save.Branch, save.ConfirmedSequence) = ("new", 13);
            var told = MergeSettlement.State(batch, save, executing, "digest-13");
            bool ended = state == MergeBatchState.Cancelled;
            Fields($"{state} 时 {stage}", ("裁决", MergeSettlement.Disposition(batch, record), expected), ("分支", told.Branch, ended ? "new" : "closed"),
                ("玩法版本", told.PlayVersion, "source-play"), ("确认点", told.ConfirmedSequence, ended ? 13L : 10L), ("摘要", told.ConfirmedDigest, ended ? "digest-13" : "digest-10"),
                ("未确认部分作废", told.HasPendingQueue, stage == MergeSwitchStage.Recovered),
                ("处置", told.Target.Action, (int)(state == MergeBatchState.Effective ? MergeVersionAction.UpdateRelogin : MergeVersionAction.SettleOldBranch)));
        }

        var (late, _) = Save(MergeSwitchStage.None);
        (late.PlayVersion, late.State) = ("older-play", [1, 2, 3]);
        MergeSettlement.Adopt(Batch(MergeBatchState.Effective), late, "older-release", "digest-10", "target-10", Now);
        Fields("没登录的角色之后开局", ("存档规则", late.PlayVersion, "target-play"), ("状态字节", Convert.ToHexString(late.State), "010203"), ("可写分支", late.Branch, ""),
            ("确认点", late.ConfirmedSequence, Confirmed), ("阶段", late.Switch!.Stage, MergeSwitchStage.Recovered), ("原因", late.Switch.Reason, MergeRecoveryReason.Absent),
            ("原规则", late.Switch.PlayVersion, "older-play"), ("原发布号", late.Switch.Release, "older-release"), ("原摘要", late.Switch.ConfirmedDigest, "digest-10"),
            ("目标摘要", late.Switch.TargetDigest, "target-10"));
        Pass("放行后重复询问得到同一份结清结果，撤销优先；没登录的角色切换时状态字节和确认点不变，单独记原因");

        static MergeSwitchBatch Batch(MergeBatchState state)
            => new() { Id = 5, State = state, SettleReleases = ["able"], PlayVersion = "source-play", TargetPlayVersion = "target-play", TargetRelease = "target" };
    }

    // 批次期间开局：有能力的通知结清，没有能力的只记到场；之前冻结的上界只在换成没有能力的客户端时撤掉。
    private static void Opening(GameplayVersion executing)
    {
        foreach (var (release, state, before, expected, check) in new (string, MergeBatchState, MergeSwitchStage, MergeSwitchStage, string)[]
        {
            ("able", MergeBatchState.Settling, MergeSwitchStage.None, MergeSwitchStage.Notified, "结清中"),
            ("able", MergeBatchState.AllSettled, MergeSwitchStage.None, MergeSwitchStage.Notified, "全部结清后又来一个"),
            ("able", MergeBatchState.Paused, MergeSwitchStage.None, MergeSwitchStage.Present, "暂停中"),
            ("able", MergeBatchState.Settling, MergeSwitchStage.Present, MergeSwitchStage.Notified, "换上有能力的版本"),
            ("able", MergeBatchState.Paused, MergeSwitchStage.Frozen, MergeSwitchStage.Frozen, "暂停中续接已冻结的"),
            ("old", MergeBatchState.Settling, MergeSwitchStage.None, MergeSwitchStage.Present, "没有能力"),
            ("", MergeBatchState.Settling, MergeSwitchStage.None, MergeSwitchStage.Present, "没报发布号"),
            ("old", MergeBatchState.Settling, MergeSwitchStage.Frozen, MergeSwitchStage.Present, "冻结后换成没有能力的客户端"),
            ("old", MergeBatchState.Settling, MergeSwitchStage.Settled, MergeSwitchStage.Settled, "结清后换成没有能力的客户端")
        })
        {
            var (save, _) = Save(before, before == MergeSwitchStage.Frozen ? 14 : null);
            if (before == MergeSwitchStage.None)
                save.Switch = null;
            save.LoadedRelease = release;
            var batch = new MergeSwitchBatch { Id = 5, State = state, SettleReleases = ["able"] };
            Fields($"批次期间开局：{check}", ("有改动", MergeSettlement.Enter(batch, save, executing), before != expected), ("阶段", save.Switch!.Stage, expected),
                ("上界", save.Switch.UpperSequence, expected == MergeSwitchStage.Frozen ? 14L : null),
                ("让客户端结清", MergeSettlement.Announced(batch, save), release == "able" && expected >= MergeSwitchStage.Notified));
        }
        Pass("批次期间开局按结清能力通知或只记到场，没有能力的客户端不会收到结清处置，也不受旧上界限制");
    }

    // 对不上存档的声明：什么都不改。
    private static void Rejected()
    {
        foreach (var (claim, check) in new[]
        {
            (Claim(11, 12), "确认点超过服务器"), (Claim(-1, 12), "确认点为负"), (Claim(8, 9), "上界低于服务器确认点"),
            (Claim(10, MaxSequence + 1), "上界超过玩法上限"), (Claim(10, 12, pending: false), "有待补序号却说没有队列"),
            (Claim(10, 10, pending: true), "没有待补序号却说有队列"), (Claim(10, 12, digest: ""), "没有摘要"),
            (Claim(3, 12), "确认点已滑出回执窗口，核对不了摘要"), (Claim(10, 12, entry: MergeSwitchEntry.Unknown), "没说续接还是冷登录")
        })
        {
            var (save, record) = Save(MergeSwitchStage.Notified);
            Fields($"结清声明：{check}", ("有改动", Declare(record, save, claim), false), ("阶段", record.Stage, MergeSwitchStage.Notified),
                ("上界", record.UpperSequence, null), ("分支", save.Branch, "current"), ("确认点", save.ConfirmedSequence, Confirmed));
        }
        foreach (var stage in new[] { MergeSwitchStage.Present, MergeSwitchStage.Settled, MergeSwitchStage.Recovered, MergeSwitchStage.Revoked })
        {
            var (save, record) = Save(stage);
            Fields($"{stage} 时收到声明", ("有改动", Declare(record, save, Claim(10, 10)), false), ("阶段", record.Stage, stage));
        }
        Pass("对不上存档、残缺或已有结果时的声明什么都不改");
    }

    private static void Outcomes()
    {
        foreach (var (frozen, claim, stage, reason, upper, check) in new (long?, InnerMergeSwitchState, MergeSwitchStage, MergeRecoveryReason, long?, string)[]
        {
            (null, Claim(10, 10), MergeSwitchStage.Settled, MergeRecoveryReason.None, 10, "续接且没有队列"),
            (null, Claim(9, 10), MergeSwitchStage.Settled, MergeRecoveryReason.None, 10, "最后一批已确认、客户端还没收到"),
            (null, Claim(10, 14), MergeSwitchStage.Frozen, MergeRecoveryReason.None, 14, "续接且有队列"),
            (null, Claim(10, 14, entry: MergeSwitchEntry.ColdLogin), MergeSwitchStage.Frozen, MergeRecoveryReason.None, 14, "冷登录带着本机积压"),
            (null, Claim(10, 10, entry: MergeSwitchEntry.ColdLogin), MergeSwitchStage.Recovered, MergeRecoveryReason.ColdLogin, null, "冷登录没有队列"),
            (14, Claim(10, 10, entry: MergeSwitchEntry.ColdLogin), MergeSwitchStage.Recovered, MergeRecoveryReason.ColdLogin, 14, "冻结后冷登录没有队列"),
            (14, Claim(10, 10), MergeSwitchStage.Recovered, MergeRecoveryReason.QueueLost, 14, "冻结后续接，队列没了"),
            (null, Claim(10, 14, digest: "other"), MergeSwitchStage.Recovered, MergeRecoveryReason.DigestMismatch, 14, "同一确认点摘要不同"),
            (14, Claim(9, 14, digest: "other"), MergeSwitchStage.Recovered, MergeRecoveryReason.DigestMismatch, 14, "较早确认点的摘要与回执不同")
        })
        {
            var (save, record) = Save(frozen == null ? MergeSwitchStage.Notified : MergeSwitchStage.Frozen, frozen);
            bool closed = stage != MergeSwitchStage.Frozen;
            Fields($"结清声明：{check}", ("有改动", Declare(record, save, claim), true), ("阶段", record.Stage, stage), ("原因", record.Reason, reason),
                ("上界", record.UpperSequence, upper), ("可写分支", save.Branch, closed ? "" : "current"), ("旧分支", save.PreviousBranch, closed ? "" : "previous"),
                ("关闭的分支", record.ClosedBranch, closed ? "current" : ""), ("最终确认点", record.ConfirmedSequence, closed ? Confirmed : 0L),
                ("最终摘要", record.ConfirmedDigest, closed ? "digest-10" : ""), ("存档确认点", save.ConfirmedSequence, Confirmed));
        }
        Pass("正常结清、冻结和三种权威恢复各得各的结果，确认点都取存档，不随声明前进");
    }

    // 首次声明定下上界：之后不扩大，也不因为队列变短而改小；补到上界才结清。
    private static void Upper()
    {
        var (save, record) = Save(MergeSwitchStage.Notified);
        Declare(record, save, Claim(10, 14));
        foreach (var (upper, check) in new[] { (15L, "扩大"), (12L, "缩短"), (14L, "重复") })
            Fields($"冻结后{check}上界", ("有改动", Declare(record, save, Claim(10, upper)), false), ("上界", record.UpperSequence, 14L), ("阶段", record.Stage, MergeSwitchStage.Frozen));
        save.ConfirmedSequence = 13;
        Fields("补到 13", ("结清", MergeSettlement.Complete(record, save, "digest-13", Now), false), ("可写分支", save.Branch, "current"));
        save.ConfirmedSequence = 14;
        Fields("补到 14", ("结清", MergeSettlement.Complete(record, save, "digest-14", Now), true), ("阶段", record.Stage, MergeSwitchStage.Settled),
            ("最终确认点", record.ConfirmedSequence, 14L), ("最终摘要", record.ConfirmedDigest, "digest-14"), ("可写分支", save.Branch, ""));
        Fields("结清后撤销邀请", ("有改动", MergeSettlement.Revoke(record, save, "digest-14", Now), true), ("阶段", record.Stage, MergeSwitchStage.Revoked),
            ("最终确认点", record.ConfirmedSequence, 14L), ("关闭的分支", record.ClosedBranch, "current"));
        Pass("首次声明的上界不再变，连续确认到上界才正常结清；撤销单独记，不算结清");
    }

    private static bool Declare(MergeSwitchRecord record, MergeSaveData save, InnerMergeSwitchState claim) => MergeSettlement.Declare(record, save, claim,
        sequence => sequence is 9 or 10 ? $"digest-{sequence}" : null, MaxSequence, Now);

    private static (MergeSaveData Save, MergeSwitchRecord Record) Save(MergeSwitchStage stage, long? upper = null)
    {
        var record = new MergeSwitchRecord { Generation = 5, Stage = stage, Branch = "origin", UpperSequence = upper };
        return (new MergeSaveData { Branch = "current", PreviousBranch = "previous", ConfirmedSequence = Confirmed, Switch = record }, record);
    }

    private static InnerMergeSwitchState Claim(long confirmed, long upper, bool? pending = null, string? digest = null,
        MergeSwitchEntry entry = MergeSwitchEntry.Resume)
    {
        var state = InnerMergeSwitchState.Create();
        state.Entry = (int)entry;
        state.HasPendingQueue = pending ?? upper > confirmed;
        state.ConfirmedSequence = confirmed;
        state.ConfirmedDigest = digest ?? $"digest-{confirmed}";
        state.PendingUpperSequence = upper;
        return state;
    }

    private static void Pass(string check) => Console.WriteLine($"PASS [结清判定] {check}");
}
