using System;
using System.Reflection;
using YooAsset;

namespace DGame.Tests
{
    /// <summary>
    /// 按文件系统参数建出 YooAsset 文件系统，逐帧加载其中一个加密资源包（#451）。
    /// 程序集取 YooAsset 预留的友元名 YooAsset.Test.Editor，直接用它的内部类型，不走反射。
    /// </summary>
    public sealed class BundleLoadProbe
    {
        private readonly IFileSystem m_fileSystem;
        private readonly FSLoadBundleOperation m_operation;

        public BundleLoadProbe(FileSystemParameters parameters, string fileName)
        {
            m_fileSystem = parameters.CreateFileSystem("DefaultPackage");
            var bundle = new PackageBundle { BundleName = fileName, FileHash = Guid.NewGuid().ToString("N"), Encrypted = true };
            bundle.InitBundle(new PackageManifest
            {
                OutputNameStyle = (int)EFileNameStyle.BundleName,
                BuildBundleType = (int)EBuildBundleType.AssetBundle,
            });
            FilePath = m_fileSystem.GetBundleFilePath(bundle);
            m_operation = m_fileSystem.LoadBundleFile(bundle);
            m_operation.StartOperation();
        }

        public string FilePath { get; }
        public bool IsDone => m_operation.IsDone;
        public bool Succeeded => m_operation.Status == EOperationStatus.Succeed;
        public string Error => m_operation.Error;

        /// <summary>文件系统自己决定哪些包走解包缓存；没有覆盖时 Android 上加密包一律走。</summary>
        public bool OverridesUnpackRule =>
            m_fileSystem.GetType().GetMethod("IsUnpackBundleFile", BindingFlags.Instance | BindingFlags.NonPublic).DeclaringType == m_fileSystem.GetType(); // redline-ok: Windows Editor 编译不到 YooAsset 的 Android 分支，只能核对覆盖关系

        public void Update() => m_operation.UpdateOperation();

        public void Unload() => m_operation.Result?.UnloadBundleFile();

        public static object Parameter(FileSystemParameters parameters, string name) =>
            parameters.CreateParameters.TryGetValue(name, out var value) ? value : null;
    }
}
