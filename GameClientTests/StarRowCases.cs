using GameLogic;

/// <summary>日程窗口的一排子块：等距、居中，放不下时等比缩小（#661）。</summary>
internal static class StarRowCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(StarRowKeepsTheGapWhenItFits), StarRowKeepsTheGapWhenItFits),
        (nameof(StarRowShrinksToTheScreen), StarRowShrinksToTheScreen)
    ];

    private static void StarRowKeepsTheGapWhenItFits()
    {
        Check.Equal("540", Centers(new StarRow(1, 300, 285)), "一项在正中");
        Check.Equal("390,690", Centers(new StarRow(2, 300, 285)), "两项");
        Check.Equal("240,540,840", Centers(new StarRow(3, 300, 285)), "三项");
        Check.Equal(1f, new StarRow(3, 300, 285).Scale, "放得下时不缩放");
        Check.Equal(1f, new StarRow(3, 400, 240).Scale, "正好放满时不缩放");
    }

    private static void StarRowShrinksToTheScreen()
    {
        // 间距 400、块宽 480 的五项要 2080，缩到一半。
        var row = new StarRow(5, 400, 480);
        Check.Equal(.5f, row.Scale, "按同一比例缩小");
        Check.Equal("140,340,540,740,940", Centers(row), "仍然等距、居中");
        Check.Equal(20f, row.X(0) - 240 * row.Scale, "左边留 20");
    }

    private static string Centers(StarRow row) => string.Join(",", Enumerable.Range(0, row.Count).Select(row.X));
}
