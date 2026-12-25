using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using NUnit.Framework;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>联机棋盘上的道具棋子（spec #579、票 #587）：规则参数、棋子和经营日都取自配置，正常调数不影响。</summary>
public sealed partial class OnlineMergeBoardTests
{
    /// <summary>在界面上用一次双磁铁和一次造型机：服务器确认的事件与状态和预测一致，没有快照恢复。</summary>
    [UnityTest]
    public IEnumerator PlayerUsesToolsOnlineWithoutCorrection() => Run(PlayOnline(ToolsOnline));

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
}
