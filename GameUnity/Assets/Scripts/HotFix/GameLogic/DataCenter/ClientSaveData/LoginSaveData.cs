namespace GameLogic
{
    [ClientSaveData("LoginSaveData")]
    public sealed class LoginSaveData : BaseClientSaveData
    {
        public int IsFirstOpenUserPrivacy = 1;
        public int SetAgreeUserPrivacy;

        /// <summary>本机已播放开场视频（全局，不分账号）；播完、跳过、失败都记 1，被打断不记。</summary>
        public int OpeningVideoPlayed;

        /// <summary>
        /// 获取系统保存数据实例
        /// </summary>
        public static LoginSaveData Get => BaseClientSaveData.Get<LoginSaveData>();
    }
}