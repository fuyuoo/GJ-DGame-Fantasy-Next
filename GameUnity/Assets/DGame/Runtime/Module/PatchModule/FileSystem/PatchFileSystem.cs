using System;
using System.Collections.Generic;
using UnityEngine.Scripting;
using YooAsset;

namespace DGame.Patch
{
    /// <summary>
    /// 本次启动版本的 YooAsset 文件系统（#451）。本目录经 asmref 编进 YooAsset 的友元程序集 YooAsset.RuntimeExtension，才能继承它的内部类型。
    /// </summary>
    public static class PatchFileSystem
    {
        /// <param name="decryptionServices">加密资源包的解密服务。</param>
        /// <param name="bootPackageRoot">启动前已整版校验的版本目录；空表示内置基线。</param>
        public static FileSystemParameters CreateBootParameters(IDecryptionServices decryptionServices, string bootPackageRoot)
        {
            if (string.IsNullOrEmpty(bootPackageRoot))
            {
                // 内置基线在 APK 里，加密包只能解到缓存再读：初始化时按缓存自带的 CRC 记录校验内容，不只比大小（不对照资源清单）
                var builtin = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(decryptionServices);
                builtin.AddParameter(FileSystemParametersDefine.FILE_VERIFY_LEVEL, EFileVerifyLevel.High);
                ClearUnpackCacheOnNewApp(builtin);
                return builtin;
            }
            var type = typeof(PatchDirectoryFileSystem);
            var directory = new FileSystemParameters($"{type.FullName},{type.Assembly.GetName().Name}", bootPackageRoot);
            directory.AddParameter(FileSystemParametersDefine.DECRYPTION_SERVICES, decryptionServices);
            // 版本目录与补丁站同构，没有内置目录清单
            directory.AddParameter(FileSystemParametersDefine.DISABLE_CATALOG_FILE, true);
            ClearUnpackCacheOnNewApp(directory);
            return directory;
        }

        /// <summary>
        /// 覆盖安装后首次启动清空解包缓存：里面是旧安装包的条目，新包用不到。YooAsset 按安装包标识判断，只清一次；
        /// 首次启动用的是补丁版本时标识同样会更新，所以两种启动都要设。
        /// </summary>
        private static void ClearUnpackCacheOnNewApp(FileSystemParameters parameters) =>
            parameters.AddParameter(FileSystemParametersDefine.INSTALL_CLEAR_MODE, EOverwriteInstallClearMode.ClearAllCacheFiles);

        /// <summary>安装包内置资源的目录清单，出包时由 YooAsset 写在内置资源目录里。</summary>
        public const string BUILTIN_CATALOG_FILE = DefaultBuildinFileSystemDefine.BuildinCatalogBinaryFileName;

        /// <summary>安装包内置资源目录里一个文件的读取地址，供 UnityWebRequest 使用。</summary>
        public static string BuiltinUrl(string packageName, string file) =>
            DownloadSystemHelper.ConvertToWWWPath(PathUtility.Combine(YooAssetSettingsData.GetYooDefaultBuildinRoot(), packageName, file));

        /// <summary>从内置目录清单取出包内资源文件名；内容不合法时抛出。</summary>
        public static ICollection<string> ReadBuiltinNames(byte[] catalog)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wrapper in CatalogTools.DeserializeFromBinary(catalog).Wrappers)
            {
                names.Add(wrapper.FileName);
            }
            return names;
        }
    }

    /// <summary>
    /// 补丁版本目录：资源包都是磁盘文件，加密包也直接从目录加载。不走跨版本共用的解包缓存，
    /// 它按哈希命中而不核对签名清单，缺条目时还会对坏文件无限重试解包。由 YooAsset 按类型名反射创建。
    /// 只支持 AssetBundle 类型的包：RawBundle 在 Android 上不经解包就加载不了。
    /// </summary>
    [Preserve]
    internal sealed class PatchDirectoryFileSystem : DefaultBuildinFileSystem
    {
        [Preserve]
        public PatchDirectoryFileSystem()
        {
        }

        protected override bool IsUnpackBundleFile(PackageBundle bundle) => false;
    }
}
