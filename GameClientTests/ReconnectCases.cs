using GameLogic;

/// <summary>断线重连的轮次、间隔、作废和提示次数（spec #751）。真实的断线和切网在 OnlineMergeBoardTests.QuietReconnect。</summary>
internal static class ReconnectCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(ReconnectRoundsStartAtOnceAfterADrop), ReconnectRoundsStartAtOnceAfterADrop),
        (nameof(ReconnectRoundsSkipTheIntervalOnRetry), ReconnectRoundsSkipTheIntervalOnRetry),
        (nameof(ReconnectRoundsRestartAtOnceWhenAbandoned),ReconnectRoundsRestartAtOnceWhenAbandoned),
        (nameof(ReconnectRoundsTellTheDropOnce), ReconnectRoundsTellTheDropOnce)
    ];

    private const double INTERVAL = 3;

    private static MergeReconnectRounds Begun(bool connected, double now)
    {
        var rounds = new MergeReconnectRounds(INTERVAL);
        Check.True(!rounds.Running && !rounds.Abandoned, "新会话没在重连");
        rounds.Begin(connected, now);
        Check.True(rounds.Running, "正在重连");
        return rounds;
    }

    /// <summary>断线后第一轮立即开始，连接还在时先等一个间隔；之后每轮从上一轮结束起隔 3 秒；还在发送时不开始。</summary>
    private static void ReconnectRoundsStartAtOnceAfterADrop()
    {
        var rounds = Begun(connected: false, now: 100);
        Check.True(!rounds.IsDue(sending: true, 100), "还在发送");
        Check.True(rounds.IsDue(sending: false, 100), "断线后第一轮立即开始");

        rounds.StartRound();
        rounds.FinishRound(108);
        Check.True(!rounds.IsDue(false, 110.9), "从上一轮结束算起，不足 3 秒");
        Check.True(rounds.IsDue(false, 111), "满 3 秒");
        Check.True(!rounds.IsDue(true, 120), "到点了还在发送");

        rounds.StartRound();
        rounds.FinishRound(112);
        Check.True(!rounds.IsDue(false, 114.9), "再下一轮也要等");
        Check.True(rounds.IsDue(false, 115), "再下一轮满 3 秒");

        rounds.End();
        Check.True(!rounds.Running, "重连结束");

        rounds = Begun(connected: true, now: 200);
        Check.True(!rounds.IsDue(false, 202.9), "连接还在，先等一个间隔");
        Check.True(rounds.IsDue(false, 203), "满一个间隔");
    }

    /// <summary>玩家点重试：不等间隔，下一轮立即开始，但不作废进行中的一轮；之后恢复正常间隔。</summary>
    private static void ReconnectRoundsSkipTheIntervalOnRetry()
    {
        var rounds = Begun(connected: false, now: 100);
        rounds.StartRound();
        rounds.FinishRound(101);
        Check.True(!rounds.IsDue(false, 101), "点重试前要等间隔");
        rounds.SkipInterval();
        Check.True(!rounds.Abandoned, "点重试不作废进行中的一轮");
        Check.True(!rounds.IsDue(true, 101), "还在发送");
        Check.True(rounds.IsDue(false, 101), "不等间隔");

        rounds.StartRound();
        rounds.FinishRound(102);
        Check.True(!rounds.IsDue(false, 104.9), "之后仍隔 3 秒");
        Check.True(rounds.IsDue(false, 105), "之后满 3 秒");
    }

    /// <summary>作废后不等间隔立即重来，仍要等在途发送收尾；到新一轮开始前都算作废（会话据此不把它算作失败），之后恢复正常间隔。</summary>
    private static void ReconnectRoundsRestartAtOnceWhenAbandoned()
    {
        // 切网、切回前台：重连正在进行一轮，或正等着间隔。
        foreach (bool inRound in new[] { true, false })
        {
            var rounds = Begun(connected: false, now: 100);
            rounds.StartRound();
            if (inRound)
                rounds.Abandon();
            rounds.FinishRound(101);
            if (!inRound)
                rounds.Abandon();
            RestartsAtOnce(rounds, 101, inRound ? "一轮进行中作废" : "等间隔时作废");
        }

        // 切网、切回前台时还没在重连：断线后才开始的第一轮照样立即开始。
        // 会话里这时连接已断；这里按连接还在传入（本来要等一个间隔），证明立即开始来自作废。
        var idle = new MergeReconnectRounds(INTERVAL);
        idle.Abandon();
        idle.Begin(connected: true, now: 100);
        RestartsAtOnce(idle, 100, "开始重连前就已作废");

        // 原连接上重新开局失败、正等着间隔，这时才断线。
        var reopened = Begun(connected: true, now: 100);
        Check.True(!reopened.IsDue(false, 101), "连接还在，等着间隔");
        Check.True(reopened.Lose(), "刚断线");
        reopened.Abandon();
        RestartsAtOnce(reopened, 101, "重开失败后才断线");
    }

    private static void RestartsAtOnce(MergeReconnectRounds rounds, double now, string what)
    {
        Check.True(rounds.Abandoned, $"{what}：不算失败");
        Check.True(!rounds.IsDue(true, now), $"{what}：先等发送收尾");
        Check.True(rounds.IsDue(false, now), $"{what}：立即重来");
        rounds.StartRound();
        Check.True(!rounds.Abandoned, $"{what}：新的一轮照常算");
        rounds.FinishRound(now + 1);
        Check.True(!rounds.IsDue(false, now + 3.9), $"{what}：之后仍隔 3 秒");
        Check.True(rounds.IsDue(false, now + 4), $"{what}：满 3 秒");
    }

    /// <summary>一次断线只提示一次，中途又断也不再提示；恢复后再断线重新算；连接没断过时不提示。</summary>
    private static void ReconnectRoundsTellTheDropOnce()
    {
        var rounds = Begun(connected: true, now: 100);
        Check.True(!rounds.TakeLostTip(), "连接没断过");

        foreach (string round in new[] { "第一次断线", "恢复后再断线" })
        {
            Check.True(rounds.Lose(), $"{round}：刚断线");
            Check.True(rounds.TakeLostTip(), $"{round}：提示");
            Check.True(!rounds.TakeLostTip(), $"{round}：后面几轮不再提示");
            Check.True(!rounds.Lose(), $"{round}：重连途中又断，还是同一次");
            Check.True(!rounds.TakeLostTip(), $"{round}：仍不再提示");
            rounds.Recover();
            Check.True(!rounds.TakeLostTip(), $"{round}：恢复后不提示");
        }

        rounds.Lose();
        rounds.Recover();
        Check.True(!rounds.TakeLostTip(), "没来得及提示就恢复了");
    }
}
