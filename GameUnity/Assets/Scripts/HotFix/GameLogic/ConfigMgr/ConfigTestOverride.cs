using System;

namespace GameLogic
{
    /// <summary>
    /// 受控测试临时换掉一份客户端配置的共用写法：配置管理器持有一个静态实例，取值时先看 <see cref="Value"/>，
    /// 并给出 <c>internal static IDisposable OverrideForTests(…)</c>；用例写 <c>using</c>，作用域可以嵌套，释放时换回之前的。
    /// 测试目录以外调用 <c>OverrideForTests</c> 由红线规则拦截。
    /// </summary>
    internal sealed class ConfigTestOverride<T> where T : class
    {
        /// <summary>当前的覆盖值，没有覆盖时为 null。</summary>
        public T Value { get; private set; }

        /// <summary>换成 <paramref name="value"/>（null 为不覆盖），返回的作用域释放时换回之前的。</summary>
        public IDisposable Begin(T value)
        {
            var scope = new Scope(this, Value);
            Value = value;
            return scope;
        }

        private sealed class Scope : IDisposable
        {
            private readonly ConfigTestOverride<T> m_owner;
            private readonly T m_previous;

            public Scope(ConfigTestOverride<T> owner, T previous)
            {
                m_owner = owner;
                m_previous = previous;
            }

            public void Dispose() => m_owner.Value = m_previous;
        }
    }
}
