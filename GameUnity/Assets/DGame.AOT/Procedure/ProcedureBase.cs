using System;
using Cysharp.Threading.Tasks;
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
        internal static string StageName(PatchStage stage)
        {
            string[] names = UpdateUIDefine.Instance.Patch_Stage_Names.Split('|');
            int index = (int)stage;
            return index < names.Length ? names[index] : stage.ToString();
        }

        /// <summary>失败提示的详情最多显示这么多字，全文在日志里；保证对话框最后一行的操作提示放得下。</summary>
        public const int FAILURE_DETAIL_LIMIT = 120;

        /// <summary>整版补丁失败提示：按模板填入阶段名与详情（超长截断）。</summary>
        internal static string FailureTips(string template, PatchStage stage, string detail)
        {
            if (detail != null && detail.Length > FAILURE_DETAIL_LIMIT)
            {
                detail = detail.Substring(0, FAILURE_DETAIL_LIMIT - 1) + "…";
            }
            return Utility.StringUtil.Format(template, StageName(stage), detail);
        }

        /// <summary>一闪而过会看不清的提示（新版本已就绪、已退回本机版本、连不上更新服务器）至少停留这么多秒，停够自动继续，不需要点击。</summary>
        public const float NOTICE_SECONDS = 2f;

        /// <summary>等到 <paramref name="shownAt"/> 起显示的提示停够 <see cref="NOTICE_SECONDS"/>。</summary>
        protected static async UniTask HoldNotice(double shownAt, Func<double> clock, Func<UniTask> nextFrame)
        {
            while (clock() - shownAt < NOTICE_SECONDS)
            {
                await nextFrame();
            }
        }

        /// <summary>放弃本次候选准备，用本次启动选中的完整版本继续（已校验的候选文件保留，下次续传）。</summary>
        protected void ContinueWithLocalVersion()
        {
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Preparing_Tips);
            SwitchState<PreloadProcedure>();
        }
    }
}
