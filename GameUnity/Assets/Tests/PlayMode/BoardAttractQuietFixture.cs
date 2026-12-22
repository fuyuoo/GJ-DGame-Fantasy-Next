using GameLogic;
using GameProto;
using NUnit.Framework;

/// <summary>
/// 本程序集全部 PlayMode 用例的公共夹具：默认把合成吸引的检查间隔设成远大于用例时长的值，已有用例断言棋子的缩放、父节点和离格时不受吸引影响。
/// 合成吸引自己的用例（<c>OfflineMergeBoardTests.BoardAttract</c>）在用例内用作用域覆盖给受控值，离开作用域回到这里。
/// </summary>
[SetUpFixture]
public sealed class BoardAttractQuietFixture
{
    private System.IDisposable m_quiet;

    [OneTimeSetUp]
    public void SilenceAttract() => m_quiet = BoardAttractConfigMgr.OverrideForTests(new BoardAttractConfig
    {
        // 一小时：任何用例都到不了。其余字段只为让配置完整，不会被用到。
        CheckIntervalSeconds = 3600f, MoveCellRatio = 0.1f, PeakScale = 1.1f, PullSeconds = 0.1f, ReturnSeconds = 0.1f,
        PulseGapSeconds = 0f, TailSeconds = 0f, StopSeconds = 0.1f
    });

    [OneTimeTearDown]
    public void RestoreAttract() => m_quiet?.Dispose();
}
