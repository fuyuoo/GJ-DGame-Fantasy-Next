using System;
using System.Collections;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 全局提示窗口：新提示替换正在显示的提示并重新计时；同一文案正在显示时不重新计时。显示时长按字数，用例写入受控的每字时长；
/// 时长怎么算由 GameClientTests 的 <c>TipDurationFollowsTheTextLength</c> 覆盖。
/// </summary>
public sealed class TipsUITests
{
    // “tip A”“tip B”都是 5 个半角字符，折算 2.5 字。
    private const float TIP_CHARS = 2.5f;

    [SetUp]
    public void StartSilentTest() => OfflineMergeBoardTests.StartSilent();

    [TearDown]
    public void DisposeAbandonedTest() => OfflineMergeBoardTests.DisposeAbandoned();

    /// <summary>提示-新提示替换：A 显示 0.4 秒时来了 B，文字立即为 B；A 的原计时到点时 B 仍在；B 显示满时长（1 秒）后关闭。</summary>
    [UnityTest]
    public IEnumerator NewTipReplacesTheShowingTipAndRestartsTheTimer() => OfflineMergeBoardTests.Run(NewTipSteps());

    private static IEnumerator NewTipSteps()
    {
        yield return OfflineMergeBoardTests.LoadLogin();
        const int perChar = 400;
        const float duration = TIP_CHARS * perChar / 1000;
        using var scope = new TipDurationScope(100, perChar, 5000);
        try
        {
            GameModule.UIModule.ShowTipsUI("tip A");
            yield return OfflineMergeBoardTests.WaitFor(() => OfflineMergeBoardTests.TipText() == "tip A", "显示提示 A");
            float shownA = Time.realtimeSinceStartup;
            yield return WaitUntil(shownA + 0.4f);

            GameModule.UIModule.ShowTipsUI("tip B");
            float shownB = Time.realtimeSinceStartup;
            Assert.That(OfflineMergeBoardTests.TipText(), Is.EqualTo("tip B"), "文字立即换成 B");

            yield return WaitUntil(shownA + duration + 0.1f);
            Assert.That(OfflineMergeBoardTests.TipText(), Is.EqualTo("tip B"), "A 的原计时到点时 B 仍在显示");

            yield return OfflineMergeBoardTests.WaitForTipGone("B 显示满时长后关闭");
            Assert.That(Time.realtimeSinceStartup - shownB, Is.InRange(duration - 0.1f, duration + 0.3f), "从 B 显示起计时");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<TipsUI>();
        }
    }

    /// <summary>提示-同文案不续时：A 显示 0.4 秒时再显示 A，窗口在第一次显示满时长（0.75 秒）时关闭，不顺延。</summary>
    [UnityTest]
    public IEnumerator SameTipWhileShowingDoesNotRestartTheTimer() => OfflineMergeBoardTests.Run(SameTipSteps());

    private static IEnumerator SameTipSteps()
    {
        yield return OfflineMergeBoardTests.LoadLogin();
        const int perChar = 300;
        const float duration = TIP_CHARS * perChar / 1000;
        using var scope = new TipDurationScope(100, perChar, 5000);
        try
        {
            GameModule.UIModule.ShowTipsUI("tip A");
            yield return OfflineMergeBoardTests.WaitFor(() => OfflineMergeBoardTests.TipText() == "tip A", "显示提示 A");
            float shownA = Time.realtimeSinceStartup;
            yield return WaitUntil(shownA + 0.4f);

            GameModule.UIModule.ShowTipsUI("tip A");
            yield return OfflineMergeBoardTests.WaitForTipGone("第一次显示满时长后关闭");
            Assert.That(Time.realtimeSinceStartup - shownA, Is.InRange(duration - 0.1f, duration + 0.3f), "不从第二次显示起顺延");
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

    /// <summary>写入受控的提示时长（毫秒），释放时还原成配置值。进登录页、配置表加载之后再建。</summary>
    internal sealed class TipDurationScope : IDisposable
    {
        private readonly FuncParamConfig m_config = TbFuncParamConfig.Instance.Data;
        private readonly (int Min, int PerChar, int Max) m_entered;

        public TipDurationScope(int min, int perChar, int max)
        {
            m_entered = (m_config.TipsMinDuration, m_config.TipsCharDuration, m_config.TipsMaxDuration);
            Write((min, perChar, max));
        }

        public void Dispose() => Write(m_entered);

        private void Write((int Min, int PerChar, int Max) value) =>
            (m_config.TipsMinDuration, m_config.TipsCharDuration, m_config.TipsMaxDuration) = value;
    }
}
