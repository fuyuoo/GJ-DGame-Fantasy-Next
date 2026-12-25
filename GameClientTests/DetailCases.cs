using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

/// <summary>
/// 合成链详情页的界面逻辑（spec #208「内容怎么算」）：链、可用数量、订单三态、产物、来源发射器与说明、返回栈、
/// 两种提示、恢复时关闭、入口门禁、信息栏详情按钮。阶段链与来源配置见 <see cref="ControlledRules"/>。
/// </summary>
internal static class DetailCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(DetailListsTheWholeChain), DetailListsTheWholeChain),
        (nameof(DetailCountsUsablePieces), DetailCountsUsablePieces),
        (nameof(DetailMarksOrderStatus), DetailMarksOrderStatus),
        (nameof(EmitterDetailListsItsProducts), EmitterDetailListsItsProducts),
        (nameof(DetailShowsTheSourceEmitter), DetailShowsTheSourceEmitter),
        (nameof(DetailNavigationStack), DetailNavigationStack),
        (nameof(BackpackDetailReturnsWithoutTakingOrHinting), BackpackDetailReturnsWithoutTakingOrHinting),
        (nameof(BackpackCountBadgeHintsOnlyWhenReturningToTheBag), BackpackCountBadgeHintsOnlyWhenReturningToTheBag),
        (nameof(CountBadgeClosesOneLayerAndHintsPieces), CountBadgeClosesOneLayerAndHintsPieces),
        (nameof(ClosingToTheBoardHintsSourceEmitters), ClosingToTheBoardHintsSourceEmitters),
        (nameof(DetailClosesWhenTheBoardIsRestored), DetailClosesWhenTheBoardIsRestored),
        (nameof(DetailEntriesIgnoreTapsWhileModal), DetailEntriesIgnoreTapsWhileModal),
        (nameof(InfoBarShowsTheDetailButton), InfoBarShowsTheDetailButton),
        (nameof(ToolPieceHasNoDetail), ToolPieceHasNoDetail)
    ];

    /// <summary>道具棋子选中后只有名称和说明，没有详情按钮和满级标；背包据 HasDetail 不显示它的感叹号，从背包入口也打不开详情页。</summary>
    private static void ToolPieceHasNoDetail()
    {
        var board = new Board(Build(3, $"{Magnet}N 1N 0E"));
        var data = board.View.Data;
        board.Logic.Tap(0);
        Check.Equal(($"name{Magnet}", $"desc{Magnet}", 0), (data.Title, data.Description, data.DetailPiece), "道具的信息栏");
        Check.Equal(MergeMaxLevelMark.None, data.Cells[0].MaxLevelMark, "没有满级标");
        Check.Equal((false, true), (board.Logic.HasDetail(Magnet), board.Logic.HasDetail(Produced)), "背包感叹号：道具没有，产品有");
        board.Logic.OpenDetail(Magnet, MergeDetailContext.Backpack);
        ExpectClosed(board, "从背包点道具");
        Open(board, Produced, MergeDetailContext.Backpack);
    }

    private static MergePieceDetailData Open(Board board, int piece, MergeDetailContext context = MergeDetailContext.InfoBar)
    {
        board.Logic.OpenDetail(piece, context);
        return board.View.Data.Detail ?? throw new CheckFailed($"打开 {piece} 的详情页：页面没打开");
    }

    private static MergePieceDetailData Shown(Board board, string what) =>
        board.View.Data.Detail ?? throw new CheckFailed($"{what}：详情页应开着");

    private static void ExpectClosed(Board board, string what) => Check.Equal(null, board.View.Data.Detail, $"{what}：详情页关闭");

    private static IEnumerable<int> Ids(IEnumerable<MergeDetailCard> cards) => cards.Select(card => card.PieceId);

    private static int CountOf(MergePieceDetailData detail, int piece) => detail.Chain.Single(card => card.PieceId == piece).Count;

    /// <summary>链按等级升序、当前项、“等级 n”、链顶满级标；头部只有名称与等级，产品没有说明。</summary>
    private static void DetailListsTheWholeChain()
    {
        var board = new Board(Build(2, "2N 0E 0E 0E"));
        board.Logic.Tap(0);
        board.Logic.OpenSelectedDetail();
        var detail = Shown(board, "信息栏打开");
        Check.Equal(Merged, detail.PieceId, "当前项是选中的棋子");
        Check.Equal(MergeDetailContext.InfoBar, detail.Context, "入口是信息栏");
        Check.Equal(1, detail.Depth, "只有一层");
        Check.Equal($"name{Merged}", detail.Name, "名称");
        Check.Equal("#51000100(2)", detail.Level, "等级文字取界面文本 51000100，参数是等级");
        Check.True(!detail.MaxLevel, "中间等级没有满级标");
        Check.Sequence([Produced, Merged, 3], Ids(detail.Chain), "整条链按等级升序");
        Check.Equal(null, detail.Explanation, "产品没有说明");

        detail = Open(board, 3, MergeDetailContext.Order);
        Check.True(detail.MaxLevel, "链顶有满级标");
        Check.Equal("#51000100(3)", detail.Level, "链顶的等级");

        detail = Open(board, StageProduct);
        Check.Sequence([StageProduct, StageProductTop], Ids(detail.Chain), "另一条链");
        detail = Open(board, PrerequisiteLow + 1);
        Check.Sequence([61, 62, 63, FirstStageEmitter, ProducingEmitter, TopStageEmitter], Ids(detail.Chain),
            "前置物与发射器同链：按等级排在一起");
    }

    /// <summary>普通格加背包；气泡格、半遮罩格、遮罩格不计；0 照样给出（界面不显示角标）；页面开着时棋盘多一颗，数量随之加一。</summary>
    private static void DetailCountsUsablePieces()
    {
        var board = new Board(Build(3, "1N 1N 1B 1H 1M 20N 0E 0E 0E", Settings(backpackMaxSlots: 1)));
        board.Logic.StoreToBag(1);
        Check.Sequence([Produced], board.Session.State.Backpack, "一颗进了背包");
        var detail = Open(board, Produced);
        Check.Sequence([2, 0, 0], detail.Chain.Select(card => card.Count), "格 0 加背包 1 颗；气泡、半遮罩、遮罩不算；没有的是 0");

        board.Logic.Tap(5);
        board.Logic.Tap(5);
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, "发射器产出一颗 1");
        Check.Equal(3, CountOf(Shown(board, "产出后"), Produced), "页面开着时棋盘多一颗，角标加一（按逻辑状态，不等落地）");
    }

    /// <summary>
    /// 订单 A 要 1×1 与 6×1，订单 B 要 1×3；棋盘两颗 1。1 在 A 里够、在 B 里不足 → 单项已够；合出 6 后 A 整单凑齐 → 整单已齐优先。
    /// 没有订单要的棋子是第三态。
    /// </summary>
    private static void DetailMarksOrderStatus()
    {
        var board = new Board(Build(3, "1N 1N 5N 5N 0E 0E 0E 0E 0E",
            orders: [new(101, [new(Produced, 1), new(6, 1)], []), new(102, [new(Produced, 3)], [])],
            days: [new(1, [], [101, 102])]));
        var detail = Open(board, Produced);
        Check.Sequence([MergeDetailOrderStatus.Enough, MergeDetailOrderStatus.None, MergeDetailOrderStatus.None],
            detail.Chain.Select(card => card.Order), "1 在 A 里够、B 里不足 → 单项已够；2、3 没有订单要");

        detail = Open(board, Plain);
        Check.Sequence([MergeDetailOrderStatus.None, MergeDetailOrderStatus.None], detail.Chain.Select(card => card.Order),
            "6 还没有，A 不足；5 没有订单要");

        board.Logic.Drag(2, 3);
        Check.Equal(MergeRejection.None, board.Session.Submitted[^1].Rejection, "合成出 6");
        detail = Shown(board, "合成后");
        Check.Sequence([MergeDetailOrderStatus.None, MergeDetailOrderStatus.OrderReady], detail.Chain.Select(card => card.Order),
            "A 整单凑齐：6 换整单已齐，5 仍是默认");
        detail = Open(board, Produced);
        Check.Equal(MergeDetailOrderStatus.OrderReady, detail.Chain[0].Order, "1 在 A 整单已齐、B 不足 → 整单已齐优先");
    }

    /// <summary>发射器的产物取掉落袋，去重、按 ID 升序，带拥有数量，没有订单状态；非发射器没有产物块。</summary>
    private static void EmitterDetailListsItsProducts()
    {
        var board = new Board(Build(3, "5N 70N 70N 65N 0E 0E 0E 0E 0E"));
        var detail = Open(board, ProducingEmitter);
        Check.True(detail.ShowsProducts, "发射器显示产物块");
        Check.Sequence([Plain, StageProduct, StageProductTop], Ids(detail.Products), "袋 [71,5,70,71] 去重升序");
        Check.Sequence([1, 2, 0], detail.Products.Select(card => card.Count), "各自的拥有数量");
        Check.True(detail.Products.All(card => card.Order == MergeDetailOrderStatus.None), "产物卡没有订单状态");

        detail = Open(board, FirstStageEmitter);
        Check.Sequence([Plain], Ids(detail.Products), "另一级发射器按自己的袋");

        detail = Open(board, StageProduct);
        Check.True(!detail.ShowsProducts, "普通产品没有产物块");
        Check.Equal(0, detail.Products.Count, "普通产品没有产物");
        detail = Open(board, PrerequisiteLow);
        Check.True(!detail.ShowsProducts, "前置物没有产物块");
    }

    /// <summary>
    /// 来源取来源链里能产出本链的最低一级发射器（链 20 第一级发射器 64 不产出链 21，取 65）；来源列为 0 时不显示；
    /// 来源链没有发射器产出本链时不显示；资源棋子只有说明时底部区仍显示；两样都没有时底部区隐藏。
    /// </summary>
    private static void DetailShowsTheSourceEmitter()
    {
        var board = new Board(Build(2, "0E 0E 0E 0E"));
        var detail = Open(board, StageProduct);
        Check.Equal(ProducingEmitter, detail.SourceEmitter, "最低可产出级 65，不是链里第一级发射器 64");
        Check.True(detail.ShowsBottom, "有来源时显示底部区");
        Check.Equal(ProducingEmitter, Open(board, StageProductTop).SourceEmitter, "同链另一级的来源相同");
        Check.Equal(Emitter, Open(board, Merged).SourceEmitter, "链 1 的来源是发射器 20");

        detail = Open(board, Other);
        Check.Equal(0, detail.SourceEmitter, "来源链 20 没有发射器掉链 3 的棋子：不显示");
        Check.True(!detail.ShowsBottom, "没有来源也没有说明：底部区隐藏");
        detail = Open(board, Plain);
        Check.Equal(0, detail.SourceEmitter, "来源列为 0：不显示");
        Check.True(!detail.ShowsBottom, "来源列为 0 且没有说明：底部区隐藏");

        detail = Open(board, GoldResource);
        Check.Equal(0, detail.SourceEmitter, "资源棋子没有来源");
        Check.Equal(GoldResourceText, detail.Explanation, "说明取详情说明列");
        Check.True(detail.ShowsBottom, "只有说明时底部区仍显示");

        // 另一组配置：链 21 改指向链 6（发射器 20 只掉链 1），不显示来源；链 1 改指向链 20（没有发射器掉链 1）。
        var details = new FakePieceDetails();
        details.SourceChains[StageProduct] = 6;
        details.SourceChains[Produced] = StageChain;
        board = new Board(Build(2, "0E 0E 0E 0E"), details: details);
        Check.Equal(0, Open(board, StageProduct).SourceEmitter, "来源链 6 不产出链 21");
        Check.Equal(0, Open(board, Produced).SourceEmitter, "来源链 20 不产出链 1");
        Check.Equal(null, Open(board, GoldResource).Explanation, "这组配置没有说明");
    }

    /// <summary>点链卡替换栈顶不加层；点来源发射器压一层；没有来源时不压；逐层关闭，栈空才关页。</summary>
    private static void DetailNavigationStack()
    {
        var board = new Board(Build(2, "0E 0E 0E 0E"));
        Open(board, StageProduct);
        board.Logic.ShowDetailPiece(StageProductTop);
        var detail = Shown(board, "点链卡");
        Check.Equal((StageProductTop, 1), (detail.PieceId, detail.Depth), "点链卡换成那颗棋子，不加层");

        board.Logic.OpenDetailSource();
        Check.Equal((ProducingEmitter, 2), (detail.PieceId, detail.Depth), "点来源发射器压一层");
        board.Logic.ShowDetailPiece(TopStageEmitter);
        Check.Equal((TopStageEmitter, 2), (detail.PieceId, detail.Depth), "第二层里点链卡也只替换栈顶");
        board.Logic.OpenDetailSource();
        Check.Equal((TopStageEmitter, 2), (detail.PieceId, detail.Depth), "发射器没有来源：不压层");

        board.Logic.CloseDetail();
        detail = Shown(board, "关一层");
        Check.Equal((StageProductTop, 1), (detail.PieceId, detail.Depth), "关闭回到上一颗棋子");
        board.Logic.CloseDetail();
        ExpectClosed(board, "再关");
    }

    private static void BackpackDetailReturnsWithoutTakingOrHinting()
    {
        var board = new Board(Build(2, "70N 65N 0E 0E", Settings(backpackMaxSlots: 1)));
        board.Logic.StoreToBag(0);
        Open(board, StageProduct, MergeDetailContext.Backpack);
        board.Logic.ShowDetailPiece(StageProductTop);
        board.Logic.OpenDetailSource();
        var source = Shown(board, "背包中查看来源");
        Check.Equal((MergeDetailContext.Backpack, ProducingEmitter, 2), (source.Context, source.PieceId, source.Depth),
            "切换链卡不加层，下钻保留背包入口");
        board.Logic.CloseDetail();
        Check.Equal(StageProductTop, Shown(board, "退一层").PieceId, "回到切换后的棋子");
        board.Logic.CloseDetail();
        ExpectClosed(board, "返回背包");
        Check.Equal(0, board.View.Data.Hints.Count, "不在底层棋盘提示发射器");
        Check.Equal(0, board.View.Data.BagHintPiece, "普通关闭不提示背包棋子");
        Check.Sequence([StageProduct], board.Session.State.Backpack, "浏览不取出");
    }

    private static void BackpackCountBadgeHintsOnlyWhenReturningToTheBag()
    {
        var board = new Board(Build(3, "70N 70N 70B 71N 65N 0E 0E 0E 0E"));
        board.Logic.StoreToBag(0);
        Open(board, StageProduct, MergeDetailContext.Backpack);
        board.Logic.ShowDetailPiece(StageProductTop);
        board.Logic.OpenDetailSource();
        var source = Shown(board, "来源层");
        Check.Equal(2, source.Products.Single(card => card.PieceId == StageProduct).Count, "产物数量合计普通格与背包");
        board.Logic.HintDetailPiece(StageProduct);
        var detail = Shown(board, "产物角标只退一层");
        Check.Equal((StageProductTop, 1), (detail.PieceId, detail.Depth), "回到原等级");
        Check.Equal(0, board.View.Data.Hints.Count, "不提前提示棋盘");
        Check.Equal(0, board.View.Data.BagHintPiece, "退到上一层详情不提示背包");
        Check.Equal(2, CountOf(detail, StageProduct), "链卡数量与产物一致，排除气泡");
        board.Logic.HintDetailPiece(StageProduct);
        ExpectClosed(board, "链卡数量返回背包");
        Check.Equal(StageProduct, board.View.Data.BagHintPiece, "退回背包时提示点中的棋子");
        Check.Equal(0, board.View.Data.Hints.Count, "不提示棋盘上的同 ID 棋子");
        board.Logic.Refresh();
        Check.Equal(0, board.View.Data.BagHintPiece, "再次刷新不重发背包提示");
        Check.Sequence([StageProduct], board.Session.State.Backpack, "点击数量不取出");
    }

    /// <summary>点数量角标：栈深 2 时回上一页并提示该棋子的可用实例（气泡格不算）；栈底时关回棋盘，只提示该棋子、不提示来源；全在背包时不提示。</summary>
    private static void CountBadgeClosesOneLayerAndHintsPieces()
    {
        var board = new Board(Build(3, "70N 65N 70B 0E 70N 0E 0E 0E 0E"));
        Open(board, StageProduct);
        board.Logic.OpenDetailSource();
        board.Logic.HintDetailPiece(StageProduct);
        var detail = Shown(board, "栈深 2 点角标");
        Check.Equal((StageProduct, 1), (detail.PieceId, detail.Depth), "关一层回到上一页");
        Check.Sequence([0, 4], board.View.Data.Hints, "提示棋盘上的 70（气泡格不算）");

        board.Logic.Tap(3);
        Check.Equal(0, board.View.Data.Hints.Count, "提示只发一次");

        board.Logic.HintDetailPiece(StageProduct);
        ExpectClosed(board, "栈底点角标");
        Check.Sequence([0, 4], board.View.Data.Hints, "关回棋盘只提示该棋子，不提示来源发射器 65");
        Check.Equal(0, board.View.Data.BagHintPiece, "关回棋盘不提示背包");

        board = new Board(Build(2, "71N 0E 0E 0E"));
        board.Logic.StoreToBag(0);
        Open(board, StageProductTop);
        board.Logic.HintDetailPiece(StageProductTop);
        ExpectClosed(board, "全在背包时点角标");
        Check.Equal(0, board.View.Data.Hints.Count, "全在背包：棋盘上不提示");
    }

    /// <summary>
    /// 从栈底关回棋盘：信息栏与订单入口提示来源链全部发射器的可用实例（各等级；前置物、半遮罩格不算）；
    /// 商城入口不提示；关的不是栈底不提示；棋盘上一个都没有就不提示。
    /// </summary>
    private static void ClosingToTheBoardHintsSourceEmitters()
    {
        var rules = Build(3, "70N 64N 65N 66N 65N 61N 65H 0E 0E");
        int[] emitters = [1, 2, 3, 4];
        foreach (var context in new[] { MergeDetailContext.InfoBar, MergeDetailContext.Order })
        {
            var board = new Board(rules);
            Open(board, StageProduct, context);
            board.Logic.CloseDetail();
            ExpectClosed(board, $"{context}：关回棋盘");
            Check.Sequence(emitters, board.View.Data.Hints, $"{context}：提示 64、65、66 的全部可用实例");
        }

        var shop = new Board(rules);
        Open(shop, StageProduct, MergeDetailContext.Shop);
        shop.Logic.CloseDetail();
        ExpectClosed(shop, "商城入口关回");
        Check.Equal(0, shop.View.Data.Hints.Count, "商城入口不提示");

        var nested = new Board(rules);
        Open(nested, StageProduct);
        nested.Logic.OpenDetailSource();
        nested.Logic.CloseDetail();
        Check.Equal(1, Shown(nested, "关第二层").Depth, "回到第一层");
        Check.Equal(0, nested.View.Data.Hints.Count, "没有关回棋盘：不提示");
        nested.Logic.CloseDetail();
        Check.Sequence(emitters, nested.View.Data.Hints, "按栈底这颗棋子的来源链提示");

        var none = new Board(Build(3, "70N 61N 0E 0E 0E 0E 0E 0E 0E"));
        Open(none, StageProduct);
        none.Logic.CloseDetail();
        Check.Equal(0, none.View.Data.Hints.Count, "棋盘上没有来源发射器：不提示");
    }

    /// <summary>切后台（跳到终态并重算）不关；恢复与纠正后界面收到关闭、返回栈清空、不发关闭后的提示。</summary>
    private static void DetailClosesWhenTheBoardIsRestored()
    {
        var board = new Board(Build(3, "70N 65N 0E 0E 0E 0E 0E 0E 0E"));
        Open(board, StageProduct);
        board.Logic.OpenDetailSource();
        board.Logic.SkipToLatest();
        board.Logic.Refresh();
        Check.Equal(2, Shown(board, "切后台回来").Depth, "切后台不关，内容重算");

        board.Session.Restore(board.Session.Game.Clone());
        ExpectClosed(board, "恢复后");
        Check.Equal(0, board.View.Data.Hints.Count, "恢复关闭不发来源提示");
        board.Logic.CloseDetail();
        Check.Equal(0, board.View.Data.Hints.Count, "恢复后再点关闭没有效果");
        Check.Equal(1, Open(board, StageProduct).Depth, "返回栈已清空：再打开只有一层");
    }

    /// <summary>换天模态与恢复中，信息栏详情按钮与订单需求图标都不响应；模态结束、恢复完成后可以打开。</summary>
    private static void DetailEntriesIgnoreTapsWhileModal()
    {
        var board = new Board(Build(3, "5N 5N 0E 0E 0E 0E 0E 0E 0E",
            orders: [new(101, [new(Plain, 1)], []), new(102, [new(Plain, 1)], [])],
            days: [new(1, [], [101]), new(2, [], [102])]));
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Logic.Tap(1);
        Check.Equal(Plain, board.View.Data.DetailPiece, "选中格显示详情按钮");
        board.Logic.TapProgressCard();
        Check.Equal(MergeCommandType.ClaimDayReward, board.Session.Committed[^1].Command.Kind, "领日奖励进入模态");

        board.Logic.OpenSelectedDetail();
        ExpectClosed(board, "模态中点信息栏详情按钮");
        board.Logic.OpenDetail(Plain, MergeDetailContext.Order);
        ExpectClosed(board, "模态中点订单需求图标");

        board.View.CompleteAll();
        Open(board, Plain, MergeDetailContext.Order);
        board.Logic.CloseDetail();

        board.Session.Status = EMergeSessionStatus.Recovering;
        board.Logic.OpenDetail(Plain, MergeDetailContext.Order);
        ExpectClosed(board, "恢复中点订单需求图标");
        board.Session.Status = EMergeSessionStatus.Ready;
        Open(board, Plain, MergeDetailContext.Order);
    }

    /// <summary>普通格、气泡格显示详情按钮；遮罩格、空格不显示；出售后可撤销时显示，打开的是刚处置的那颗。</summary>
    private static void InfoBarShowsTheDetailButton()
    {
        var board = new Board(Build(3, "1N 1M 1B 1H 0E 12N 0E 0E 0E"));
        var data = board.View.Data;
        Check.Equal(0, data.DetailPiece, "没有选中：不显示");
        foreach (var (cell, piece, what) in new[] { (0, Produced, "普通格"), (1, 0, "遮罩格"), (2, Produced, "气泡格"),
                     (3, Produced, "半遮罩格"), (4, 0, "空格") })
        {
            board.Logic.Tap(cell);
            Check.Equal(piece, board.View.Data.DetailPiece, $"{what}的详情按钮");
        }

        board.Logic.Tap(5);
        board.Logic.Sell();
        Check.Equal(Sellable, board.Session.State.UndoPiece, "出售后可撤销");
        Check.Equal(-1, board.View.Data.Selected, "出售后没有选中");
        Check.Equal(Sellable, board.View.Data.DetailPiece, "可撤销状态显示详情按钮");
        board.Logic.OpenSelectedDetail();
        var detail = Shown(board, "可撤销状态点详情按钮");
        Check.Equal((Sellable, MergeDetailContext.InfoBar), (detail.PieceId, detail.Context), "打开刚处置的棋子，入口是信息栏");
    }
}
