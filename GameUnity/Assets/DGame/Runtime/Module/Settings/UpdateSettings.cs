using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DGame
{
    /// <summary>
    /// AssetBundle 包版本生成方式
    /// </summary>
    public enum PackageVersionMode
    {
        /// <summary>
        /// 自动使用当前时间生成唯一版本号
        /// </summary>
        [InspectorName("自动时间戳")]
        AutoTimestamp = 0,

        /// <summary>
        /// 手动指定版本号
        /// </summary>
        [InspectorName("手动输入")]
        Manual = 1,
    }

    /// <summary>
    /// 强制更新类型
    /// </summary>
    public enum UpdateStyle
    {
        /// <summary>
        /// 强制更新(不更新无法进入游戏)
        /// </summary>
        [InspectorName("强制更新(不更新无法进入游戏)")]
        Force = 0,

        /// <summary>
        /// 非强制(不更新可以进入游戏)
        /// </summary>
        [InspectorName("非强制(不更新可以进入游戏)")]
        Optional = 1,
    }

    /// <summary>
    /// 是否有提示更新
    /// </summary>
    public enum UpdateNotice
    {
        /// <summary>
        /// 更新存在提示
        /// </summary>
        [InspectorName("更新存在提示")]
        Notice = 0,

        /// <summary>
        /// 更新非提示
        /// </summary>
        [InspectorName("更新非提示")]
        NoNotice = 1,
    }

    [CreateAssetMenu(fileName = "UpdateSettings", menuName = "DGame/UpdateSettings")]
    public class UpdateSettings : ScriptableObject
    {
        [SerializeField]
        private string projectName = "Demo";

        public bool Enable
        {
             get
             {
#if ENABLE_HYBRIDCLR
                return true;
#else
                return false;
#endif
             }
        }

        [Header("自动同步 [HybridCLRGlobalSettings]")]
        public List<string> HotUpdateAssemblies = new List<string>() { "GameProto.dll", "GameLogic.dll" };
        public List<string> AOTMetaAssemblies = new List<string>() { "mscorlib.dll", "System.dll", "System.Core.dll", "DGame.Runtime.dll" ,"UniTask.dll", "YooAsset.dll" };

        /// <summary>
        /// 主热更DLL
        /// </summary>
        public string LogicMainDllName = "GameLogic.dll";

        /// <summary>
        /// 程序集文本资产打包Asset后缀名
        /// </summary>
        public string AssemblyTextAssetExtension = ".bytes";

        /// <summary>
        /// 程序集文本AB资产资源目录
        /// </summary>
        public string AssemblyTextAssetPath = "BundleAssets/DLL";

        [Header("更新设置")]
        public UpdateStyle UpdateStyle = UpdateStyle.Force;

        public UpdateNotice UpdateNotice = UpdateNotice.Notice;

        [SerializeField]
        private string m_resDownloadPath = "https://127.0.0.1:8081";

        [SerializeField]
        private string m_fallbackResDownloadPath = "https://127.0.0.1:8082";

        [SerializeField]
        private LoadResWayWebGL m_loadResWayWebGL = LoadResWayWebGL.Remote;

        /// <summary>
        /// WebGL平台加载本地资源/加载远程资源
        /// </summary>
        public LoadResWayWebGL GetLoadResWayWebGL() => m_loadResWayWebGL;

        [SerializeField]
        private bool m_isAutoAssetCopyToBuildAddress = false;

        /// <summary>
        /// 是否自动将打包资源复制到打包后的StreamingAssets地址和buildAddress地址
        /// </summary>
        public bool IsAutoAssetCopyToBuildAddress() => m_isAutoAssetCopyToBuildAddress;

        [SerializeField]
        private string m_buildAddress = "../../Builds/Unity_Data/StreamingAssets";

        [SerializeField]
        private bool m_replaceAssetPathWithAddress = false;

        [SerializeField]
        private bool m_forceGenerateAtlas = false;

        [SerializeField]
        private PackageVersionMode m_packageVersionMode = PackageVersionMode.AutoTimestamp;

        [SerializeField]
        private string m_manualBuildVersion = "1.0";

        /// <summary>
        /// 打包程序资源缓存地址
        /// </summary>
        public string GetBuildAddress() => m_buildAddress;

        /// <summary>
        /// 获取 AB 包版本生成模式
        /// </summary>
        public PackageVersionMode GetPackageVersionMode() => m_packageVersionMode;

        /// <summary>
        /// 获取手动指定的 AB 包版本号
        /// </summary>
        public string GetManualBuildVersion() => m_manualBuildVersion;
        
        /// <summary>
        /// 获取手动指定的 AB 包版本号
        /// </summary>
        public void SetManualBuildVersion(string version) => m_manualBuildVersion = version;

        /// <summary>
        /// 获取本次打包使用的资源包版本号
        /// </summary>
        public string GetBuildPackageVersion()
        {
            if (m_packageVersionMode == PackageVersionMode.Manual)
            {
                string manualVersion = m_manualBuildVersion?.Trim();
                if (!string.IsNullOrEmpty(manualVersion))
                {
                    return manualVersion;
                }
            }

            return GetAutoBuildPackageVersion();
        }

        /// <summary>
        /// 是否使用可寻址资源代替资源路径
        /// <remarks>说明：开启此项可以节省运行时清单占用的内存！</remarks>
        /// </summary>
        public bool GetReplaceAssetPathWithAddress() => m_replaceAssetPathWithAddress;

        /// <summary>
        /// 是否打包的时候强制重新生成图集
        /// </summary>
        public bool ForceGenerateAtlas => m_forceGenerateAtlas;

        public void SetResDownloadPath(string path) => m_resDownloadPath = path;

        /// <summary>
        /// 获取资源服务器地址。https://127.0.0.1:8081/Demo/Android
        /// </summary>
        public string GetResDownloadPath() =>
            m_packageVersionMode switch
            {
                PackageVersionMode.AutoTimestamp => Path.Combine(m_resDownloadPath, projectName, GetPlatformName()).Replace("\\", "/"),
                PackageVersionMode.Manual => Path.Combine(m_resDownloadPath, projectName, GetPlatformName(), m_manualBuildVersion).Replace("\\", "/"),
                _ => Path.Combine(m_resDownloadPath, projectName, GetPlatformName()).Replace("\\", "/")
            };

        public void SetFallbackResDownloadPath(string path) => m_fallbackResDownloadPath = path;

        /// <summary>
        /// 获取资源服务备用地址 https://127.0.0.1:8081/Demo/Android
        /// </summary>
        public string GetFallbackResDownloadPath() =>
            m_packageVersionMode switch
            {
                PackageVersionMode.AutoTimestamp => Path.Combine(m_fallbackResDownloadPath, projectName, GetPlatformName()).Replace("\\", "/"),
                PackageVersionMode.Manual => Path.Combine(m_fallbackResDownloadPath, projectName, GetPlatformName(), m_manualBuildVersion).Replace("\\", "/"),
                _ => Path.Combine(m_fallbackResDownloadPath, projectName, GetPlatformName()).Replace("\\", "/")
            };

        [Header("整版补丁（Host 模式，入口 <地址>/<projectName>/Android/<渠道>/entry.json）")]
        [SerializeField]
        private string m_patchChannel = "";

        [SerializeField]
        private string m_patchEnvironment = "";

        [SerializeField, TextArea(2, 6), Tooltip("验签公钥 RSA XML，与 Tools/BuildTools/Patch/patch-signing.public.xml 相同")]
        private string m_patchPublicKey = "";

        [SerializeField, Tooltip("无进展超时（秒）：补丁站请求连续这么久没有收到新数据就中止；只要还在收数据，总时长不限")]
        private int m_patchTimeoutSeconds = 15;

        [SerializeField, Min(1), Tooltip("读入口的期限（秒）：主、备地址各自的总时长，两个都不通时最多等两倍")]
        private int m_patchEntryTimeoutSeconds = 5;

        [SerializeField, Tooltip("用内置版本启动时手机至少要剩这么多空间（MB），不够先提示：内置资源要解包才能用")]
        private int m_patchBootMinMegabytes = 120;

        [SerializeField, Tooltip("下载候选前在所需空间之外预留的空间（MB）")]
        private int m_patchReserveMegabytes = 32;

        [SerializeField, Tooltip("要下载的不到这么多 MB 时不弹确认框，直接准备")]
        private int m_patchPromptMegabytes = 1;

        [SerializeField, Min(1), Tooltip("同时下载的补丁文件数")]
        private int m_patchParallelDownloads = 3;

        /// <summary>补丁渠道；为空时不启用整版补丁。</summary>
        public string PatchChannel => m_patchChannel;

        /// <summary>补丁环境（invite-&lt;名&gt;）。</summary>
        public string PatchEnvironment => m_patchEnvironment;

        /// <summary>签名入口与清单的验签公钥（RSA XML）。</summary>
        public string PatchPublicKey => m_patchPublicKey;

        /// <summary>补丁站请求的无进展超时（秒），不是总时限。</summary>
        public int PatchTimeoutSeconds => m_patchTimeoutSeconds;

        /// <summary>主、备地址各自读入口的总时长上限（秒）。</summary>
        public int PatchEntryTimeoutSeconds => m_patchEntryTimeoutSeconds;

        /// <summary>用内置版本启动时剩余空间的下限（MB）。</summary>
        public int PatchBootMinMegabytes => m_patchBootMinMegabytes;

        public int PatchReserveMegabytes => m_patchReserveMegabytes;

        /// <summary>要下载的不到这么多 MB 时不询问玩家。</summary>
        public int PatchPromptMegabytes => m_patchPromptMegabytes;

        /// <summary>同时下载的补丁文件数。</summary>
        public int PatchParallelDownloads => m_patchParallelDownloads;

        [SerializeField]
        public string packageName = "DefaultPackage";

        /// <summary>
        /// 资源包名
        /// </summary>
        public string PackageName { get => packageName; set => packageName = value; }

        public string updateUIDefineConfigPath = "Config/UpdateUIDefine";

        /// <summary>
        /// 热更新流程文本配置路径
        /// </summary>
        public string UpdateUIDefineConfigPath => updateUIDefineConfigPath;

        [SerializeField] private bool m_enableAddressable = true;

        /// <summary>
        /// AB资源是否支持可寻址
        /// </summary>
        public bool EnableAddressable => m_enableAddressable;

        /// <summary>
        /// 自动生成构建包版本号
        /// 格式：yyyy-MM-dd-分钟段（每10分钟一个段）
        /// </summary>
        private static string GetAutoBuildPackageVersion()
        {
            int totalMinutes = DateTime.Now.Hour * 6 + DateTime.Now.Minute / 10;
            return DateTime.Now.ToString("yyyy-MM-dd") + "-" + totalMinutes;
        }

        /// <summary>
        /// 获取当前平台名称
        /// </summary>
        /// <returns></returns>
        public static string GetPlatformName()
        {
#if UNITY_ANDROID
            return "Android";
#elif UNITY_IOS
            return "IOS";
#elif UNITY_WEBGL
            return "WebGL";
#else
            switch (Application.platform)
            {
                    case RuntimePlatform.WindowsEditor:
                            return "Windows64";
                    case RuntimePlatform.WindowsPlayer:
                            return "Windows64";
                    case RuntimePlatform.OSXEditor:
                    case RuntimePlatform.OSXPlayer:
                            return "MacOS";
                    case RuntimePlatform.IPhonePlayer:
                            return "IOS";
                    case RuntimePlatform.Android:
                            return "Android";
                    case RuntimePlatform.WebGLPlayer:
                            return "WebGL";
                    case RuntimePlatform.PS5:
                            return "PS5";
                    default:
                            throw new NotSupportedException($"没有支持平台: '{Application.platform.ToString()}'");
            }
#endif
        }
    }
}
