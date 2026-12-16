using Fantasy;

namespace GameLogic
{
    /// <summary>客户端按服务器目标得出的版本处置。</summary>
    public enum EMergeVersionVerdict
    {
        /// <summary>目标缺失、不完整或与实际装载版本对不上：暂停，提示稍后重试，不猜目标。</summary>
        Unknown,
        Continue,
        UpdateRelogin,
        UpgradeHost,
        /// <summary>保留确认账本，提示重连后再协商。</summary>
        Reconnect
    }

    /// <summary>
    /// 二合版本协商的客户端一侧（spec #291）：开局报告实际装载的版本，按服务器目标决定能否操作。
    /// 只依赖协议生成类型；MergeAuthority 与 InviteDeploy 链接同一份，用真实 KCP 回包核对。
    /// </summary>
    public static class MergeVersionCheck
    {
        /// <summary>二合外网协议版本。Outer 二合消息不兼容改动时与服务端 MergeVersionPolicy.ProtocolVersion 一起加一。</summary>
        public const int ProtocolVersion = 1;

        /// <summary>
        /// 响应里的目标与处置。继续只认目标玩法版本等于本机实际装载的版本；
        /// 换安装包要带最低宿主版本；其余缺字段或未知处置都按 Unknown。
        /// </summary>
        /// <param name="requireRelease">
        /// 本机按补丁入口选定了启动版本（真机整版补丁包）时为 true：服务器必须给出目标发布号和正整数代次，
        /// 缺任一项都按目标未知暂停，不把缺省读成放行（#293）。编辑器资源模式没有发布身份，传 false。
        /// </param>
        public static EMergeVersionVerdict Read(string loadedPlayVersion, CSMergeVersionTarget target, bool requireRelease)
        {
            if (target == null || string.IsNullOrEmpty(target.PlayVersion) ||
                (requireRelease && (string.IsNullOrEmpty(target.ReleaseId) || target.Generation <= 0)))
                return EMergeVersionVerdict.Unknown;

            return target.Action switch
            {
                MergeVersionAction.Continue when target.PlayVersion == loadedPlayVersion => EMergeVersionVerdict.Continue,
                MergeVersionAction.UpdateRelogin => EMergeVersionVerdict.UpdateRelogin,
                MergeVersionAction.UpgradeHost when !string.IsNullOrEmpty(target.MinHostVersion) => EMergeVersionVerdict.UpgradeHost,
                MergeVersionAction.SettleOldBranch or MergeVersionAction.Reconnect => EMergeVersionVerdict.Reconnect,
                _ => EMergeVersionVerdict.Unknown
            };
        }
    }

    /// <summary>
    /// 切换通知的去重：每条连接对同一代次只消费一次，重连后同一代次再消费一次；更低的代次迟到时忽略，不回退。
    /// </summary>
    public sealed class MergeSwitchTracker
    {
        private int m_consumedConnection = -1;

        /// <summary>已消费的最高代次；没有时为 0。</summary>
        public long Generation { get; private set; }

        /// <param name="connection">当前连接的序号，每次重新进入 Gate 递增。</param>
        /// <returns>这条通知应当消费（发回执）时为 true。</returns>
        public bool Accept(long generation, int connection)
        {
            if (generation <= 0 || generation < Generation ||
                (generation == Generation && connection == m_consumedConnection))
                return false;

            Generation = generation;
            m_consumedConnection = connection;
            return true;
        }
    }
}
