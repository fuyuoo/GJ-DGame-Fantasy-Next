using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using Launcher;

namespace Procedure
{
    /// <summary>
    /// 5 - 读签名入口，决定是否准备整版候选（#297）。读不到或不可信时可重试，也可继续使用本机完整版本。
    /// </summary>
    public sealed class CreateDownloaderProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        private CancellationTokenSource m_cancellation;

        public override void OnEnter()
        {
            DLogger.Info("======== 5-检查整版补丁入口 ========");
            if (!PatchRuntime.Enabled)
            {
                SwitchState<PreloadProcedure>();
                return;
            }
            Begin(PatchRuntime.Boot, PatchRuntime.Preparer);
        }

        /// <summary>
        /// 开始检查入口。本次是试用时直接预载：试用前刚在线复核过入口，再查一次只会拉长“没进登录页就被关掉”的时间，好版本因此被隔离。
        /// </summary>
        internal void Begin(PatchBoot boot, PatchPreparer preparer)
        {
            if (boot is { IsTrial: true })
            {
                SwitchState<PreloadProcedure>();
                return;
            }
            // 检查新版本...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Create_Downloader_Begin_Tips);
            m_cancellation = new CancellationTokenSource();
            Check(preparer, m_cancellation.Token).Forget();
        }

        public override void OnExit()
        {
            m_cancellation?.Cancel();
            m_cancellation?.Dispose();
            m_cancellation = null;
        }

        private async UniTaskVoid Check(PatchPreparer preparer, CancellationToken cancellationToken)
        {
            var check = await preparer.CheckAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            HandleCheck(check);
        }

        /// <summary>按检查结果提示或转到下一个流程；要下载时把检查结果放进流程共享数据，由 <see cref="DownloadFileProcedure"/> 取用。</summary>
        internal void HandleCheck(PatchCheck check)
        {
            switch (check.Kind)
            {
                case PatchCheckKind.Failed:
                    DLogger.Warning($"======== 补丁入口检查失败 {check.Stage}：{check.Detail} ========");
                    // 暂时无法确认新版本（{0}）：{1}，确定重试，取消继续使用本机版本
                    LauncherMgr.ShowMessageBox(FailureTips(UpdateUIDefine.Instance.Patch_Check_Failed_Tips, check.Stage, check.Detail),
                        SwitchState<CreateDownloaderProcedure>, ContinueWithLocalVersion);
                    break;

                case PatchCheckKind.Download:
                    DLogger.Info($"======== 候选 {check.Entry.Release}（代次 {check.Entry.Generation}）需要 {check.Missing.Count} 个文件 ========");
                    AddShareData(DownloadFileProcedure.CHECK_KEY, check);
                    if (check.Missing.Count == 0)
                    {
                        // 文件都在，只需重写清单并登记：没有要下载的，不用确认
                        SwitchState<DownloadFileProcedure>();
                        break;
                    }
                    // 发现新版本 {0}：{1} 个文件，共 {2:F1}MB，确定下载，取消继续使用本机版本
                    LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Create_Downloader_Total_Download_files_Tips,
                            check.Entry.Release, check.Missing.Count, check.MissingBytes / 1048576f),
                        SwitchState<DownloadFileProcedure>, ContinueWithLocalVersion);
                    break;

                case PatchCheckKind.Ready:
                    DLogger.Info($"======== 候选 {check.Entry.Release} 已就绪，下次启动生效 ========");
                    // 与刚下载完同一条路：提示停够时长再继续
                    SwitchState<DownloadOverProcedure>();
                    break;

                default:
                    if (check.Entry.IsBuiltin && PatchRuntime.Boot is { IsBuiltin: false })
                    {
                        DLogger.Info($"======== 入口（代次 {check.Entry.Generation}）已指向 builtin，下次启动回到内置版本 ========");
                    }
                    SwitchState<PreloadProcedure>();
                    break;
            }
        }
    }
}
