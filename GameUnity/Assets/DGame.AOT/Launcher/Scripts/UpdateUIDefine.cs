using System;
using System.Text;
using DGame;
using UnityEngine;

namespace Launcher
{
    /// <summary>一条启动文本的中英两列。</summary>
    [Serializable]
    public class LauncherText
    {
        public string CN;
        public string EN;

        /// <summary>当前语言的文字。</summary>
        public string Text => UpdateUIDefine.Instance.UseChinese ? CN : EN;
    }

    [Serializable]
    public class TextDefine
    {
        // 一闪而过的内部步骤（核对本机版本、清单等）
        public LauncherText Preparing_Tips = new LauncherText { CN = "正在准备…", EN = "Getting ready…" };

        // PreloadProcedure
        public LauncherText Preload_Loading_Tips = new LauncherText { CN = "正在载入 {0}%", EN = "Loading {0}%" };

        // CreateDownloaderProcedure
        public LauncherText Create_Downloader_Begin_Tips = new LauncherText { CN = "正在检查新版本…", EN = "Checking for updates…" };
        public LauncherText Update_Available_Tips = new LauncherText
        {
            CN = "发现新版本，需要下载 {0:F1} MB\n下载好后，下次启动生效",
            EN = "New version available ({0:F1} MB)\nIt takes effect next launch",
        };
        public LauncherText Patch_Entry_Unreachable_Tips = new LauncherText
        {
            CN = "暂时连不上更新服务器，先进入游戏",
            EN = "Can't reach the update server. Starting the game…",
        };
        public LauncherText Patch_Host_Outdated_Tips = new LauncherText
        {
            CN = "这个安装包收不到新版本了\n请安装最新的安装包",
            EN = "This app can't get new updates\nPlease install the latest version",
        };

        // DownloadFileProcedure、DownloadOverProcedure
        public LauncherText Download_File_Progress_Tips = new LauncherText
        {
            CN = "正在下载 {0:F1} / {1:F1} MB，约剩 {2}",
            EN = "Downloading {0:F1} / {1:F1} MB, about {2} left",
        };
        public LauncherText Download_Over_Tips = new LauncherText
        {
            CN = "新版本已下载好，下次启动生效",
            EN = "Update downloaded. It takes effect next launch.",
        };

        // 新版本没准备好（ProcedureBase.ShowUpdateFailure 按原因选用）
        public LauncherText Update_Disconnected_Tips = new LauncherText
        {
            CN = "网络断开，下载没有完成\n已下载的部分会保留",
            EN = "Connection lost before the download finished\nDownloaded files are kept",
        };
        public LauncherText Update_Incomplete_Tips = new LauncherText
        {
            CN = "下载的文件不完整，请重试",
            EN = "Some files didn't download correctly.\nPlease try again.",
        };
        public LauncherText Update_No_Space_Tips = new LauncherText
        {
            CN = "手机空间不足，还需要 {0} MB\n清理后再试",
            EN = "Not enough storage. {0} MB more is needed.\nFree up space and try again.",
        };
        public LauncherText Update_Not_Saved_Tips = new LauncherText
        {
            CN = "更新文件没能保存，请检查手机空间后重试",
            EN = "Couldn't save the update.\nCheck your storage and try again.",
        };

        // 启动：上次试用已退回、本次启动失败（补丁版本、内置版本）、解包前空间太少、内置资源没载入
        public LauncherText Patch_Trial_Recovered_Tips = new LauncherText
        {
            CN = "新版本没能启动，已换回原来的版本",
            EN = "The update couldn't start. Your previous version is back.",
        };
        public LauncherText Patch_Boot_Failed_Tips = new LauncherText
        {
            CN = "游戏没能启动\n重新打开会自动换回可用的版本",
            EN = "The game couldn't start\nReopen it to use a working version",
        };
        public LauncherText Builtin_Boot_Failed_Tips = new LauncherText
        {
            CN = "游戏没能启动，请重新打开再试",
            EN = "The game couldn't start.\nPlease reopen it and try again.",
        };
        public LauncherText Boot_Low_Storage_Tips = new LauncherText
        {
            CN = "手机空间不足，可能进不了游戏\n请留出至少 {0} MB",
            EN = "Storage is almost full and the game may not start\nPlease free up at least {0} MB",
        };
        public LauncherText Load_Failed_Tips = new LauncherText
        {
            CN = "游戏资源没能载入，请重试",
            EN = "Couldn't load game files. Please try again.",
        };

        // 启动画面按钮（LoadTipsUI、LoadUpdateUI）
        public LauncherText Dialog_Download_Text = new LauncherText { CN = "下载", EN = "Download" };
        public LauncherText Dialog_Retry_Text = new LauncherText { CN = "重试", EN = "Retry" };
        public LauncherText Dialog_Play_Now_Text = new LauncherText { CN = "先进游戏", EN = "Play now" };
        public LauncherText Dialog_Got_It_Text = new LauncherText { CN = "知道了", EN = "OK" };
        public LauncherText Dialog_Continue_Text = new LauncherText { CN = "继续", EN = "Continue" };
        public LauncherText Dialog_Quit_Text = new LauncherText { CN = "退出", EN = "Quit" };
    }

    [Serializable]
    public class UpdateUIDefine : TextDefine
    {
        // 与热更层 GameProto.LocalAreaType 的值一致；启动层不能引用热更程序集，由 StartupTextFollowsTheGameLanguage 核对
        private const int SAVED_CN = 0;
        private const int SAVED_GAT = 2;

        private static UpdateUIDefine m_instance;
        public static UpdateUIDefine Instance => m_instance != null ? m_instance : m_instance = new UpdateUIDefine();

        /// <summary>启动文本用中文还是英文。</summary>
        public bool UseChinese { get; internal set; }

        public void InitConfigData(TextAsset config)
        {
            if (config == null)
            {
                DLogger.Warning("没有找到相关的热更文本配置文件，将使用默认的");
                return;
            }
            JsonUtility.FromJsonOverwrite(config.text, this);
        }

        /// <summary>
        /// 选启动文本的语言：先用游戏保存的（GameStart.InitLanguageSettings 写入的 <see cref="Constant.Settings.LANGUAGE"/>），
        /// 没有就看系统语言。简体、繁体用中文，其余用英文。
        /// </summary>
        public void InitLanguage(SystemLanguage systemLanguage)
        {
            if (Utility.PlayerPrefsUtil.HasSetting(Constant.Settings.LANGUAGE))
            {
                int saved = Utility.PlayerPrefsUtil.GetInt(Constant.Settings.LANGUAGE);
                UseChinese = saved == SAVED_CN || saved == SAVED_GAT;
                return;
            }
            UseChinese = systemLanguage == SystemLanguage.Chinese || systemLanguage == SystemLanguage.ChineseSimplified ||
                         systemLanguage == SystemLanguage.ChineseTraditional;
        }

#if UNITY_EDITOR

        /// <summary>随包启动文本由代码默认值生成：改了 TextDefine 的字段或文案后重新生成，覆盖旧文件。</summary>
        [UnityEditor.MenuItem("DGame Tools/Settings/Save Update UI Define Config")]
        public static void Save()
        {
            string dirPath = Application.dataPath + "/Resources/Config/";
            string filePath = dirPath + "UpdateUIDefine.json";

            if (!System.IO.Directory.Exists(dirPath))
            {
                System.IO.Directory.CreateDirectory(dirPath);
            }

            var jsonStr = JsonUtility.ToJson(new TextDefine(), true);
            System.IO.File.WriteAllText(filePath, jsonStr, Encoding.UTF8);
            UnityEditor.AssetDatabase.Refresh();
            Debug.Log($"配置文件已生成: {filePath}");
        }

#endif
    }
}
