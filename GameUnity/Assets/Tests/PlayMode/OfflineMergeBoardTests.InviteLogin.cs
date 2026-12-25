using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 「触屏双入口」：内测首屏中英文都能触达登录和 GM，注册不可用，口令不从本地档回填；GM 面板只有本地快捷项和关闭。
    /// 不登录、不联网进 GM 离线棋盘，用棋盘上的触屏 GM 入口摆棋、入仓，保存、重开、取消清空和确认清空；返回登录后原账号不变。
    /// </summary>
    [UnityTest]
    public IEnumerator InviteLoginTouchEntriesReachGmAndLoginInBothLanguages() => Run(InviteEntrySteps());

    private static IEnumerator InviteEntrySteps()
    {
        yield return LoadLogin();
        var config = TbFuncParamConfig.Instance.Data;
        bool savedInvite = config.InviteOnly;
        var language = GameModule.LocalizationModule.CurrentLanguage;
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var auth = QuickAuthSaveData.Get;
        string savedUid = auth.Uid;
        const string account = "invite-account";
        try
        {
            config.InviteOnly = true;
            auth.Uid = account;
            yield return ReopenLogin();
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
                yield return CaptureSettled("invite-home-" + locale);
                yield return TapLoginControl(Find("m_btnOpenLogin"));
                Assert.That(Exists("m_btnRegister"), Is.False, "内测没有注册入口");
                Assert.That(Shown("m_textLogin"), Is.EqualTo(G.R(51000210)));
                Assert.That(Find("m_inputAccount").GetComponent<InputField>().text, Is.EqualTo(account), "记住账号名");
                Assert.That(Find("m_inputPassword").GetComponent<InputField>().text, Is.Empty, "口令不从本地档回填");
                yield return CaptureSettled("invite-form-" + locale);
                yield return TapLoginControl(Find("m_btnCloseAccount"));

                yield return TapLoginControl(Find("m_btnGm"));
                yield return WaitFor(() => Exists(nameof(GMPanel)) && PlayingAnimations().Length == 0, "触屏打开 GM 面板");
                foreach (string name in new[] { "m_inputGm", "m_inputGmID", "m_inputGmNum", "m_inputGmExecute", "m_btnExecute",
                             "m_btnExecuteNoClose", "m_btnLastExecute" })
                    Assert.That(Exists(name), Is.False, name + "：内测不开放任意命令");
                Assert.That(QuickGmButtons().Select(button => button.GetComponentInChildren<Text>().text),
                    Is.EqualTo(TbGmConfig.DataList.Select(row => row.GmDesc)), "复用 GM 表的快捷项");
                yield return CaptureSettled("invite-gm-panel-" + locale);
                yield return Click(Find("m_btnClose"));
                yield return WaitFor(() => !Exists(nameof(GMPanel)), "关闭 GM 面板回到登录页");
            }

            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            yield return OpenGmBoard(Find("m_btnGm"));
            var session = GameModule.OfflineMergeBoard;
            Assert.That(GameClient.Instance.IsStatusEnter, Is.False, "不联网进入 GM 离线棋盘");
            Assert.That(Exists("m_btnBoardGm") && Exists("m_btnSave") && Exists("m_btnClear") && Exists("m_btnCloseBoard"),
                Is.True, "离线棋盘有触屏 GM、保存、清空和返回");
            // 开局棋盘没有空格：先触屏合成一次腾出空格。
            var merge = FirstMergeablePair(session);
            yield return Drag(merge.Source, merge.Target);
            yield return WaitForPresentation(session);
            var put = TbGmConfig.DataList.First(row => row.GmOrder == "merge_put" && row.Num == 0);
            var store = TbGmConfig.DataList.First(row => row.GmOrder == "merge_store");
            int pieces = session.State.Cells.Count(piece => piece == put.OrderID);
            int stored = session.State.RewardDepot.Count(piece => piece == store.OrderID);
            yield return RunQuickGm(put.GmDesc);
            Assert.That(session.State.Cells.Count(piece => piece == put.OrderID), Is.EqualTo(pieces + 1), "快捷项摆棋");
            yield return RunQuickGm(store.GmDesc);
            Assert.That(session.State.RewardDepot.Count(piece => piece == store.OrderID), Is.EqualTo(stored + 1), "快捷项入仓");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            yield return CaptureSettled("invite-gm-board");

            yield return Click(Find("m_btnSave"));
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Saved)));
            var saved = session.State;
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists(nameof(GmMergeBoardUI)) && Exists("m_btnGm"), "返回登录页");
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            yield return OpenGmBoard(Find("m_btnGm"), "重开 GM 棋盘");
            session = GameModule.OfflineMergeBoard;
            Assert.That(session.State.Cells, Is.EqualTo(saved.Cells), "重开读回保存的棋盘");
            Assert.That(session.State.RewardDepot, Is.EqualTo(saved.RewardDepot), "重开读回保存的临时仓");

            yield return Click(Find("m_btnClear"));
            yield return CaptureSettled("invite-gm-confirm-clear");
            yield return Click(Find("m_btnSave"));
            Assert.That(File.Exists(GmSlot(slot, session.Rules)), Is.True, "取消清空保留存档");
            Assert.That(session.State.Cells, Is.EqualTo(saved.Cells));
            yield return Click(Find("m_btnClear"));
            yield return Click(Find("m_btnClear"));
            Assert.That(File.Exists(GmSlot(slot, session.Rules)), Is.False, "确认清空删掉存档");
            Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()));
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists(nameof(GmMergeBoardUI)) && Exists("m_btnGm"), "清空后返回登录页");
            Assert.That(auth.Uid, Is.EqualTo(account), "GM 游玩不改登录账号");
            Assert.That(LoginDataMgr.Instance.Token, Is.Null, "GM 游玩不产生授权");
            Assert.That(DataCenterSys.Instance.CurPlayerData, Is.Null);
            Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            config.InviteOnly = savedInvite;
            auth.Uid = savedUid;
            GameModule.LocalizationModule.SetLanguage(language);
            GameModule.UIModule.CloseWindow<MainLoginUI>();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }
    }

    /// <summary>离线棋盘的 GM 面板上，直接执行的摆棋和加星快捷项逐个点一次：盘上多出那件棋子、应援星增加，随后面板关闭。</summary>
    [UnityTest]
    public IEnumerator QuickGmPutsToolsAndAddsStars() => Run(QuickGmSteps());

    private static IEnumerator QuickGmSteps()
    {
        yield return LoadLogin();
        var rows = TbGmConfig.DataList.Where(row => row.ExecuteDirectly && row.GmOrder is "merge_put" or "merge_assist").ToArray();
        // 应援解锁的那天才能加星。
        yield return AssistScreen(null, default, (session, _) => Click(session), session =>
        {
            FastForwardTo(session, session.Rules.Assist.UnlockDay, ForwardStop.DayStart);
            LeaveEmpty(session, rows.Length);
        });

        IEnumerator Click(IMergeBoardSession session)
        {
            foreach (var row in rows)
            {
                bool put = row.GmOrder == "merge_put";
                int Count() => put ? session.State.Cells.Count(piece => piece == row.OrderID) : session.State.AssistStars;
                int before = Count();
                yield return RunQuickGm(row.GmDesc);
                // 加星加满为止。
                Assert.That(Count(), Is.EqualTo(put ? before + 1 : Mathf.Min(before + row.OrderID, session.Rules.Assist.FirstTarget)), row.GmDesc);
                yield return WaitForIdle();
                AssertBoard(session.State);
            }
        }
    }

    /// <summary>重开登录页，按当前（测试注入的）内测开关重新创建。</summary>
    internal static IEnumerator ReopenLogin()
    {
        GameModule.UIModule.CloseWindow<MainLoginUI>();
        yield return null;
        GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        yield return WaitFor(() => Exists("m_btnGm") && Exists("m_btnOpenLogin"), "登录页重新打开");
    }

    internal static Button[] QuickGmButtons() => Find(Find(nameof(GMPanel)), "m_tfQuickList").GetComponentsInChildren<Button>();

    /// <summary>从离线棋盘的触屏 GM 入口打开面板，点 GM 表里描述为 <paramref name="label"/> 的快捷项。</summary>
    private static IEnumerator RunQuickGm(string label)
    {
        // 按屏幕坐标点：按钮在安全区内且没有被遮挡。
        yield return TapLoginControl(Find("m_btnBoardGm"));
        yield return WaitFor(() => Exists(nameof(GMPanel)), "棋盘上打开 GM 快捷项");
        ClickButton(QuickGmButtons().Single(button => button.GetComponentInChildren<Text>().text == label));
        yield return WaitFor(() => !Exists(nameof(GMPanel)), label + "：执行后关闭面板");
    }
}
