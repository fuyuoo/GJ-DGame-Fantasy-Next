using DGame;
using DGame.Patch;
using Launcher;

namespace Procedure
{
    public abstract class ProcedureBase : DGame.ProcedureBase
    {
        public abstract bool UseNativeDialog { get; }

        protected readonly IResourceModule m_resourceModule = ModuleSystem.GetModule<IResourceModule>();

        protected void SetRemoteServerURL(string resDownloadPath, string fallbackResDownloadPath)
            => m_resourceModule?.SetRemoteServerURL(resDownloadPath, fallbackResDownloadPath);

        protected void SetPlayMode(YooAsset.EPlayMode playMode) => m_resourceModule.PlayMode = playMode;

        protected void SetDefaultPackageName(string packageName) => m_resourceModule.DefaultPackageName = packageName;

        /// <summary>整版补丁失败阶段的提示名，取随包启动文本。</summary>
        protected static string StageName(PatchStage stage)
        {
            string[] names = UpdateUIDefine.Instance.Patch_Stage_Names.Split('|');
            int index = (int)stage;
            return index < names.Length ? names[index] : stage.ToString();
        }

        /// <summary>放弃本次候选准备，用本次启动选中的完整版本继续（已校验的候选文件保留，下次续传）。</summary>
        protected void ContinueWithLocalVersion()
        {
            // 继续使用本机版本 {0}
            LauncherMgr.ShowUI<LoadUpdateUI>(Utility.StringUtil.Format(UpdateUIDefine.Instance.Patch_Continue_Local_Tips, m_resourceModule.GetPackageVersion()));
            SwitchState<PreloadProcedure>();
        }
    }
}
