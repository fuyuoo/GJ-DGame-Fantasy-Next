using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using DGame.Patch;
using GameLogic;
using NUnit.Framework;
using UnityEngine.TestTools;

public sealed partial class OfflineMergeBoardTests
{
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
