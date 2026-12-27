using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using Launcher;
using UnityEngine;

namespace Procedure
{
    /// <summary>
    /// 5 - 读签名入口，决定是否准备整版候选（#297）。入口读不到或不可信时提示一下就用本机完整版本继续（#725）。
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
            Begin(PatchRuntime.Boot, PatchRuntime.Preparer, () => Time.realtimeSinceStartupAsDouble, () => UniTask.Yield().ToUniTask());
        }

        /// <summary>
        /// 开始检查入口。本次是试用时直接预载：试用前刚在线复核过入口，再查一次只会拉长“没进登录页就被关掉”的时间，好版本因此被隔离。
        /// </summary>
        internal void Begin(PatchBoot boot, PatchPreparer preparer, Func<double> clock, Func<UniTask> nextFrame)
        {
            if (boot is { IsTrial: true })
            {
                SwitchState<PreloadProcedure>();
                return;
            }
            // 检查新版本...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Create_Downloader_Begin_Tips);
            m_cancellation = new CancellationTokenSource();
            Check(preparer, clock, nextFrame, m_cancellation.Token).Forget();
        }

        public override void OnExit()
        {
            m_cancellation?.Cancel();
            m_cancellation?.Dispose();
            m_cancellation = null;
        }

        private async UniTaskVoid Check(PatchPreparer preparer, Func<double> clock, Func<UniTask> nextFrame, CancellationToken cancellationToken)
        {
            var check = await preparer.CheckAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            if (check.Kind != PatchCheckKind.Failed || check.Stage != PatchStage.Entry)
            {
                HandleCheck(check);
                return;
            }
            // 入口读不到或不可信：玩家做不了什么，提示停一会就用本机版本进游戏
            DLogger.Warning($"======== 补丁入口不可用，用本机版本继续：{check.Detail} ========");
            // 暂时连不上更新服务器，先进入游戏
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Patch_Entry_Unreachable_Tips);
            await HoldNotice(clock(), clock, nextFrame);
            if (!cancellationToken.IsCancellationRequested)
            {
                ContinueWithLocalVersion();
            }
        }

        /// <summary>按检查结果提示或转到下一个流程；要下载时把检查结果放进流程共享数据，由 <see cref="DownloadFileProcedure"/> 取用。</summary>
        internal void HandleCheck(PatchCheck check)
        {
            switch (check.Kind)
            {
                case PatchCheckKind.Failed when check.Stage == PatchStage.Host:
                    DLogger.Warning($"======== 新版本要求别的安装包：{check.Detail} ========");
                    // 这个安装包收不到新版本了，请安装最新的安装包
                    LauncherMgr.ShowMessageBox(UpdateUIDefine.Instance.Patch_Host_Outdated_Tips, ContinueWithLocalVersion,
                        confirmText: UpdateUIDefine.Instance.Dialog_Got_It_Text);
                    break;

                case PatchCheckKind.Failed:
                    DLogger.Warning($"======== 补丁入口检查失败 {check.Stage}：{check.Detail} ========");
                    // 暂时无法确认新版本（{0}）：{1}，确定重试，取消继续使用本机版本
                    LauncherMgr.ShowMessageBox(FailureTips(UpdateUIDefine.Instance.Patch_Check_Failed_Tips, check.Stage, check.Detail),
                        SwitchState<CreateDownloaderProcedure>, ContinueWithLocalVersion);
                    break;

                case PatchCheckKind.Download:
                    DLogger.Info($"======== 候选 {check.Entry.Release}（代次 {check.Entry.Generation}）缺 {check.Missing.Count} 个文件共 {check.MissingBytes} 字节，要下载 {check.DownloadBytes} 字节 ========");
                    // 上次检查留下的还是这个版本：玩家刚在失败框点了重试，接着准备，不再问一次
                    bool resuming = TryGetShareData(DownloadFileProcedure.CHECK_KEY, out PatchCheck last) &&
                                    last.Entry.Release == check.Entry.Release && last.Entry.ManifestSha256 == check.Entry.ManifestSha256;
                    AddShareData(DownloadFileProcedure.CHECK_KEY, check);
                    if (resuming || !check.NeedsPrompt)
                    {
                        SwitchState<DownloadFileProcedure>();
                        break;
                    }
                    // 发现新版本，需要下载 {0} MB
                    LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Create_Downloader_Total_Download_files_Tips, check.DownloadBytes / 1048576f),
                        SwitchState<DownloadFileProcedure>, ContinueWithLocalVersion,
                        confirmText: UpdateUIDefine.Instance.Dialog_Download_Text, cancelText: UpdateUIDefine.Instance.Dialog_Play_Now_Text);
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
