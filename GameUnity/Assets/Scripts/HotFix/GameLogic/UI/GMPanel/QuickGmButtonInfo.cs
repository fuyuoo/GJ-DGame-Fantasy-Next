using System;
using GameProto;

namespace GameLogic
{
    public class CacheGm
    {
        public GmConfig CacheCfg = new GmConfig();
        public int BatchNum;
    }

    public class QuickGmButtonInfo
    {
        public string GmName;
        public string GmText;
        public Action<string, GmConfig> GmCfgAction;
        public GmConfig GmCfg;

        public QuickGmButtonInfo(string gmName, string gmText, Action<string, GmConfig> gmCfgAction, GmConfig gmCfg = null)
        {
            GmName = gmName;
            GmText = gmText;
            GmCfgAction = gmCfgAction;
            GmCfg = gmCfg;
        }

        public void Execute()
        {
            GmCfgAction?.Invoke(GmName, GmCfg);
        }
    }
}