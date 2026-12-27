using System;
using System.IO;
using System.Reflection;
using System.Text;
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
    }

    /// <summary>按 YooAsset 出包时的格式写一份内置资源目录清单。</summary>
    public static class BuiltinCatalogProbe
    {
        public static byte[] Write(params string[] fileNames)
        {
            var catalog = new DefaultBuildinFileCatalog { FileVersion = CatalogDefine.FileVersion, PackageName = "DefaultPackage", PackageVersion = "b1" };
            foreach (string name in fileNames)
            {
                catalog.Wrappers.Add(new DefaultBuildinFileCatalog.FileWrapper { BundleGUID = Guid.NewGuid().ToString("N"), FileName = name });
            }
            string path = Path.GetTempFileName();
            try
            {
                CatalogTools.SerializeToBinary(path, catalog);
                return File.ReadAllBytes(path);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>内置基线的解包缓存：放进受控的临时目录，写好条目后跑真实的初始化，看哪些条目留下（#301）。</summary>
    public sealed class UnpackCacheProbe : IDisposable
    {
        private const string PACKAGE = "UnpackCacheProbe";
        private readonly string m_root;
        private readonly bool m_ownsRoot;
        private readonly IFileSystem m_fileSystem;
        private FSInitializeFileSystemOperation m_operation;

        /// <param name="root">缓存目录，由调用方删除；不传就自建一个临时目录并自己删。</param>
        /// <param name="builtin">内置基线的参数；补丁版本目录的参数自己已经关了目录清单。</param>
        public UnpackCacheProbe(FileSystemParameters parameters, string root = null, bool builtin = true)
        {
            m_ownsRoot = root == null;
            m_root = root ?? Path.Combine(Path.GetTempPath(), "dgame-unpack-cache-" + Guid.NewGuid().ToString("N"));
            parameters.AddParameter(FileSystemParametersDefine.UNPACK_FILE_SYSTEM_ROOT, m_root);
            if (builtin)
            {
                // Editor 里没有随包资源目录清单，与缓存校验无关
                parameters.AddParameter(FileSystemParametersDefine.DISABLE_CATALOG_FILE, true);
            }
            m_fileSystem = parameters.CreateFileSystem(PACKAGE);
        }

        public bool IsDone => m_operation.IsDone;
        public bool Succeeded => m_operation.Status == EOperationStatus.Succeed;
        public string Error => m_operation.Error;

        /// <summary>写一个缓存条目：信息文件按 recorded 记 CRC 与大小，数据文件放 actual。</summary>
        public void Write(string bundleGuid, string recorded, string actual)
        {
            string dir = EntryDir(bundleGuid);
            Directory.CreateDirectory(dir);
            byte[] bytes = Encoding.UTF8.GetBytes(recorded);
            new DefaultCacheFileSystem().WriteBundleInfoFile(Path.Combine(dir, DefaultCacheFileSystemDefine.BundleInfoFileName), HashUtility.BytesCRC32Value(bytes), bytes.Length);
            File.WriteAllBytes(Path.Combine(dir, DefaultCacheFileSystemDefine.BundleDataFileName), Encoding.UTF8.GetBytes(actual));
        }

        /// <summary>记下上次运行的是哪个安装包；和本次不同就是覆盖安装后的首次启动。</summary>
        public void WriteFootPrint(string footPrint)
        {
            string dir = Path.Combine(m_root, DefaultUnpackFileSystemDefine.SaveManifestFilesFolderName);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, DefaultCacheFileSystemDefine.AppFootPrintFileName), footPrint);
        }

        public void StartInitialize()
        {
            m_operation = m_fileSystem.InitializeFileSystemAsync();
            m_operation.StartOperation();
        }

        public void Update() => m_operation.UpdateOperation();

        public bool Contains(string bundleGuid) => Directory.Exists(EntryDir(bundleGuid));

        public void Dispose()
        {
            OperationSystem.ClearPackageOperation(PACKAGE);
            if (m_ownsRoot && Directory.Exists(m_root))
            {
                Directory.Delete(m_root, true);
            }
        }

        private string EntryDir(string bundleGuid) =>
            Path.Combine(m_root, DefaultUnpackFileSystemDefine.SaveBundleFilesFolderName, bundleGuid.Substring(0, 2), bundleGuid);
    }
}
