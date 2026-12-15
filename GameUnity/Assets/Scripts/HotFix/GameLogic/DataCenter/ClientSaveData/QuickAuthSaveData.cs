namespace GameLogic
{
    /// <summary>登录表单记住的账号名。口令和授权只在本次登录的内存里（见 <see cref="LoginNetMgr"/>、<see cref="LoginDataMgr.Token"/>），不进本地档。</summary>
    [ClientSaveData("QuickAuthSaveData")]
    public sealed class QuickAuthSaveData : BaseClientSaveData
    {
        public string Uid;

        // 版本 2 起不再保存口令和授权：旧档读入时按新结构重写一次，丢掉旧字段。
        protected override int CurrentSaveDataVersion => 2;

        /// <summary>
        /// 获取系统保存数据实例
        /// </summary>
        public static QuickAuthSaveData Get => BaseClientSaveData.Get<QuickAuthSaveData>();
    }
}
