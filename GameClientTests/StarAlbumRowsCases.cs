using GameLogic;

/// <summary>相册网格滚到某处时，哪些日子看得到、哪些成片留着（#633）。每行两格；行高 100、视口高 250、第一行上方留白 20。</summary>
internal static class StarAlbumRowsCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(StarAlbumSeesOnlyRowsInsideTheView), StarAlbumSeesOnlyRowsInsideTheView),
        (nameof(StarAlbumKeepsPrintsWithinOneScreen), StarAlbumKeepsPrintsWithinOneScreen),
        (nameof(StarAlbumRowsFollowTheLayout), StarAlbumRowsFollowTheLayout)
    ];

    private static readonly StarAlbumRows s_rows = new(20, 100, 250);

    private static int[] Days(Func<int, bool> match) => Enumerable.Range(1, 18).Where(match).ToArray();

    private static void StarAlbumSeesOnlyRowsInsideTheView()
    {
        // 第 n 行占 20 + 100(n - 1) 到 120 + 100(n - 1)。
        Check.Equal("1,2,3,4,5,6", string.Join(",", Days(day => s_rows.Near(day, 0, 0))), "顶部看得到前三行，第三行只露一截");
        Check.Equal("3,4,5,6,7,8", string.Join(",", Days(day => s_rows.Near(day, 120, 0))), "第一行刚好滚出去就不算看得到");
        Check.Equal("13,14,15,16,17,18", string.Join(",", Days(day => s_rows.Near(day, 670, 0))), "底部是最后三行");
    }

    private static void StarAlbumKeepsPrintsWithinOneScreen()
    {
        Check.Equal("1,2,3,4,5,6,7,8,9,10", string.Join(",", Days(day => s_rows.Keeps(day, 0))), "顶部往下多留一屏");
        Check.Equal(true, s_rows.Keeps(1, 369), "第一行离视口差一点到一屏，还留着");
        Check.Equal(false, s_rows.Keeps(1, 370), "离开整一屏就释放");
        Check.Equal(true, s_rows.Keeps(3, 370), "第二行还在一屏以内");
    }

    private static void StarAlbumRowsFollowTheLayout()
    {
        var tall = new StarAlbumRows(0, 300, 250);
        Check.Equal("1,2", string.Join(",", Days(day => tall.Near(day, 0, 0))), "行更高时只看得到一行");
        Check.Equal("3", string.Join(",", Enumerable.Range(1, 3).Where(day => tall.Near(day, 300, 0))), "单数个时最后一行只有一格");
    }
}
