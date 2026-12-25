using System;
using GameProto;

namespace GameLogic
{
    /// <summary>升级派对的表现时长；缺值和越界由源表的 Luban 校验在导表时拒绝，这里不兜底。</summary>
    public class MergePartyShowConfigMgr : Singleton<MergePartyShowConfigMgr>
    {
        private static readonly ConfigTestOverride<MergePartyShowConfig> s_override = new();

        public MergePartyShowConfig Config => s_override.Value ?? TbMergePartyShowConfig.Instance.Data;

        /// <summary>受控测试换一行时长，作用域释放时换回之前的。</summary>
        internal static IDisposable OverrideForTests(MergePartyShowConfig config) => s_override.Begin(config);
    }
}
