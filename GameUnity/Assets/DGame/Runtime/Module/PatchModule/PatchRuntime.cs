using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace DGame.Patch
{
    /// <summary>
    /// 启动流程使用的补丁入口（#297）：按 UpdateSettings 组装范围、本地目录与补丁站读取。
    /// 渠道、环境或验签公钥任一为空时不启用，Host 模式只用内置基线。
    /// </summary>
    public static class PatchRuntime
    {
        private static PatchStore s_store;
        private static PatchPreparer s_preparer;

        public static bool Enabled
        {
            get
            {
                var settings = Settings.UpdateSettings;
                return !string.IsNullOrEmpty(settings.PatchChannel) && !string.IsNullOrEmpty(settings.PatchEnvironment) &&
                       !string.IsNullOrEmpty(settings.PatchPublicKey);
            }
        }

        public static PatchStore Store => s_store ??= CreateStore();

        public static PatchPreparer Preparer => s_preparer ??= new PatchPreparer(Store, new PatchSettings
        {
            Sources = new[] { Settings.UpdateSettings.GetResDownloadPath(), Settings.UpdateSettings.GetFallbackResDownloadPath() },
            StallSeconds = Settings.UpdateSettings.PatchTimeoutSeconds,
            ReserveBytes = Settings.UpdateSettings.PatchReserveMegabytes * 1048576L,
        }, new UnityPatchTransport(), new DevicePatchDisk());

        /// <summary>本次启动选中的版本；InitPackageProcedure 选定，之后只读。非 Host 模式为空。</summary>
        public static PatchBoot Boot { get; private set; }

        /// <summary>最近一次入口检查，CreateDownloaderProcedure 写入、DownloadFileProcedure 读取。</summary>
        public static PatchCheck LastCheck { get; set; }

        private static PatchLaunch s_launch;

        /// <summary>选本进程唯一的启动版本（#298）；重复调用返回同一结果。</summary>
        public static async UniTask<PatchBoot> SelectBootAsync(CancellationToken cancellationToken)
        {
            if (Boot == null)
            {
                if (Enabled)
                {
                    s_launch = new PatchLaunch(Store, Preparer);
                    Boot = await s_launch.SelectAsync(cancellationToken);
                }
                else
                {
                    Boot = new PatchBoot { Release = PatchProtocol.BUILTIN, Reason = "未配置补丁入口" };
                }
            }
            return Boot;
        }

        /// <summary>登录页可用且本地规则能装配：试用版本转为当前可用。返回是否提交了试用版本。</summary>
        public static bool CommitBoot() => s_launch != null && s_launch.Commit();

        /// <summary>装载或进入业务失败：隔离本次版本，下次新进程退回上个完整版本或内置基线。</summary>
        public static void FailBoot(PatchStage stage, string detail) => s_launch?.Fail(stage, detail);

        private static PatchStore CreateStore()
        {
            var settings = Settings.UpdateSettings;
            var scope = new PatchScope
            {
                Channel = settings.PatchChannel,
                Environment = settings.PatchEnvironment,
                PackageName = settings.PackageName,
                ApplicationId = Application.identifier,
                HostVersion = Application.version,
                PublicKeyXml = settings.PatchPublicKey,
            };
            return new PatchStore(Path.Combine(Application.persistentDataPath, "DGamePatch", scope.Environment, scope.Channel), scope);
        }
    }

    /// <summary>
    /// 无进展超时（#299）：从请求开始算，连续 stallSeconds 秒收到的字节数没有增加就判停滞；只要还在收数据，总时长不限。
    /// 时钟与“下一帧”由调用方传入，测试用模拟时钟同步跑完。
    /// </summary>
    public static class PatchStall
    {
        /// <summary>请求结束返回 false，停滞返回 true；取消时抛 <see cref="OperationCanceledException"/>。</summary>
        public static async UniTask<bool> WaitAsync(Func<bool> isDone, Func<long> receivedBytes, int stallSeconds, Func<double> clock,
            Func<UniTask> nextFrame, CancellationToken cancellationToken)
        {
            long bytes = 0;
            double since = clock();
            while (!isDone())
            {
                cancellationToken.ThrowIfCancellationRequested();
                long received = receivedBytes();
                double now = clock();
                if (received != bytes)
                {
                    bytes = received;
                    since = now;
                }
                else if (now - since >= stallSeconds)
                {
                    return true;
                }
                await nextFrame();
            }
            return false;
        }
    }

    /// <summary>
    /// UnityWebRequest 读取补丁站：不跟随重定向，停滞（见 <see cref="PatchStall"/>）与取消都会中止请求。请求没能发出（明文被禁、地址不合法等）也返回失败结果，
    /// 由调用方换下一个来源或提示重试；只有取消向外抛出。
    /// </summary>
    public sealed class UnityPatchTransport : IPatchTransport
    {
        public async UniTask<PatchResponse> GetAsync(string url, int stallSeconds, CancellationToken cancellationToken)
        {
            try
            {
                using (var request = UnityWebRequest.Get(url))
                {
                    request.redirectLimit = 0;
                    var operation = request.SendWebRequest();
                    bool stalled;
                    try
                    {
                        stalled = await PatchStall.WaitAsync(() => operation.isDone, () => (long)request.downloadedBytes, stallSeconds,
                            () => Time.realtimeSinceStartupAsDouble, () => UniTask.Yield().ToUniTask(), cancellationToken);
                    }
                    finally
                    {
                        if (!operation.isDone)
                        {
                            request.Abort();
                        }
                    }
                    if (stalled)
                    {
                        return PatchResponse.Fail(PatchNetError.Timeout, $"连续 {stallSeconds} 秒没有收到新数据（已收 {request.downloadedBytes} 字节）");
                    }
                    switch (request.result)
                    {
                        case UnityWebRequest.Result.Success:
                            return PatchResponse.Of(request.downloadHandler.data);
                        case UnityWebRequest.Result.ProtocolError:
                            return PatchResponse.Fail(request.responseCode == 404 ? PatchNetError.NotFound : PatchNetError.Http, $"HTTP {request.responseCode}");
                        default:
                            bool timeout = request.error != null && request.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0;
                            return PatchResponse.Fail(timeout ? PatchNetError.Timeout : PatchNetError.Offline, request.error);
                    }
                }
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                return PatchResponse.Fail(PatchNetError.Http, $"请求未发出：{e.GetType().Name} {e.Message}");
            }
        }
    }

    /// <summary>可用空间：Android 用 StatFs，其余平台用所在磁盘。</summary>
    public sealed class DevicePatchDisk : IPatchDisk
    {
        public long AvailableBytes(string path)
        {
            Directory.CreateDirectory(path);
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var statFs = new AndroidJavaObject("android.os.StatFs", path))
            {
                return statFs.Call<long>("getAvailableBytes");
            }
#else
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace;
#endif
        }
    }
}
