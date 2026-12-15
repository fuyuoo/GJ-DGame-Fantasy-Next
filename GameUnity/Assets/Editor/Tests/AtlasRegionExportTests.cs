using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.U2D;
using Object = UnityEngine.Object;

namespace DGame.Tests
{
    /// <summary>
    /// 图集区域导出 DGame.AtlasRegionExport（Assembly-CSharp-Editor，测试程序集不能直接引用，反射调用）。
    /// 包内矩形的预期取打包后图集 GetSprite 的图集 UV 包围盒：编辑模式下 GetSprite 的 textureRect 仍是源图矩形。
    /// 像素计数只记录，不断言。输出写到工程 Temp/ 下，用后删除。
    /// </summary>
    public class AtlasRegionExportTests
    {
        private const string SPRITE = "MelodyGiftStand";
        private const string ATLAS = "Assets/AssetArt/Atlas/Atlas_MergeBoard.spriteatlasv2";
        private const int MARGIN = 8;

        private static readonly MethodInfo s_export = Type.GetType("DGame.AtlasRegionExport, Assembly-CSharp-Editor", true)
            .GetMethod("Export", BindingFlags.Public | BindingFlags.Static);

        [Serializable]
        private class Rect
        {
            public int x, y, width, height;
        }

        [Serializable]
        private class Report
        {
            public string atlas;
            public string platform;
            public string textureFormat;
            public Rect rect;
            public string rotation;
            public int foreignAny, foreignOpaque, outerRingOpaque;
        }

        private string m_outDir;

        [SetUp]
        public void SetUp() => m_outDir = $"Temp/AtlasRegionExportTests_{Guid.NewGuid():N}";

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(m_outDir))
                Directory.Delete(m_outDir, true);
        }

        [Test]
        public void ExportsPackedRectOfAtlasSprite()
        {
            var summary = Export(SPRITE, m_outDir, MARGIN);

            var report = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(m_outDir, SPRITE + ".json")));
            Assert.That(report.atlas, Is.EqualTo(ATLAS));
            Assert.That(report.platform, Is.EqualTo(EditorUserBuildSettings.activeBuildTarget.ToString()));

            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(ATLAS);
            var packedSprite = atlas.GetSprite(SPRITE);
            try
            {
                var atlasTex = UnityEditor.Sprites.SpriteUtility.GetSpriteTexture(packedSprite, true);
                var pixels = UnityEditor.Sprites.SpriteUtility.GetSpriteUVs(packedSprite, true)
                    .Select(uv => new Vector2(uv.x * atlasTex.width, uv.y * atlasTex.height)).ToArray();
                int xMin = Mathf.RoundToInt(pixels.Min(p => p.x)), yMin = Mathf.RoundToInt(pixels.Min(p => p.y));
                int xMax = Mathf.RoundToInt(pixels.Max(p => p.x)), yMax = Mathf.RoundToInt(pixels.Max(p => p.y));
                Assert.That(new[] { report.rect.x, report.rect.y, report.rect.width, report.rect.height },
                    Is.EqualTo(new[] { xMin, yMin, xMax - xMin, yMax - yMin }), "json 的包内矩形等于打包后图集里这张图的位置");
                Assert.That(report.textureFormat, Is.EqualTo(atlasTex.format.ToString()));
            }
            finally
            {
                Object.DestroyImmediate(packedSprite);
            }

            var png = new Texture2D(2, 2);
            try
            {
                Assert.That(png.LoadImage(File.ReadAllBytes(Path.Combine(m_outDir, SPRITE + "-packed.png"))), Is.True);
                Assert.That(new[] { png.width, png.height },
                    Is.EqualTo(new[] { report.rect.width + 2 * MARGIN, report.rect.height + 2 * MARGIN }), "packed PNG 为矩形加 2×margin");
                Assert.That(png.LoadImage(File.ReadAllBytes(Path.Combine(m_outDir, SPRITE + "-source.png"))), Is.True);
                Assert.That(new[] { png.width, png.height },
                    Is.EqualTo(new[] { report.rect.width + 2 * MARGIN, report.rect.height + 2 * MARGIN }), "source PNG 与 packed 同一画布");
            }
            finally
            {
                Object.DestroyImmediate(png);
            }

            Debug.Log($"[AtlasRegionExportTests] {summary}");
        }

        [Test]
        public void MissingSpriteNameThrowsWithHint()
        {
            var e = Assert.Throws<ArgumentException>(() => Export("MelodyGiftStand_NotExist", m_outDir, MARGIN));
            StringAssert.Contains("MelodyGiftStand_NotExist", e.Message);
            StringAssert.Contains("Atlas_MergeBoard", e.Message, "提示里列出相近图所在的图集");
            StringAssert.Contains("MelodyGiftStand.png", e.Message, "提示里列出相近的图");
            Assert.That(Directory.Exists(m_outDir), Is.False, "出错时不写文件");
        }

        private static string Export(string spriteName, string outDir, int margin)
        {
            try
            {
                return (string)s_export.Invoke(null, new object[] { spriteName, outDir, margin });
            }
            catch (TargetInvocationException e)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }
    }
}
