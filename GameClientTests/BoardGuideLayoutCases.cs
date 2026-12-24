using GameLogic;

/// <summary>
/// 棋盘引导画面的摆放（spec #570「界面」，票 #572）：棋盘格目标的对话先放上方，订单栏、日程和新包袋先放下方，放不下换另一侧，
/// 不盖目标、不出画面；手指不盖目标中心、不出画面；相邻两格合成一个框。真实节点的位置由 PlayMode <c>BoardGuideFits</c> 覆盖。
/// </summary>
internal static class BoardGuideLayoutCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(BoardGuideLayoutPutsBoardLinesAbove), BoardGuideLayoutPutsBoardLinesAbove),
        (nameof(BoardGuideLayoutPutsOrderLinesBelow), BoardGuideLayoutPutsOrderLinesBelow),
        (nameof(BoardGuideLayoutSwitchesSidesWhenThereIsNoRoom), BoardGuideLayoutSwitchesSidesWhenThereIsNoRoom),
        (nameof(BoardGuideLayoutJoinsOnlyNeighbours), BoardGuideLayoutJoinsOnlyNeighbours),
        (nameof(BoardGuideLayoutHandStaysOnScreenBesideTheCenter), BoardGuideLayoutHandStaysOnScreenBesideTheCenter),
        (nameof(BoardGuideLayoutOnlyTheDialogueBodyTakesTouches), BoardGuideLayoutOnlyTheDialogueBodyTakesTouches)
    ];

    private const float SCREEN = 2400f;

    private static MergeGuideBox Cell(float x, float y, float scale = 1f) => new(x, y, 155f * scale, 155f * scale, scale);

    private static bool Below(params MergeGuideTargetKind[] kinds) =>
        MergeBoardGuideLayout.PrefersBelow(kinds.Select(kind => new MergeGuideTarget(kind)).ToArray());

    private static float Top(bool below, params MergeGuideBox[] boxes)
    {
        float top = MergeBoardGuideLayout.DialogueTop(boxes, below, 0f, SCREEN);
        Check.True(top >= 0 && top + MergeBoardGuideLayout.DIALOGUE_HEIGHT <= SCREEN, $"对话 {top} 在画面内");
        return top;
    }

    private static void BoardGuideLayoutPutsBoardLinesAbove()
    {
        Check.True(!Below(MergeGuideTargetKind.Cell, MergeGuideTargetKind.Cell), "两格先放上方");
        Check.True(!Below(MergeGuideTargetKind.Cell, MergeGuideTargetKind.Bag), "入包先放上方");
        var high = Cell(300f, 900f);
        var low = Cell(800f, 1800f);
        Check.True(Top(false, low, high) + MergeBoardGuideLayout.DIALOGUE_HEIGHT <= high.Top, "对话在较高的一格上方");
    }

    private static void BoardGuideLayoutPutsOrderLinesBelow()
    {
        foreach (var kind in new[]
                 {
                     MergeGuideTargetKind.Order, MergeGuideTargetKind.OrderDeliver, MergeGuideTargetKind.Depot,
                     MergeGuideTargetKind.ProgressCard, MergeGuideTargetKind.Schedule
                 })
            Check.True(Below(kind), $"{kind} 先放下方");
        Check.True(Below(MergeGuideTargetKind.Cell, MergeGuideTargetKind.OrderNeed), "新包袋先放下方");
        var card = new MergeGuideBox(600f, 1000f, 365f, 441f);
        Check.True(Top(true, card) >= card.Bottom, "上方放得下也放在下方");
    }

    private static void BoardGuideLayoutSwitchesSidesWhenThereIsNoRoom()
    {
        var high = Cell(300f, 300f);
        Check.True(Top(false, high) >= high.Bottom, "上方放不下换到下方");
        var low = Cell(300f, 2200f);
        Check.True(Top(true, low) + MergeBoardGuideLayout.DIALOGUE_HEIGHT <= low.Top, "下方放不下换到上方");
        Top(false, high, low);
        // 刘海占去的高度也算放不下。
        var middle = Cell(300f, 500f);
        Check.True(MergeBoardGuideLayout.DialogueTop([middle], false, 0f, SCREEN) < middle.Top, "没有刘海时放上方");
        Check.True(MergeBoardGuideLayout.DialogueTop([middle], false, 100f, SCREEN) >= middle.Bottom, "有刘海时放下方");
    }

    private static void BoardGuideLayoutJoinsOnlyNeighbours()
    {
        foreach (float scale in new[] { 1f, 0.8f })
        {
            float step = 150f * scale;
            var from = Cell(400f, 1000f, scale);
            Check.True(MergeBoardGuideLayout.Joined(from, Cell(400f + step, 1000f, scale)), "左右相邻");
            Check.True(MergeBoardGuideLayout.Joined(from, Cell(400f, 1000f - step, scale)), "上下相邻");
            Check.True(!MergeBoardGuideLayout.Joined(from, Cell(400f + step, 1000f + step, scale)), "斜向不合");
            Check.True(!MergeBoardGuideLayout.Joined(from, Cell(400f + 2 * step, 1000f, scale)), "隔一格不合");
        }
        var joined = MergeBoardGuideLayout.Union(Cell(550f, 1000f), Cell(400f, 1000f));
        Check.Equal((475f, 1000f, 305f, 155f), (joined.X, joined.Y, joined.Width, joined.Height), "合成的框包住两格");
    }

    private static void BoardGuideLayoutHandStaysOnScreenBesideTheCenter()
    {
        foreach (var kind in Enum.GetValues<MergeGuideTargetKind>())
        foreach (bool alone in new[] { false, true })
        foreach (float scale in new[] { 1f, 0.8f })
        foreach (var (x, y) in new[] { (90f, 600f), (540f, 1200f), (990f, 2000f) })
        {
            bool card = kind == MergeGuideTargetKind.Order;
            var box = new MergeGuideBox(x, y, 160f * scale, (card ? 441f : 160f) * scale, scale);
            var hand = MergeBoardGuideLayout.Hand(kind, box, alone, SCREEN);
            string what = $"{kind} 单独 {alone} 缩放 {scale} 目标 {x},{y}";
            float left = hand.X - MergeBoardGuideLayout.HAND_TIP_X * hand.Width;
            float top = hand.Y - MergeBoardGuideLayout.HAND_TIP_Y * hand.Width * MergeBoardGuideLayout.HAND_ASPECT;
            Check.True(hand.X > box.Left && hand.X < box.Right && hand.Y > box.Top && hand.Y < box.Bottom, $"{what}：指尖在目标内");
            Check.True(left > box.X || top > box.Y, $"{what}：不盖目标中心");
            Check.True(hand.Width > 40f, $"{what}：手指还看得清，宽 {hand.Width}");
            Check.True(left + hand.Width <= MergeBoardGuideLayout.WIDTH, $"{what}：右边不出画面");
            Check.True(top + hand.Width * MergeBoardGuideLayout.HAND_ASPECT <= SCREEN, $"{what}：下边不出画面");
        }
    }

    private static void BoardGuideLayoutOnlyTheDialogueBodyTakesTouches()
    {
        foreach (var (x, y, what) in new[] { (165f, 202f, "头像"), (565f, 60f, "名字条"), (700f, 200f, "气泡") })
            Check.True(MergeBoardGuideLayout.DialogueContains(x, y), $"点{what}收起");
        foreach (var (x, y, what) in new[] { (40f, 80f, "头像框外角"), (900f, 40f, "名字条右侧"), (540f, 335f, "气泡下方"), (1070f, 200f, "气泡右侧") })
            Check.True(!MergeBoardGuideLayout.DialogueContains(x, y), $"{what}交给棋盘");
    }
}
