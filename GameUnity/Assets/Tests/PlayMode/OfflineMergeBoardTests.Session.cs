using System;
using System.Collections;
using System.IO;
using System.Reflection;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>离线会话：PlayMode 用例换当前离线会话、用隔离存档目录的唯一入口（spec #673，票 #675）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>作用域之外只剩 <c>OfflineMergeBoardTests.StarSchedule*.cs</c> 在用，由 #681 换掉后移进 <see cref="SessionScope"/>。</summary>
    internal static readonly FieldInfo s_sessionField =
        typeof(GameModule).GetField("s_offlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic); // redline-ok: 反射只用于注入离线棋盘会话，不用于断言

    /// <summary>只剩 <c>OfflineMergeBoardTests.StarSchedule*.cs</c> 在用，由 #681 换掉后删除。</summary>
    internal static readonly Type s_sessionType = typeof(OfflineMergeBoardSession);

    /// <summary>
    /// 离线会话作用域：记下进入时的当前会话，给一个隔离存档目录；释放时还原进入时的会话（不是中途换上的）并删掉这个目录。
    /// 用 <c>using var</c> 声明在 <c>try</c> 之前，用例的 <c>finally</c> 先关窗，再轮到这里还原；关窗后还要重开界面的，在 <c>finally</c> 里自己调 <see cref="Dispose"/>。
    /// 用例中途失败时由 TearDown 的 <see cref="DisposeAbandoned"/> 执行释放。
    /// </summary>
    internal sealed class SessionScope : IDisposable
    {
        private readonly object m_entered = s_sessionField.GetValue(null);

        /// <summary>本作用域的存档目录，第一次存档时才建出来。</summary>
        public string Saves { get; } = Path.Combine(Application.temporaryCachePath, $"offline-{Guid.NewGuid():N}");

        /// <summary>正式规则。</summary>
        public static MergeRules ProductionRules => MergeBoardTables.Rules;

        /// <summary>当前离线会话，还没有时为空。</summary>
        public static IMergeBoardSession Current => (IMergeBoardSession)s_sessionField.GetValue(null);

        /// <summary>在本作用域的存档目录上新建会话，不读档、不换当前会话；<paramref name="rules"/> 不传时用正式规则。</summary>
        public OfflineMergeBoardSession Create(MergeRules rules = null) => new(Saves, rules);

        /// <summary>把 <paramref name="session"/> 换成当前会话。</summary>
        public void Use(IMergeBoardSession session) => s_sessionField.SetValue(null, session);

        /// <summary>新建会话并换成当前会话；同一作用域可以多次调用（重开、读档）。</summary>
        public OfflineMergeBoardSession Open(MergeRules rules = null)
        {
            var session = Create(rules);
            Use(session);
            return session;
        }

        public void Dispose()
        {
            s_sessionField.SetValue(null, m_entered);
            DeleteGmSaves(Saves);
        }
    }

    /// <summary>
    /// 两层会话作用域，内层存档并中途重开后抛异常：测试框架直接丢下各层协程；TearDown 的清理从内到外还原，
    /// 外层看到自己的会话，全部清完回到进入前的会话，两个存档目录都已删掉。
    /// 清理由用例自己调，所以用例本身不经 <see cref="Run"/>。
    /// </summary>
    [UnityTest]
    public IEnumerator SessionScopeRestoresAfterAFailure()
    {
        yield return Run(LoadLogin());
        var entered = SessionScope.Current;
        IMergeBoardSession outer = null, inner = null, restored = null;
        string outerSaves = null, innerSaves = null;

        IEnumerator Outer()
        {
            using var scope = new SessionScope();
            outerSaves = scope.Saves;
            var session = scope.Open();
            session.Save();
            outer = session;
            try
            {
                yield return Fails();
            }
            finally
            {
                restored = SessionScope.Current;
            }
        }

        IEnumerator Fails()
        {
            using var scope = new SessionScope();
            innerSaves = scope.Saves;
            scope.Open().Save();
            var session = scope.Open();
            session.Load();
            inner = session;
            yield return Throws();
        }

        // 再套一层才抛：直接抛异常的那层会当场执行自己的 using，不会被丢下。
        static IEnumerator Throws()
        {
            yield return null;
            throw new InvalidOperationException("故意失败");
        }

        // EachFrame 和测试框架一样逐层推进，异常时不 Dispose 任何一层。
        var frames = EachFrame(Run(Outer()));
        Assert.Throws<InvalidOperationException>(() =>
        {
            while (frames.MoveNext())
            {
            }
        });
        bool saved = Directory.Exists(outerSaves) && Directory.Exists(innerSaves);

        DisposeAbandoned();
        Assert.That(saved, Is.True, "失败时两层都存过档");
        Assert.That(inner, Is.Not.SameAs(outer));
        Assert.That(restored, Is.SameAs(outer), "内层先还原到外层的会话");
        Assert.That(SessionScope.Current, Is.SameAs(entered), "全部清完回到进入前的会话");
        Assert.That(Directory.Exists(outerSaves) || Directory.Exists(innerSaves), Is.False, "两个存档目录都已删掉");
    }
}
