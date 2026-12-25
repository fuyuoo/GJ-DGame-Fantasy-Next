using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>联机棋盘上的道具棋子（spec #607、票 #614）：订单、道具和材料都取自配置。</summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>
    /// 第 1 天的三张订单各缺一件：发夹拖到等级最低那张的订单卡上，补的是它，不是自动会选的等级最高那张；
    /// 再把一只发夹拖到另一只上，一次补齐另外两张。两次都由服务器确认，事件与状态和预测一致，没有快照恢复。
    /// </summary>
    [UnityTest]
    public IEnumerator PlayerUsesTheButterflyOnlineWithoutCorrection() => Run(PlayOnline(ButterflyOnline));

    private static IEnumerator ButterflyOnline(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        var rules = session.Rules;
        void Do(MergeCommand command, string what) =>
            Assert.That(session.TrySubmit(command, out var rejection) && rejection == MergeRejection.None, Is.True, $"{what}（{rejection}）");
        int LowerTwice(int piece) => rules.LowerLevelOf(rules.LowerLevelOf(piece));

        while (ProductionStepPicker.FirstMerge(rules, session.State, mergeOnlyTarget: true) is { } pair)
            Do(MergeCommand.Drag(pair.Source, pair.Target), "合成腾格");
        Assert.That(session.State.States.Count(state => state == CellState.Empty), Is.GreaterThanOrEqualTo(3), "腾出 3 格");
        var ids = rules.Days[session.State.Day - 1].OrderIds;
        var orders = ids.Select(id => (Id: id, Need: rules.Orders[id].Requirements.Single().PieceId))
            .OrderByDescending(order => rules.Pieces[order.Need].Level).ToArray();
        Assert.That(orders, Has.Length.EqualTo(3));
        Assert.That(MergeOrders.Reserve(rules, session.State).Missing.Select(item => (item.OrderId, item.PieceId)), Is.EquivalentTo(orders),
            "三张订单都在场，各缺一件");
        var (highest, middle, lowest) = (orders[0], orders[1], orders[2]);

        // 单蝶：最高和最低两张的材料都摆上，不指定时会补最高的那张。
        int butterfly = rules.Tools.Butterfly.PieceId;
        int tool = PutPiece(session, butterfly);
        int highestMaterial = PutPiece(session, LowerTwice(highest.Need));
        int lowestMaterial = PutPiece(session, rules.LowerLevelOf(lowest.Need));
        Assert.That(MergeTools.PlanButterfly(rules, session.State, tool, tool).Fills.Single().OrderId, Is.EqualTo(highest.Id),
            "不指定订单时补等级最高的那张");
        yield return SkipForwardedPresentation();
        yield return WaitForPlacement();
        var pointer = ScreenPointer.Press(CellCenter(tool), Find($"MergeCell{tool}"));
        pointer.MoveTo(ScreenCenter(Find(Find($"MergeOrder{ids.ToList().IndexOf(lowest.Id)}"), "m_rectCard")));
        pointer.Release();
        Assert.That(online.Commits[^1].Command, Is.EqualTo(MergeCommand.UseButterfly(tool, tool, lowest.Id)), "在订单卡上松手，指定这张订单");
        Assert.That(online.Commits[^1].Events, Is.EqualTo(new[]
        {
            new MergeEvent(MergeEventKind.ToolUsed, tool, tool, butterfly, (int)MergeToolEffect.Butterfly),
            new MergeEvent(MergeEventKind.ButterflyFilled, lowestMaterial, lowestMaterial, lowest.Need, lowest.Id)
        }), "补的是指定的那张订单");
        yield return WaitForIdle();
        AssertBoard(session.State);
        yield return online.AssertConfirmedAsPredicted("单蝶");

        // 双蝶：补好的那件入包，仍留给它的订单；中间那张的材料在半遮罩上合出来，不占空格。
        Do(MergeCommand.StoreToBag(lowestMaterial), "补好的棋子入包");
        int half = LowerTwice(middle.Need);
        int middleMaterial = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
            session.State.States[cell] == CellState.HalfMask && session.State.Cells[cell] == half).DefaultIfEmpty(-1).First();
        Assert.That(middleMaterial, Is.GreaterThanOrEqualTo(0), $"半遮罩上有 {half}");
        Do(MergeCommand.Drag(PutPiece(session, half), middleMaterial), "在半遮罩上合出材料");
        int source = PutPiece(session, butterfly), target = PutPiece(session, butterfly);
        yield return SkipForwardedPresentation();
        yield return Drag(source, target);
        Assert.That(online.Commits[^1].Command, Is.EqualTo(MergeCommand.UseButterfly(source, target)), "两只发夹叠放");
        var events = online.Commits[^1].Events;
        Assert.That(events.Take(2), Is.EqualTo(new[]
        {
            new MergeEvent(MergeEventKind.ToolUsed, source, target, butterfly, (int)MergeToolEffect.TwinButterfly),
            new MergeEvent(MergeEventKind.SecondToolUsed, target, target, butterfly, 0)
        }));
        // 两件材料同级时谁补哪张由落点规则定，Headless 已覆盖。
        var fills = events.Skip(2).ToArray();
        Assert.That(fills.Select(item => (item.Kind, item.Value, item.Piece)), Is.EqualTo(new[]
        {
            (MergeEventKind.ButterflyFilled, highest.Id, highest.Need), (MergeEventKind.ButterflyFilled, middle.Id, middle.Need)
        }), "另外两张订单各补一件");
        Assert.That(fills.Select(item => item.Target), Is.EquivalentTo(new[] { highestMaterial, middleMaterial }), "用的是摆好的两件材料");
        Assert.That(MergeOrders.Reserve(rules, session.State).Missing, Is.Empty, "三张订单都备齐");
        yield return WaitForIdle();
        AssertBoard(session.State);
        yield return online.AssertConfirmedAsPredicted("双蝶");
    }
}
