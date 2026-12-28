// 客户端逻辑测试：脱离 Unity 运行棋盘页界面逻辑、表现任务队列与联机确认账本的用例。
// 用法：dotnet run --project GameClientTests [-- --filter 用例名片段]。任一用例失败退出码为 1，用法错误或没有匹配的用例为 2。

if (args.Length != 0 && (args.Length != 2 || args[0] != "--filter"))
{
    Console.Error.WriteLine("用法：dotnet run --project GameClientTests -- [--filter 用例名片段]");
    return 2;
}

var cases = PresentationQueueCases.All()
    .Concat(PresentationLandingCases.All())
    .Concat(StageCases.All())
    .Concat(TimerCases.All())
    .Concat(ProductionCases.All())
    .Concat(AutoEmitCases.All())
    .Concat(CellMarkCases.All())
    .Concat(OrderCases.All())
    .Concat(OrderBadgeCases.All())
    .Concat(AssistCases.All())
    .Concat(DayClaimCases.All())
    .Concat(DisposalCases.All())
    .Concat(SubmitEntryCases.All())
    .Concat(ShopCases.All())
    .Concat(ShelfCases.All())
    .Concat(DetailCases.All())
    .Concat(DetailShopCases.All())
    .Concat(LedgerCases.All())
    .Concat(NetworkWatchCases.All())
    .Concat(ReconnectCases.All())
    .Concat(InviteConfigCases.All())
    .Concat(ConnectFailureCases.All())
    .Concat(SessionFailureCases.All())
    .Concat(LoginFailureCases.All())
    .Concat(PatchTextCases.All())
    .Concat(PatchNegotiationCases.All())
    .Concat(SwitchCases.All())
    .Concat(OpeningVideoCases.All())
    .Concat(BoardPointerCases.All())
    .Concat(EmitterHoldCases.All())
    .Concat(BoardSnapCases.All())
    .Concat(BoardSettleCases.All())
    .Concat(BoardMergeReboundCases.All())
    .Concat(BoardProductFlightCases.All())
    .Concat(BoardSuccessFeedbackCases.All())
    .Concat(BoardLandingFeedbackCases.All())
    .Concat(BoardRejectionFeedbackCases.All())
    .Concat(BoardChargeFeedbackCases.All())
    .Concat(BoardIntroPlanCases.All())
    .Concat(BoardAttractCases.All())
    .Concat(BoardAttractCurveCases.All())
    .Concat(BoardGuideCases.All())
    .Concat(BoardGuideLayoutCases.All())
    .Concat(StarAlbumRowsCases.All())
    .Concat(StarRowCases.All())
    .Concat(AssistGuideCases.All())
    .Concat(PartyPlanCases.All())
    .Concat(PerfRecordCases.All())
    .Concat(MemoryLogCases.All())
    .Concat(BoardRefreshCases.All())
    .Concat(ToolShowCases.All())
    .Concat(ToolDragCases.All())
    .Concat(PlayerTextCases.All())
    .Concat(FontCases.All())
    .Concat(TipDurationCases.All())
    .Concat(SpineSkeletonCases.All())
    .Concat(MergeRoleSkeletonCases.All())
    .Where(item => args.Length == 0 || item.Name.Contains(args[1], StringComparison.Ordinal))
    .ToArray();
if (cases.Length == 0)
{
    Console.Error.WriteLine($"没有匹配的用例：{args[1]}");
    return 2;
}

int failed = 0;
foreach (var (name, run) in cases)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.WriteLine($"FAIL {name}: {(error is CheckFailed ? error.Message : error.ToString())}");
    }
}

Console.WriteLine($"{cases.Length - failed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
