using System.IO;
using System.Text;
using System.Xml;
using UnityEditor.Android;
using UnityEditor.Build;

namespace DGame
{
    /// <summary>
    /// Android 出包时改写 unityLibrary 清单（#299）：关闭系统备份（补丁状态与 GM 档不随备份迁到别的设备），
    /// 允许明文访问 HTTP 补丁站，并显式声明震动权限（触感走 JNI，不靠 Handheld.Vibrate 引用自动带出）。
    /// launcher 清单不写这些属性，Gradle 合并后以这里为准。改写幂等，重复执行结果相同。
    /// </summary>
    public sealed class AndroidManifestPatch : IPostGenerateGradleAndroidProject
    {
        private const string ANDROID_NS = "http://schemas.android.com/apk/res/android";

        public static readonly string[] Permissions = { "android.permission.VIBRATE" };

        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(manifest))
            {
                throw new BuildFailedException($"找不到 unityLibrary 清单，无法写入 allowBackup、明文与震动权限：{manifest}");
            }
            File.WriteAllText(manifest, Apply(File.ReadAllText(manifest)), new UTF8Encoding(false));
        }

        /// <summary>返回改写后的清单文本。</summary>
        public static string Apply(string xml)
        {
            var document = new XmlDocument { PreserveWhitespace = true };
            document.LoadXml(xml);
            var manifest = document.DocumentElement;
            if (manifest?.Name != "manifest" || !(manifest["application"] is XmlElement application))
            {
                throw new BuildFailedException("unityLibrary 清单缺 <manifest> 或 <application>");
            }
            string prefix = manifest.GetPrefixOfNamespace(ANDROID_NS);
            if (string.IsNullOrEmpty(prefix))
            {
                throw new BuildFailedException("unityLibrary 清单没有声明 android 命名空间");
            }

            SetAndroidAttribute(application, prefix, "allowBackup", "false");
            SetAndroidAttribute(application, prefix, "usesCleartextTraffic", "true");
            foreach (string permission in Permissions)
            {
                if (HasPermission(manifest, permission))
                {
                    continue;
                }
                var element = document.CreateElement("uses-permission");
                SetAndroidAttribute(element, prefix, "name", permission);
                manifest.InsertBefore(element, application);
                manifest.InsertBefore(document.CreateWhitespace("\n  "), application);
            }
            return document.OuterXml;
        }

        private static bool HasPermission(XmlElement manifest, string permission)
        {
            foreach (XmlNode node in manifest.ChildNodes)
            {
                if (node is XmlElement element && element.Name == "uses-permission" && element.GetAttribute("name", ANDROID_NS) == permission)
                {
                    return true;
                }
            }
            return false;
        }

        private static void SetAndroidAttribute(XmlElement element, string prefix, string name, string value)
        {
            var attribute = element.GetAttributeNode(name, ANDROID_NS);
            if (attribute == null)
            {
                attribute = element.OwnerDocument.CreateAttribute(prefix, name, ANDROID_NS);
                element.Attributes.Append(attribute);
            }
            attribute.Value = value;
        }
    }
}
