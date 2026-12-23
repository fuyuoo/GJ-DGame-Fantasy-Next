using Fantasy;
using GameplayCandidate;
using GameplayContract;
using Hotfix;
using static MergeContractFixture;

/// <summary>结清声明的判定（#306），不起 Fantasy 和数据库：哪些声明有效、冻结到哪、走哪一种结果。经 KCP 的整条流程见 MergeAuthority 的 SettleCheck。</summary>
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
        Opening(new GameplayVersion(new GameplayTarget("source"), 4, play, null));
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
