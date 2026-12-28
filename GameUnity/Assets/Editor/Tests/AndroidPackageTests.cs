using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.TestTools;

namespace DGame.Tests
{
    /// <summary>
    /// 安装包的桌面名、图标和裁剪名单（#727），以及构建失败时留下的结果文件（#367 R4）。都不出包。
    /// </summary>
    public class AndroidPackageTests
    {
        // 照 Unity 导出的 launcher/src/main/res/values/strings.xml。
        private const string STRINGS = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<resources>\n  <string name=\"app_name\">GameUnity</string>\n" +
            "  <string name=\"game_view_content_description\">Game view</string>\n</resources>";

        private string m_root;

        [SetUp]
        public void SetUp()
        {
            m_root = Path.Combine(Path.GetTempPath(), "dgame-package-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(m_root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(m_root, true);

        [TestCase("com.dgame.fantasy.qa", "Melody Merge")]
        [TestCase("com.dgame.fantasy.qa.smoke", "Melody Merge Smoke")]
        public void AppNameIsWrittenIntoTheAndroidProject(string applicationId, string expected)
        {
            string library = Path.Combine(m_root, "unityLibrary");
            string strings = Path.Combine(m_root, "launcher", "src", "main", "res", "values", "strings.xml");
            Assert.Throws<BuildFailedException>(() => AndroidAppName.Write(library, applicationId), "找不到文件就让构建失败，不出名字不对的包");

            Directory.CreateDirectory(Path.GetDirectoryName(strings));
            File.WriteAllText(strings, STRINGS);
            AndroidAppName.Write(library, applicationId);
            Assert.That(File.ReadAllText(strings), Is.EqualTo(STRINGS.Replace(">GameUnity<", $">{expected}<")), "只换名字，其余不动");
            AndroidAppName.Write(library, applicationId);
            Assert.That(File.ReadAllText(strings), Is.EqualTo(STRINGS.Replace(">GameUnity<", $">{expected}<")), "重复改写结果相同");
            Assert.That(PlayerSettings.productName, Is.EqualTo("GameUnity"), "productName 决定编辑器的本地存档目录，不能改");
        }

        [Test]
        public void AndroidIconsAreProvidedAtTheirExactSize()
        {
            foreach (var (kind, layers) in new[] { (AndroidPlatformIconKind.Adaptive, 2), (AndroidPlatformIconKind.Round, 1), (AndroidPlatformIconKind.Legacy, 1) })
            {
                foreach (var icon in PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind))
                {
                    var textures = icon.GetTextures().Where(texture => texture != null).ToArray();
                    Assert.That(textures, Has.Length.EqualTo(layers), $"{kind} {icon.width}");
                    foreach (var texture in textures)
                    {
                        Assert.That((texture.width, texture.height), Is.EqualTo((icon.width, icon.height)), $"{kind} {icon.width}：{texture.name} 不经缩放，小图标不糊");
                    }
                }
            }
        }

        [Test]
        public void LinkXmlKeepsOnlyExistingAssembliesAndTypes()
        {
            var link = new XmlDocument();
            link.Load(Path.Combine(Application.dataPath, "link.xml"));
            foreach (XmlElement entry in link.SelectNodes("linker/assembly"))
            {
                // 名字写错时裁剪器不报错，只是不保留。
                var assembly = Assembly.Load(entry.GetAttribute("fullname"));
                foreach (XmlElement type in entry.SelectNodes("type"))
                {
                    Assert.That(assembly.GetType(type.GetAttribute("fullname")), Is.Not.Null, type.GetAttribute("fullname"));
                }
            }
            var core = (XmlElement)link.SelectSingleNode("linker/assembly[@fullname='UnityEngine.CoreModule']");
            Assert.That(core.HasAttribute("preserve"), Is.False, "CoreModule 不整体保留");
        }

        [Test]
        public void FailedBuildLeavesTheSummaryAndTheFirstError()
        {
            string path = Path.Combine(m_root, "build-result.json");
            var before = ReleaseTools.LastPlayerSummary;
            try
            {
                LogAssert.Expect(LogType.Error, "第一条");
                LogAssert.Expect(LogType.Error, "第二条");
                bool ok = BuildResultFile.Run(path, () =>
                {
                    Debug.Log("普通日志");
                    Debug.LogError("第一条");
                    Debug.LogError("第二条");
                    ReleaseTools.LastPlayerSummary = default(BuildSummary);
                    return false;
                });
                Assert.That(ok, Is.False);
                var data = JObject.Parse(File.ReadAllText(path));
                Assert.That((bool)data["ok"], Is.False);
                Assert.That((string)data["firstError"], Is.EqualTo("第一条"));
                Assert.That(((JObject)data["summary"]).Properties().Select(p => p.Name), Is.EqualTo(new[] { "platform", "result", "errors", "warnings", "seconds" }));
                Assert.That((string)data["summary"]["result"], Is.EqualTo("Unknown"));

                Assert.Throws<InvalidOperationException>(() => BuildResultFile.Run(path, () => throw new InvalidOperationException("没走到打包")));
                data = JObject.Parse(File.ReadAllText(path));
                Assert.That((string)data["firstError"], Does.Contain("没走到打包"));
                Assert.That(data["summary"].Type, Is.EqualTo(JTokenType.Null), "不留上一次构建的摘要");

                Assert.That(BuildResultFile.Run(path, () => true), Is.True);
                data = JObject.Parse(File.ReadAllText(path));
                Assert.That((bool)data["ok"], Is.True);
                Assert.That(data["firstError"].Type, Is.EqualTo(JTokenType.Null));
            }
            finally
            {
                ReleaseTools.LastPlayerSummary = before;
            }
        }
    }
}
