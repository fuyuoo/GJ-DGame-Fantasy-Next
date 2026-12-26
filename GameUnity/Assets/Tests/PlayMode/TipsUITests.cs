using System.Collections;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>全局提示窗口：新提示替换正在显示的提示并重新计时；同一文案正在显示时不重新计时。显示时长 1 秒。</summary>
public sealed class TipsUITests
{
    private const float DURATION = 1f;

    [SetUp]
    public void StartSilentTest() => OfflineMergeBoardTests.StartSilent();

    /// <summary>提示-新提示替换：A 显示 0.4 秒时来了 B，文字立即为 B；A 的原计时到点时 B 仍在；B 显示满 1 秒后关闭。</summary>
    [UnityTest]
    public IEnumerator NewTipReplacesTheShowingTipAndRestartsTheTimer()
    {
        yield return OfflineMergeBoardTests.LoadLogin();
        try
        {
            GameModule.UIModule.ShowTipsUI("tip A");
            yield return OfflineMergeBoardTests.WaitFor(() => OfflineMergeBoardTests.TipText() == "tip A", "显示提示 A");
            float shownA = Time.realtimeSinceStartup;
            yield return WaitUntil(shownA + 0.4f);

            GameModule.UIModule.ShowTipsUI("tip B");
            float shownB = Time.realtimeSinceStartup;
            Assert.That(OfflineMergeBoardTests.TipText(), Is.EqualTo("tip B"), "文字立即换成 B");

            yield return WaitUntil(shownA + DURATION + 0.1f);
            Assert.That(OfflineMergeBoardTests.TipText(), Is.EqualTo("tip B"), "A 的原计时到点时 B 仍在显示");

            yield return OfflineMergeBoardTests.WaitFor(() => OfflineMergeBoardTests.TipText() == null, "B 显示满 1 秒后关闭", 3);
            Assert.That(Time.realtimeSinceStartup - shownB, Is.InRange(DURATION - 0.1f, DURATION + 0.3f), "从 B 显示起计时 1 秒");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<TipsUI>();
        }
    }

    /// <summary>提示-同文案不续时：A 显示 0.5 秒时再显示 A，窗口在第一次显示满 1 秒时关闭，不顺延。</summary>
    [UnityTest]
    public IEnumerator SameTipWhileShowingDoesNotRestartTheTimer()
    {
        yield return OfflineMergeBoardTests.LoadLogin();
        try
        {
            GameModule.UIModule.ShowTipsUI("tip A");
            yield return OfflineMergeBoardTests.WaitFor(() => OfflineMergeBoardTests.TipText() == "tip A", "显示提示 A");
            float shownA = Time.realtimeSinceStartup;
            yield return WaitUntil(shownA + 0.5f);

            GameModule.UIModule.ShowTipsUI("tip A");
            yield return OfflineMergeBoardTests.WaitFor(() => OfflineMergeBoardTests.TipText() == null, "第一次显示满 1 秒后关闭", 3);
            Assert.That(Time.realtimeSinceStartup - shownA, Is.InRange(DURATION - 0.1f, DURATION + 0.3f), "不从第二次显示起顺延");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<TipsUI>();
        }
    }

    private static IEnumerator WaitUntil(float realtime)
    {
        while (Time.realtimeSinceStartup < realtime)
            yield return null;
    }
}
