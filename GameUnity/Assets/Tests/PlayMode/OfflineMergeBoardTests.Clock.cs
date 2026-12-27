using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>时钟：PlayMode 用例改倍速的唯一入口，新写或改到的等待也用这里的（spec #673，票 #674）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 交付、奖励入场、领取表现这些共用链路只为走到被测时点、不受断言约束，临时按 4 倍速走（#410；联机夹具全程也是 4 倍速）；
    // 打断后按游戏时间确认不残留的等待也用这个倍速。touch-close 按不受倍速影响的时间播，不会变快。
    private const float CHAIN_TIME_SCALE = 4f;

    /// <summary>
    /// 按 <paramref name="scale"/> 倍速跑完 <paramref name="steps"/>，再还原进入前的倍速（联机夹具里是 4 倍速，不是 1）。
    /// 中途失败时由 TearDown 的 <see cref="DisposeAbandoned"/> 执行这里的 finally，嵌套时逐层还原。
    /// 只包需要这个倍速的语句：<paramref name="steps"/> 第一次推进时已经换好倍速。
    /// </summary>
    internal static IEnumerator AtTimeScale(float scale, IEnumerator steps)
    {
        float entered = Time.timeScale;
        try
        {
            Time.timeScale = scale;
            yield return steps;
        }
        finally
        {
            Time.timeScale = entered;
        }
    }

    /// <summary>按 <see cref="CHAIN_TIME_SCALE"/> 倍速跑完不受断言约束的共用链路。</summary>
    private static IEnumerator AtChainSpeed(IEnumerator steps) => AtTimeScale(CHAIN_TIME_SCALE, steps);

    /// <summary>共用等待用：开始等时是 1 倍速就按 <see cref="AtChainSpeed"/> 走；用例自己换过倍速（慢放、联机夹具）时照当前的走。
    /// 分不出特意要求的 1 倍速，量原速时长的那一段不要用这几个等待。</summary>
    private static IEnumerator AtChainSpeedWhenNormal(IEnumerator steps)
    {
        yield return Time.timeScale == 1f ? AtChainSpeed(steps) : steps;
    }

    /// <summary>按真实时间等 <paramref name="seconds"/> 秒，不受倍速影响。</summary>
    internal static IEnumerator WaitRealSeconds(double seconds)
    {
        var until = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < until)
            yield return null;
    }

    /// <summary>按游戏时间等 <paramref name="seconds"/> 秒，倍速照当前的走；要快些等完就包一层 <see cref="AtChainSpeed"/>。</summary>
    internal static IEnumerator WaitGameSeconds(double seconds)
    {
        var until = Time.timeAsDouble + seconds;
        while (Time.timeAsDouble < until)
            yield return null;
    }

    // 期限可能被一次整段卡顿用完，这时界面还没机会响应：到期后再给两帧，一帧让计时器走完卡掉的时间，一帧让 Destroy 生效。
    private const int GRACE_FRAMES = 2;

    /// <summary>
    /// 逐帧等 <paramref name="ready"/>，<paramref name="seconds"/> 秒（真实时间）内不成立，再给 <see cref="GRACE_FRAMES"/> 帧仍不成立即失败。
    /// </summary>
    internal static IEnumerator WaitFor(Func<bool> ready, string expected, float seconds = 15)
    {
        var deadline = Time.realtimeSinceStartup + seconds;
        while (!ready() && Time.realtimeSinceStartup < deadline)
            yield return null;
        for (int frame = 0; frame < GRACE_FRAMES && !ready(); frame++)
            yield return null;
        AssertTraced(ready(), Is.True, expected);
    }

    /// <summary>
    /// 两层倍速作用域的内层抛异常：测试框架直接丢下各层协程，倍速停在内层；TearDown 的清理从内到外还原，
    /// 外层看到自己的倍速，全部清完回到进入前的倍速。
    /// </summary>
    [Test]
    public void ClockRestoresTheTimeScaleAfterAFailure()
    {
        float entered = Time.timeScale, outer = entered + 2, inner = entered + 1;
        var restored = new List<float>();

        IEnumerator Outer()
        {
            try
            {
                yield return AtTimeScale(inner, Fails());
            }
            finally
            {
                restored.Add(Time.timeScale);
            }
        }

        static IEnumerator Fails()
        {
            yield return null;
            throw new InvalidOperationException("故意失败");
        }

        AbandonOnThrow(Run(AtTimeScale(outer, Outer())));
        Assert.That(Time.timeScale, Is.EqualTo(inner), "异常后各层被丢下，倍速还停在内层");

        DisposeAbandoned();
        Assert.That(restored, Is.EqualTo(new[] { outer }), "内层先还原到外层的倍速");
        Assert.That(Time.timeScale, Is.EqualTo(entered), "全部清完回到进入前的倍速");
    }

    /// <summary>清理自己又抛异常：里外两层的清理各抛一个，中间和外面的倍速作用域照样还原，两个异常都报出来，没有留下没清的层。</summary>
    [Test]
    public void AFailingCleanupStillCleansTheOtherLayers()
    {
        float entered = Time.timeScale;

        static IEnumerator BreaksOnCleanup(string message, IEnumerator steps)
        {
            try
            {
                yield return steps;
            }
            finally
            {
                throw new InvalidOperationException(message);
            }
        }

        static IEnumerator Fails()
        {
            yield return null;
            throw new InvalidOperationException("故意失败");
        }

        AbandonOnThrow(Run(AtTimeScale(entered + 1,
            BreaksOnCleanup("外层清理失败", AtTimeScale(entered + 2, BreaksOnCleanup("内层清理失败", Fails()))))));

        var errors = Assert.Throws<AggregateException>(DisposeAbandoned);
        Assert.That(errors.InnerExceptions.Select(error => error.Message), Is.EqualTo(new[] { "内层清理失败", "外层清理失败" }));
        Assert.That(Time.timeScale, Is.EqualTo(entered), "清理失败的层外面照样还原");
        Assert.That(s_running, Is.Empty, "没有留给后面用例的层");
    }

    /// <summary>
    /// 验失败清理的用例用：和测试框架一样逐层推进 <paramref name="steps"/>，直到抛 <see cref="InvalidOperationException"/>，
    /// 各层都不 Dispose、直接丢下。在一帧内推进完，不真的等帧。
    /// </summary>
    private static void AbandonOnThrow(IEnumerator steps)
    {
        var layers = new Stack<IEnumerator>();
        layers.Push(steps);
        Assert.Throws<InvalidOperationException>(() =>
        {
            while (layers.Count > 0)
            {
                if (!layers.Peek().MoveNext())
                    layers.Pop();
                else if (layers.Peek().Current is IEnumerator nested)
                    layers.Push(nested);
            }
        });
    }
}
