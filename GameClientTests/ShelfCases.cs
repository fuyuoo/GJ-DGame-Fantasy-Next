using DGame.SharedGameplay;
using static ControlledRules;

/// <summary>
/// 货架的界面逻辑（spec #200）：空闲时自动提交商城结算、货架显示参数、购买与付费刷新被拒的提示、扣钻与兑现时机。
/// 夹具见 <see cref="ShelfShop"/>：货架总是兜底池 40–45 洗牌后的 6 个，每批 2 格打 3000 折。
/// </summary>
internal static class ShelfCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ShopSettlesWhenTheShelfIsDue), ShopSettlesWhenTheShelfIsDue),
        (nameof(ShopShowsTheShelf), ShopShowsTheShelf),
        (nameof(ShelfRejectionsShowTips), ShelfRejectionsShowTips),
        (nameof(ShelfRejectsClicksOnAnOldBatch), ShelfRejectsClicksOnAnOldBatch),
        (nameof(ShelfAcceptsTheCurrentPriceWithinTheSameBatch), ShelfAcceptsTheCurrentPriceWithinTheSameBatch),
        (nameof(ShelfPurchaseSpendsNowAndLandsLater), ShelfPurchaseSpendsNowAndLandsLater)
    ];

    /// <summary>开局之后的第一个货架刷新点（对齐 Unix 时间网格）。</summary>
    private const long FirstRefresh = (Fixture.OpeningTime / ShelfRefreshSeconds + 1) * ShelfRefreshSeconds;

    /// <summary>手动发射器 20 加一个空格，第 <paramref name="unlockDay"/> 个经营日解锁货架；构造后还没判过空闲提交。</summary>
    private static Board ShelfBoard(int unlockDay = 1, MergeSettings? settings = null) =>
        new(Build(2, "20N 0E", settings, shop: ShelfShop(unlockDay)));

    /// <summary>提交过的商城结算条数（含被拒）。</summary>
    private static int Settles(Board board) =>
        board.Session.Submitted.Count(item => item.Command.Kind == MergeCommandType.SettleShop);

    /// <summary>被接受的商城结算条数。</summary>
    private static int AcceptedSettles(Board board) =>
        board.Session.Committed.Count(commit => commit.Command.Kind == MergeCommandType.SettleShop);

    /// <summary>点发射器产出一件，产物表现挂着不播完：棋盘不空闲。</summary>
    private static void ProduceAndHold(Board board)
    {
        board.Logic.Tap(0);
        board.Logic.Tap(0);
        Check.Equal(MergeCommandType.TapEmitter, board.Session.Committed[^1].Command.Kind, "点发射器被接受");
        Check.True(board.View.Pending.Any(), "产物表现在播");
    }

    /// <summary>
    /// 进入棋盘页、到刷新点、表现播完、打开商城、换天表现落地之后，棋盘空闲且货架已解锁、过期时提交商城结算，且不清快照恢复提示；
    /// 没过期、未解锁、表现播放中不提交。
    /// </summary>
    private static void ShopSettlesWhenTheShelfIsDue()
    {
        var board = ShelfBoard();
        board.Session.NeedsReplay = false;
        board.Session.Restore(board.Session.Game);
        Check.Equal(0, Settles(board), "整体重算内部不提交");
        board.Tick();
        Check.Equal(1, AcceptedSettles(board), "进入棋盘页：空闲且过期（还没生成过）即提交");
        Check.Equal(1, board.Session.State.ShelfRevision, "生成第 1 版货架");
        Check.Equal(SubmitEntryCases.TextRestored, board.View.Data.Description, "商城结算不是玩家输入，不清快照恢复提示");

        board.Tick(3);
        board.Logic.OnShopOpened();
        board.Tick(3);
        Check.Equal(1, Settles(board), "没过期：之后各帧与打开商城都不提交");

        // 商城没开、棋盘空闲：倒计时归零是变化点，到点整体重算，下一帧提交。
        board.Session.LogicalTime = FirstRefresh - 1;
        board.Tick(2);
        Check.Equal(1, Settles(board), "刷新点前一秒不提交");
        board.Session.LogicalTime = FirstRefresh;
        board.Tick(2);
        Check.Equal(2, AcceptedSettles(board), "倒计时归零：棋盘空闲时提交");

        // 表现播放中不提交（商城开着也一样），播完后提交。
        ProduceAndHold(board);
        board.Session.LogicalTime = FirstRefresh + ShelfRefreshSeconds;
        board.Tick(2);
        board.Logic.OnShopOpened();
        board.Tick(2);
        Check.Equal(2, Settles(board), "表现播放中不提交");
        board.View.CompleteAll();
        board.Tick();
        Check.Equal(3, AcceptedSettles(board), "表现播完后提交");

        // 到点那次整体重算后的判定错过了（当时不可提交）：打开商城时空闲且过期即提交。
        board.Session.CanSubmit = false;
        board.Session.LogicalTime = FirstRefresh + 2 * ShelfRefreshSeconds;
        board.Tick(2);
        board.Session.CanSubmit = true;
        board.Tick(2);
        Check.Equal(3, Settles(board), "没有新的判定时机不提交");
        board.Logic.OnShopOpened();
        board.Tick();
        Check.Equal(4, AcceptedSettles(board), "打开商城：空闲且过期即提交");

        // 未解锁：各时机都不提交，货架区不显示。
        board = ShelfBoard(unlockDay: 2);
        board.Tick(3);
        board.Logic.OnShopOpened();
        board.Tick();
        board.Session.LogicalTime = FirstRefresh;
        board.Tick(2);
        Check.Equal(0, Settles(board), "未解锁不提交");
        Check.True(!board.View.Data.ShelfShown, "未解锁不显示货架区");
        Check.Equal(-1L, board.View.Data.ShelfCountdown, "未解锁没有倒计时");

        // 换天到解锁经营日：换天表现落地前不提交、不显示，落地后提交。
        board = new Board(Build(2, "3N 0E", shop: ShelfShop(unlockDay: 2),
            orders: [new MergeOrder(1, [new PieceCount(3, 1)], [Gold(10)]), new MergeOrder(2, [new PieceCount(3, 1)], [Gold(10)])],
            days: [new MergeDay(1, [], [1]), new MergeDay(2, [], [2])]));
        board.Logic.DeliverOrder(0);
        board.View.CompleteAll();
        board.Logic.TapProgressCard();
        Check.Equal(2, board.Session.State.Day, "逻辑已换到第 2 天");
        board.Tick(2);
        Check.Equal(0, Settles(board), "换天表现没落地不提交");
        Check.True(!board.View.Data.ShelfShown, "换天表现没落地不显示货架区");
        board.View.CompleteAll();
        board.Tick();
        Check.Equal(1, AcceptedSettles(board), "换天表现落地后提交");
        Check.True(board.View.Data.ShelfShown, "换天后显示货架区");
    }

    /// <summary>
    /// 未解锁或已解锁但货架还没生成（版本 0）时不显示货架区；6 格的棋子、当前价、折扣角标、剩余与售罄，付费刷新价，
    /// 倒计时（到下一个刷新点，逐逻辑秒更新）。
    /// </summary>
    private static void ShopShowsTheShelf()
    {
        var board = ShelfBoard(unlockDay: 2);
        Check.True(!board.View.Data.ShelfShown, "未解锁不显示货架区");

        // 已解锁、商城结算还没提交（货架版本 0，没生成过）：不显示货架区，没有 -1 价格。
        board = ShelfBoard();
        Check.Equal(0, board.Session.State.ShelfRevision, "还没结算");
        Check.True(!board.View.Data.ShelfShown, "已解锁但货架还没生成不显示货架区");
        Check.Equal(-1L, board.View.Data.ShelfCountdown, "货架还没生成没有倒计时");
        board.Tick();
        var state = board.Session.State;
        var data = board.View.Data;
        Check.True(data.ShelfShown, "已解锁显示货架区");
        Check.Sequence(ShelfPool, data.ShelfSlots.Select(slot => slot.Piece).Order(), "6 格是兜底池的 6 个棋子");
        int discounted = 0;
        for (int slot = 0; slot < data.ShelfSlots.Length; slot++)
        {
            var view = data.ShelfSlots[slot];
            int original = ShelfPrices[Array.IndexOf(ShelfPool, view.Piece)];
            bool discount = state.ShelfFirstDiscounts[slot] != 0;
            Check.Equal(discount, view.Discounted, $"格 {slot}：打折");
            Check.Equal(discount ? Math.Max(1, original * ShelfDiscountRate / 10000) : original, view.Price, $"格 {slot}：当前价");
            Check.Equal(discount ? 70 : 0, view.DiscountOff, $"格 {slot}：角标减去的比例（折扣 3000 → 70）");
            Check.Equal(ShelfLimits[slot], view.Remaining, $"格 {slot}：剩余");
            Check.True(!view.SoldOut, $"格 {slot}：没售罄");
            discounted += discount ? 1 : 0;
        }
        Check.Equal(2, discounted, "每批 2 格打折");
        Check.Equal(10, data.ShelfRefreshPrice, "付费刷新第一档");
        Check.Equal(FirstRefresh - Fixture.OpeningTime, data.ShelfCountdown, "倒计时到下一个刷新点");
        board.Session.LogicalTime += 61;
        board.Tick();
        Check.Equal(FirstRefresh - Fixture.OpeningTime - 61, board.View.Data.ShelfCountdown, "倒计时逐逻辑秒更新");

        // 买完限购 1 的第 0 格：售罄，首购折扣清零回原价。
        int piece0 = data.ShelfSlots[0].Piece;
        Check.True(board.Logic.BuyShelfPiece(0, out _), "买第 0 格被接受");
        var sold = board.View.Data.ShelfSlots[0];
        Check.Equal(0, sold.Remaining, "第 0 格剩余");
        Check.True(sold.SoldOut, "第 0 格售罄");
        Check.True(!sold.Discounted && sold.DiscountOff == 0, "第 0 格没有折扣");
        Check.Equal(ShelfPrices[Array.IndexOf(ShelfPool, piece0)], sold.Price, "第 0 格回原价");

        // 买一格打折的（不是第 0 格）：折扣只对第一次，剩余减 1。
        int discountedSlot = Enumerable.Range(1, 5).First(slot => board.View.Data.ShelfSlots[slot].Discounted);
        int discountedPiece = board.View.Data.ShelfSlots[discountedSlot].Piece;
        Check.True(board.Logic.BuyShelfPiece(discountedSlot, out _), "买打折格被接受");
        var bought = board.View.Data.ShelfSlots[discountedSlot];
        Check.Equal(ShelfLimits[discountedSlot] - 1, bought.Remaining, "打折格剩余减 1");
        Check.True(!bought.Discounted, "打折格买过一次后没有折扣");
        Check.Equal(ShelfPrices[Array.IndexOf(ShelfPool, discountedPiece)], bought.Price, "打折格买过一次后回原价");

        // 付费刷新：换成第 2 版，剩余回到限购，刷新价涨到第二档。
        Check.True(board.Logic.RefreshShelf(out _), "付费刷新被接受");
        data = board.View.Data;
        Check.Equal(2, board.Session.State.ShelfRevision, "换成第 2 版");
        Check.Sequence(ShelfLimits, data.ShelfSlots.Select(slot => slot.Remaining), "新的一批剩余为限购");
        Check.Equal(20, data.ShelfRefreshPrice, "付费刷新第二档");
    }

    /// <summary>
    /// 钻石不足（买与付费刷新）、已售罄、货架已变化（买与付费刷新）各一条提示；货架已变化后按最新状态重算，空闲时提交结算。
    /// 点显示为售罄的格子由界面拦下：不提交、不提示。
    /// </summary>
    private static void ShelfRejectionsShowTips()
    {
        var board = ShelfBoard(settings: Settings(initialDiamond: 0));
        board.Tick();
        SubmitEntryCases.ExpectTip(board, "钻石不足时买货架棋子", () =>
        {
            Check.True(!board.Logic.BuyShelfPiece(0, out var rejection), "钻石不足时买货架棋子：未接受");
            Check.Equal(MergeRejection.NotEnoughDiamond, rejection, "钻石不足时买货架棋子：入口给出拒绝原因");
        }, MergeRejection.NotEnoughDiamond, SubmitEntryCases.TextNoDiamond);
        SubmitEntryCases.ExpectTip(board, "钻石不足时付费刷新", () => board.Logic.RefreshShelf(out _),
            MergeRejection.NotEnoughDiamond, SubmitEntryCases.TextNoDiamond);

        // 已售罄：逻辑里第 0 格（限购 1）已买完，界面显示的还是可买 → 提交，被拒提示“已售罄”。
        board = ShelfBoard();
        board.Tick();
        board.Session.SubmitUnseen(MergeCommand.BuyShelfPiece(1, 0));
        SubmitEntryCases.ExpectTip(board, "已售罄时买货架棋子", () => board.Logic.BuyShelfPiece(0, out _),
            MergeRejection.SoldOut, SubmitEntryCases.TextSoldOut);
        // 界面显示为售罄的格子：拦下不提交、不提示，原因给已售罄（界面播不可购买音效）。
        board.Logic.Refresh();
        Check.True(board.View.Data.ShelfSlots[0].SoldOut, "重算后第 0 格显示售罄");
        int submitted = board.Session.Submitted.Count;
        int tips = board.View.Tips.Count;
        Check.True(!board.Logic.BuyShelfPiece(0, out var soldOut), "点售罄格：未接受");
        Check.Equal(MergeRejection.SoldOut, soldOut, "点售罄格：原因");
        Check.Equal(submitted, board.Session.Submitted.Count, "点售罄格：不提交");
        Check.Equal(tips, board.View.Tips.Count, "点售罄格：不提示");

        // 货架已变化：过了刷新点，到点那次判定时不可提交，结算还没提交；买与付费刷新都提示“货架已刷新，请重试”，
        // 被拒后随即按最新状态重算，下一帧空闲时提交结算，显示新的一批。
        board = ShelfBoard();
        board.Tick();
        board.Session.CanSubmit = false;
        board.Session.LogicalTime = FirstRefresh;
        board.Tick(2);
        board.Session.CanSubmit = true;
        board.Tick(2);
        Check.Equal(0L, board.View.Data.ShelfCountdown, "过期等待结算：倒计时停在 0");
        Check.Equal(1, AcceptedSettles(board), "还没提交结算");
        int renders = board.View.Renders;
        SubmitEntryCases.ExpectTip(board, "货架已变化时买货架棋子", () => board.Logic.BuyShelfPiece(1, out _),
            MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged);
        Check.True(board.View.Renders > renders, "货架已变化后重算");
        SubmitEntryCases.ExpectTip(board, "货架已变化时付费刷新", () => board.Logic.RefreshShelf(out _),
            MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged);
        board.Tick();
        Check.Equal(2, AcceptedSettles(board), "重算后空闲时提交结算");
        Check.Equal(2, board.Session.State.ShelfRevision, "换成第 2 版");
        Check.Equal((long)ShelfRefreshSeconds, board.View.Data.ShelfCountdown, "新的一批倒计时到下一个刷新点");
    }

    /// <summary>状态已换批而画面还停在上一批时，购买和付费刷新都不能操作新一批。</summary>
    private static void ShelfRejectsClicksOnAnOldBatch()
    {
        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        board.Tick();
        board.Session.SubmitUnseen(MergeCommand.RefreshShelf(1));
        SubmitEntryCases.ExpectTip(board, "购买旧批次", () => board.Logic.BuyShelfPiece(0, out _),
            MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged);
        Check.Equal(20, board.View.Data.ShelfRefreshPrice, "被拒后按第二批重算报价");
        Check.Sequence(board.Session.State.ShelfPieces, board.View.Data.ShelfSlots.Select(slot => slot.Piece), "同步第二批商品");

        board.Session.SubmitUnseen(MergeCommand.RefreshShelf(2));
        SubmitEntryCases.ExpectTip(board, "刷新旧批次", () => board.Logic.RefreshShelf(out _),
            MergeRejection.ShelfChanged, SubmitEntryCases.TextShelfChanged);
        Check.True(!board.View.Pending.Any(), "拒绝不触发飞行");
        Check.True(board.Logic.BuyShelfPiece(0, out _), "显示第三批后重试成功");
        Check.Equal(3, board.Session.Submitted[^1].Command.A, "购买使用当前显示的第三批");
    }

    /// <summary>同批首购已消耗、画面还显示折扣时，按当前原价结算，不触发换批拒绝。</summary>
    private static void ShelfAcceptsTheCurrentPriceWithinTheSameBatch()
    {
        var board = ShelfBoard(settings: Settings(initialDiamond: 1000));
        board.Tick();
        int index = Array.FindIndex(board.View.Data.ShelfSlots, slot => slot.Discounted && slot.Remaining > 1);
        Check.True(index >= 0, "受控货架存在可连买的折扣格");
        var offer = board.View.Data.ShelfSlots[index];
        int original = ShelfPrices[Array.IndexOf(ShelfPool, offer.Piece)];
        board.Session.SubmitUnseen(MergeCommand.BuyShelfPiece(1, index));
        int balance = board.Session.State.Diamond;
        Check.True(board.Logic.BuyShelfPiece(index, out _), "同批变价不拒绝");
        Check.Equal(balance - original, board.View.Data.Diamond, "第二件扣原价");
        Check.Equal(offer.Remaining - 2, board.View.Data.ShelfSlots[index].Remaining, "两件均从本格扣除");
        Check.True(!board.View.Tips.Any(), "未提示换批");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "第二件落地");
    }

    /// <summary>买货架棋子：钻石在提交时立即扣减显示，临时奖励仓角标在入仓表现落地后才变。</summary>
    private static void ShelfPurchaseSpendsNowAndLandsLater()
    {
        var board = ShelfBoard();
        board.Tick();
        var data = board.View.Data;
        var slot = data.ShelfSlots[1];
        int diamond = data.Diamond;
        int depot = data.DepotCount;
        Check.True(board.Logic.BuyShelfPiece(1, out _), "买第 1 格被接受");
        Check.Equal(diamond - slot.Price, board.View.Data.Diamond, "扣钻立即显示");
        Check.Equal(depot, board.View.Data.DepotCount, "落地前仓角标不变");

        var stored = board.View.Pending.Single(play => play.Event.Kind == MergeEventKind.RewardStored);
        Check.Equal(slot.Piece, stored.Event.Piece, "入仓的是这一格的棋子");
        stored.Land();
        Check.Equal(depot + 1, board.View.Data.DepotCount, "落地后仓角标加一");
        Check.Equal(slot.Piece, board.View.Data.DepotTopPiece, "仓入口显示这枚棋子");
        board.View.CompleteAll();
        board.AssertShows(board.Session.State, "表现播完");
    }
}
