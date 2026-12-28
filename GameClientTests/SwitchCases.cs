using DGame.SharedGameplay;
using Fantasy;
using GameLogic;
using static Fixture;

/// <summary>
/// 规则切换的客户端判定（#307）：同一批只处理一次、旧代次与取消之后的通知不改变进度；旧分支关闭时账本怎么收尾；
/// 棋盘页暂停新操作和各阶段的说明行。与真实服务器的往返在 OnlineMergeBoardTests.Switch。
/// </summary>
internal static class SwitchCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(SwitchProgressHandlesEachBatchOnce), SwitchProgressHandlesEachBatchOnce),
        (nameof(SwitchProgressStopsAtCancellation), SwitchProgressStopsAtCancellation),
        (nameof(SwitchProgressEndsOnRevocation), SwitchProgressEndsOnRevocation),
        (nameof(SwitchEntryIsColdUntilTheSavedBacklogIsSent), SwitchEntryIsColdUntilTheSavedBacklogIsSent),
        (nameof(LedgerClosesOnALostConfirmation), LedgerClosesOnALostConfirmation),
        (nameof(LedgerDropsWhatWasNotSettledWhenClosing), LedgerDropsWhatWasNotSettledWhenClosing),
        (nameof(LedgerClosesOnADifferentDigest), LedgerClosesOnADifferentDigest),
        (nameof(SwitchPausesPlayerAndIdleCommands), SwitchPausesPlayerAndIdleCommands),
        (nameof(SwitchAsksForRedoOnlyWhenSomethingWasDropped), SwitchAsksForRedoOnlyWhenSomethingWasDropped),
        (nameof(SwitchStatusLinesNameEachPhase), SwitchStatusLinesNameEachPhase)
    ];

    private static MergeSwitchTarget Batch(long generation) => new("rules-b", $"release-{generation}", "1.0.0", generation);

    /// <summary>通知、回包和回执答复带同一批时只有第一次算变化；同一批只向前走，旧代次不改变进度，更高代次重新开始。</summary>
    private static void SwitchProgressHandlesEachBatchOnce()
    {
        var progress = new MergeSwitchProgress();
        Check.True(!progress.Begin(Batch(0)), "没有代次的目标不算切换");
        Check.True(progress.Begin(Batch(5)), "第一次得知要结清");
        Check.True(!progress.Begin(Batch(5)), "同一批再来不算变化");
        Check.True(!progress.Begin(Batch(4)), "旧代次不算变化");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.NotYet), "还不能结清");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.Unknown), "没有裁决");
        Check.True(!progress.Rule(Batch(4), MergeSettleDisposition.TargetEffective), "旧代次的生效通知");
        Check.Equal(EMergeSwitchPhase.Settling, progress.Phase, "一直在结清");

        Check.True(progress.Rule(Batch(5), MergeSettleDisposition.SettledAwaitBatch), "本人已结清");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.SettledAwaitBatch), "重复的结清结果");
        Check.True(progress.Rule(Batch(5), MergeSettleDisposition.TargetEffective), "整批生效");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.SettledAwaitBatch), "生效之后迟到的结清结果");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.BatchCancelled), "生效之后不能取消");
        Check.Equal(EMergeSwitchPhase.Effective, progress.Phase, "停在生效");

        Check.True(progress.Begin(Batch(6)), "更高代次重新开始");
        Check.Equal("release-6", progress.Target.ReleaseId, "目标换成新的一批");
        Check.Equal(EMergeSwitchPhase.Settling, progress.Phase, "重新结清");
    }

    /// <summary>取消对那一代次是终态：可能先于在途回包到达，之后同代次的结清要求和生效通知都不理会；没见过的一批也一样。</summary>
    private static void SwitchProgressStopsAtCancellation()
    {
        foreach (bool known in new[] { true, false })
        {
            var progress = new MergeSwitchProgress();
            if (known)
                progress.Begin(Batch(5));
            Check.True(progress.Rule(Batch(5), MergeSettleDisposition.BatchCancelled), "取消");
            Check.Equal(EMergeSwitchPhase.None, progress.Phase, "不再暂停");
            Check.True(!progress.Begin(Batch(5)), "在途回包带来的同一批");
            foreach (var late in new[] { MergeSettleDisposition.SettledAwaitBatch, MergeSettleDisposition.TargetEffective, MergeSettleDisposition.BatchCancelled })
                Check.True(!progress.Rule(Batch(5), late), $"取消后迟到的 {late}");
            Check.Equal(EMergeSwitchPhase.None, progress.Phase, "仍不暂停");
            Check.True(progress.Begin(Batch(6)), "之后的新一批照常");
        }
    }

    private static void SwitchProgressEndsOnRevocation()
    {
        var progress = new MergeSwitchProgress();
        progress.Begin(Batch(5));
        progress.Rule(Batch(5), MergeSettleDisposition.SettledAwaitBatch);
        Check.True(progress.Rule(Batch(5), MergeSettleDisposition.InviteRevoked), "撤销邀请");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.InviteRevoked), "只处理一次");
        Check.True(!progress.Rule(Batch(5), MergeSettleDisposition.TargetEffective), "撤销后不理会生效");
        Check.Equal(EMergeSwitchPhase.Revoked, progress.Phase, "停在撤销");
    }

    /// <summary>局内遇到切换一律算续接；登录时就遇到的，接上本机积压并发完之后才算续接，没接上的一直是冷登录。</summary>
    private static void SwitchEntryIsColdUntilTheSavedBacklogIsSent()
    {
        foreach (var (atLogin, pending, resumed, expected) in new[]
                 {
                     (false, false, false, MergeSwitchEntry.Resume),
                     (false, false, true, MergeSwitchEntry.Resume),
                     (false, true, false, MergeSwitchEntry.Resume),
                     (false, true, true, MergeSwitchEntry.Resume),
                     (true, false, false, MergeSwitchEntry.ColdLogin),
                     (true, false, true, MergeSwitchEntry.Resume),
                     (true, true, false, MergeSwitchEntry.ColdLogin),
                     (true, true, true, MergeSwitchEntry.ColdLogin)
                 })
            Check.Equal(expected, MergeSwitchProgress.EntryOf(atLogin, pending, resumed),
                $"登录时遇到 {atLogin}、还有积压 {pending}、接上本机积压 {resumed}");
    }

    private static readonly MergeRules s_rules = ControlledRules.Build(3, "5N 5N 0E 7N 7N 0E 0E 0E 0E");

    // 开局后本地走三步：合成、合成、移动。
    private static (MergeConfirmationLedger Ledger, MergeGame Server) Played()
    {
        var ledger = new MergeConfirmationLedger(allowGm: false);
        var server = MergeGame.Create(s_rules, OpeningTime);
        ledger.Adopt(server.Clone(), 0, server.ComputeStateDigest(0));
        foreach (var command in new[] { MergeCommand.Drag(0, 1), MergeCommand.Drag(3, 4), MergeCommand.Drag(1, 2) })
            Check.True(ledger.Submit(command, OpeningTime).Accepted, "本地接受");
        return (ledger, server);
    }

    private static string Execute(MergeGame server, MergeConfirmationLedger ledger, int count)
    {
        foreach (var (sequence, time, command) in ledger.TakeBatch()[..count])
            server.Submit(command, sequence, time);
        return server.ComputeStateDigest(count);
    }

    /// <summary>服务器已结清而最后的确认丢了：本地重放对得上，全部算已确认，预测不变，不要求重做。</summary>
    private static void LedgerClosesOnALostConfirmation()
    {
        var (ledger, server) = Played();
        var predicted = ledger.State;
        Check.True(!ledger.Close(3, Execute(server, ledger, 3)), "没有丢弃操作");
        Check.Equal(0, ledger.PendingCount, "全部算已确认");
        Check.Equal(3L, ledger.ConfirmedSequence, "确认点推进到最后一条");
        Check.True(ReferenceEquals(predicted, ledger.State), "预测不变，界面不用重建");
        Check.True(!ledger.Close(3, ledger.ConfirmedDigest), "重复的结清结果不改变什么");
        Check.Equal(3L, ledger.ConfirmedSequence, "确认点不动");
    }

    /// <summary>只确认了一部分就关闭：保留确认过的，丢掉之后的，预测退回已确认状态并要求重做。</summary>
    private static void LedgerDropsWhatWasNotSettledWhenClosing()
    {
        var (ledger, server) = Played();
        Check.True(ledger.Close(1, Execute(server, ledger, 1)), "丢弃了操作");
        Check.Equal(0, ledger.PendingCount, "没有待确认");
        Check.Equal(1L, ledger.ConfirmedSequence, "停在服务器的确认点");
        Check.Sequence(server.State.Cells, ledger.State.Cells, "显示的是已确认状态");
    }

    /// <summary>摘要对不上：不冒认服务器的确认点，丢掉积压并要求重做，等重新登录取服务器进度。</summary>
    private static void LedgerClosesOnADifferentDigest()
    {
        var (ledger, server) = Played();
        Check.True(ledger.Close(3, "other"), "丢弃了操作");
        Check.Equal(0L, ledger.ConfirmedSequence, "停在本地原来的确认点");
        Check.Equal(0, ledger.PendingCount, "没有待确认");
        Check.Sequence(server.State.Cells, ledger.State.Cells, "显示的是本地已确认状态");
    }

    /// <summary>
    /// 暂停时点击、拖拽、自动补位都不提交；取消后同一局面照常自动补位。商城结算与自动补位走同一个空闲入口，另查一局货架过期的。
    /// </summary>
    private static void SwitchPausesPlayerAndIdleCommands()
    {
        foreach (var (name, rules) in new[]
                 {
                     ("自动补位", ControlledRules.Build(3, $"0E 0E 0E 0E {ControlledRules.AutoEmitter}N 0E 0E 0E 0E")),
                     ("商城结算", ControlledRules.Build(2, "20N 0E", shop: ControlledRules.ShelfShop(1)))
                 })
        {
            var board = new Board(rules);
            board.Session.SwitchPaused = true;
            board.Session.CanSubmit = false;
            board.Logic.OnBoardChanged(board.Session);
            for (int i = 0; i < 3; i++)
                board.Tick();
            for (int cell = 0; cell < board.Session.State.Cells.Count; cell++)
            {
                Check.True(!board.Logic.CanDrag(cell), $"{name}：格 {cell} 拿不起来");
                board.Logic.Tap(cell);
            }
            Check.Equal(0, board.Session.Submitted.Count, $"{name}：暂停时没有任何指令");

            board.Session.SwitchPaused = false;
            board.Session.CanSubmit = true;
            board.Logic.OnBoardChanged(board.Session);
            board.Tick();
            Check.True(board.Session.Submitted.Count > 0, $"{name}：取消后恢复");
        }
    }

    /// <summary>
    /// 按权威恢复结清、等待整批时：本机确实丢了积压才说要重做，没有积压的只有一句；整批生效后不分这两种。登录页和棋盘页用同一处判断。
    /// </summary>
    private static void SwitchAsksForRedoOnlyWhenSomethingWasDropped()
    {
        foreach (var (next, replay, dropped, expected) in new[]
                 {
                     (PatchTexts.SETTLED_AWAIT_BATCH, false, false, new[] { PatchTexts.SETTLED_AWAIT_BATCH }),
                     (PatchTexts.SETTLED_AWAIT_BATCH, true, false, [51000447]),
                     (PatchTexts.SETTLED_AWAIT_BATCH, true, true, [51000036, PatchTexts.SETTLED_AWAIT_BATCH]),
                     (PatchTexts.UPDATE_RELOGIN, true, false, [51000036, PatchTexts.UPDATE_RELOGIN]),
                     (PatchTexts.UPDATE_RELOGIN, true, true, [51000036, PatchTexts.UPDATE_RELOGIN])
                 })
        {
            var board = new Board(ControlledRules.Build(2, "11B 0E"));
            (board.Session.SwitchPaused, board.Session.CanSubmit) = (true, false);
            (board.Session.NeedsReplay, board.Session.DroppedPending) = (replay, dropped);
            board.Session.Status = next == PatchTexts.UPDATE_RELOGIN ? EMergeSessionStatus.UpdateRequired : EMergeSessionStatus.SwitchSettled;
            Check.Sequence(expected, PatchTexts.SwitchLines(board.Session, next), $"{next}，重做 {replay}，丢了积压 {dropped}");
            board.Logic.OnBoardChanged(board.Session);
            Check.Equal(string.Join("\n", expected.Select(text => $"#{text}")), board.View.Data.Description, $"棋盘页：{next}，重做 {replay}，丢了积压 {dropped}");
        }
    }

    private static void SwitchStatusLinesNameEachPhase()
    {
        var board = new Board(ControlledRules.Build(2, "11B 0E"));
        board.Session.SwitchPaused = true;
        board.Session.CanSubmit = false;
        foreach (var (status, pending, replay, expected) in new[]
                 {
                     (EMergeSessionStatus.Ready, 2, false, $"#{PatchTexts.SETTLE_WAITING}"),
                     (EMergeSessionStatus.Disconnected, 2, false, $"#{PatchTexts.RECONNECT_KEPT}(2)"),
                     (EMergeSessionStatus.RecoveryFailed, 2, false, $"#{PatchTexts.RECONNECT_KEPT}(2)"),
                     (EMergeSessionStatus.Disconnected, 0, false, "#51000034(0)"),
                     (EMergeSessionStatus.SwitchSettled, 0, false, $"#{PatchTexts.SETTLED_AWAIT_BATCH}"),
                     (EMergeSessionStatus.UpdateRequired, 0, false, $"#{PatchTexts.UPDATE_RELOGIN}")
                 })
        {
            (board.Session.Status, board.Session.PendingCount, board.Session.NeedsReplay) = (status, pending, replay);
            board.Logic.OnBoardChanged(board.Session);
            Check.Equal(expected, board.View.Data.Description, $"{status}，待确认 {pending}，重做 {replay}");
        }
    }
}
