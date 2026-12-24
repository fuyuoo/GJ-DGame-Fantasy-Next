using System.Collections;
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
}
