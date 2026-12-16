using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 整版补丁下的 GM 档（#298）：每个玩法版本一个槽位。换了玩法版本后原档不动，提示并等确认；取消不写任何槽位，
    /// 确认另开后两版各存各的，同版重开读回本版进度，清空只删本版本的槽位，切回旧版仍读到旧档；全程不登录、不产生授权。
    /// 登录页显示的是本进程实际装载的资源版本。
    /// </summary>
    [UnityTest]
    public IEnumerator PatchGmSaveKeepsEachPlayVersionApartAndAsksBeforeOpeningANewSlot() => Run(PatchGmSaveSteps());

    private static IEnumerator PatchGmSaveSteps()
    {
        yield return LoadLogin();
        Assert.That(Shown("m_textVersion"), Is.EqualTo(GameModule.ResourceModule.GetPackageVersion()), "登录页显示本进程实际装载的资源版本");
        var gm = Find("m_btnGm");
        var previous = s_sessionField.GetValue(null);
        var directory = Path.Combine(Application.temporaryCachePath, $"gm-{Guid.NewGuid():N}");
        try
        {
            var current = new OfflineMergeBoardSession(directory);
            var oldRules = MergeRules.FromTables(ControlledTables(current.Rules, "patch-gm-old"));
            Assert.That(oldRules.PlayVersion, Is.Not.EqualTo(current.Rules.PlayVersion), "受控旧规则是另一个玩法版本");
            string oldSlot = GmSlot(directory, oldRules);
            string newSlot = GmSlot(directory, current.Rules);
            string prompt = $"{G.R(Texts.GmSaveOtherVersion)}\n{G.R(Texts.GmSaveConfirmSeparate)}";

            // 旧版：合成一次并保存。
            s_sessionField.SetValue(null, new OfflineMergeBoardSession(directory, oldRules));
            yield return OpenGmBoard(gm, "旧版打开 GM 棋盘");
            var session = GameModule.OfflineMergeBoard;
            Assert.That(Feedback(), Is.Not.EqualTo(prompt), "目录里没有其他版本的存档时不询问");
            var merge = FirstMergeablePair(session);
            yield return Drag(merge.Source, merge.Target);
            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnSave"));
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Saved)));
            var oldCells = session.State.Cells.ToArray();
            var oldBytes = File.ReadAllBytes(oldSlot);
            yield return Click(Find("m_btnCloseBoard"));

            // 新版首次打开：本版本没有槽位、目录里有旧版存档，提示并等确认。
            s_sessionField.SetValue(null, current);
            yield return OpenGmBoard(gm, "新版打开 GM 棋盘");
            session = GameModule.OfflineMergeBoard;
            Assert.That(Feedback(), Is.EqualTo(prompt), "提示存档来自其他版本、原档保留，并询问是否另开");
            Assert.That(Shown("m_textBoardSave"), Is.EqualTo(G.R(Texts.Cancel)), "等待另开时保存按钮是取消");
            Assert.That(Shown("m_textBoardClear"), Is.EqualTo(G.R(Texts.GmSaveSeparate)), "等待另开时清空按钮是另开进度");
            Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()), "确认前按表开局");
            yield return CaptureSettled("patch-gm-save-other-version");

            // 取消：关闭棋盘回到登录页，两个槽位都不写。
            yield return Click(Find("m_btnSave"));
            yield return WaitFor(() => !Exists(nameof(GmMergeBoardUI)) && Exists("m_btnGm"), "取消另开回到登录页");
            Assert.That(File.ReadAllBytes(oldSlot), Is.EqualTo(oldBytes), "取消不动旧版存档");
            Assert.That(File.Exists(newSlot), Is.False, "取消不写新版槽位");

            // 确认另开：只写新版槽位，之后照常保存。
            yield return OpenGmBoard(gm, "再次打开新版 GM 棋盘");
            Assert.That(Feedback(), Is.EqualTo(prompt), "未确认前每次打开都询问");
            yield return Click(Find("m_btnClear"));
            Assert.That(File.Exists(newSlot), Is.True, "确认后为新版另开槽位");
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Saved)));
            Assert.That(Shown("m_textBoardSave"), Is.EqualTo(G.R(Texts.Save)), "另开后恢复保存");
            Assert.That(Shown("m_textBoardClear"), Is.EqualTo(G.R(Texts.Clear)), "另开后恢复清空");
            merge = FirstMergeablePair(session);
            yield return Drag(merge.Source, merge.Target);
            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnSave"));
            var newCells = session.State.Cells.ToArray();
            Assert.That(File.ReadAllBytes(oldSlot), Is.EqualTo(oldBytes), "另开和保存都不动旧版存档");
            yield return CaptureSettled("patch-gm-save-separate-opened");
            yield return Click(Find("m_btnCloseBoard"));

            // 同版重开：读回新版进度，不再询问。
            s_sessionField.SetValue(null, new OfflineMergeBoardSession(directory));
            yield return OpenGmBoard(gm, "同版重开");
            session = GameModule.OfflineMergeBoard;
            Assert.That(session.State.Cells, Is.EqualTo(newCells), "同版重开读回本版进度");
            Assert.That(Feedback(), Is.Not.EqualTo(prompt));

            // 只清选中槽位：确认清空只删新版槽位，旧版存档还在。
            yield return Click(Find("m_btnClear"));
            yield return Click(Find("m_btnClear"));
            Assert.That(File.Exists(newSlot), Is.False, "确认清空删掉本版本槽位");
            Assert.That(File.ReadAllBytes(oldSlot), Is.EqualTo(oldBytes), "清空不动其他版本的存档");
            yield return Click(Find("m_btnCloseBoard"));

            // 旧版重开：读回旧档，不询问。
            s_sessionField.SetValue(null, new OfflineMergeBoardSession(directory, oldRules));
            yield return OpenGmBoard(gm, "旧版重开");
            session = GameModule.OfflineMergeBoard;
            Assert.That(session.State.Cells, Is.EqualTo(oldCells), "切回旧版读回旧档");
            Assert.That(Feedback(), Is.Not.EqualTo(prompt));
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists(nameof(GmMergeBoardUI)) && Exists("m_btnGm"), "返回登录页");

            // GM 档只在本机：全程没有登录、没有授权，账号进度与确认点不受影响（联机一侧见 InviteLogin 的“GM 清空只动本地档”）。
            Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
            Assert.That(LoginDataMgr.Instance.Token, Is.Null);
            Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(directory);
        }
    }
}
