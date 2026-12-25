using System.Collections;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using static OfflineMergeBoardTests;

/// <summary>联机棋盘上的道具棋子（spec #579、票 #587；spec #607、票 #614）：规则参数、棋子、订单和经营日都取自配置，正常调数不影响。</summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>在界面上用一次双磁铁和一次造型机：服务器确认的事件与状态和预测一致，没有快照恢复。</summary>
    [UnityTest]
    public IEnumerator PlayerUsesToolsOnlineWithoutCorrection() => Run(PlayOnline(ToolsOnline));

    /// <summary>
    /// 两张在场订单各缺一件：发夹拖到不会被自动选中的那张的订单卡上，补的是它；再把一只发夹拖到另一只上，补齐刚才没指定的那张。
    /// 两次都由服务器确认，事件与状态和预测一致，没有快照恢复。
    /// </summary>
    [UnityTest]
    public IEnumerator PlayerUsesTheButterflyOnlineWithoutCorrection() => Run(PlayOnline(ButterflyOnline));

    private static IEnumerator ToolsOnline(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        // 第 1 天有开局教学，期间不能用道具。
        FastForwardTo(session, 2);
        yield return SkipForwardedPresentation();
        var (rules, tools) = (session.Rules, session.Rules.Tools);
        var orders = rules.Days[session.State.Day - 1].OrderIds;
        var needed = MergeOrders.Active(rules, session.State).SelectMany(index => MergeOrders.Needs(rules, session.State, orders[index]))
            .Select(need => rules.Pieces[need.PieceId]).ToArray();

        // 遮罩没解开时只腾得出 3 格：先和一件半遮罩上的产品合成，得到一件订单不要的，再放一件同款和两枚磁铁，正好用满。
        yield return MakeEmptyCells(online, 3);
        var board = session.State;
        int masked = Enumerable.Range(0, board.Cells.Count).Where(cell => board.States[cell] == CellState.HalfMask)
            .Where(cell => rules.Pieces[board.Cells[cell]] is { Kind: PieceKind.Product, MergeResultId: not 0 } piece &&
                rules.Pieces[piece.MergeResultId] is { MergeResultId: not 0 } result && result.AfterMergeDrops.Count == 0 && !needed.Contains(result))
            .OrderBy(cell => rules.Pieces[board.Cells[cell]].Level).First();
        yield return Drag(PutPiece(session, board.Cells[masked]), masked);
        PutPiece(session, session.State.Cells[masked]);
        int from = PutPiece(session, tools.MagnetPieceId), at = PutPiece(session, tools.MagnetPieceId);
        yield return WaitForIdle();
        yield return UseTool(from, at, MergeToolEffect.TwinMagnet, MergeTools.PlanMagnet(rules, session.State, from, at));

        // 给造型机卷的一件与在场订单要的都不同链，换来的一定不是它自己。
        int center = PutPiece(session, rules.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product &&
            piece.Level == tools.SweepMaxLevel && needed.All(need => need.ChainId != piece.ChainId)).Min(piece => piece.Id));
        int styler = PutPiece(session, tools.StylerPieceId);
        yield return WaitForIdle();
        yield return UseTool(styler, center, MergeToolEffect.Wind, MergeTools.PlanStyler(rules, session.State, styler, center));

        IEnumerator UseTool(int source, int target, MergeToolEffect effect, MergeToolPlan plan)
        {
            Assert.That((plan.Effect, plan.Effective), Is.EqualTo((effect, true)), $"{effect}：这个局面有效果");
            int commits = online.Commits.Count;
            yield return Drag(source, target);
            Assert.That(online.Commits, Has.Count.GreaterThan(commits), $"{effect}：松手提交");
            var used = online.Commits[commits].Events[0];
            Assert.That((used.Kind, used.Source, used.Target, used.Value), Is.EqualTo((MergeEventKind.ToolUsed, source, target, (int)effect)));
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return online.AssertConfirmedAsPredicted(effect.ToString());
        }
    }

    private static IEnumerator ButterflyOnline(OnlineFixture online)
    {
        yield return online.Login();
        var session = online.BoardSession;
        // 第 1 天有开局教学，期间不能用道具。
        FastForwardTo(session, 2);
        yield return SkipForwardedPresentation();
        var rules = session.Rules;
        var settings = rules.Tools.Butterfly;
        var ids = rules.Days[session.State.Day - 1].OrderIds.ToList();
        var needed = MergeOrders.Active(rules, session.State).SelectMany(index => MergeOrders.Needs(rules, session.State, ids[index]))
            .Select(need => need.PieceId).ToArray();
        MergeMissingPiece[] Missing() => MergeOrders.Reserve(rules, session.State).Missing.ToArray();
        // 跨级上限内、在场订单都不要的最高一级材料，没有为 0。
        int MaterialOf(int need)
        {
            int piece = need;
            for (int gap = settings.LevelGaps.First(item => rules.Pieces[need].Level >= item.MinLevel).MaxGap; gap > 0 && piece != 0; gap--)
            {
                piece = rules.LowerLevelOf(piece);
                if (piece != 0 && !needed.Contains(piece))
                    return piece;
            }
            return 0;
        }

        // 遮罩没解开时只腾得出 3 格：放一只发夹和两张订单的材料，正好用满。
        yield return MakeEmptyCells(online, 3);
        // 缺两件以上的订单先补到只缺一件，补的件入包，不占格子。
        while (Missing().GroupBy(item => item.OrderId).FirstOrDefault(order => order.Count() > 1) is { } order)
            StoreToBag(PutPiece(session, order.First().PieceId));
        var pair = Missing().Where(item => MaterialOf(item.PieceId) != 0).Take(2).ToArray();
        Assert.That(pair, Has.Length.EqualTo(2), "两张在场订单各缺一件，都有材料可用");
        int tool = PutPiece(session, settings.PieceId);
        foreach (var item in pair)
            PutPiece(session, MaterialOf(item.PieceId));

        int automatic = MergeTools.PlanButterfly(rules, session.State, tool, tool).Fills.Single().OrderId;
        var chosen = pair.First(item => item.OrderId != automatic);
        yield return SkipForwardedPresentation();
        yield return WaitForPlacement();
        var bar = OnlineBoard().OrderBar;
        yield return WaitFor(() =>
        {
            // 订单栏可能还在滑回最前，那时不接受别的滑动。
            bar.Reveal(new[] { chosen.OrderId }, 0, Ease.Linear);
            var rect = (RectTransform)Card().transform;
            var camera = rect.GetComponentInParent<GraphicRaycaster>().eventCamera;
            var center = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
            return bar.OrderAt(center, camera) == chosen.OrderId;
        }, "要指定的订单卡露出来", 5);
        var pointer = ScreenPointer.Press(CellCenter(tool), Find($"MergeCell{tool}"));
        pointer.MoveTo(ScreenCenter(Card()));
        pointer.Release();
        Assert.That(online.Commits[^1].Command, Is.EqualTo(MergeCommand.UseButterfly(tool, tool, chosen.OrderId)), "在订单卡上松手，指定这张订单");
        var fill = online.Commits[^1].Events.Single(item => item.Kind == MergeEventKind.ButterflyFilled);
        Assert.That((fill.FilledOrderId, fill.Piece), Is.EqualTo((chosen.OrderId, chosen.PieceId)), "补的是指定的那张订单");
        Assert.That(Missing().Select(item => item.OrderId), Has.No.Member(chosen.OrderId), "指定的订单备齐");
        yield return WaitForIdle();
        AssertBoard(session.State);
        yield return online.AssertConfirmedAsPredicted("单蝶");

        // 双蝶：补好的那件入包，仍留给它的订单，腾出的两格放两只发夹。
        StoreToBag(fill.Target);
        int source = PutPiece(session, settings.PieceId), target = PutPiece(session, settings.PieceId);
        var before = Missing();
        yield return SkipForwardedPresentation();
        yield return Drag(source, target);
        Assert.That(online.Commits[^1].Command, Is.EqualTo(MergeCommand.UseButterfly(source, target)), "两只发夹叠放");
        var events = online.Commits[^1].Events;
        Assert.That((events[0].Kind, events[0].ToolEffect), Is.EqualTo((MergeEventKind.ToolUsed, MergeToolEffect.TwinButterfly)));
        var filled = events.Where(item => item.Kind == MergeEventKind.ButterflyFilled).Select(item => item.FilledOrderId).ToArray();
        Assert.That(filled, Does.Contain(automatic), "补了刚才没指定的那张订单");
        Assert.That(Missing().Select(item => item.OrderId), Is.EquivalentTo(before.Select(item => item.OrderId).Except(filled)), "补到的订单都备齐");
        yield return WaitForIdle();
        AssertBoard(session.State);
        yield return online.AssertConfirmedAsPredicted("双蝶");

        void StoreToBag(int cell) => Assert.That(session.TrySubmit(MergeCommand.StoreToBag(cell), out var rejection) &&
            rejection == MergeRejection.None, Is.True, $"入包（{rejection}）");
        GameObject Card() => Find(Find($"MergeOrder{ids.IndexOf(chosen.OrderId)}"), "m_rectCard");
    }
}
