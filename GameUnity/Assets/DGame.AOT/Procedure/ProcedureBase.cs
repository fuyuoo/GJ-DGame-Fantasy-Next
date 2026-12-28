using System;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using Launcher;
using UnityEngine;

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

        /// <summary>失败编号的阶段字母，顺序同 <see cref="PatchStage"/>；对照表在 dgame-dev 的 hotpatch-workflow.md。</summary>
        private const string STAGE_CODES = "EMHSDVWRIALPCG";

        /// <summary>给玩家反馈用的失败编号：阶段字母加原因，如 D-01。</summary>
        internal static string FailureCode(PatchStage stage, PatchReason reason) => $"{STAGE_CODES[(int)stage]}-{(int)reason:00}";

        /// <summary>失败框正文：该怎么做，最后一行是小号浅色的编号；详情只写日志。</summary>
        internal static string FailureTips(string text, PatchStage stage, PatchReason reason) => $"{text}\n<size=20><color=#A39FC9>{FailureCode(stage, reason)}</color></size>";

        /// <summary>新版本没准备好：按原因说明该怎么做。重试会先重读入口，还是同一个版本就直接接着下；也可以先用本机版本进游戏。</summary>
        /// <param name="shortBytes">空间不足时还差多少字节。</param>
        protected void ShowUpdateFailure(PatchStage stage, PatchReason reason, string detail, long shortBytes = 0)
        {
            DLogger.Warning($"======== 新版本没准备好 {FailureCode(stage, reason)} {stage}：{detail} ========");
            var texts = UpdateUIDefine.Instance;
            string text = reason switch
            {
                PatchReason.Network => texts.Update_Disconnected_Tips.Text,
                PatchReason.Space => Utility.StringUtil.Format(texts.Update_No_Space_Tips.Text, (shortBytes + 1048575) / 1048576),
                PatchReason.Write => texts.Update_Not_Saved_Tips.Text,
                _ => texts.Update_Incomplete_Tips.Text,
            };
            LauncherMgr.ShowMessageBox(FailureTips(text, stage, reason), texts.Dialog_Retry_Text.Text, SwitchState<CreateDownloaderProcedure>,
                texts.Dialog_Play_Now_Text.Text, ContinueWithLocalVersion);
        }

        /// <summary>资源包没载入：补丁版本按启动失败处理，否则可重试或退出。</summary>
        internal static void ShowLoadFailure(PatchBoot boot, string detail, Action retry)
        {
            if (BootGuard.TryFailPatch(boot, PatchStage.Verify, detail))
            {
                return;
            }
            DLogger.Error($"======== 内置资源没有载入 {FailureCode(PatchStage.Verify, PatchReason.Load)}：{detail} ========");
            var texts = UpdateUIDefine.Instance;
            LauncherMgr.ShowMessageBox(FailureTips(texts.Load_Failed_Tips.Text, PatchStage.Verify, PatchReason.Load),
                texts.Dialog_Retry_Text.Text, retry, texts.Dialog_Quit_Text.Text, Application.Quit);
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
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Preparing_Tips.Text);
            SwitchState<PreloadProcedure>();
        }
    }
}
