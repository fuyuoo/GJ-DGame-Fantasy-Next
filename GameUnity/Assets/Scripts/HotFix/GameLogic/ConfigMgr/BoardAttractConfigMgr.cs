using System;
using GameProto;

namespace GameLogic
{
    /// <summary>棋盘合成吸引的客户端参数；缺值和越界由源表的 Luban 校验在导表时拒绝，这里不兜底。</summary>
    public class BoardAttractConfigMgr : Singleton<BoardAttractConfigMgr>
    {
        private static readonly ConfigTestOverride<BoardAttractConfig> s_override = new();

        public BoardAttractConfig Config => s_override.Value ?? TbBoardAttractConfig.Instance.Data;

        /// <summary>受控测试换一行吸引配置，作用域释放时换回之前的。</summary>
        internal static IDisposable OverrideForTests(BoardAttractConfig config) => s_override.Begin(config);
    }
}
