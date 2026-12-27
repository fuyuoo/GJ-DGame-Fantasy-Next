using GameLogic;

/// <summary>离开棋盘后记内存的计时（spec #715，票 #718）。</summary>
internal static class MemoryLogCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(MemoryLogStopsAfterSevenMinutes), MemoryLogStopsAfterSevenMinutes),
        (nameof(MemoryLogRestartsWhenTheBoardReopens), MemoryLogRestartsWhenTheBoardReopens),
        (nameof(MemoryLogSkipsMinutesNobodyTicked), MemoryLogSkipsMinutesNobodyTicked)
    ];

    private static void MemoryLogStopsAfterSevenMinutes()
    {
        var timer = new MemoryLogTimer();
        Check.Sequence([], Minutes(timer, 0, 100), "还没进过棋盘不记");
        timer.BoardClosed(100);
        Check.Equal(0, timer.Tick(159.5), "不满一分钟不记");
        Check.Sequence([(160, 1), (220, 2), (280, 3), (340, 4), (400, 5), (460, 6), (520, 7)],
            Minutes(timer, 160, 1300), "每满一分钟记一次，到第 7 分钟为止");
    }

    private static void MemoryLogRestartsWhenTheBoardReopens()
    {
        var timer = new MemoryLogTimer();
        timer.BoardClosed(0);
        Check.Sequence([(60, 1), (120, 2)], Minutes(timer, 0, 130), "第一次离开");
        timer.BoardOpened();
        Check.Sequence([], Minutes(timer, 131, 400), "棋盘开着不记");
        timer.BoardClosed(400);
        Check.Sequence([(460, 1), (520, 2)], Minutes(timer, 401, 530), "再次离开从第 1 分钟重新计");
    }

    private static void MemoryLogSkipsMinutesNobodyTicked()
    {
        var timer = new MemoryLogTimer();
        timer.BoardClosed(0);
        Check.Equal(1, timer.Tick(60), "第 1 分钟");
        Check.Equal(4, timer.Tick(250), "隔了几分钟只记当前这一分钟");
        Check.Equal(0, timer.Tick(251), "同一分钟不重复");
        Check.Equal(0, timer.Tick(480), "过了第 7 分钟才回来不再记");
    }

    /// <summary>每秒调用一次，收集要记的（秒，分钟）。</summary>
    private static List<(int Second, int Minute)> Minutes(MemoryLogTimer timer, int from, int to)
    {
        var logged = new List<(int, int)>();
        for (int second = from; second <= to; second++)
        {
            int minute = timer.Tick(second);
            if (minute > 0)
                logged.Add((second, minute));
        }
        return logged;
    }
}
