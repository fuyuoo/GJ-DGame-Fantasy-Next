using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 一轮生产的兑现时机（原 PlayMode <c>ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLand</c> 的逻辑断言）：
/// 花费立即扣，产出、气泡、奖励和收取的资源都在表现落地时才显示。
/// 棋盘 3×3：奖励遮罩（体力 5、棋子 1）在格 0，下面一行是 空格 3、手动发射器 4、空格 5，其余是不相关的棋子。
/// </summary>
internal static class ProductionCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ProductionChargesCostsAtOnceAndLandsOutputs), ProductionChargesCostsAtOnceAndLandsOutputs),
        (nameof(BubbleReleaseCollectAndDepotClaimLandTheirGains), BubbleReleaseCollectAndDepotClaimLandTheirGains)
    ];

    private const int RewardCell = 0, First = 3, EmitterCell = 4, Second = 5, RewardStamina = 5;
    private const string TextCharging = "#51000018";
    // 参数是杂项表的戳破金币 PopGold。
    private const string TextBubble = "#51000015(4)";

    private static Board ProductionBoard() => new(Build(3, "9R 9N 9N 0E 20N 0E 9N 9N 9N",
        rewards: new() { [RewardCell] = [new(RewardType.Stamina, 0, RewardStamina), new(RewardType.Piece, Produced, 1)] }));

    /// <summary>
    /// 第一次点发射器是选中，再点才产出：体力立即扣、倒计时出现，产物落地才显示；产出期间发射器不锁、可以连点。
    /// 用完一层进入充能：遮罩满格，再点被拒并提示“恢复中”；跳过充能立即扣钻石、遮罩和跳过价格消失。
    /// </summary>
    private static void ProductionChargesCostsAtOnceAndLandsOutputs()
    {
        var board = ProductionBoard();
        var rules = board.Session.Rules;
        var data = board.View.Data;
        Check.Equal(StaminaMax, board.Session.State.Stamina, "开局体力是满的");
        Check.Equal(-1L, data.StaminaCountdown, "体力满时不显示恢复倒计时");
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[EmitterCell].EmitterBadge, "可激活的手动发射器显示体力角标");
        Check.Equal(0f, data.Charges[EmitterCell], "没有在充能");

        board.Logic.Tap(EmitterCell);
        Check.Equal(0, board.Session.Submitted.Count, "第一次点击只是选中");
        Check.Equal(EmitterCell, data.Selected, "发射器被选中");
        Check.Equal(-1, data.SkipPrice, "没有在充能时不显示跳过按钮");

        board.Logic.Tap(EmitterCell);
        var produced = board.Session.State;
        Check.Equal(Produced, produced.Cells[First], "产出落在离发射器最近的空格");
        Check.Equal(StaminaMax - EmitterStaminaCost, produced.Stamina, "逻辑立即扣体力");
        Check.Equal(produced.Stamina, data.Stamina, "花掉的体力立即显示");
        Check.Equal((long)rules.Settings.StaminaRecoverSeconds, data.StaminaCountdown, "体力低于上限时显示恢复倒计时");
        Check.Equal(0, data.Cells[First].Piece, "产出的棋子落地前不显示");

        board.Logic.Tap(EmitterCell);
        Check.Equal(Produced, board.Session.State.Cells[Second], "发射器在产出表现期间可以连点");
        Check.Equal(0, data.Cells[Second].Piece, "第二件落地前不显示");
        board.View.Pending.First().Land();
        Check.Equal(Produced, data.Cells[First].Piece, "第一件落地后显示");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "产出全部落地后");

        var charging = board.Session.State;
        Check.True(charging.ChargeEndTime(EmitterCell) > 0, "用完一层进入充能");
        Check.Equal(1f, data.Charges[EmitterCell], "充能遮罩按剩余时间占比填满");
        board.Logic.Tap(EmitterCell);
        Check.Equal(MergeRejection.EmitterCharging, board.Session.Submitted[^1].Rejection, "充能中点击发射器被拒");
        Check.True(ReferenceEquals(charging, board.Session.State), "被拒后状态不变");
        Check.Sequence([TextCharging], board.View.Tips, "充能中点击发射器提示“恢复中”");

        int price = MergeGame.SkipChargePrice(rules, board.Session.Project(), EmitterCell);
        Check.Equal(SkipPrice, price, "受控规则的跳过价格");
        Check.Equal(price, data.SkipPrice, "选中充能中的发射器显示跳过价格");
        board.Logic.SkipCharge();
        Check.Equal(0L, board.Session.State.ChargeEndTime(EmitterCell), "跳过充能后发射器恢复可用");
        Check.Equal(charging.Diamond - price, board.Session.State.Diamond, "逻辑立即扣钻石");
        Check.Equal(charging.Diamond - price, data.Diamond, "花掉的钻石立即显示");
        Check.Equal(0f, data.Charges[EmitterCell], "跳过后充能遮罩消失");
        Check.Equal(-1, data.SkipPrice, "跳过后跳过按钮隐藏");
        Check.Equal(MergeEmitterBadge.StarAndStamina, data.Cells[EmitterCell].EmitterBadge, "跳过后体力角标回来");
    }

    /// <summary>
    /// 合成揭开奖励遮罩并掉出带气泡的体力资源：气泡、奖励体力和临时奖励仓都在落地后才显示。
    /// 钻石释放气泡立即扣钻石、气泡破掉才消失；收取资源后体力飞到顶栏落地才入账、取消选中；领取临时奖励仓的棋子落地才出现。
    /// </summary>
    private static void BubbleReleaseCollectAndDepotClaimLandTheirGains()
    {
        var board = ProductionBoard();
        var data = board.View.Data;
        board.ProduceTwice(EmitterCell);
        board.View.CompleteAll();
        var beforeMerge = board.Session.State;

        board.Logic.Drag(Second, First);
        var merged = board.Session.State;
        Check.Equal(Merged, merged.Cells[First], "逻辑立即合成");
        Check.Equal(CellState.Bubble, merged.States[Second], "合成后在最近的空格掉落气泡");
        Check.Equal(StaminaResource, merged.Cells[Second], "气泡里是体力资源");
        Check.Sequence([Produced], merged.RewardDepot, "奖励棋子进临时奖励仓");
        Check.Equal(beforeMerge.Stamina + RewardStamina, merged.Stamina, "奖励体力立即入账");
        Check.Equal(Produced, data.Cells[First].Piece, "合成结果落地前目标格显示旧棋子");
        Check.Equal(new MergeCellView(Produced, CellState.Normal, 0, 0, MergeMaxLevelMark.None, MergeEmitterBadge.None), data.Cells[Second], "气泡落地前不显示");
        Check.Equal(0, data.DepotCount, "奖励棋子落地前临时奖励仓入口不出现");
        Check.Equal(beforeMerge.Stamina, data.Stamina, "奖励体力落地前顶栏是旧值");
        board.View.CompleteAll();
        board.AssertShows(merged, "合成全部落地后");
        Check.Equal(CellState.Bubble, data.Cells[Second].State, "气泡落地后显示");
        Check.True(merged.Stamina >= StaminaMax, "受控规则的奖励把体力加到上限以上");
        Check.Equal(-1L, data.StaminaCountdown, "体力不低于上限时倒计时隐藏");

        board.Logic.Tap(Second);
        Check.True(data.CanPopBubble, "选中的气泡显示戳破按钮");
        Check.Equal(ReleasePrice, data.ReleasePrice, "钻石释放按钮的价格");
        Check.Equal(TextBubble, data.Description, "气泡的说明写明戳破得到的金币");
        board.Logic.ReleaseBubble();
        var released = board.Session.State;
        Check.Equal(CellState.Normal, released.States[Second], "逻辑立即释放");
        Check.Equal(StaminaResource, released.Cells[Second], "释放保留原棋子");
        Check.Equal(merged.Diamond - ReleasePrice, released.Diamond, "逻辑立即扣钻石");
        Check.Equal(released.Diamond, data.Diamond, "花掉的钻石立即显示");
        Check.Equal(CellState.Bubble, data.Cells[Second].State, "气泡破掉前仍罩着");
        board.View.CompleteAll();
        Check.Equal(CellState.Normal, data.Cells[Second].State, "气泡破掉后消失");
        Check.True(!data.CanPopBubble && data.ReleasePrice < 0, "气泡按钮隐藏");

        board.Logic.Tap(Second);
        var collected = board.Session.State;
        Check.Equal(0, collected.Cells[Second], "收取后棋子立即拿走");
        Check.Equal(released.Stamina + ResourceStamina, collected.Stamina, "收取的体力立即入账");
        Check.Equal(released.Stamina, data.Stamina, "收取的体力落地前顶栏是旧值");
        board.View.CompleteAll();
        board.AssertShows(collected, "收取落地后");
        Check.Equal(-1, data.Selected, "收取后取消选中");

        board.Logic.ClaimReward();
        var claimed = board.Session.State;
        Check.Equal(0, claimed.RewardDepot.Count, "领取后临时奖励仓为空");
        Check.Equal(Produced, claimed.Cells[Second], "领取到行优先第一个空格");
        Check.Equal(0, data.Cells[Second].Piece, "领取的棋子落地前不显示");
        board.View.CompleteAll();
        board.AssertShows(claimed, "领取落地后");
        Check.Equal(0, data.DepotCount, "领完后入口隐藏");
    }
}
