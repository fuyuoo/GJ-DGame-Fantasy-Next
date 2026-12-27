using DGame.SharedGameplay;
using GameLogic;
using static ControlledRules;

// 信息栏同一时间只显示一种内容（设计文档“新手引导 · 信息栏短句”，spec #708、票 #710）：界面逻辑里的各种内容两两同时成立时显示哪一种。
// 道具播放时的说明和礼盒名称在界面层，排在这些之前，由 PlayMode 用例看。
internal static partial class BoardGuideCases
{
    /// <summary>界面逻辑里会占用信息栏的内容，越靠前越优先。</summary>
    private enum InfoBarItem
    {
        /// <summary>从临时奖励仓取出的棋子名称。</summary>
        TakenPiece,
        /// <summary>拿着道具瞄准的提示。</summary>
        ToolAim,
        /// <summary>会话状态文字。</summary>
        Status,
        /// <summary>升级派对的件数。</summary>
        Party,
        /// <summary>盖过选中棋子的引导短句（道具教学）。</summary>
        LessonNote,
        /// <summary>选中棋子的说明被引导换掉。</summary>
        GuidedSelection,
        /// <summary>选中棋子的说明。</summary>
        Selection,
        /// <summary>撤销提示。</summary>
        Undo,
        /// <summary>其他引导短句。</summary>
        GuideNote,
        /// <summary>常驻提示，引导启用时一直在。</summary>
        Tip
    }

    private const int PairCell = 2, MagnetCell = 5, SelectableCell = 4, UndoCell = 9;
    private const string PartyNote = "派对", StatusNote = "恢复了";

    /// <summary>信息栏最后显示的文字，取法同棋盘页的 ShowInfoBar：有短句只显示短句，否则是说明，引导可以换掉说明。</summary>
    private static string InfoBarText(Board board, string? party) =>
        board.Logic.InfoNote(party) ?? board.Logic.GuideSelectedNote ?? board.View.Data.Description;

    /// <summary>教造型机的一天：第 3 天，格 2、3 是一对 7，格 5 是磁铁。</summary>
    private static Board LessonBoard() => ToolBoard(ToolGuide(),
        (0, Styler), (PairCell, Other), (PairCell + 1, Other), (SelectableCell, SingleLevel), (MagnetCell, Magnet), (UndoCell, Sellable));

    /// <summary>教合手提衣箱的一天：第 2 天，格 0、1 是一对手提衣箱，其余同上。磁铁已经教过。</summary>
    private static Board SuitcaseBoard() => OnDay(2,
        LaterDays($"65N 65N {Other}N {Other}N {SingleLevel}N {Magnet}N 0E 0E 0E {Sellable}N"),
        SecondDayGuide(Remembering(MergeGuideFact.TaughtMagnet)));

    /// <summary>
    /// 让 <paramref name="items"/> 同时成立。引导的内容靠收起遮挡出现，没有它们时盖着弹窗，只剩常驻提示。
    /// </summary>
    private static void BeginInfo(Board board, params InfoBarItem[] items)
    {
        ShowGuideFor(board, []);
        // 提交指令会清掉会话提示，所以要提交的先做。
        if (items.Contains(InfoBarItem.Undo))
        {
            board.Logic.Tap(UndoCell);
            board.Logic.Sell();
            board.View.CompleteAll();
            Check.True(board.View.Data.CanUndo, "刚出售，能撤销");
        }
        if (items.Contains(InfoBarItem.TakenPiece))
        {
            StoreReward(board, SingleLevel);
            Check.True(TakeOne(board, s_takeTimes) != UndoCell, "没有落在撤销的原格");
        }
        if (items.Contains(InfoBarItem.GuidedSelection))
            board.Logic.Tap(0);
        if (items.Contains(InfoBarItem.Selection))
            board.Logic.Tap(SelectableCell);
        if (items.Contains(InfoBarItem.ToolAim))
        {
            board.Logic.LiftTool(MagnetCell);
            board.Logic.AimTool(PairCell, 0);
        }
        if (items.Contains(InfoBarItem.Status))
        {
            board.Session.Notice = StatusNote;
            board.Logic.Refresh();
        }
        ShowGuideFor(board, items);
    }

    private static void ShowGuideFor(Board board, InfoBarItem[] items)
    {
        board.OverlayOpen = !items.Any(item => item is InfoBarItem.LessonNote or InfoBarItem.GuidedSelection or InfoBarItem.GuideNote);
        board.Tick();
    }

    /// <summary>结束 <paramref name="item"/>，<paramref name="rest"/> 照旧成立。</summary>
    private static void EndInfo(Board board, InfoBarItem item, params InfoBarItem[] rest)
    {
        switch (item)
        {
            case InfoBarItem.TakenPiece:
                board.Logic.DepotTakes.Advance(10);
                break;
            case InfoBarItem.ToolAim:
                board.Logic.ReleaseTool();
                break;
            case InfoBarItem.Status:
                board.Session.Notice = null;
                board.Logic.Refresh();
                break;
            case InfoBarItem.GuidedSelection or InfoBarItem.Selection:
                board.Logic.Tap(board.Session.State.States.ToList().LastIndexOf(CellState.Empty));
                break;
            case InfoBarItem.Undo:
                Put(board, UndoCell, SingleLevel);
                break;
        }
        ShowGuideFor(board, rest);
    }

    /// <summary>
    /// 两两同时成立时显示靠前的一种，它结束后显示另一种（证明另一种确实一直成立）。
    /// 同一时刻只有一句引导、一个选中的棋子，所以引导的内容分在两个棋盘上，两种选中不配对。
    /// 三个例外：教道具时拿着别的棋子收起说明；撤销的原格被占时撤销提示让位；开局入场期间引导还没出现就先写开局教学的短句。
    /// </summary>
    private static void InfoBarPriorityTable()
    {
        InfoBarItem[] lesson =
        [
            InfoBarItem.TakenPiece, InfoBarItem.ToolAim, InfoBarItem.Status, InfoBarItem.Party, InfoBarItem.LessonNote,
            InfoBarItem.Selection, InfoBarItem.Undo, InfoBarItem.Tip
        ];
        InfoBarItem[] suitcase =
        [
            InfoBarItem.TakenPiece, InfoBarItem.ToolAim, InfoBarItem.Status, InfoBarItem.Party, InfoBarItem.GuidedSelection,
            InfoBarItem.Selection, InfoBarItem.Undo, InfoBarItem.GuideNote, InfoBarItem.Tip
        ];
        (string Name, Func<Board> Make, InfoBarItem[] Items)[] scenes =
            [("教造型机", LessonBoard, lesson), ("合手提衣箱", SuitcaseBoard, suitcase)];
        var texts = new Dictionary<InfoBarItem, string>
        {
            [InfoBarItem.TakenPiece] = $"name{SingleLevel}",
            [InfoBarItem.ToolAim] = $"#51000803(name{Other},2)",
            [InfoBarItem.Status] = StatusNote,
            [InfoBarItem.Party] = PartyNote,
            [InfoBarItem.LessonNote] = "#51000922",
            [InfoBarItem.GuidedSelection] = "#51000542(name66)",
            [InfoBarItem.Selection] = $"desc{SingleLevel}",
            [InfoBarItem.Undo] = $"#51000022({SellPrice})",
            [InfoBarItem.GuideNote] = "#51000534",
            [InfoBarItem.Tip] = TipDefault
        };

        void AssertInfo(Board board, InfoBarItem expected, string what, params InfoBarItem[] active) =>
            Check.Equal(texts[expected], InfoBarText(board, active.Contains(InfoBarItem.Party) ? PartyNote : null), what);

        foreach (var (name, make, items) in scenes)
        {
            for (int first = 0; first < items.Length; first++)
            {
                for (int second = first + 1; second < items.Length; second++)
                {
                    InfoBarItem high = items[first], low = items[second];
                    if ((high, low) == (InfoBarItem.GuidedSelection, InfoBarItem.Selection))
                        continue;
                    var board = make();
                    string what = $"{name}：{high} 与 {low}";
                    BeginInfo(board, high, low);
                    AssertInfo(board, high, $"{what}同时成立", high, low);
                    EndInfo(board, high, low);
                    AssertInfo(board, low, $"{what}，前一种结束后", low);
                }
            }
        }

        // 教道具时拿着别的棋子：说明收起，换成排在它后面的；放回后恢复。别的引导短句不受拿着棋子影响。
        foreach (bool selected in new[] { true, false })
        {
            var lifted = LessonBoard();
            var behind = selected ? InfoBarItem.Selection : InfoBarItem.Tip;
            BeginInfo(lifted, InfoBarItem.LessonNote, behind);
            lifted.Logic.SetDragging(true);
            AssertInfo(lifted, behind, "教道具时拿着别的棋子");
            lifted.Logic.SetDragging(false);
            AssertInfo(lifted, InfoBarItem.LessonNote, "放回后");
        }
        var carried = SuitcaseBoard();
        BeginInfo(carried, InfoBarItem.GuideNote);
        carried.Logic.SetDragging(true);
        AssertInfo(carried, InfoBarItem.GuideNote, "别的引导，拿着棋子时照旧");

        // 撤销的原格又有了棋子：撤销还记着，但提示让给引导短句。
        var occupied = SuitcaseBoard();
        BeginInfo(occupied, InfoBarItem.Undo, InfoBarItem.GuideNote);
        AssertInfo(occupied, InfoBarItem.Undo, "原格空着");
        Put(occupied, UndoCell, SingleLevel);
        occupied.Tick();
        Check.True(occupied.Session.State.UndoPiece == Sellable && occupied.Logic.GuideLine != null, "撤销还记着，引导还在");
        AssertInfo(occupied, InfoBarItem.GuideNote, "原格被占");

        // 开局入场期间引导不显示，先写开局教学的短句；只有它占着常驻提示的位置，前面的照样优先。
        Board Entering()
        {
            var board = Open(OpeningCells);
            board.IntroIdle = false;
            board.Tick();
            Check.Equal(null, board.Logic.GuideLine, "入场时不显示引导");
            return board;
        }
        const string opening = "#51000534";
        var entering = Entering();
        Check.Equal(opening, InfoBarText(entering, null), "开局入场");
        Check.Equal(PartyNote, InfoBarText(entering, PartyNote), "开局入场，派对");
        entering.Session.Notice = StatusNote;
        entering.Logic.Refresh();
        Check.Equal(StatusNote, InfoBarText(entering, null), "开局入场，会话状态");
        var chosen = Entering();
        chosen.Logic.Tap(0);
        Check.Equal($"desc{Low}", InfoBarText(chosen, null), "开局入场，选中棋子");
        var entered = Entering();
        entered.IntroIdle = entered.OverlayOpen = true;
        entered.Tick();
        Check.Equal(TipDefault, InfoBarText(entered, null), "入场结束、弹窗开着，换成常驻提示");
    }
}
