using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using Launcher;
using UnityEngine;
using YooAsset;

namespace Procedure
{
    /// <summary>
    /// 4 - 初始化资源：挂上本次启动锁定版本的资源清单。Host 模式只读本地完整版本（#297），不再记录或读取 GAME_VERSION（#298）。
    /// </summary>
    public sealed class InitResourceProcedure : ProcedureBase
    {
        public override bool UseNativeDialog => true;

        private bool m_initResourcesComplete;

        public override void OnEnter()
        {
            // DLogger.Info("======== 4-进入资源初始化 InitResourceProcedure 流程 ========");
            m_initResourcesComplete = false;
            // 初始化资源中...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Init_Resource_Tips);

            // 使用单机资源模式时：需要在初始化资源前 先构建 AssetBundle 并复制到 StreamingAssets 中 否则会提示 HTTP 404 错误
            InitResources().Forget();
        }

        private async UniTaskVoid InitResources()
        {
            // 更新清单文件...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Init_Resource_Update_Manifest_Tips);
            // 1.获取资源清单的版本信息
            var operation1 = m_resourceModule.RequestPackageVersionAsync();
            await operation1.ToUniTask();

            if (operation1.Status != EOperationStatus.Succeed)
            {
                OnInitResourcesError(operation1.Error);
                return;
            }

            var packageVersion = operation1.PackageVersion;
            m_resourceModule.PackageVersion = packageVersion;

            DLogger.Info($"======== 初始化资源版本 : {packageVersion} ========");
            // 2.传入版本信息更新资源清单
            var operation2 = m_resourceModule.UpdatePackageManifestAsync(packageVersion);
            await operation2.ToUniTask();
            if (operation2.Status != EOperationStatus.Succeed)
            {
                OnInitResourcesError(operation2.Error);
                return;
            }
            m_initResourcesComplete = true;
        }

        private void OnInitResourcesError(string message)
        {
            // 本机补丁版本的清单读不出：本进程已锁定它，隔离后下次启动退回上个完整版本或内置基线
            if (PatchRuntime.Boot is { IsBuiltin: false })
            {
                BootGuard.Fail(PatchStage.Verify, message);
                return;
            }

            DLogger.Error(message);
            // 初始化资源失败！点击确认重试\n <color=#FF0000>原因: {0}</color>
            LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Init_Resource_Error_Try_Again_WebGL_Tips, message),
                () =>
                {
                    InitResources().Forget();
                }, Application.Quit);
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            if (!m_initResourcesComplete)
            {
                return;
            }

            // 联机模式和WEBGL模式
            if (m_resourceModule.PlayMode == EPlayMode.HostPlayMode ||
                m_resourceModule.PlayMode == EPlayMode.WebPlayMode)
            {
                DLogger.Log($"======== 资源版本: {m_resourceModule.GetPackageVersion()} ========");
                // 如果当前是WebGL或者边玩边下直接进入预加载阶段
                if (m_resourceModule.PlayMode == EPlayMode.WebPlayMode || m_resourceModule.UpdatableWhilePlaying)
                {
                    // 边玩边下载还可以拓展首包支持
                    SwitchState<PreloadProcedure>();
                    return;
                }

                SwitchState<CreateDownloaderProcedure>();
                return;
            }

            // 单机模式和编辑器模式直接预载资源
            SwitchState<PreloadProcedure>();
        }
    }
}
