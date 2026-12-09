using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

/// <summary>
/// 纯生产试玩的选步：Headless 脚本试玩（GameHeadless/OrderPlaythrough.cs）和 PlayMode 联机用例编译同一份文件，
/// 所以这里只用共享核心，不引用 Unity、NUnit 或 GameLogic。
/// </summary>
internal static class ProductionStepPicker
{
    /// <summary>
    /// 按 <paramref name="state"/> 选下一条指令，固定优先级：领取日奖励 → 交付凑得齐的订单 → 合成（按格子下标取第一对，目标可以是半遮罩）→
    /// 领取临时奖励仓 → 收取资源棋子 → 点发射器（优先能掉出订单所需棋子链的）→ 满盘时处置一个订单用不上的最低级棋子。都做不了返回 null。
    /// </summary>
    public static MergeCommand? Next(MergeRules rules, IMergeQuery state)
    {
        if (state.DayRewardReady)
            return MergeCommand.ClaimDayReward();

        var orderIds = rules.Days[state.Day - 1].OrderIds;
        var wantedChains = new HashSet<int>();
        for (int i = 0; i < orderIds.Count; i++)
        {
            if (state.OrderDone[i])
                continue;
            var order = rules.Orders[orderIds[i]];
            if (MergeGame.OrderProgress(rules, state, order.Id).Deliverable)
                return MergeCommand.DeliverOrder(order.Id);
            foreach (var need in order.Requirements)
                wantedChains.Add(rules.Pieces[need.PieceId].ChainId);
        }

        var normal = Enumerable.Range(0, state.Cells.Count).Where(cell => state.States[cell] == CellState.Normal).ToArray();
        foreach (int source in normal)
        {
            if (rules.Pieces[state.Cells[source]].MergeResultId == 0)
                continue;
            for (int target = 0; target < state.Cells.Count; target++)
            {
                if (target != source && state.Cells[target] == state.Cells[source] &&
                    state.States[target] is CellState.Normal or CellState.HalfMask)
                    return MergeCommand.Drag(source, target);
            }
        }

        bool hasEmpty = state.States.Contains(CellState.Empty);
        if (hasEmpty && state.RewardDepot.Count > 0)
            return MergeCommand.ClaimReward(state.RewardDepot[state.RewardDepot.Count - 1]);
        foreach (int cell in normal)
        {
            if (rules.Pieces[state.Cells[cell]].Kind == PieceKind.Resource)
                return MergeCommand.CollectResource(cell);
        }

        var emitters = normal.Where(cell => rules.Pieces[state.Cells[cell]].Emitter?.Mode == EmitMode.Manual &&
            state.ChargeEndTime(cell) == 0).ToArray();
        if (emitters.Length == 0 || state.Stamina < rules.Settings.EmitterStaminaCost)
            return null;
        if (hasEmpty)
        {
            bool Useful(int cell) => rules.Pieces[state.Cells[cell]].Emitter.DropBag
                .Any(entry => wantedChains.Contains(rules.Pieces[entry.PieceId].ChainId));
            return MergeCommand.TapEmitter(emitters.Where(Useful).DefaultIfEmpty(emitters[0]).First());
        }

        // 满盘：处置一个订单用不上的最低级棋子，腾出产出位置。
        int spare = normal.Where(cell => rules.Pieces[state.Cells[cell]] is { Kind: not PieceKind.Emitter, Disposal: not PieceDisposal.None } piece &&
                !wantedChains.Contains(piece.ChainId))
            .OrderBy(cell => rules.Pieces[state.Cells[cell]].Level).ThenBy(cell => cell).DefaultIfEmpty(-1).First();
        if (spare < 0)
            return null;
        return rules.Pieces[state.Cells[spare]].Disposal == PieceDisposal.Sell
            ? MergeCommand.Sell(spare)
            : MergeCommand.Delete(spare);
    }
}
