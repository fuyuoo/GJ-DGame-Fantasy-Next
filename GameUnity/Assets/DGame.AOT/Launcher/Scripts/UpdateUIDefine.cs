using System;
using System.Text;
using DGame;
using UnityEngine;

namespace Launcher
{
    [Serializable]
    public class TextDefine
    {
        // 本地资源版本号存储Key
        public string Game_Version_Key = "GAME_VERSION";

        // InitPackageProcedure
        public string Init_Package_Error_Tips =
            "请检查StreamingAssets/package/DefaultPackage/PackageManifest_DefaultPackage.version是否存在";
        public string Init_Package_Failed_Tips = "资源初始化失败！";
        public string Init_Package_Failed_Try_Again_Tips = "资源初始化失败！点击确认重试 \n \n <color=#FF0000>原因: {0}</color>";
        public string Init_Package_Retry_Tips = "重新初始化资源中...";

        // InitResourceProcedure
        public string Init_Resource_Tips = "初始化资源中...";
        public string Init_Resource_Update_Manifest_Tips = "更新清单文件...";
        public string Init_Resource_Error_Try_Again_Tips = "获取远程版本失败！点击确认重试\n <color=#FF0000>原因: {0}</color>";
        public string Init_Resource_Error_Try_Again_WebGL_Tips = "初始化资源失败！点击确认重试\n <color=#FF0000>原因: {0}</color>";
        public string Init_Resource_Network_Error_Try_Again_WebGL_Tips = "当前网络不可用，请检查本地网络设置后点击确认进行重试";
        public string Init_Resource_No_Find_Local_Record_Tips = "没有找到本地版本记录，需要更新资源！";
        public string Init_Resource_Have_Notice_No_Force_Update_Tips = "检测到可选资源更新，推荐完成更新提升游戏体验";
        public string Init_Resource_Have_Notice_No_Force_Update_Suggestion_Tips = "更新失败，检测到可选资源更新，推荐完成更新提升游戏体验！ \n \n 确定再试一次，取消进入游戏";

        // PreloadProcedure
        public string Preload_Loading_Tips = "正在载入...{0}%";
        public string Preload_Loading_Success_Tips = "载入完成";

        // CreateDownloaderProcedure
        public string Create_Downloader_Begin_Tips = "检查新版本...";
        public string Create_Downloader_Total_Download_files_Tips = "发现新版本 {0}：{1} 个文件，共 {2:F1}MB\n下载校验完成后，下次启动生效\n\n确定下载，取消继续使用本机版本";

        // DownloadFileProcedure
        public string Download_File_Begin_Tips = "开始下载更新文件...";
        public string Download_File_Error_Tips = "新版本未准备好（{0}）：{1}\n已校验的文件会保留\n\n确定重试，取消继续使用本机版本";
        public string Download_File_Update_Line1_Tips = "正在更新，已更新 {0}/{1} ({2:F2}%)";
        public string Download_File_Update_Line2_Tips = "已更新大小 {0}MB/{1}MB";
        public string Download_File_Update_Line3_Tips = "当前网速 {0}/s，剩余时间 {1}";

        // DownloadOverProcedure
        public string Download_Over_Tips = "新版本已就绪，下次启动生效";

        // 整版补丁（#297）：入口检查失败、继续使用本机版本、失败阶段名（顺序同 DGame.Patch.PatchStage，以 | 分隔）
        public string Patch_Check_Failed_Tips = "暂时无法确认新版本（{0}）：{1}\n\n确定重试，取消继续使用本机版本";
        public string Patch_Continue_Local_Tips = "继续使用本机版本 {0}";
        public string Patch_Stage_Names = "发布入口|版本清单|安装包|存储空间|下载|文件校验|写入|登记";

        // ClearCacheProcedure
        public string Clear_Cache_Begin_Tips = "清理未使用的缓存文件...";
        public string Clear_Cache_Over_Tips = "清理完成 即将进入游戏...";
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

            // 本地资源版本号存储Key
            Game_Version_Key = textDefine.Game_Version_Key;

            // InitPackageProcedure
            Init_Package_Error_Tips = textDefine.Init_Package_Error_Tips;
            Init_Package_Failed_Tips = textDefine.Init_Package_Failed_Tips;
            Init_Package_Failed_Try_Again_Tips = textDefine.Init_Package_Failed_Try_Again_Tips;
            Init_Package_Retry_Tips = textDefine.Init_Package_Retry_Tips;

            // InitResourceProcedure
            Init_Resource_Tips = textDefine.Init_Resource_Tips;
            Init_Resource_Update_Manifest_Tips = textDefine.Init_Resource_Update_Manifest_Tips;
            Init_Resource_Error_Try_Again_Tips = textDefine.Init_Resource_Error_Try_Again_Tips;
            Init_Resource_Error_Try_Again_WebGL_Tips = textDefine.Init_Resource_Error_Try_Again_WebGL_Tips;
            Init_Resource_Network_Error_Try_Again_WebGL_Tips =
                textDefine.Init_Resource_Network_Error_Try_Again_WebGL_Tips;
            Init_Resource_No_Find_Local_Record_Tips = textDefine.Init_Resource_No_Find_Local_Record_Tips;
            Init_Resource_Have_Notice_No_Force_Update_Tips = textDefine.Init_Resource_Have_Notice_No_Force_Update_Tips;
            Init_Resource_Have_Notice_No_Force_Update_Suggestion_Tips =
                textDefine.Init_Resource_Have_Notice_No_Force_Update_Suggestion_Tips;

            // PreloadProcedure
            Preload_Loading_Tips = textDefine.Preload_Loading_Tips;
            Preload_Loading_Success_Tips = textDefine.Preload_Loading_Success_Tips;

            // CreateDownloaderProcedure
            Create_Downloader_Begin_Tips = textDefine.Create_Downloader_Begin_Tips;
            Create_Downloader_Total_Download_files_Tips = textDefine.Create_Downloader_Total_Download_files_Tips;

            // DownloadFileProcedure
            Download_File_Begin_Tips = textDefine.Download_File_Begin_Tips;
            Download_File_Error_Tips = textDefine.Download_File_Error_Tips;
            Download_File_Update_Line1_Tips = textDefine.Download_File_Update_Line1_Tips;
            Download_File_Update_Line2_Tips = textDefine.Download_File_Update_Line2_Tips;
            Download_File_Update_Line3_Tips = textDefine.Download_File_Update_Line3_Tips;

            // DownloadOverProcedure
            Download_Over_Tips = textDefine.Download_Over_Tips;

            // 整版补丁
            Patch_Check_Failed_Tips = textDefine.Patch_Check_Failed_Tips;
            Patch_Continue_Local_Tips = textDefine.Patch_Continue_Local_Tips;
            Patch_Stage_Names = textDefine.Patch_Stage_Names;

            // ClearCacheProcedure
            Clear_Cache_Begin_Tips = textDefine.Clear_Cache_Begin_Tips;
            Clear_Cache_Over_Tips = textDefine.Clear_Cache_Over_Tips;
        }

#if UNITY_EDITOR

        [UnityEditor.MenuItem("DGame Tools/Settings/Save Update UI Define Config")]
        public static void Save()
        {
            string dirPath = Application.dataPath + "/Resources/Config/";
            string filePath = dirPath + "UpdateUIDefine.json";

            if (!System.IO.Directory.Exists(dirPath))
            {
                System.IO.Directory.CreateDirectory(dirPath);
            }

            if (System.IO.File.Exists(filePath))
            {
                Debug.LogWarning($"配置文件已经存在: {filePath}");
                return;
            }
            var jsonStr = JsonUtility.ToJson(Instance, true);
            System.IO.File.WriteAllText(filePath, jsonStr, Encoding.UTF8);
            UnityEditor.AssetDatabase.Refresh();
            Debug.Log($"配置文件已生成: {filePath}");
        }

#endif
    }
}