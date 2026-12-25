using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

// 从临时奖励仓取出（spec #615、票 #620）：各件的起飞、落地和收掉的时刻，期间信息栏写什么、引导让开、能操作的范围不变。
// 起飞点、光带、放大幅度和声音在 PlayMode 的 DepotTakeFliesLikeAGift 里看。
internal static partial class BoardGuideCases
{
    private static readonly MergeDepotTakeTimes s_takeTimes = new() { Flight = 0.36f, Settle = 0.29f, ToolSettle = 0.68f };

    /// <summary>点仓取出一件，照正式界面的接法起飞：落地时这条表现才播完。返回落点格；<paramref name="landings"/> 记下落地的格和是不是道具。</summary>
    private static int TakeOne(Board board, MergeDepotTakeTimes times, List<(int Cell, bool Tool)>? landings = null)
    {
        int plays = board.View.Plays.Count;
        board.Logic.ClaimReward();
        Check.Equal(plays + 1, board.View.Plays.Count, "取出后马上起飞，不等前一件");
        var play = board.View.Plays[^1];
        Check.Equal(MergeEventKind.RewardClaimed, play.Event.Kind, "取出的表现");
        board.Logic.TakeFromDepot(play.Event, times, tool =>
        {
            landings?.Add((play.Event.Target, tool));
            play.Complete();
        });
        return play.Event.Target;
    }

    /// <summary>
    /// 任何棋子都飞配置的秒数，落地才显示、才能操作；连着取时各飞各的。名称从起飞写到全部落地效果播完，一直是最近取出的那件，
    /// 先于会话状态、派对和拿着道具的提示。期间整盘和别的格子照常能操作；跳到终态当场收掉。引导没有启用时也一样。
    /// </summary>
    private static void DepotTakeFliesLikeAGift()
    {
        foreach (bool guided in new[] { true, false })
        {
            foreach (var times in new[] { s_takeTimes, new MergeDepotTakeTimes { Flight = 0.5f, Settle = 0.2f, ToolSettle = 0.9f } })
                Flies(guided, times);
        }

        static void Flies(bool guided, MergeDepotTakeTimes times)
        {
            const float gap = 0.1f, near = 0.01f;
            var board = guided ? TipBoard(Wants(StageProductTop), [(3, Magnet), (4, Other)]) : new Board(Build(5, EmptyCells));
            if (!guided)
                Put(board, 4, Other);
            var takes = board.Logic.DepotTakes;
            string? before = board.Logic.InfoNote(null);
            var landings = new List<(int Cell, bool Tool)>();
            int Shown(int cell) => board.View.Data.Cells[cell].Piece;
            void Named(int piece, string what) => Check.Equal($"name{piece}", board.Logic.InfoNote(null), what);
            // 引导启用时常驻提示随棋盘变，只看名称收起；没有启用时与取出前相同。
            void Restored(string what)
            {
                string? note = board.Logic.InfoNote(null);
                Check.True(guided ? note != $"name{SingleLevel}" && note != $"name{Styler}" : note == before, $"{what}：信息栏照旧");
            }

            // 先取道具，隔一会再取普通棋子：普通的先播完，道具的闪光最后。
            StoreReward(board, SingleLevel, Styler);
            int tool = TakeOne(board, times, landings);
            Check.Equal(1, board.View.Data.DepotCount, "起飞时仓里就少一件");
            Named(Styler, "从起飞起");
            Check.Equal($"name{Styler}", board.Logic.InfoNote("派对"), "先于派对");
            board.Session.Notice = "恢复了";
            board.Logic.Refresh();
            Named(Styler, "先于会话状态");
            board.Session.Notice = "";
            board.Logic.Refresh();
            if (guided)
            {
                board.Logic.LiftTool(3);
                board.Logic.AimTool(4, 0);
                Check.True(board.Logic.ToolAim?.Message != null, "拿着道具有提示");
                Named(Styler, "先于拿着道具的提示");
                board.Logic.ReleaseTool();
            }

            takes.Advance(gap);
            int plain = TakeOne(board, times, landings);
            Named(SingleLevel, "普通棋子也写，写后取的");
            Check.Sequence([(tool, true, 0f, times.Flight), (plain, false, gap, gap + times.Flight)],
                takes.Gifts.Select(gift => (gift.Cell, gift.Tool, gift.Launch, gift.Land)), "各从自己起飞时算起，飞的时长相同");
            Check.True(board.View.Data.CanInteract && board.Logic.CanOpenPanels, "整盘不锁");
            Check.True(!board.Logic.CanDrag(tool) && !board.Logic.CanDrag(plain), "落点格落地前不能操作");
            Check.True(board.Logic.CanDrag(4) && board.Logic.Drag(4, 8), "别的格子照常能操作");

            takes.Advance(times.Flight - gap - near);
            Check.True(landings.Count == 0 && Shown(tool) == 0, "还差一点，没有落地");
            takes.Advance(2 * near);
            Check.Sequence([(tool, true)], landings, "道具先落地");
            Check.Equal((Styler, 0), (Shown(tool), Shown(plain)), "落地才显示，后一件还在飞");
            Check.True(board.Logic.CanDrag(tool), "落地就能操作，不等效果播完");
            Named(SingleLevel, "仍写后取的");
            takes.Advance(gap);
            Check.Sequence([(tool, true), (plain, false)], landings, "后一件按自己的时刻落地");
            Check.True(Shown(plain) == SingleLevel && board.Logic.Idle, "都显示了，表现播完");

            // 普通棋子的效果播完了，道具的还在播：仍写最近取出的。
            takes.Advance(times.Flight + times.ToolSettle - takes.Age - near);
            Check.True(takes.Age > gap + times.Flight + times.Settle && takes.Active, "只剩道具的闪光");
            Named(SingleLevel, "到最后一件的效果播完");
            takes.Advance(2 * near);
            Check.True(!takes.Active, "收掉");
            Restored("最后一件的效果播完");

            // 只取普通棋子：结束得更早。
            StoreReward(board, SingleLevel);
            TakeOne(board, times);
            takes.Advance(times.Flight + times.Settle - near);
            Named(SingleLevel, "普通棋子的落地效果期间");
            takes.Advance(2 * near);
            Restored("普通棋子播完");

            // 一件在飞、一件在播效果时跳到终态。
            StoreReward(board, SingleLevel, Styler);
            landings.Clear();
            TakeOne(board, times, landings);
            takes.Advance(times.Flight);
            int last = TakeOne(board, times, landings);
            board.Logic.SkipToLatest();
            board.Logic.Refresh();
            Check.True(!takes.Active && board.Logic.InfoNote(null) != $"name{SingleLevel}", "跳到终态当场收掉");
            Check.Equal(SingleLevel, Shown(last), "直接显示结果");
            takes.Advance(10);
            Check.Equal(1, landings.Count, "收掉的件不再落地");
        }
    }

    /// <summary>
    /// 取出的一件从起飞到落地效果播完，引导的对白、高亮和手指都收起，道具教学不计时，合成吸引停播，播完马上恢复；道具和普通棋子一样。
    /// 只是提示让开，棋盘照常能操作。
    /// </summary>
    private static void DepotTakeKeepsTheGuideQuiet()
    {
        // 停在这一刻过很久，都没有引导。
        void Quiet(Board board, string what)
        {
            board.Tick(20, Step);
            AssertSilent(board, what);
            Check.True(board.View.Data.CanInteract && board.Logic.CanOpenPanels, $"{what}：照常能操作");
        }

        foreach (int piece in new[] { Styler, SingleLevel })
        {
            var board = ToolBoard(ToolGuide());
            if (piece != Styler)
                Put(board, 0, Styler);
            StoreReward(board, piece);
            board.Tick(1, Step);
            Check.True(board.Logic.GuideLine is { Tool: Styler }, "取出前在教");

            int cell = TakeOne(board, s_takeTimes);
            var takes = board.Logic.DepotTakes;
            Quiet(board, "在飞");
            takes.Advance(s_takeTimes.Flight);
            Check.True(board.Logic.Idle, "已经落地");
            Quiet(board, "刚落地，效果还在播");
            // 造型机本来就不能挪到空格，只看拿不拿得起来。
            Check.True(piece == Styler ? board.Logic.CanDrag(cell) : board.Logic.Drag(cell, 9), "这时能拖刚落地的棋子");
            board.View.CompleteAll();
            Quiet(board, "拖过以后效果仍在播");
            takes.Advance(piece == Styler ? s_takeTimes.ToolSettle : s_takeTimes.Settle);
            board.Tick();
            // 取到普通棋子后造型机有了目标，说明带手指。
            AssertNotice(board, Styler, 0, "播完马上恢复", pointed: piece != Styler);
            TickFor(board, NoticeSeconds - 2 * Step);
            AssertNotice(board, Styler, 0, "期间没有计时", pointed: piece != Styler);
            TickFor(board, 2 * Step);
            Check.True(board.Logic.GuideLine is not { Lead: "#51000901" }, "说明停够了");
        }

        // 三种道具都教过，有一对能合的 7。
        var attract = TipBoard(Wants(StageProductTop), [(3, Other), (4, Other)]);
        attract.AttractInterval = Step;
        StoreReward(attract, SingleLevel);
        attract.Tick(4, Step);
        Check.True(attract.View.Attracts.Count > 0, "平时播合成吸引");
        int stops = attract.View.AttractStops;
        TakeOne(attract, s_takeTimes);
        attract.Tick();
        Check.Equal(stops + 1, attract.View.AttractStops, "起飞后停掉在播的");
        attract.View.Attracts.Clear();
        attract.Tick(20, Step);
        attract.Logic.DepotTakes.Advance(s_takeTimes.Flight);
        attract.Tick(20, Step);
        Check.Equal(0, attract.View.Attracts.Count, "整段取出期间都不播");
        attract.Logic.DepotTakes.Advance(s_takeTimes.Settle);
        attract.Tick(4, Step);
        Check.True(attract.View.Attracts.Count > 0, "播完恢复");
    }
}
