namespace GameLogic
{
    /// <summary>
    /// 开场视频的统一入口：联机登录、GM 离线和游客进入三条路径都在显示棋盘之后调用同一个方法，
    /// 本机没播过才在棋盘之上盖一层全屏视频窗口，播完或跳过后直接揭开已经就绪的棋盘（spec #472）。
    /// </summary>
    public static class OpeningVideo
    {
        /// <summary>本机已播放过（登录存档里的全局标记，不分账号）。</summary>
        public static bool Played => !OpeningVideoFlow.ShouldPlay(LoginSaveData.Get.OpeningVideoPlayed);

        /// <summary>若未播放则在当前棋盘之上打开开场视频窗口，返回是否打开了窗口。</summary>
        public static bool PlayIfNeeded()
        {
            if (Played)
                return false;
            GameModule.UIModule.ShowWindow<OpeningVideoUI>();
            return true;
        }
    }
}
