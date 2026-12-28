using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;

namespace DGame
{
    /// <summary>
    /// Android 出包时写桌面名（#727）。不改 productName：Windows 编辑器的本地存档目录由它决定，改了旧档就找不到。
    /// </summary>
    public sealed class AndroidAppName : IPostGenerateGradleAndroidProject
    {
        private const string NAME = "Melody Merge";
        private const string SMOKE_NAME = "Melody Merge Smoke";
        /// <summary>Build-InviteAndroid.ps1 -Smoke 给应用 ID 加的后缀。</summary>
        private const string SMOKE_SUFFIX = ".smoke";
        private static readonly Regex s_name = new Regex("(?<=<string name=\"app_name\">)[^<]*(?=</string>)");

        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            Write(path, PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android));
        }

        /// <param name="unityLibrary">导出工程的 unityLibrary 目录；桌面名在旁边的 launcher 里。</param>
        /// <param name="applicationId">应用 ID，冒烟包带 .smoke 后缀。</param>
        public static void Write(string unityLibrary, string applicationId)
        {
            string file = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(unityLibrary)), "launcher", "src", "main", "res", "values", "strings.xml");
            string text = File.Exists(file) ? File.ReadAllText(file) : string.Empty;
            if (!s_name.IsMatch(text))
            {
                throw new BuildFailedException($"找不到 app_name，无法写入桌面名：{file}");
            }
            File.WriteAllText(file, s_name.Replace(text, applicationId.EndsWith(SMOKE_SUFFIX) ? SMOKE_NAME : NAME), new UTF8Encoding(false));
        }
    }
}
