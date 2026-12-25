using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;

/// <summary>
/// 纯生产试玩的选步和测试用的局面查找：Headless（Program.cs 的固定输入、OrderPlaythrough.cs 的脚本试玩）和 PlayMode 用例编译同一份文件，
/// 所以这里只用共享核心，不引用 Unity、NUnit 或 GameLogic。一格能做什么只问格子准入（<see cref="MergeCellAccess"/> 的查询），不按格子状态判断。
/// </summary>
internal static class ProductionStepPicker
{
    /// <summary>
    /// 按 <paramref name="state"/> 选下一条指令，固定优先级：领取日奖励 → 交付凑得齐的在场订单 → 合成（按格子下标取第一对，目标可以只接受合成，不动留给在场订单的棋子）→
    /// 领取临时奖励仓 → 收取资源棋子 → 点发射器（优先能掉出在场订单缺件所在棋子链的）→ 满盘时处置一个订单用不上的最低级棋子。都做不了返回 null。
    /// </summary>
    public static MergeCommand? Next(MergeRules rules, IMergeQuery state)
    {
        if (MergeGame.SchedulePrepared(rules, state) && !MergeGame.HasPendingPhoto(state))
        {
            var schedule = rules.Schedules[state.Day];
            return MergeCommand.RecordSchedulePhoto(state.Day, schedule.Choices[0], schedule.RequiresInk ? ScheduleInk.Flower : null);
        }
        if (state.DayRewardReady)
            return MergeCommand.ClaimDayReward();

        var orderIds = rules.Days[state.Day - 1].OrderIds;
        var wantedChains = new HashSet<int>();
        foreach (int index in MergeOrders.Active(rules, state))
        {
            int orderId = orderIds[index];
            if (MergeGame.OrderProgress(rules, state, orderId).Deliverable)
                return MergeCommand.DeliverOrder(orderId);
            foreach (var need in MergeOrders.Needs(rules, state, orderId))
                wantedChains.Add(rules.Pieces[need.PieceId].ChainId);
        }

        // 留给在场订单的棋子不拿去合成；发射器先点能补上缺件的。双需求订单靠这两条凑齐：
        // 否则已有的一项会被合掉，或一直点只出那一项的发射器。
        var reserved = MergeOrders.Reserve(rules, state);
        var missingChains = reserved.Missing.Select(item => rules.Pieces[item.PieceId].ChainId).ToHashSet();
        foreach (var (source, target) in Merges(rules, state, mergeOnlyTarget: true))
        {
            if (!reserved.Cells.Contains(source) && !reserved.Cells.Contains(target))
                return MergeCommand.Drag(source, target);
        }

        bool hasEmpty = state.States.Contains(CellState.Empty);
        if (hasEmpty && state.RewardDepot.Count > 0)
            return MergeCommand.ClaimReward(state.RewardDepot[state.RewardDepot.Count - 1]);
        var cells = Enumerable.Range(0, state.Cells.Count).ToArray();
        foreach (int cell in cells)
        {
            if (MergeCellAccess.CanActivate(rules, state, cell) && rules.Pieces[state.Cells[cell]].Kind == PieceKind.Resource)
                return MergeCommand.CollectResource(cell);
        }

        var emitters = ManualEmitters(rules, state).Where(cell => state.ChargeEndTime(cell) == 0).ToArray();
        if (emitters.Length == 0 || state.Stamina < rules.Settings.EmitterStaminaCost)
            return null;
        if (hasEmpty)
        {
            bool Useful(int cell) => rules.Pieces[state.Cells[cell]].Emitter.DropBag
                .Any(entry => missingChains.Contains(rules.Pieces[entry.PieceId].ChainId));
            return MergeCommand.TapEmitter(emitters.Where(Useful).DefaultIfEmpty(emitters[0]).First());
        }

        // 满盘：处置一个订单用不上的最低级棋子，腾出产出位置。
        bool CanSell(int cell) => MergeCellAccess.CanDispose(rules, state, cell, PieceDisposal.Sell);
        int spare = cells.Where(cell => (CanSell(cell) || MergeCellAccess.CanDispose(rules, state, cell, PieceDisposal.Delete)) &&
                rules.Pieces[state.Cells[cell]] is { Kind: not PieceKind.Emitter } piece && !wantedChains.Contains(piece.ChainId))
            .OrderBy(cell => rules.Pieces[state.Cells[cell]].Level).ThenBy(cell => cell).DefaultIfEmpty(-1).First();
        if (spare < 0)
            return null;
        return CanSell(spare) ? MergeCommand.Sell(spare) : MergeCommand.Delete(spare);
    }

    /// <summary>
    /// 按格子下标（先源格、再目标格）列出拖过去会合成的格子对。<paramref name="mergeOnlyTarget"/> 为假时目标格也要可拖起，两格可以对调；
    /// 为真时目标还可以是只接受合成、不能拖起的格子（正式配置的半遮罩格）。
    /// </summary>
    public static IEnumerable<(int Source, int Target)> Merges(MergeRules rules, IMergeQuery state, bool mergeOnlyTarget)
    {
        for (int source = 0; source < state.Cells.Count; source++)
        {
            for (int target = 0; target < state.Cells.Count; target++)
            {
                if (MergeCellAccess.CanMerge(rules, state, source, target) &&
                    (mergeOnlyTarget || MergeCellAccess.CanDrag(rules, state, target)))
                    yield return (source, target);
            }
        }
    }

    /// <summary>
    /// <see cref="Merges"/> 的第一对，没有返回 null。正式配置下 <paramref name="mergeOnlyTarget"/> 为假时取到的源格下标一定小于目标格：
    /// 两格可以对调，下标更小的那个会先被当作源格取到。
    /// </summary>
    public static (int Source, int Target)? FirstMerge(MergeRules rules, IMergeQuery state, bool mergeOnlyTarget)
    {
        foreach (var pair in Merges(rules, state, mergeOnlyTarget))
            return pair;
        return null;
    }

    /// <summary>按格子下标列出可激活的手动发射器。</summary>
    public static IEnumerable<int> ManualEmitters(MergeRules rules, IMergeQuery state) =>
        Enumerable.Range(0, state.Cells.Count).Where(cell => MergeCellAccess.CanActivate(rules, state, cell) &&
            rules.Pieces[state.Cells[cell]].Emitter?.Mode == EmitMode.Manual);

    /// <summary>第一个可激活的手动发射器，没有返回 -1。</summary>
    public static int FirstManualEmitter(MergeRules rules, IMergeQuery state) =>
        ManualEmitters(rules, state).DefaultIfEmpty(-1).First();
}
