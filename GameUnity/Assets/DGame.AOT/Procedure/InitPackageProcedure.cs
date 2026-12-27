using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using Launcher;
using UnityEngine;
using YooAsset;

namespace Procedure
{
    /// <summary>
    /// 3 - 初始化 YooAsset Package
    /// </summary>
    public sealed class InitPackageProcedure : ProcedureBase
    {
        public override bool UseNativeDialog { get; }

        private readonly string INIT_PACKAGE_ERROR_TIPS =
            "PackageManifest_DefaultPackage.version Error : HTTP/1.1 404 Not Found";

        public override void OnEnter()
        {
            // DLogger.Info("======== 3-进入游戏初始化 Yooasset Package 流程 ========");
            InitPackage().Forget();
        }

        private async UniTaskVoid InitPackage()
        {
            // DLogger.Info("======== InitPackage ========");
            try
            {
                // 随包启动文本初始化（只读 Resources，不依赖资源包）
                UpdateUIDefine.Instance.InitConfigData(Resources.Load<TextAsset>(Settings.UpdateSettings.UpdateUIDefineConfigPath));
                if (m_resourceModule.PlayMode == EPlayMode.HostPlayMode)
                {
                    // 整版补丁：加载程序集前锁定本进程唯一版本。上次没走完的试用先隔离；待试候选在线复核通过且本地完整才试用，
                    // 否则用已校验的当前可用、上个可用或内置基线，补丁站不可达也能启动（#298）
                    LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Patch_Trial_Check_Tips);
                    var boot = await PatchRuntime.SelectBootAsync(CancellationToken.None);
                    m_resourceModule.BootPackageRoot = boot.PackageRoot;
                    DLogger.Info($"======== 启动版本 {boot.Release}{(boot.IsTrial ? "（试用）" : string.Empty)}：{boot.Reason} ========");
                    await ConfirmStorage(boot, () => new DevicePatchDisk().AvailableBytes(Application.persistentDataPath), Settings.UpdateSettings.PatchBootMinMegabytes);
                }
                var initOperation = await InitUnderRecoveredNotice(PatchRuntime.Boot?.TakeRecoveredNotice(),
                    () => m_resourceModule.InitPackage(m_resourceModule.DefaultPackageName),
                    () => Time.realtimeSinceStartupAsDouble, () => UniTask.Yield().ToUniTask());

                if (initOperation.Status == EOperationStatus.Succeed)
                {
                    var playMode = m_resourceModule.PlayMode;
                    switch (playMode)
                    {
                        case EPlayMode.EditorSimulateMode:
                            DLogger.Info("======== 当前处于编辑器资源模式 ========");
                            SwitchState<InitResourceProcedure>();
                            break;

                        case EPlayMode.OfflinePlayMode:
                            DLogger.Info("======== 当前处于单机资源模式 ========");
                            SwitchState<InitResourceProcedure>();
                            break;

                        case EPlayMode.HostPlayMode:
                        case EPlayMode.WebPlayMode:
                            LauncherMgr.ShowUI<LoadUpdateUI>();
                            DLogger.Info("======== 当前处于联机/WebGL资源模式 ========");
                            SwitchState<InitResourceProcedure>();
                            break;
                        default:
                            DLogger.Error("======== 未知的资源模式 请检查 ResourcesModuleDriver 中的设置 ========");
                            break;
                    }
                }
                else
                {
                    OnInitPackageFailed(initOperation.Error);
                }
            }
            catch (Exception e)
            {
                OnInitPackageFailed(e.Message);
                throw;
            }
        }

        /// <summary>
        /// 用内置版本启动而剩余空间低于下限时先提示：内置资源要解包，解到一半写满会一直失败。点“重试”重新量，点“继续”照常启动。
        /// </summary>
        internal static async UniTask ConfirmStorage(PatchBoot boot, Func<long> availableBytes, int minMegabytes)
        {
            while (boot.IsBuiltin && availableBytes() < minMegabytes * 1048576L)
            {
                DLogger.Warning($"======== 用内置版本启动，剩余空间不足 {minMegabytes} MB ========");
                var retry = new UniTaskCompletionSource<bool>();
                // 手机空间不足，可能进不了游戏，请留出至少 {0} MB
                LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Boot_Low_Storage_Tips, minMegabytes),
                    () => retry.TrySetResult(true), () => retry.TrySetResult(false),
                    confirmText: UpdateUIDefine.Instance.Dialog_Retry_Text, cancelText: UpdateUIDefine.Instance.Dialog_Continue_Text);
                if (!await retry.Task)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// 初始化资源包；上次试用被退回时先显示退回提示，初始化照常同时进行，做完后提示还没停够 <see cref="ProcedureBase.NOTICE_SECONDS"/> 就等满再继续。
        /// </summary>
        internal static async UniTask<InitializationOperation> InitUnderRecoveredNotice(string recovered, Func<UniTask<InitializationOperation>> init,
            Func<double> clock, Func<UniTask> nextFrame)
        {
            if (recovered == null)
            {
                return await init();
            }
            // 新版本 {0} 上次没能启动，已退回本机版本
            LauncherMgr.ShowUI<LoadUpdateUI>(Utility.StringUtil.Format(UpdateUIDefine.Instance.Patch_Trial_Recovered_Tips, recovered));
            double shownAt = clock();
            var operation = await init();
            await HoldNotice(shownAt, clock, nextFrame);
            return operation;
        }

        private void OnInitPackageFailed(string message)
        {
            DLogger.Error($"======== OnInitPackageFailed ========> {message}");
            if (BootGuard.TryFailPatch(PatchStage.Verify, message))
            {
                return;
            }
            // 资源初始化失败！
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Init_Package_Failed_Tips);
            // PackageManifest_DefaultPackage.version Error : HTTP/1.1 404 Not Found
            if (message.Contains(INIT_PACKAGE_ERROR_TIPS))
            {
                // 请检查StreamingAssets/package/DefaultPackage/PackageManifest_DefaultPackage.version是否存在
                message = UpdateUIDefine.Instance.Init_Package_Error_Tips;
            }
            // 资源初始化失败！点击确认重试 \n \n <color=#FF0000>原因: {0}</color>
            LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Init_Package_Failed_Try_Again_Tips, message),
                Retry, Application.Quit);
        }

        /// <summary>
        /// 重试初始化包
        /// </summary>
        private void Retry()
        {
            DLogger.Error($"======== 重新尝试 InitPackage ========");
            // 重新初始化资源中...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Init_Package_Retry_Tips);
            InitPackage().Forget();
        }
    }
}