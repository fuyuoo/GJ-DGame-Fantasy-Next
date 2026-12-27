using System;
using System.Text;
using DGame;
using UnityEngine;

namespace Launcher
{
    [Serializable]
    public class TextDefine
    {
        // InitPackageProcedure
        public string Init_Package_Error_Tips =
            "请检查StreamingAssets/package/DefaultPackage/PackageManifest_DefaultPackage.version是否存在";
        public string Init_Package_Failed_Tips = "资源初始化失败！";
        public string Init_Package_Failed_Try_Again_Tips = "资源初始化失败！点击确认重试 \n \n <color=#FF0000>原因: {0}</color>";
        public string Init_Package_Retry_Tips = "重新初始化资源中...";

        // InitResourceProcedure
        public string Init_Resource_Tips = "初始化资源中...";
        public string Init_Resource_Update_Manifest_Tips = "更新清单文件...";
        public string Init_Resource_Error_Try_Again_WebGL_Tips = "初始化资源失败！点击确认重试\n <color=#FF0000>原因: {0}</color>";

        // PreloadProcedure
        public string Preload_Loading_Tips = "正在载入...{0}%";
        public string Preload_Loading_Success_Tips = "载入完成";

        // CreateDownloaderProcedure
        public string Create_Downloader_Begin_Tips = "检查新版本...";
        public string Create_Downloader_Total_Download_files_Tips = "发现新版本，需要下载 {0:F1} MB\n下载好后，下次启动生效";

        // DownloadFileProcedure
        public string Download_File_Error_Tips = "新版本未准备好（{0}）：{1}\n已下载的部分会保留";
        public string Download_File_Progress_Tips = "正在下载 {0:F1} / {1:F1} MB，约剩 {2}";

        // DownloadOverProcedure
        public string Download_Over_Tips = "新版本已下载好，下次启动生效";

        // 一闪而过的内部步骤
        public string Preparing_Tips = "正在准备…";

        // 整版补丁（#297）：入口检查失败、失败阶段名（顺序同 DGame.Patch.PatchStage，以 | 分隔）
        public string Patch_Check_Failed_Tips = "暂时无法确认新版本（{0}）：{1}\n\n确定重试，取消继续使用本机版本";
        public string Patch_Stage_Names = "发布入口|版本清单|安装包|存储空间|下载|文件校验|写入|登记|上次启动中断|AOT 元数据|热更程序集|预载资源|配置|进入登录页";

        // 冷启动试用（#298）：复核候选、上次试用未完成已退回、本次启动失败须重开
        public string Patch_Trial_Check_Tips = "核对新版本...";
        public string Patch_Trial_Recovered_Tips = "新版本 {0} 上次没能启动，已退回本机版本";
        public string Patch_Boot_Failed_Tips = "启动失败（{0}）：{1}\n下次启动将退回上一个可用版本\n\n请重新打开游戏";

        // 启动等待与空间（#725）：读不到入口、安装包过旧、解包前空间太少
        public string Patch_Entry_Unreachable_Tips = "暂时连不上更新服务器，先进入游戏";
        public string Patch_Host_Outdated_Tips = "这个安装包收不到新版本了\n请安装最新的安装包";
        public string Boot_Low_Storage_Tips = "手机空间不足，可能进不了游戏\n请留出至少 {0} MB";

        // 启动画面按钮（LoadTipsUI、LoadUpdateUI）
        public string Dialog_Confirm_Text = "确定";
        public string Dialog_Cancel_Text = "取消";
        public string Dialog_Update_Text = "更新";
        public string Dialog_Download_Text = "下载";
        public string Dialog_Retry_Text = "重试";
        public string Dialog_Play_Now_Text = "先进游戏";
        public string Dialog_Got_It_Text = "知道了";
        public string Dialog_Continue_Text = "继续";
    }

    public class UpdateUIDefine : TextDefine
    {
        private static UpdateUIDefine m_instance;
        public static UpdateUIDefine Instance => m_instance != null ? m_instance : m_instance = new UpdateUIDefine();

        public void InitConfigData(TextAsset config)
        {
            if (config == null)
            {
                DLogger.Warning("没有找到相关的热更文本配置文件，将使用默认的");
                return;
            }

            TextDefine textDefine = JsonUtility.FromJson<TextDefine>(config.text);

            if (textDefine == null)
            {
                DLogger.Warning("加载的配置文件无法转换成热更文本配置数据，将使用默认的");
                return;
            }

            // InitPackageProcedure
            Init_Package_Error_Tips = textDefine.Init_Package_Error_Tips;
            Init_Package_Failed_Tips = textDefine.Init_Package_Failed_Tips;
            Init_Package_Failed_Try_Again_Tips = textDefine.Init_Package_Failed_Try_Again_Tips;
            Init_Package_Retry_Tips = textDefine.Init_Package_Retry_Tips;

            // InitResourceProcedure
            Init_Resource_Tips = textDefine.Init_Resource_Tips;
            Init_Resource_Update_Manifest_Tips = textDefine.Init_Resource_Update_Manifest_Tips;
            Init_Resource_Error_Try_Again_WebGL_Tips = textDefine.Init_Resource_Error_Try_Again_WebGL_Tips;

            // PreloadProcedure
            Preload_Loading_Tips = textDefine.Preload_Loading_Tips;
            Preload_Loading_Success_Tips = textDefine.Preload_Loading_Success_Tips;

            // CreateDownloaderProcedure
            Create_Downloader_Begin_Tips = textDefine.Create_Downloader_Begin_Tips;
            Create_Downloader_Total_Download_files_Tips = textDefine.Create_Downloader_Total_Download_files_Tips;

            // DownloadFileProcedure
            Download_File_Error_Tips = textDefine.Download_File_Error_Tips;
            Download_File_Progress_Tips = textDefine.Download_File_Progress_Tips;

            // DownloadOverProcedure
            Download_Over_Tips = textDefine.Download_Over_Tips;

            // 一闪而过的内部步骤
            Preparing_Tips = textDefine.Preparing_Tips;

            // 整版补丁
            Patch_Check_Failed_Tips = textDefine.Patch_Check_Failed_Tips;
            Patch_Stage_Names = textDefine.Patch_Stage_Names;
            Patch_Trial_Check_Tips = textDefine.Patch_Trial_Check_Tips;
            Patch_Trial_Recovered_Tips = textDefine.Patch_Trial_Recovered_Tips;
            Patch_Boot_Failed_Tips = textDefine.Patch_Boot_Failed_Tips;

            // 启动等待与空间
            Patch_Entry_Unreachable_Tips = textDefine.Patch_Entry_Unreachable_Tips;
            Patch_Host_Outdated_Tips = textDefine.Patch_Host_Outdated_Tips;
            Boot_Low_Storage_Tips = textDefine.Boot_Low_Storage_Tips;

            // 启动画面按钮
            Dialog_Confirm_Text = textDefine.Dialog_Confirm_Text;
            Dialog_Cancel_Text = textDefine.Dialog_Cancel_Text;
            Dialog_Update_Text = textDefine.Dialog_Update_Text;
            Dialog_Download_Text = textDefine.Dialog_Download_Text;
            Dialog_Retry_Text = textDefine.Dialog_Retry_Text;
            Dialog_Play_Now_Text = textDefine.Dialog_Play_Now_Text;
            Dialog_Got_It_Text = textDefine.Dialog_Got_It_Text;
            Dialog_Continue_Text = textDefine.Dialog_Continue_Text;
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