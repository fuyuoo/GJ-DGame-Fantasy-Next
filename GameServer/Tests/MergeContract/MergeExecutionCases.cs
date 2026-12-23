using DGame.SharedGameplay;
using Fantasy;
using GameProto;
using Hotfix;
using static MergeContractFixture;

/// <summary>
/// 服务端玩法执行（MergeExecution），不起 Fantasy 和数据库。规则取服务端同一份 Binary，时间边界按配置里的容差算，不写死数值。
/// </summary>
static class MergeExecutionCases
{
    private const long OpeningTime = 1700000000;

    public static void Run()
    {
        int tolerance = MergeRuleTables.Load(ConfigSystem.Instance.Tables).Settings.CommandTimeToleranceSeconds;
        int piece = ConfigSystem.Instance.Tables.TbMergePieceConfig.dataList[0].Id;
        var opening = MergeExecution.Create(OpeningTime).SaveState();
        var store = Operation(1, OpeningTime, MergeCommandType.GmStoreReward, piece);

        var game = MergeExecution.Restore(opening);
        var accepted = game.Execute(store, OpeningTime, allowGm: true)!;
        Fields("玩法执行：接受",
            ("Rejection", accepted.Rejection, (int)MergeRejection.None), ("有事件", accepted.Events.Length > 0, true),
            ("Digest", accepted.Digest, game.Digest(1)), ("状态改变", game.SaveState().SequenceEqual(opening), false),
            ("恢复后的摘要", MergeExecution.Restore(game.SaveState()).Digest(1), accepted.Digest));
        Pass("接受的指令带事件，回执摘要等于结算后状态在该序号上的摘要，存出再恢复摘要不变");

        foreach (var (operation, allowGm, expected, check) in new[]
        {
            (store, false, MergeRejection.GmNotAllowed, "不允许 GM"),
            (Operation(1, OpeningTime + tolerance + 1, MergeCommandType.GmStoreReward, piece), true, MergeRejection.LogicalTimeAhead, "晚于收到时间加容差"),
            (Operation(1, OpeningTime - 1, MergeCommandType.GmStoreReward, piece), true, MergeRejection.LogicalTimeRegressed, "早于上一条已生效指令")
        })
        {
            var rejecting = MergeExecution.Restore(opening);
            var receipt = rejecting.Execute(operation, OpeningTime, allowGm)!;
            Fields($"玩法执行：{check}",
                ("Rejection", receipt.Rejection, (int)expected), ("Events", receipt.Events.Length, 0),
                ("Digest", receipt.Digest, MergeExecution.Restore(opening).Digest(1)), ("状态不变", rejecting.SaveState().SequenceEqual(opening), true));
        }
        var edge = MergeExecution.Restore(opening).Execute(
            Operation(1, OpeningTime + tolerance, MergeCommandType.GmStoreReward, piece), OpeningTime, allowGm: true)!;
        Fields("玩法执行：正好等于容差", ("Rejection", edge.Rejection, (int)MergeRejection.None));
        Pass("不允许 GM、时间超前和时间倒退都有回执、零事件、状态不变；正好等于容差时接受");

        foreach (var (operation, check) in new[]
        {
            (Operation(1, OpeningTime, (MergeCommandType)99), "未知类型"),
            (Operation(1, OpeningTime, MergeCommandType.GmStoreReward, piece, 1), "多余参数")
        })
        {
            var untouched = MergeExecution.Restore(opening);
            Fields($"玩法执行：{check}", ("没有回执", untouched.Execute(operation, OpeningTime, allowGm: true) == null, true),
                ("状态不变", untouched.SaveState().SequenceEqual(opening), true));
        }
        Pass("未知类型和多余参数没有回执，状态不变");
    }

    private static InnerMergeOperation Operation(long sequence, long time, MergeCommandType kind, int a = 0, int b = 0)
    {
        var operation = InnerMergeOperation.Create();
        operation.Sequence = sequence;
        operation.LogicalTime = time;
        operation.Kind = (int)kind;
        operation.A = a;
        operation.B = b;
        return operation;
    }

    private static void Pass(string check) => Console.WriteLine($"PASS [玩法执行] {check}");
}
