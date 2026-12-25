using System;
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
    /// 每一段都换上自己的画面和信息栏短句，播完解锁、信息栏恢复成常驻提示，棋盘与逻辑一致，不留给下一段。
    /// 引导开着但都教过了，所以没有这些短句时总有一句常驻提示；出售后的撤销提示同样压过它（#619）。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistGiftToolAndPartyPlayInTurn()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Chain(session), session =>
            {
                FastForwardTo(session, session.Rules.Settings.PartyUnlockDay);
                // 棋盘页打开时读一次记录。
                GuideOn();
                var records = MergeGuideRecords.Offline(BoardGuideSaveData.Get);
                foreach (MergeGuideFact fact in Enum.GetValues(typeof(MergeGuideFact)))
                    records.Mark(fact);
            });
        }

        static IEnumerator Chain(IMergeBoardSession session)
        {
            var rules = session.Rules;
            var board = GiftBoard();
            LeaveEmpty(session, 3);
            yield return WaitForIdle();
            // 腾空格时合成过，合出的棋子还选中着：点空格取消选中。
            yield return Tap(session.State.States.ToList().IndexOf(CellState.Empty));
            yield return ReadyGift(session);
            AssertNote(G.R(51000844), "领取前");
            var before = session.State.Cells.ToArray();
            ClaimGift(session);
            AssertNote(G.R(51000820), "发奖时写礼盒名称");
            yield return Capture("stage-chain-gift");
            int styler = Enumerable.Range(0, before.Length).Single(cell => before[cell] == 0 && session.State.Cells[cell] == rules.Tools.StylerPieceId);
            Assert.That(IconName(styler), Is.Null, "造型机落地前不显示");
            yield return Ends("发奖");

            int target = Enumerable.Range(0, before.Length).First(cell => MergeTools.PlanStyler(rules, session.State, styler, cell).Effective);
            int swept = MergeTools.PlanStyler(rules, session.State, styler, target).Wind.SweptCells.Count;
            DropTool(styler, target);
            Assert.That(session.State.Cells[styler], Is.Not.EqualTo(rules.Tools.StylerPieceId), "造型机用掉");
            Assert.That(board.Idle, Is.False, "旋风在播");
            AssertNote(G.R(51000812, swept), "旋风的卷入件数");
            yield return Capture("stage-chain-tool");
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
            AssertNote(G.R(TEXT_PARTY_NOTE, 0), "信息栏写着升级件数");
            yield return Capture("stage-chain-party");
            // 合出的棋子还选中着，信息栏恢复成它的说明；处置掉它，再撤销。
            yield return WaitFor(() => board.Idle, "派对播完解锁");
            var made = rules.Pieces[session.State.Cells[empty[1]]];
            AssertNoNote(new MergeBoardTexts().PieceDescription(made.Id), "派对之后");
            AssertBoard(session.State);
            Submit(session, made.Disposal == PieceDisposal.Sell ? MergeCommand.Sell(empty[1]) : MergeCommand.Delete(empty[1]), "处置合出的棋子");
            yield return WaitForIdle();
            yield return null;
            Assert.That(Exists("m_btnUndo") && Exists("m_goInfoTitle"), Is.True, "撤销提示");
            Assert.That(Exists("m_textGuideNote"), Is.False, "撤销提示压过常驻提示");
            yield return Capture("stage-chain-undo");
            yield return ClickDetailButton(Find("m_btnUndo"));
            yield return Ends("撤销");

            IEnumerator Ends(string what)
            {
                yield return WaitFor(() => board.Idle, $"{what}播完解锁");
                AssertTip(session, $"{what}：信息栏恢复");
                Assert.That(GiftGraphics(), Is.Empty, $"{what}：没有发奖的画面");
                AssertBoard(session.State);
            }
        }
    }
}
