using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine.TestTools;

/// <summary>同一局里三种正式的整段表现接连播放：领取应援礼盒（#588）、用掉礼盒发的道具（#579）、升级派对（#595）。各自的画面由各自的用例验。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 从派对开放日开一局：领首盒，礼盒发到棋盘的造型机播完就能拖去用，接着合出还没触发过的等级开派对。
    /// 每一段都换上自己的画面和信息栏短句，播完解锁、信息栏恢复，棋盘与逻辑一致，不留给下一段。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistGiftToolAndPartyPlayInTurn()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Chain(session),
                session => FastForwardTo(session, session.Rules.Settings.PartyUnlockDay));
        }

        static IEnumerator Chain(IMergeBoardSession session)
        {
            var rules = session.Rules;
            var board = GiftBoard();
            LeaveEmpty(session, 3);
            yield return ReadyGift(session);
            var before = session.State.Cells.ToArray();
            ClaimGift(session);
            Assert.That(Shown("m_textGuideNote"), Is.EqualTo(G.R(51000820)), "发奖时写礼盒名称");
            int styler = Enumerable.Range(0, before.Length).Single(cell => before[cell] == 0 && session.State.Cells[cell] == rules.Tools.StylerPieceId);
            Assert.That(IconName(styler), Is.Null, "造型机落地前不显示");
            yield return Ends("发奖");

            int target = Enumerable.Range(0, before.Length).First(cell => MergeTools.PlanStyler(rules, session.State, styler, cell).Effective);
            DropTool(styler, target);
            Assert.That(session.State.Cells[styler], Is.Not.EqualTo(rules.Tools.StylerPieceId), "造型机用掉");
            Assert.That(board.Idle, Is.False, "旋风在播");
            Assert.That(Exists("m_textGuideNote"), Is.True, "信息栏写着道具说明");
            yield return Ends("旋风");

            LeaveEmpty(session, 2);
            int level = Enumerable.Range(rules.Settings.PartyTriggerLevel, session.State.PartyLevels.Count + 1)
                .First(item => !session.State.PartyLevels.Contains(item));
            int piece = rules.Pieces.Values.First(item => item.Kind == PieceKind.Product && item.Level == level - 1 && item.MergeResultId != 0).Id;
            var empty = Enumerable.Range(0, before.Length).Where(cell => session.State.States[cell] == CellState.Empty).Take(2).ToArray();
            foreach (int cell in empty)
                Submit(session, MergeCommand.GmPutPiece(cell, piece, 0), "放一对高级产品");
            yield return WaitForIdle();
            Submit(session, MergeCommand.Drag(empty[0], empty[1]), "合成");
            Assert.That(session.State.PartyLevels, Has.Member(level), "触发派对");
            Assert.That(Shown("m_textGuideNote"), Is.EqualTo(G.R(TEXT_PARTY_NOTE, 0)), "信息栏写着升级件数");
            yield return Ends("派对");

            IEnumerator Ends(string what)
            {
                yield return WaitFor(() => board.Idle, $"{what}播完解锁");
                Assert.That(Exists("m_textGuideNote"), Is.False, $"{what}：信息栏恢复");
                Assert.That(GiftGraphics(), Is.Empty, $"{what}：没有发奖的画面");
                AssertBoard(session.State);
            }
        }
    }
}
