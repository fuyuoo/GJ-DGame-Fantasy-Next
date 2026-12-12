using DGame.SharedGameplay;
using static ControlledRules;

/// <summary>
/// 出售、删除、撤销与背包（原 PlayMode <c>DisposalLandsSaleGoldAndBackpackUpdatesAtOnce</c> 的逻辑断言）：
/// 出售的金币和处置掉的棋子在表现落地时才显示，撤销、入包、出包、扩容立即显示。
/// 棋盘 3×2：可出售的 12 在格 0，可删除的 5 在格 1，格 2 空；背包初始 1 格、上限 3 格，扩到第 2、3 格各 7、9 钻石。
/// </summary>
internal static class DisposalCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(SaleGoldLandsLaterWhileUndoAndDeleteShowAtOnce), SaleGoldLandsLaterWhileUndoAndDeleteShowAtOnce),
        (nameof(DisposalRejectionsShowTheirTips), DisposalRejectionsShowTheirTips)
    ];

    private const int SellCell = 0, DeleteCell = 1, Empty = 2, SecondSlotPrice = 7;
    private const string TextUndoDelete = "#51000023", TextBagFull = "#51000024", TextUndoOccupied = "#51000026";

    private static Board DisposalBoard() => new(Build(3, "12N 5N 0E 9N 9N 9N", Settings(backpackMaxSlots: 3),
        expansions: [new(2, SecondSlotPrice), new(3, 9)]));

    /// <summary>
    /// 出售：逻辑立即拿走棋子、按售价加金币；落地前棋子还在、金币是旧值、不能撤销。落地后取消选中，信息栏留着被出售的棋子，
    /// 说明行写撤销要花的金币。撤销立即显示。删除不加金币，落地前棋子还在。入包、扩容、出包都立即显示。
    /// </summary>
    private static void SaleGoldLandsLaterWhileUndoAndDeleteShowAtOnce()
    {
        var board = DisposalBoard();
        var data = board.View.Data;
        var opening = board.Session.State;
        Check.True(!data.CanSell && !data.CanDelete, "没有选中时不显示出售和删除按钮");
        Check.True(!data.CanUndo, "没有处置过时不显示撤销按钮");

        board.Logic.Tap(SellCell);
        Check.True(data.CanSell, "出售棋子显示出售按钮");
        Check.True(!data.CanDelete, "出售棋子不显示删除按钮");
        board.Logic.Sell();
        var afterSale = board.Session.State;
        Check.Equal(0, afterSale.Cells[SellCell], "逻辑立即拿走出售的棋子");
        Check.Equal(opening.Gold + SellPrice, afterSale.Gold, "金币按棋子表的售价结算");
        Check.Equal(Sellable, data.Cells[SellCell].Piece, "出售表现播完前棋子还在");
        Check.Equal(opening.Gold, data.Gold, "出售的金币落地前顶栏是旧值");
        Check.True(!data.CanUndo, "出售表现播完前不能撤销");
        board.Logic.Undo();
        Check.Equal(1, board.Session.Submitted.Count, "出售表现播完前撤销不提交");

        board.View.Pending.First().Land();
        Check.Equal(0, data.Cells[SellCell].Piece, "出售的棋子落地后消失");
        Check.Equal(opening.Gold, data.Gold, "金币的表现还没落地");
        board.View.CompleteAll();
        board.AssertShows(afterSale, "出售全部落地后");
        Check.Equal(-1, data.Selected, "出售后取消选中");
        Check.Equal($"name{Sellable}", data.Title, "出售后标题仍是被出售的棋子");
        Check.Equal($"#51000022({SellPrice})", data.Description, "说明行写撤销要花的金币");
        Check.True(!data.CanSell && data.CanUndo, "出售按钮换成撤销按钮");

        board.Logic.Undo();
        var undone = board.Session.State;
        Check.Equal(Sellable, undone.Cells[SellCell], "撤销后棋子回到原格");
        Check.Equal(opening.Gold, undone.Gold, "撤销扣回金币");
        Check.Equal(0, board.View.Pending.Count(), "撤销不播表现");
        board.AssertShows(undone, "撤销立即显示");
        Check.True(!data.CanUndo, "撤销后记录用掉");

        board.Logic.Tap(DeleteCell);
        Check.True(data.CanDelete, "删除棋子显示删除按钮");
        Check.True(!data.CanSell, "删除棋子不显示出售按钮");
        board.Logic.Delete();
        var afterDelete = board.Session.State;
        Check.Equal(0, afterDelete.Cells[DeleteCell], "逻辑立即删除棋子");
        Check.Equal(opening.Gold, afterDelete.Gold, "删除不加金币");
        Check.Equal(Plain, data.Cells[DeleteCell].Piece, "删除表现播完前棋子还在");
        Check.True(!data.CanUndo, "删除表现播完前不能撤销");
        board.View.CompleteAll();
        board.AssertShows(afterDelete, "删除落地后");
        Check.Equal(TextUndoDelete, data.Description, "说明行写撤销删除不花金币");
        board.Logic.Undo();
        Check.Equal(Plain, board.Session.State.Cells[DeleteCell], "撤销删除后棋子回到原格");
        Check.Equal(opening.Gold, board.Session.State.Gold, "撤销删除不花金币");
        board.AssertShows(board.Session.State, "撤销删除立即显示");

        board.Logic.StoreToBag(SellCell);
        Check.Sequence([Sellable], board.Session.State.Backpack, "棋子进背包");
        Check.Equal((1, 1), (data.BagCount, data.BagCapacity), "入包即显示已用格数和当前容量");
        board.AssertShows(board.Session.State, "入包立即离开棋盘");

        board.Logic.ExpandBag();
        Check.Equal(2, board.Session.State.BackpackCapacity, "扩容加一格");
        Check.Equal((1, 2), (data.BagCount, data.BagCapacity), "扩容即时更新，分母不取扩容上限");
        Check.Equal(opening.Diamond - SecondSlotPrice, board.Session.State.Diamond, "扩容按扩容表的价格扣钻石");
        Check.Equal(board.Session.State.Diamond, data.Diamond, "扩容花的钻石立即扣");

        board.Logic.TakeFromBag(0);
        Check.Equal(0, board.Session.State.Backpack.Count, "出包后背包为空");
        Check.Equal((0, 2), (data.BagCount, data.BagCapacity), "出包后保留扩容后的容量");
        Check.Equal(Sellable, board.Session.State.Cells[SellCell], "取到行优先第一个空格");
        Check.Equal(0, board.View.Pending.Count(), "入包、扩容、出包都不播表现");
        board.AssertShows(board.Session.State, "出包立即显示");
    }

    /// <summary>原格被占时撤销被拒绝并提示，腾出原格后还能撤；背包满时入包被拒绝并提示。被拒绝的指令不改状态。</summary>
    private static void DisposalRejectionsShowTheirTips()
    {
        var board = DisposalBoard();
        var opening = board.Session.State;
        board.Logic.Tap(SellCell);
        board.Logic.Sell();
        board.View.CompleteAll();
        board.Logic.Drag(DeleteCell, SellCell);
        Check.Equal(Plain, board.Session.State.Cells[SellCell], "把另一个棋子移进原格");

        var occupied = board.Session.State;
        board.Logic.Undo();
        Check.Equal(MergeRejection.CellOccupied, board.Session.Submitted[^1].Rejection, "原格被占时撤销被拒绝");
        Check.True(ReferenceEquals(occupied, board.Session.State), "原格被占时撤销不生效");
        Check.Sequence([TextUndoOccupied], board.View.Tips, "提示原位置已被占用");

        board.Logic.Drag(SellCell, DeleteCell);
        board.Logic.Undo();
        Check.Equal(Sellable, board.Session.State.Cells[SellCell], "腾出原格后撤销成功");
        Check.Equal(opening.Gold, board.Session.State.Gold, "撤销扣回金币");

        board.Logic.StoreToBag(SellCell);
        var stored = board.Session.State;
        Check.Sequence([Sellable], stored.Backpack, "背包只有 1 格，第一个入包成功");
        board.Logic.StoreToBag(DeleteCell);
        Check.Equal(MergeRejection.BagFull, board.Session.Submitted[^1].Rejection, "背包满时入包被拒绝");
        Check.True(ReferenceEquals(stored, board.Session.State), "背包满时入包不生效");
        Check.Sequence([TextUndoOccupied, TextBagFull], board.View.Tips, "提示背包已满");
    }
}
