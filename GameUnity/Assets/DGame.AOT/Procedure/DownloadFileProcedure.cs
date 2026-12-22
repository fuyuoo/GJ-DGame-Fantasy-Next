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

        private CancellationTokenSource m_cancellation;
        private float m_startTime;

        public override void OnEnter()
        {
            DLogger.Info("======== 6-下载整版候选 ========");
            // 开始下载更新文件...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Download_File_Begin_Tips);
            m_startTime = Time.realtimeSinceStartup;
            m_cancellation = new CancellationTokenSource();
            Download(PatchRuntime.LastCheck, m_cancellation.Token).Forget();
        }

        public override void OnExit()
        {
            m_cancellation?.Cancel();
            m_cancellation?.Dispose();
            m_cancellation = null;
        }

        private async UniTaskVoid Download(PatchCheck check, CancellationToken cancellationToken)
        {
            var outcome = await PrepareNextFrame(PatchRuntime.Preparer, check, progress =>
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    ShowProgress(progress);
                }
            }, () => UniTask.Yield().ToUniTask(), cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            DLogger.Info($"======== 候选 {check.Entry.Release}：{outcome.Kind}，下载 {outcome.Downloaded}，复用 {outcome.Reused} {outcome.Detail} ========");
            switch (outcome.Kind)
            {
                case PatchOutcomeKind.Ready:
                    SwitchState<DownloadOverProcedure>();
                    break;

                case PatchOutcomeKind.Failed:
                    // 新版本未准备好（{0}）：{1}，确定重试，取消继续使用本机版本
                    LauncherMgr.ShowMessageBox(FailureTips(UpdateUIDefine.Instance.Download_File_Error_Tips, outcome.Stage, outcome.Detail),
                        SwitchState<CreateDownloaderProcedure>, ContinueWithLocalVersion);
                    break;

                default:
                    // 入口在下载期间变了：重新读入口
                    SwitchState<CreateDownloaderProcedure>();
                    break;
            }
        }

        /// <summary>
        /// 下一帧才开始准备候选：<see cref="PatchPreparer.PrepareAsync"/> 可能同步返回（空间不足、候选已变化），
        /// 不延后就会在本流程的 OnEnter 里再次切换流程。
        /// </summary>
        public static async UniTask<PatchOutcome> PrepareNextFrame(PatchPreparer preparer, PatchCheck check, Action<PatchProgress> onProgress,
            Func<UniTask> nextFrame, CancellationToken cancellationToken)
        {
            await nextFrame();
            return await preparer.PrepareAsync(check, onProgress, cancellationToken);
        }

        private void ShowProgress(PatchProgress progress)
        {
            const float BYTES_PER_MB = 1024f * 1024f;
            float elapsed = Mathf.Max(Time.realtimeSinceStartup - m_startTime, 0.01f);
            float speed = progress.DoneBytes / elapsed;
            int remaining = speed > 0 ? (int)((progress.TotalBytes - progress.DoneBytes) / speed) : 0;
            // 正在更新，已更新 {0}/{1} ({2:F2}%)
            string line1 = Utility.StringUtil.Format(UpdateUIDefine.Instance.Download_File_Update_Line1_Tips, progress.DoneFiles, progress.TotalFiles, progress.Ratio * 100);
            // 已更新大小 {0}MB/{1}MB
            string line2 = Utility.StringUtil.Format(UpdateUIDefine.Instance.Download_File_Update_Line2_Tips,
                (progress.DoneBytes / BYTES_PER_MB).ToString("f1"), (progress.TotalBytes / BYTES_PER_MB).ToString("f1"));
            // 当前网速 {0}/s，剩余时间 {1}
            string line3 = Utility.StringUtil.Format(UpdateUIDefine.Instance.Download_File_Update_Line3_Tips,
                Utility.File.GetLengthString((int)speed), new TimeSpan(0, 0, remaining).ToString(@"hh\:mm\:ss"));
            LauncherMgr.ShowUI<LoadUpdateUI>($"{line1}\n{line2}\n{line3}");
            LauncherMgr.RefreshProgress(progress.Ratio);
        }
    }
}
