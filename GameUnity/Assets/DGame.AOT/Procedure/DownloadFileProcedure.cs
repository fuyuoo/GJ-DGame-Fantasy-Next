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
    /// 6 - 下载并校验整版候选（#297）。写在候选自己的版本目录，不动本次运行的版本；离开本流程即取消，迟到的回调不再生效。
    /// </summary>
    public sealed class DownloadFileProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        /// <summary>流程共享数据里的入口检查结果（<see cref="PatchCheck"/>），进入本流程前由 <see cref="CreateDownloaderProcedure"/> 写入。</summary>
        internal const string CHECK_KEY = "PatchCheck";

        private CancellationTokenSource m_cancellation;
        /// <summary>收到第一批数据前的时刻，算平均网速用；复制本机文件的时间不算。</summary>
        private float m_startTime;

        public override void OnEnter()
        {
            DLogger.Info("======== 6-下载整版候选 ========");
            Begin(PatchRuntime.Preparer, GetShareData<PatchCheck>(CHECK_KEY), () => UniTask.Yield().ToUniTask());
        }

        /// <summary>显示下载画面并开始准备。点“先进游戏”就离开本流程，<see cref="OnExit"/> 取消下载，已校验的文件留着下次接着用。</summary>
        internal void Begin(PatchPreparer preparer, PatchCheck check, Func<UniTask> nextFrame)
        {
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Preparing_Tips);
            LauncherMgr.SetPlayNow(ContinueWithLocalVersion);
            m_cancellation = new CancellationTokenSource();
            Download(preparer, check, nextFrame, m_cancellation.Token).Forget();
        }

        public override void OnExit()
        {
            m_cancellation?.Cancel();
            m_cancellation?.Dispose();
            m_cancellation = null;
        }

        /// <summary>
        /// 准备候选，按结果转到下一个流程或弹失败框。下一帧才开始：<see cref="PatchPreparer.PrepareAsync"/> 可能同步返回（空间不足、候选已变化），
        /// 不延后就会在本流程的 OnEnter 里再次切换流程。
        /// </summary>
        internal async UniTask<PatchOutcome> Download(PatchPreparer preparer, PatchCheck check, Func<UniTask> nextFrame, CancellationToken cancellationToken)
        {
            await nextFrame();
            var outcome = await preparer.PrepareAsync(check, progress =>
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    ShowProgress(progress, check.NeedsPrompt);
                }
            }, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return outcome;
            }
            DLogger.Info($"======== 候选 {check.Entry.Release}：{outcome.Kind}，下载 {outcome.Downloaded}，复用 {outcome.Reused} {outcome.Detail} ========");
            switch (outcome.Kind)
            {
                case PatchOutcomeKind.Ready:
                    SwitchState<DownloadOverProcedure>();
                    break;

                case PatchOutcomeKind.Failed:
                    // 新版本未准备好（{0}）：{1}。重试先重读入口，还是同一个版本就直接接着下
                    LauncherMgr.SetPlayNow(null);
                    LauncherMgr.ShowMessageBox(FailureTips(UpdateUIDefine.Instance.Download_File_Error_Tips, outcome.Stage, outcome.Detail),
                        SwitchState<CreateDownloaderProcedure>, ContinueWithLocalVersion,
                        confirmText: UpdateUIDefine.Instance.Dialog_Retry_Text, cancelText: UpdateUIDefine.Instance.Dialog_Play_Now_Text);
                    break;

                default:
                    // 入口在下载期间变了：重新读入口
                    SwitchState<CreateDownloaderProcedure>();
                    break;
            }
            return outcome;
        }

        /// <param name="showSize">玩家同意下载的才写大小和剩余时间；没问过的（很小）与全部收完后只写正在准备。</param>
        private void ShowProgress(PatchProgress progress, bool showSize)
        {
            if (progress.DoneBytes == 0)
            {
                m_startTime = Time.realtimeSinceStartup;
            }
            LauncherMgr.RefreshUpdateText(showSize && progress.DoneBytes < progress.TotalBytes
                ? ProgressTips(progress, Time.realtimeSinceStartup - m_startTime)
                : UpdateUIDefine.Instance.Preparing_Tips);
            LauncherMgr.RefreshProgress(progress.Ratio);
        }

        /// <summary>下载进度文字：正在下载 {0} / {1} MB，约剩 {2}。剩余时间按平均网速算，还没有数据时写 --:--。</summary>
        internal static string ProgressTips(PatchProgress progress, float elapsedSeconds)
        {
            const float BYTES_PER_MB = 1024f * 1024f;
            string left = "--:--";
            if (progress.DoneBytes > 0)
            {
                var remaining = TimeSpan.FromSeconds((double)(progress.TotalBytes - progress.DoneBytes) / progress.DoneBytes * elapsedSeconds);
                left = $"{(int)remaining.TotalMinutes}:{remaining.Seconds:00}";
            }
            return Utility.StringUtil.Format(UpdateUIDefine.Instance.Download_File_Progress_Tips, progress.DoneBytes / BYTES_PER_MB, progress.TotalBytes / BYTES_PER_MB, left);
        }
    }
}
