using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 发射拒绝与满包的声音意图（spec #274 BoardRejectionFeedback，票 #280）：拒绝声按原指令与原因一起认，每次被拒的提交给一条
/// （点击发射器充能中、点击发射器 / 背包取出 / 临时奖励仓领取满盘、拖入背包满包），原提示照旧、在声音之前，不带触感意图。
/// 体力不足只开弹窗；不能入包、其他拒绝、GM 直接提交的满盘、预检拦下与没提交都没有声音。音效 ID 与实际起播由 PlayMode 同名用例核对。
/// </summary>
internal static class BoardRejectionFeedbackCases
{
    private const string ChargingTip = "#51000018", BoardFullTip = "#51000021", BagFullTip = "#51000024", CannotStoreTip = "#51000027",
        NoDiamondTip = "#51000020";

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardRejectionFeedbackChargingTapCuesEveryRejection), BoardRejectionFeedbackChargingTapCuesEveryRejection),
        (nameof(BoardRejectionFeedbackBoardFullCuesTheThreeCommands), BoardRejectionFeedbackBoardFullCuesTheThreeCommands),
        (nameof(BoardRejectionFeedbackBagFullCuesAndReturns), BoardRejectionFeedbackBagFullCuesAndReturns),
        (nameof(BoardRejectionFeedbackNothingElse), BoardRejectionFeedbackNothingElse),
        (nameof(BoardRejectionFeedbackFullStaysQuietWhileTalking), BoardRejectionFeedbackFullStaysQuietWhileTalking)
    ];

    /// <summary>
    /// 阿律的对话显示着时，满盘点发射器、点临时奖励仓都照样被拒，但不提示、不响（策划版 <c>base.js</c> 的 <c>command</c>）；
    /// 别的拒绝照常，对话收起后恢复。
    /// </summary>
    private static void BoardRejectionFeedbackFullStaysQuietWhileTalking()
    {
        var board = new Board(Build(2, "20N 5N 7N 8N"));
        board.View.CompletesAtOnce = true;
        Check.True(board.Session.TrySubmit(MergeCommand.GmStoreReward(Plain), out var stored) && stored == MergeRejection.None, "仓里放一件");
        board.Logic.Tap(0);
        board.View.DialogueShown = true;
        foreach (var (what, enter) in new (string, Action)[] { ("发射器", () => board.Logic.Tap(0)), ("临时奖励仓", board.Logic.ClaimReward) })
        {
            int submitted = board.Session.Submitted.Count;
            enter();
            Check.Equal((submitted + 1, MergeRejection.BoardFull), (board.Session.Submitted.Count, board.Session.Submitted[^1].Rejection), $"{what}：被拒");
            Check.Equal((0, 0), (board.View.Tips.Count, board.View.Cues.Count), $"{what}：不提示、不响");
        }
        Check.True(!board.Logic.StoreToBag(0), "发射器不能入包");
        Check.Equal(CannotStoreTip, board.View.Tips.Single(), "别的拒绝照常提示");

        board.View.DialogueShown = false;
        int from = board.View.Cues.Count;
        board.Logic.ClaimReward();
        AssertCue(board, from, MergeSoundCause.BoardFullRejected, BoardFullTip, "对话收起后");
    }

    /// <summary>自 <paramref name="from"/> 起收到恰好一条 <paramref name="cause"/>，它前面紧挨着那句原提示，没有新的起飞合成反馈。</summary>
    private static void AssertCue(Board board, int from, MergeSoundCause cause, string tip, string what)
    {
        var cues = board.View.Cues.Skip(from).ToArray();
        Check.Equal(1, cues.Length, $"{what}：一条声音意图");
        Check.Equal(new FakeCue(cause, 0, board.View.Tips.Count, board.View.StaminaPopups, board.View.Plays.Count,
            board.View.Feedbacks.Count), cues[0], $"{what}：起因、操作，原提示已给出，没有新表现与触感");
        Check.Equal(tip, board.View.Tips[^1], $"{what}：原提示");
    }

    /// <summary>
    /// 手动发射器两次用完后进入充能：再点被拒，充能中的提示与一条充能中拒绝声；再点一次是另一次独立的拒绝，再给一条（提示的去重归界面）。
    /// 两次拒绝都不提交、不产出。
    /// </summary>
    private static void BoardRejectionFeedbackChargingTapCuesEveryRejection()
    {
        var board = new Board(Build(3, "20N 0E 0E 0E 0E 0E"));
        board.View.CompletesAtOnce = true;
        board.ProduceTwice(0);
        Check.Equal(0, board.View.Cues.Count, "成功发射没有拒绝声");
        int committed = board.Session.Committed.Count;
        for (int round = 1; round <= 2; round++)
        {
            int from = board.View.Cues.Count;
            board.Logic.Tap(0);
            Check.Equal(MergeRejection.EmitterCharging, board.Session.Submitted[^1].Rejection, $"第 {round} 次：充能中被拒");
            AssertCue(board, from, MergeSoundCause.ChargingRejected, ChargingTip, $"第 {round} 次");
        }
        Check.Equal(committed, board.Session.Committed.Count, "被拒不产出");
    }

    /// <summary>
    /// 满盘时点击发射器、背包取出、临时奖励仓领取各被拒一次，各一条满盘拒绝声（取出、领取没有棋盘格），原提示照旧。
    /// 腾出空格后取出、领取成功：没有拒绝声，照常入盘。
    /// </summary>
    private static void BoardRejectionFeedbackBoardFullCuesTheThreeCommands()
    {
        var board = new Board(Build(2, "20N 5N 7N 8N"));
        board.View.CompletesAtOnce = true;
        board.Logic.Tap(0);
        int from = board.View.Cues.Count;
        board.Logic.Tap(0);
        Check.Equal(MergeRejection.BoardFull, board.Session.Submitted[^1].Rejection, "点击发射器满盘");
        AssertCue(board, from, MergeSoundCause.BoardFullRejected, BoardFullTip, "点击发射器满盘");

        Check.True(board.Logic.StoreToBag(1), "收一枚进背包");
        Check.True(board.Session.TrySubmit(MergeCommand.GmPutPiece(1, Other, 0), out var put) && put == MergeRejection.None, "GM 填回满盘");
        Check.True(board.Session.TrySubmit(MergeCommand.GmStoreReward(Plain), out var stored) && stored == MergeRejection.None,
            "GM 往临时奖励仓放一件");
        Check.Equal(0, board.View.Cues.Count - from - 1, "入包、GM 生成与入仓没有声音意图");

        from = board.View.Cues.Count;
        board.Logic.TakeFromBag(0);
        Check.Equal((MergeCommand.TakeFromBag(0), MergeRejection.BoardFull), board.Session.Submitted[^1], "背包取出满盘");
        AssertCue(board, from, MergeSoundCause.BoardFullRejected, BoardFullTip, "背包取出满盘");
        from = board.View.Cues.Count;
        board.Logic.ClaimReward();
        Check.Equal((MergeCommand.ClaimReward(Plain), MergeRejection.BoardFull), board.Session.Submitted[^1], "临时奖励仓领取满盘");
        AssertCue(board, from, MergeSoundCause.BoardFullRejected, BoardFullTip, "临时奖励仓领取满盘");

        from = board.View.Cues.Count;
        foreach (var claim in new Action[] { () => board.Logic.TakeFromBag(0), board.Logic.ClaimReward })
        {
            board.Logic.Tap(3);
            board.Logic.Delete();
            claim();
            Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, $"腾格后 {board.Session.Submitted[^1].Command.Kind} 成功");
            Check.True(board.Session.State.Cells[3] != 0, "取到腾出的格子");
        }
        Check.Equal(0, board.View.Cues.Count - from, "取出、领取成功没有拒绝声");
        board.AssertShows(board.Session.State, "成功后照常显示");
    }

    /// <summary>
    /// 单格背包已满时把另一枚拖进背包被拒：满包提示与一条满包拒绝声（源格），返回假、棋子留在原格（界面据此回源）。
    /// 把发射器拖进背包是不能入包：原提示，没有声音。
    /// </summary>
    private static void BoardRejectionFeedbackBagFullCuesAndReturns()
    {
        var board = new Board(Build(3, "20N 5N 7N 0E 0E 0E"));
        board.View.CompletesAtOnce = true;
        Check.True(board.Logic.StoreToBag(1), "第一枚入包");
        int from = board.View.Cues.Count;
        Check.True(!board.Logic.StoreToBag(2), "满包：返回假，界面回源");
        Check.Equal(MergeRejection.BagFull, board.Session.Submitted[^1].Rejection, "满包被拒");
        Check.Equal(Other, board.Session.State.Cells[2], "棋子留在原格");
        AssertCue(board, from, MergeSoundCause.BagFullRejected, BagFullTip, "满包");

        from = board.View.Cues.Count;
        Check.True(!board.Logic.StoreToBag(0), "发射器不能入包");
        Check.Equal(CannotStoreTip, board.View.Tips[^1], "不能入包的原提示");
        Check.Equal(0, board.View.Cues.Count - from, "不能入包没有声音");
    }

    /// <summary>
    /// 不加声音的情形：体力不足只开体力不足弹窗；钻石不足跳过充能只有原提示；GM 直接提交的点击发射器满盘；
    /// 会话不能提交（没提交）时满包的拖入只提示不能操作，格子在播放（预检拦下）时不提示，都没有声音。
    /// </summary>
    private static void BoardRejectionFeedbackNothingElse()
    {
        var tired = new Board(Build(3, "20N 0E 0E 0E 0E 0E", Settings(initialStamina: 0)));
        tired.Logic.Tap(0);
        tired.Logic.Tap(0);
        Check.Equal(MergeRejection.NotEnoughStamina, tired.Session.Submitted[^1].Rejection, "体力不足被拒");
        Check.Equal(1, tired.View.StaminaPopups, "打开体力不足弹窗");
        Check.Equal(0, tired.View.Tips.Count, "体力不足没有文字提示");
        Check.Equal(0, tired.View.Cues.Count, "体力不足没有声音");

        var poor = new Board(Build(3, "20N 0E 0E 0E 0E 0E", Settings(initialDiamond: 0)));
        poor.View.CompletesAtOnce = true;
        poor.ProduceTwice(0);
        poor.Logic.SkipCharge();
        Check.Equal(MergeRejection.NotEnoughDiamond, poor.Session.Submitted[^1].Rejection, "钻石不足跳过被拒");
        Check.Equal(NoDiamondTip, poor.View.Tips[^1], "钻石不足的原提示");
        Check.Equal(0, poor.View.Cues.Count, "钻石不足没有声音");

        var full = new Board(Build(2, "20N 5N 7N 8N"));
        full.View.CompletesAtOnce = true;
        Check.True(full.Session.TrySubmit(MergeCommand.TapEmitter(0), out var gm) && gm == MergeRejection.BoardFull, "GM 直接提交满盘被拒");
        Check.Equal(0, full.View.Cues.Count, "不经本页的满盘没有声音");
        Check.Equal(0, full.View.Tips.Count, "不经本页的满盘没有提示");

        var bag = new Board(Build(3, "20N 5N 7N 0E 0E 0E"));
        Check.True(bag.Logic.StoreToBag(1), "第一枚入包");
        bag.Session.CanSubmit = false;
        Check.True(!bag.Logic.StoreToBag(2), "会话不能提交");
        bag.Session.CanSubmit = true;
        // 选中发射器再点：产物飞向格 1，飞行没播完前格 1 锁定。
        bag.Logic.Tap(0);
        bag.Logic.Tap(0);
        int target = bag.Session.Committed[^1].Events.Single(item => item.Kind == MergeEventKind.PieceSpawned).Target;
        Check.True(!bag.Logic.StoreToBag(target), "落点在播放，预检拦下");
        Check.Equal(MergeCommandType.TapEmitter, bag.Session.Submitted[^1].Command.Kind, "两次拖入都没有提交");
        Check.Sequence([SubmitEntryCases.TextCannotOperate], bag.View.Tips, "会话不能提交时提示一句，预检拦下不提示");
        Check.Equal(0, bag.View.Cues.Count, "没提交与预检拦下都没有声音");
    }
}
