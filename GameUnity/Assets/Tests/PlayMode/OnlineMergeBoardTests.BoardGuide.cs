using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine.TestTools;
using static OfflineMergeBoardTests;

/// <summary>联机棋盘上的棋盘引导（spec #570，票 #573）：登录后的棋盘也有引导，记录归这次登录的角色。</summary>
public sealed partial class OnlineMergeBoardTests
{
    [UnityTest]
    public IEnumerator BoardGuideOnlineRecordsGoToTheRole() => Run(PlayOnline(GuideOnline));

    private static IEnumerator GuideOnline(OnlineFixture online)
    {
        yield return online.Login();
        var save = BoardGuideSaveData.Get;
        save.GuideOn = true;
        MergeGuideRecords.Offline(save).Clear();
        yield return WaitFor(() => Exists("m_btnGuideDialogue"), "登录后的棋盘从开局教起");

        // 关上再入包：开局三步期间不能入包，记录不看开关。
        save.GuideOn = false;
        yield return null;
        yield return DragToBag(FirstStorableCell(online.BoardSession));
        ulong role = DataCenterSys.Instance.CurRoleID;
        int server = online.LoginData.CurServerInfo.ServerID;
        Assert.That(role, Is.Not.Zero);
        Assert.That(MergeGuideRecords.Online(save, server, role).Has(MergeGuideFact.UsedBag), Is.True, "记在这个区服的这个角色名下");
        Assert.That(MergeGuideRecords.Offline(save).Has(MergeGuideFact.UsedBag), Is.False, "离线棋盘不受影响");
        Assert.That(MergeGuideRecords.Online(save, server, role + 1).Has(MergeGuideFact.UsedBag), Is.False, "别的角色不受影响");
    }

    /// <summary>
    /// 用过双层衣箱和化妆包、产出过包袋由服务器确认过的操作记下；被服务器拒绝、按快照恢复时撤回那一步记下的，已确认的保留。
    /// 本机没有记录时，恢复出来的棋盘上有用过的发射器和包袋也不会补记。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideOnlineRestoreRecordsNothing() => Run(PlayOnline(GuideRestores));

    private static IEnumerator GuideRestores(OnlineFixture online)
    {
        const MergeGuideFact made = MergeGuideFact.UsedDoubleSuitcase | MergeGuideFact.UsedMakeupPouch | MergeGuideFact.MadeFirstBag;
        yield return online.Login();
        // 两台发射器各一格，产物一格。
        yield return MakeEmptyCells(online, 3);
        var session = online.BoardSession;
        var config = BoardGuideConfigMgr.Instance.Config;
        // 棋盘页里的那份记录之外，每次从存档重新读。
        MergeGuideRecords Saved() => MergeGuideRecords.Online(BoardGuideSaveData.Get, online.LoginData.CurServerInfo.ServerID,
            DataCenterSys.Instance.CurRoleID);
        MergeGuideFact Facts() => new[]
        {
            MergeGuideFact.UsedDoubleSuitcase, MergeGuideFact.UsedMakeupPouch, MergeGuideFact.MadeFirstBag, MergeGuideFact.UsedBag
        }.Where(Saved().Has).Aggregate((MergeGuideFact)0, (all, fact) => all | fact);
        void Do(MergeCommand command, string what) =>
            Assert.That(session.TrySubmit(command, out var rejection) && rejection == MergeRejection.None, Is.True, $"{what}（{rejection}）");
        int Put(int piece)
        {
            int cell = session.State.States.ToList().IndexOf(CellState.Empty);
            Do(MergeCommand.GmPutPiece(cell, piece, 0), $"放 {piece}");
            return cell;
        }

        // 本机记录清空，和换设备一样；棋盘页打开时读一次记录，所以重开它。
        IEnumerator Forget()
        {
            Saved().Clear();
            GameModule.UIModule.CloseWindow<MergeBoardUI>();
            yield return null;
            GameModule.UIModule.ShowWindow<MergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForPresentation(session);
        }

        // 产出一件，返回它在哪一格。
        int Produce(int emitter, string what)
        {
            int[] before = session.State.Cells.ToArray();
            Do(MergeCommand.TapEmitter(emitter), what);
            return Enumerable.Range(0, before.Length).First(cell => before[cell] == 0 && session.State.Cells[cell] != 0);
        }
        void Remove(int cell) => Do(session.Rules.Pieces[session.State.Cells[cell]].Disposal == PieceDisposal.Sell
            ? MergeCommand.Sell(cell) : MergeCommand.Delete(cell), "处理掉单品");

        // 腾空格时可能入过包。
        yield return Forget();
        int suitcase = Put(config.DoubleSuitcaseId), pouch = Put(config.MakeupPouchId);
        Assert.That(Facts(), Is.EqualTo((MergeGuideFact)0), "摆上去不算用过");
        Remove(Produce(pouch, "点化妆包"));
        for (int i = 0; ; i++)
        {
            Assert.That(i, Is.LessThan(60), "双层衣箱一直没有产出包袋");
            int spawned = Produce(suitcase, "点双层衣箱");
            if (session.State.Cells[spawned] == config.FirstBagId)
                break;
            Remove(spawned);
        }
        yield return WaitForSynced(online);
        yield return WaitForPresentation(session);
        Assert.That(Facts(), Is.EqualTo(made), "提交成功的都记下了");

        // 入包用界面操作，服务器不认这一批。
        IEnumerator Reject(MergeGuideFact kept)
        {
            int restores = online.Restores;
            online.TamperCommands = request => request.Commands[0].Kind = int.MaxValue;
            yield return DragToBag(FirstStorableCell(session));
            Assert.That(Saved().Has(MergeGuideFact.UsedBag), Is.True, "本地接受时先记下");
            yield return WaitFor(() => online.Restores == restores + 1, "按快照恢复", 5);
            yield return AssertRestoredForReplay(online);
            Assert.That(Facts(), Is.EqualTo(kept), "被丢弃的撤回，确认过的保留");
        }
        yield return Reject(made);

        yield return Forget();
        yield return Reject(0);
        Assert.That(new[] { config.DoubleSuitcaseId, config.MakeupPouchId, config.FirstBagId }.All(session.State.Cells.Contains), Is.True,
            "快照里有用过的发射器和包袋，恢复时没有记下");
    }
}
