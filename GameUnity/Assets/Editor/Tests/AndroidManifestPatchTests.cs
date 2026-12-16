using System;
using System.IO;
using System.Linq;
using System.Xml;
using NUnit.Framework;
using UnityEditor.Build;

namespace DGame.Tests
{
    /// <summary>
    /// Android 清单回调（#299）：对一份按 B1 出包时 Unity 生成的 unityLibrary 清单删减的样例改写，
    /// 断言 allowBackup 关闭、允许明文、震动权限只声明一次，其余内容不变，重复改写结果相同。
    /// </summary>
    public class AndroidManifestPatchTests
    {
        private const string ANDROID_NS = "http://schemas.android.com/apk/res/android";

        // B1 生成的清单去掉 VIBRATE（模拟删掉 Handheld.Vibrate 引用之后），application 带一个已有的 allowBackup="true"。
        private const string SAMPLE = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\" xmlns:tools=\"http://schemas.android.com/tools\">\n" +
            "  <uses-permission android:name=\"android.permission.INTERNET\" />\n" +
            "  <uses-permission android:name=\"android.permission.ACCESS_NETWORK_STATE\" />\n" +
            "  <uses-feature android:glEsVersion=\"0x00030000\" />\n" +
            "  <application android:enableOnBackInvokedCallback=\"true\" android:extractNativeLibs=\"true\" android:allowBackup=\"true\">\n" +
            "    <meta-data android:name=\"unity.splash-mode\" android:value=\"0\" />\n" +
            "    <activity android:name=\"com.unity3d.player.UnityPlayerActivity\" android:screenOrientation=\"portrait\" android:exported=\"true\" />\n" +
            "  </application>\n" +
            "</manifest>";

        [Test]
        public void AndroidManifestPatchDisablesBackupAllowsCleartextAndDeclaresVibrateOnce()
        {
            string patched = AndroidManifestPatch.Apply(SAMPLE);
            var manifest = Load(patched);
            var application = (XmlElement)manifest.SelectSingleNode("application");
            Assert.That(application.GetAttribute("allowBackup", ANDROID_NS), Is.EqualTo("false"));
            Assert.That(application.GetAttribute("usesCleartextTraffic", ANDROID_NS), Is.EqualTo("true"));
            Assert.That(application.GetAttribute("extractNativeLibs", ANDROID_NS), Is.EqualTo("true"), "原有属性保留");
            Assert.That(patched, Does.Contain("android:allowBackup=\"false\"").And.Contain("android:usesCleartextTraffic=\"true\""), "沿用清单里的 android 前缀");
            Assert.That(Permissions(manifest), Is.EqualTo(new[]
            {
                "android.permission.INTERNET", "android.permission.ACCESS_NETWORK_STATE", "android.permission.VIBRATE",
            }));
            Assert.That(application.SelectNodes("activity|meta-data").Count, Is.EqualTo(2), "其余节点不动");

            Assert.That(AndroidManifestPatch.Apply(patched), Is.EqualTo(patched), "重复改写结果相同");
        }

        [Test]
        public void AndroidManifestPatchRewritesTheUnityLibraryManifestFileAndFailsTheBuildWithoutIt()
        {
            string root = Path.Combine(Path.GetTempPath(), "dgame-manifest-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.Throws<BuildFailedException>(() => new AndroidManifestPatch().OnPostGenerateGradleAndroidProject(root), "找不到清单就让构建失败，不出带备份的包");

                string path = Path.Combine(root, "src", "main", "AndroidManifest.xml");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, SAMPLE);
                new AndroidManifestPatch().OnPostGenerateGradleAndroidProject(root);
                Assert.That(File.ReadAllText(path), Is.EqualTo(AndroidManifestPatch.Apply(SAMPLE)));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        private static XmlElement Load(string xml)
        {
            var document = new XmlDocument();
            document.LoadXml(xml);
            return document.DocumentElement;
        }

        private static string[] Permissions(XmlElement manifest) =>
            manifest.SelectNodes("uses-permission").Cast<XmlElement>().Select(e => e.GetAttribute("name", ANDROID_NS)).ToArray();
    }
}
