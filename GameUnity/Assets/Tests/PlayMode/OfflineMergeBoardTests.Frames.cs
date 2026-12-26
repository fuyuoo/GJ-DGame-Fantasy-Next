using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;

/// <summary>逐帧采样与按固定间隔取图连拍的入口（spec #673，票 #680）：要不要拍由这里判断，用它的用例不用自己看 <see cref="Shooting"/>。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 一段连拍：按真实时间每 <see cref="Interval"/> 秒一张，第一张立即拍，存为 <c>{Prefix}-01</c>、<c>{Prefix}-02</c>……，
    /// 序号按 <see cref="Numbering"/> 写。
    /// </summary>
    internal sealed class Burst
    {
        public readonly string Prefix;
        public readonly int Count;
        public readonly float Interval;
        public readonly Func<bool> From;
        public readonly float? TimeScale;
        public readonly string Numbering;

        /// <param name="from">首次成立的那一帧开始拍；不给就立即拍。采样到头时还没成立就不拍。</param>
        /// <param name="timeScale">拍的时候降到的倍速，拍完还原；不给就不改。降速的连拍总是立即开始，不能和 <paramref name="from"/> 同时给。</param>
        /// <param name="numbering">序号的数字格式。</param>
        public Burst(string prefix, int count, float interval, Func<bool> from = null, float? timeScale = null, string numbering = "00")
        {
            Assert.That(from == null || timeScale == null, Is.True, $"连拍 {prefix} 的 from 和 timeScale 不能同时给：降速时 from 还没成立就结束，一张也不拍");
            (Prefix, Count, Interval, From, TimeScale, Numbering) = (prefix, count, interval, from, timeScale, numbering);
        }
    }

    /// <summary>
    /// 每帧调一次 <paramref name="onFrame"/>，从当前帧起直到 <paramref name="until"/> 首次成立；<paramref name="seconds"/> 秒
    /// （真实时间，取图时加上连拍本身的时长）内不成立，和 <see cref="WaitFor"/> 一样再给 <see cref="GRACE_FRAMES"/> 帧（照样采样）仍不成立即失败。
    /// 截图目录存在时在同一循环里插入 <paramref name="burst"/>，拍完才返回，拍的时候照样逐帧采样；目录不存在时不拍、不降速，也不按连拍间隔等。
    /// </summary>
    internal static IEnumerator ObserveFrames(Func<bool> until, Action onFrame, string expected, float seconds = 15, Burst burst = null)
    {
        if (Shooting && burst?.TimeScale is { } scale)
        {
            // 只在拍的时候降速，拍完按原速看到条件成立。
            yield return AtTimeScale(scale, ObserveSteps(() => true, onFrame, expected, seconds, burst));
            burst = null;
        }
        yield return ObserveSteps(until, onFrame, expected, seconds, Shooting ? burst : null);
    }

    /// <summary>
    /// 照常跑完 <paramref name="steps"/>（含嵌套步骤），每次让出一帧之后调一次 <paramref name="onFrame"/>：
    /// 采样期间还要操作界面，或只是采样一段固定时长时用。只等一个条件成立时用上面那个。
    /// </summary>
    internal static IEnumerator ObserveFrames(IEnumerator steps, Action onFrame)
    {
        try
        {
            while (steps.MoveNext())
            {
                yield return steps.Current is IEnumerator nested ? ObserveFrames(nested, onFrame) : steps.Current;
                onFrame();
            }
        }
        finally
        {
            // steps 由这里手工推进，Run 只记得到本层：失败时由本层把它清掉。
            (steps as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// 只为取图的连拍：截图目录存在时拍完 <paramref name="count"/> 张才返回，不存在时立即返回、一帧也不等。
    /// 后面的断言要靠这段时间走到某个状态时，写明等到什么条件，不要指望连拍。
    /// </summary>
    internal static IEnumerator CaptureSequence(string prefix, int count, float interval, string numbering = "00") =>
        ObserveFrames(() => true, null, prefix, burst: new Burst(prefix, count, interval, numbering: numbering));

    private static IEnumerator ObserveSteps(Func<bool> until, Action onFrame, string expected, float seconds, Burst burst)
    {
        float deadline = Time.realtimeSinceStartup + seconds + (burst == null ? 0 : burst.Count * burst.Interval);
        float? shotsFrom = null;
        int shots = 0, graceFrames = GRACE_FRAMES;
        bool reached = false;
        while (true)
        {
            onFrame?.Invoke();
            reached = reached || until();
            float now = Time.realtimeSinceStartup;
            if (burst != null && shotsFrom == null && (burst.From == null || burst.From()))
                shotsFrom = now;
            bool shooting = shotsFrom != null && shots < burst.Count;
            if (reached && !shooting)
                yield break;
            if (!reached && now >= deadline && graceFrames-- == 0)
                AssertTraced(now, Is.LessThan(deadline), expected);
            if (shooting && now >= shotsFrom + shots * burst.Interval)
            {
                string name = $"{burst.Prefix}-{(++shots).ToString(burst.Numbering)}";
                Debug.Log($"[Burst] {name} t={now - shotsFrom:0.000}s");
                yield return Capture(name);
            }
            else
                yield return null;
        }
    }

    /// <summary>期限已经用完：到期后的第二帧才成立也算通过，仍不成立就在这一帧失败；每帧都采样一次。</summary>
    [Test]
    public void ObserveFramesGivesTwoFramesAfterTheDeadline()
    {
        int frames = 0;
        var late = ObserveSteps(() => frames == 3, () => frames++, "到期后第二帧成立", 0, null);
        while (late.MoveNext()) { }
        Assert.That(frames, Is.EqualTo(3), "到期那一帧加两帧宽限，各采样一次");

        frames = 0;
        var never = ObserveSteps(() => false, () => frames++, "一直不成立", 0, null);
        Assert.Throws<AssertionException>(() =>
        {
            while (never.MoveNext()) { }
        });
        Assert.That(frames, Is.EqualTo(3), "宽限只有两帧");
    }
}
