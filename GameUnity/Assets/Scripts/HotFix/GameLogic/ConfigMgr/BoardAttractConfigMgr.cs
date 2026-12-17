using System;
using System.Runtime.CompilerServices;
using GameProto;

// 只为本类的测试覆盖入口：EditMode 用例直接验证覆盖作用域。
[assembly: InternalsVisibleTo("DGame.Tooling.Editor.Tests")]

namespace GameLogic
{
    /// <summary>棋盘合成吸引的客户端参数；缺值和越界由源表的 Luban 校验在导表时拒绝，这里不兜底。</summary>
    public class BoardAttractConfigMgr : Singleton<BoardAttractConfigMgr>
    {
        private static BoardAttractConfig s_testConfig;

        public BoardAttractConfig Config => s_testConfig ?? TbBoardAttractConfig.Instance.Data;

        /// <summary>受控测试换一行吸引配置，返回的作用域释放时换回之前的；用例写 <c>using</c>。不是玩法开关，生产代码不调用。</summary>
        internal static IDisposable OverrideForTests(BoardAttractConfig config)
        {
            var scope = new ConfigScope(s_testConfig);
            s_testConfig = config;
            return scope;
        }

        private sealed class ConfigScope : IDisposable
        {
            private readonly BoardAttractConfig m_previous;

            public ConfigScope(BoardAttractConfig previous) => m_previous = previous;

            public void Dispose() => s_testConfig = m_previous;
        }
    }
}
