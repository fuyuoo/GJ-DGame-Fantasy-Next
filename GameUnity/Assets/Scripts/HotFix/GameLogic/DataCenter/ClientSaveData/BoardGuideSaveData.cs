using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>棋盘引导存在本机的内容：GM 开关，和各账号做过的事（键由 <see cref="MergeGuideRecords"/> 按归属给出）。</summary>
    [ClientSaveData("BoardGuideSaveData")]
    internal sealed class BoardGuideSaveData : BaseClientSaveData, IMergeGuideStorage
    {
        /// <summary>显示棋盘引导，默认开；全局，不分账号，只在 GM 面板里切换。</summary>
        public bool GuideOn = true;

        /// <summary>引导记录，没有存过的键不在里面。</summary>
        public Dictionary<string, int> Records = new();

        /// <summary>
        /// 获取系统保存数据实例
        /// </summary>
        public static BoardGuideSaveData Get => BaseClientSaveData.Get<BoardGuideSaveData>();

        int IMergeGuideStorage.Load(string key) => Records.TryGetValue(key, out int value) ? value : 0;

        void IMergeGuideStorage.Save(string key, int value)
        {
            Records[key] = value;
            Save();
        }

        void IMergeGuideStorage.Delete(string key)
        {
            if (Records.Remove(key))
                Save();
        }
    }
}
