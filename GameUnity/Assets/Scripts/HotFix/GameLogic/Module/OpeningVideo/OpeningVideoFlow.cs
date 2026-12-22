namespace GameLogic
{
    /// <summary>开场视频的结束原因。</summary>
    public enum OpeningVideoEnd
    {
        /// <summary>播到片尾。</summary>
        Completed,

        /// <summary>玩家点了“跳过”。</summary>
        Skipped,

        /// <summary>资源缺失、准备超时、解码报错等。</summary>
        Failed,

        /// <summary>顶号、同步失败、回登录页等外部原因让窗口随棋盘一起关闭。</summary>
        Interrupted,
    }

    /// <summary>
    /// 开场视频的流程规则：该不该播、“跳过”何时出现、结束时要不要写“已播放”标记。
    /// 不依赖 Unity，GameClientTests 编译同一份文件，所以这里只用基础类库。
    /// 一次播放对应一个实例；窗口负责喂入已播放时长和结束原因，并按返回值写存档。
    /// </summary>
    public sealed class OpeningVideoFlow
    {
        /// <summary>本机还没播过才播。</summary>
        public static bool ShouldPlay(int playedFlag) => playedFlag == 0;

        /// <summary>已播放时长（毫秒）不小于配置的延迟时显示“跳过”。</summary>
        public static bool SkipVisible(long playedMilliseconds, int skipDelayMilliseconds)
            => playedMilliseconds >= skipDelayMilliseconds;

        /// <summary>已经收到过结束。</summary>
        public bool Ended { get; private set; }

        /// <summary>
        /// 收到结束。只有第一次结束有效；播完、跳过、失败要求写“已播放”标记（返回 true），
        /// 被打断只关闭、不写，下次进入再播。重复结束一律返回 false。
        /// </summary>
        public bool End(OpeningVideoEnd reason)
        {
            if (Ended)
                return false;
            Ended = true;
            return reason != OpeningVideoEnd.Interrupted;
        }
    }
}
