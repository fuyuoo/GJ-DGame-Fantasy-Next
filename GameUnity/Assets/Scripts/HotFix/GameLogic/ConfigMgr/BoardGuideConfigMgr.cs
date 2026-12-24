using System;
using GameProto;

namespace GameLogic
{
    /// <summary>棋盘引导的客户端参数；缺值、越界和无效棋子由源表的 Luban 校验在导表时拒绝，这里不兜底。</summary>
    public class BoardGuideConfigMgr : Singleton<BoardGuideConfigMgr>
    {
        private static readonly ConfigTestOverride<BoardGuideConfig> s_override = new();

        public BoardGuideConfig Config => s_override.Value ?? TbBoardGuideConfig.Instance.Data;

        /// <summary>受控测试换一行引导配置，作用域释放时换回之前的。</summary>
        internal static IDisposable OverrideForTests(BoardGuideConfig config) => s_override.Begin(config);
    }
}
