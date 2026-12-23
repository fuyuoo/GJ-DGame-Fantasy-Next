namespace GameLogic
{
    /// <summary>
    /// 整版热更、版本协商与回退的界面文本（界面文本表 51000430–51000459，spec #291）。
    /// 只在热更层、文本表初始化后使用；业务 DLL 加载前的启动层用随包的 UpdateUIDefine，不读这里。
    /// </summary>
    public static class PatchTexts
    {
        /// <summary>目标未知或响应不完整：暂停新开局，提示重试。</summary>
        public const int VERSION_UNKNOWN = 51000430;
        /// <summary>旧分支有未结清操作，保留并提示重连。参数：待确认数。</summary>
        public const int RECONNECT_KEPT = 51000431;
        public const int SETTLE_WAITING = 51000432;
        public const int SETTLED_AWAIT_BATCH = 51000433;
        public const int UPDATE_RELOGIN = 51000434;
        public const int UPGRADE_HOST = 51000435;
        public const int DOWNLOAD_FAILED = 51000436;
        public const int VERIFY_FAILED = 51000437;
        public const int REVERTED_PREVIOUS = 51000438;
        public const int REVERTED_BUILT_IN = 51000439;
        public const int GM_SAVE_OTHER_VERSION = 51000440;
        public const int GM_SAVE_UNREADABLE = 51000441;
        public const int GM_SAVE_CONFIRM_SEPARATE = 51000442;
        public const int GM_SAVE_SEPARATE = 51000443;
        public const int SWITCH_CANCELLED = 51000444;
        public const int SWITCH_INVITE_REVOKED = 51000445;
        public const int CANDIDATE_READY = 51000446;
        /// <summary>按权威恢复结清、本机没有积压，等待整批放行（#301）。</summary>
        public const int RECOVERED_AWAIT_BATCH = 51000447;
        /// <summary>棋盘页的恢复提示：未同步的操作已丢弃，要重做。</summary>
        private const int RESTORED_REPLAY = 51000036;

        public static readonly int[] Status =
        {
            VERSION_UNKNOWN, RECONNECT_KEPT, SETTLE_WAITING, SETTLED_AWAIT_BATCH, UPDATE_RELOGIN, UPGRADE_HOST,
            DOWNLOAD_FAILED, VERIFY_FAILED, REVERTED_PREVIOUS, REVERTED_BUILT_IN, GM_SAVE_OTHER_VERSION,
            GM_SAVE_UNREADABLE, GM_SAVE_CONFIRM_SEPARATE, GM_SAVE_SEPARATE, SWITCH_CANCELLED, SWITCH_INVITE_REVOKED,
            CANDIDATE_READY, RECOVERED_AWAIT_BATCH
        };

        /// <summary>内测演练甲版：随冻结包内置，登录页公告按钮一次展开。</summary>
        public static readonly NoticeDrill BuildA = new NoticeDrill("A", 51000450, new[] { 51000451 }, 0, 0);

        /// <summary>内测演练乙版：随补丁投放，同一按钮分步显示。</summary>
        public static readonly NoticeDrill BuildB =
            new NoticeDrill("B", 51000452, new[] { 51000453, 51000454, 51000455 }, 51000456, 51000457);

        /// <summary>
        /// 规则切换让棋盘停下时要显示的文本，一条一行，登录页和棋盘页共用。有操作作废时先说要重做，再说下一步 <paramref name="next"/>；
        /// 本机没有积压、说不准有没有丢，又在等整批放行时，两句合成一句。
        /// </summary>
        public static int[] SwitchLines(IMergeBoardSession session, int next)
        {
            if (!session.SwitchPaused || session.NeedsReplay != true)
                return new[] { next };
            if (next == SETTLED_AWAIT_BATCH && !session.DroppedPending)
                return new[] { RECOVERED_AWAIT_BATCH };
            return new[] { RESTORED_REPLAY, next };
        }
    }

    /// <summary>一组内测演练公告内容。步骤计数和下一步按钮只有分步显示时才有，一次展开时为 0。</summary>
    public sealed class NoticeDrill
    {
        public NoticeDrill(string build, int title, int[] pages, int stepCounter, int next)
        {
            Build = build;
            Title = title;
            Pages = pages;
            StepCounter = stepCounter;
            Next = next;
        }

        public string Build { get; }
        public int Title { get; }
        public int[] Pages { get; }
        /// <summary>参数：当前步、总步数。</summary>
        public int StepCounter { get; }
        public int Next { get; }
    }
}
