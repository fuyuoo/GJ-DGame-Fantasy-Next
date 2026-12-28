using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using DGame.Patch;
using GameLogic;
using Launcher;
using NUnit.Framework;
using Procedure;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    /// <summary>热更启动后帧率上限是 60（spec #530，安装包里的初值是 120）；重开登录页、开关棋盘再开都不变。</summary>
    [UnityTest]
    public IEnumerator FrameRateCapIsSixty() => Run(FrameRateCapSteps());

    private static IEnumerator FrameRateCapSteps()
    {
        yield return LoadLogin();
        Assert.That(Application.targetFrameRate, Is.EqualTo(60), "启动后");

        GameModule.UIModule.CloseWindow<MainLoginUI>();
        yield return WaitFor(() => GameModule.UIModule.GetWindow<MainLoginUI>() == null, "关掉登录页");
        GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        yield return WaitFor(() => Exists("m_btnGm") && Exists("m_btnOpenLogin"), "登录页重新打开");
        Assert.That(Application.targetFrameRate, Is.EqualTo(60), "重进登录页");

        for (int round = 0; round < 2; round++)
        {
            yield return OnPointerBoard(OnBoard);
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            Assert.That(Application.targetFrameRate, Is.EqualTo(60), "关闭棋盘后");
        }

        static IEnumerator OnBoard(IMergeBoardSession session)
        {
            Assert.That(Application.targetFrameRate, Is.EqualTo(60), "棋盘页打开时");
            yield break;
        }
    }

    /// <summary>
    /// 启动画面留到登录页铺满（#721）：进热更入口时不关，登录页打开并提交后才关，关的时候登录页已弹到原大小，中间不露黑底。
    /// </summary>
    [UnityTest]
    public IEnumerator LauncherStaysUntilTheLoginPageCoversTheScreen() => Run(LauncherCoverSteps());

    private static IEnumerator LauncherCoverSteps()
    {
        yield return LoadLogin();
        yield return WaitFor(() => !Exists("LoadUpdateUI"), "启动后启动画面已关掉");
        GameModule.UIModule.CloseWindow<MainLoginUI>();
        yield return WaitFor(() => GameModule.UIModule.GetWindow<MainLoginUI>() == null, "先关掉登录页");
        try
        {
            LauncherMgr.ShowUI<LoadUpdateUI>("正在载入 100%");
            new StartGameProcedure().OnEnter();
            yield return null;
            Assert.That(Exists("LoadUpdateUI"), Is.True, "登录页还没打开");

            var opening = GameModule.UIModule.ShowWindowAsyncAwait<MainLoginUI>();
            yield return WaitFor(() => opening.Status != UniTaskStatus.Pending, "登录页打开");
            BootGuard.Commit();
            Assert.That(Exists("LoadUpdateUI"), Is.True, "登录页还在弹出");
            yield return WaitFor(() => !Exists("LoadUpdateUI"), "启动画面关掉");
            Assert.That(GameModule.UIModule.GetWindow<MainLoginUI>().transform.localScale, Is.EqualTo(Vector3.one), "关掉时登录页已铺满");
        }
        finally
        {
            LauncherMgr.HideAllUI();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }
        yield return WaitFor(() => Exists("m_btnGm") && Exists("m_btnOpenLogin"), "登录页可用");
    }

    /// <summary>
    /// 启动层的按钮都要真的点得到（#729）：点击走屏幕射线，不直接触发 onClick。下载画面的“先进游戏”曾因缺少 GraphicRaycaster 点了没反应。
    /// </summary>
    [UnityTest]
    public IEnumerator LauncherButtonsReceiveRealClicks() => Run(LauncherButtonSteps());

    private static IEnumerator LauncherButtonSteps()
    {
        yield return LoadLogin();
        yield return WaitFor(() => !Exists("LoadUpdateUI"), "启动后启动画面已关掉");
        GameModule.UIModule.CloseWindow<MainLoginUI>();
        yield return WaitFor(() => GameModule.UIModule.GetWindow<MainLoginUI>() == null, "先关掉登录页");
        try
        {
            var clicked = new List<string>();
            LauncherMgr.ShowUI<LoadUpdateUI>("正在下载");
            LauncherMgr.SetPlayNow(() => clicked.Add("先进游戏"));
            foreach (string button in new[] { "m_btnConfirm", "m_btnCancel" })
            {
                LauncherMgr.ShowMessageBox("正文", "确定", () => clicked.Add("m_btnConfirm"), "取消", () => clicked.Add("m_btnCancel"));
                yield return new WaitForSecondsRealtime(0.4f); // 弹出动画
                ScreenPointer.Press(ScreenCenter(Find(button)), Find(button)).Release();
                Assert.That(Exists("LoadTipsUI"), Is.False, "点了按钮对话框关掉");
            }
            Assert.That(Find("LoadUpdateUI").GetComponentInParent<GraphicRaycaster>(), Is.Not.Null, "下载画面能接收点击");
            var playNow = Find("m_btnPlayNow");
            ScreenPointer.Press(ScreenCenter(playNow), playNow).Release();
            Assert.That(clicked, Is.EqualTo(new[] { "m_btnConfirm", "m_btnCancel", "先进游戏" }));
        }
        finally
        {
            LauncherMgr.HideAllUI();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }
        yield return WaitFor(() => Exists("m_btnGm") && Exists("m_btnOpenLogin"), "登录页可用");
    }

    /// <summary>
    /// 启动时本地规则装配失败（配置不配对，#291 评审 S3）：只报启动失败（Config 阶段），不打开登录页，
    /// 启动层的失败框不会被登录页盖住；也不再报 Startup 阶段。用例结束重开登录页。
    /// </summary>
    [UnityTest]
    public IEnumerator BootConfigFailureLeavesTheLoginPageClosed() => Run(BootConfigFailureSteps());

    private static IEnumerator BootConfigFailureSteps()
    {
        yield return LoadLogin();
        var failures = new List<(PatchStage Stage, string Detail)>();
        try
        {
            GameModule.UIModule.CloseWindow<MainLoginUI>();
            yield return WaitFor(() => GameModule.UIModule.GetWindow<MainLoginUI>() == null, "先关掉登录页");

            var start = GameStart.OpenOnlineLogin(() => throw new InvalidDataException("受控缺表"),
                (stage, detail) => failures.Add((stage, detail)));
            yield return WaitFor(() => start.Status != UniTaskStatus.Pending, "启动入口结束");
            for (int frame = 0; frame < 3; frame++)
                yield return null;

            Assert.That(failures, Is.EqualTo(new[] { (PatchStage.Config, "受控缺表") }), "只报配置阶段失败");
            Assert.That(GameModule.UIModule.GetWindow<MainLoginUI>(), Is.Null, "配置失败时不打开登录页");
            Assert.That(Exists("m_btnGm"), Is.False, "登录页没有出现在界面上");
        }
        finally
        {
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }
        yield return WaitFor(() => Exists("m_btnGm") && Exists("m_btnOpenLogin"), "登录页重新打开");
    }
}
