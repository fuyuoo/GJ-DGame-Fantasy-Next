#if ENABLE_HYBRIDCLR

using System.IO;
using HybridCLR;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace DGame
{
    /// <summary>
    /// 记录裁剪后的 AOT 程序集来自 Release 还是 Development 的 Player 构建。
    /// 两种构建的 AOT 程序集 IL 不同，包内的 AOT 补充元数据必须和 Player 同类型：不同时元数据加载仍返回 OK，
    /// 但热更代码调用 AOT 泛型会报空引用。
    /// HybridCLR 在每次 BuildPlayer（含 Generate/All 里的裁剪构建）开始时重建裁剪目录，标记随之消失；
    /// 构建成功后这里写回，所以标记缺失表示裁剪目录的类型未知。
    /// </summary>
    internal sealed class AotStripBuildType : IPostprocessBuildWithReport
    {
        private const string MARKER_FILE = "dgame-build-type.txt";
        private const string RELEASE = "release";
        private const string DEVELOPMENT = "development";

        public int callbackOrder => 0;

        public void OnPostprocessBuild(BuildReport report)
        {
            string directory = SettingsUtil.GetAssembliesPostIl2CppStripDir(report.summary.platform);
            if (!Directory.Exists(directory))
            {
                return;
            }

            bool development = (report.summary.options & BuildOptions.Development) != 0;
            File.WriteAllText(Path.Combine(directory, MARKER_FILE), development ? DEVELOPMENT : RELEASE);
        }

        /// <summary>
        /// 裁剪目录里的 AOT 程序集是否来自同类型的构建。
        /// </summary>
        public static bool Matches(BuildTarget target, bool development)
        {
            string path = Path.Combine(SettingsUtil.GetAssembliesPostIl2CppStripDir(target), MARKER_FILE);
            return File.Exists(path) && File.ReadAllText(path) == (development ? DEVELOPMENT : RELEASE);
        }
    }
}

#endif
