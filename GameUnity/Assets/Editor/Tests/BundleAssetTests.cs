using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using YooAsset.Editor;

namespace DGame.Tests
{
    public class BundleAssetTests
    {
        private const string RAW_FOLDER = "Assets/BundleAssets/UIRaw/Raw";
        private const string ATLAS_FOLDER = "Assets/BundleAssets/UIRaw/Atlas";
        private static readonly string[] s_uiRawFolders = { ATLAS_FOLDER, RAW_FOLDER };

        private static IEnumerable<string> FilesUnder(params string[] folders) =>
            AssetDatabase.FindAssets("", folders).Distinct().Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !AssetDatabase.IsValidFolder(path));

        /// <summary>资源包各收集器收集到的资源路径；收集器都按文件名寻址时，地址就是去掉扩展名的文件名。</summary>
        internal static List<string> CollectedPaths(AssetBundleCollectorPackage package)
        {
            var collectors = package.Groups.SelectMany(group => group.Collectors).ToList();
            Assert.That(collectors, Is.Not.Empty, package.PackageName + " 没有收集器");
            Assert.That(collectors.Where(c => c.AddressRuleName != nameof(AddressByFileName)).Select(c => c.CollectPath), Is.Empty,
                "收集器不再是 AddressByFileName，按文件名寻址的检查（地址唯一、DLL 字节地址）需要跟着调整");
            return FilesUnder(collectors.Select(c => c.CollectPath).ToArray())
                .Where(path => !DefaultIgnoreRule.IgnoreFileExtensions.Contains(Path.GetExtension(path))).ToList();
        }

        [Test]
        public void CollectedAssetAddressesAreUnique()
        {
            foreach (var package in AssetBundleCollectorSettingData.Setting.Packages.Where(p => p.EnableAddressable))
            {
                var paths = CollectedPaths(package);
                Assert.That(paths, Is.Not.Empty, package.PackageName + " 没有收集到资源");
                var duplicates = BundleAssetRules.DuplicateAddresses(paths);
                Assert.That(duplicates, Is.Empty, "资源地址就是文件名，重名资源请加功能前缀：\n" + string.Join("\n", duplicates));
            }
        }

        /// <summary>文件损坏或没有对应的导入器时，Unity 把它当成 DefaultAsset，运行时按原类型加载不到。</summary>
        [Test]
        public void CollectedAssetsAreImportedAsTheirType()
        {
            foreach (var package in AssetBundleCollectorSettingData.Setting.Packages.Where(p => p.EnableAddressable))
            {
                var paths = CollectedPaths(package);
                Assert.That(paths, Is.Not.Empty, package.PackageName + " 没有收集到资源");
                var untyped = paths.Where(path => AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(DefaultAsset)).ToList();
                Assert.That(untyped, Is.Empty, "没有按类型导入，检查文件是否损坏、扩展名是否正确：\n" + string.Join("\n", untyped));
            }
        }

        [Test]
        public void SameFileNameInTwoFoldersIsReportedWithBothPaths()
        {
            var duplicates = BundleAssetRules.DuplicateAddresses(new[]
            {
                "Assets/BundleAssets/UI/MainUI.prefab",
                "Assets/BundleAssets/UIRaw/Atlas/Common/icon_gold.png",
                "Assets/BundleAssets/UIRaw/Raw/Shop/icon_gold.jpg",
                "Assets/BundleAssets/Audios/click.wav"
            });
            Assert.That(duplicates, Has.Count.EqualTo(1));
            Assert.That(duplicates[0], Does.Contain("Assets/BundleAssets/UIRaw/Atlas/Common/icon_gold.png")
                .And.Contain("Assets/BundleAssets/UIRaw/Raw/Shop/icon_gold.jpg"));
        }

        [Test]
        public void UiRawTexturesFollowImportConvention()
        {
            var importers = FilesUnder(s_uiRawFolders).Select(AssetImporter.GetAtPath).OfType<TextureImporter>().ToList();
            Assert.That(importers, Is.Not.Empty, "UIRaw 下没有检查到图片");
            var violations = importers.SelectMany(BundleAssetRules.ImportViolations).ToList();
            Assert.That(violations, Is.Empty, "导入设置约定见 asset-import.md：\n" + string.Join("\n", violations));
        }

        [Test]
        public void AtlasSpritesUseFullRectMeshes()
        {
            var importers = FilesUnder(ATLAS_FOLDER).Select(AssetImporter.GetAtPath).OfType<TextureImporter>().ToList();
            Assert.That(importers, Is.Not.Empty, "UIRaw/Atlas 下没有检查到图片");
            var violations = importers.Select(BundleAssetRules.AtlasMeshViolation).Where(v => v != null).ToList();
            Assert.That(violations, Is.Empty, "图集小图改成整矩形网格，做法见 asset-import.md：\n" + string.Join("\n", violations));
        }

        [Test]
        public void RawTexturesAreCompressedOnAndroid()
        {
            var importers = FilesUnder(RAW_FOLDER).Select(AssetImporter.GetAtPath).OfType<TextureImporter>().ToList();
            Assert.That(importers, Is.Not.Empty, "UIRaw/Raw 下没有检查到图片");
            // Atlas 目录下路径含排除关键词的图不进图集（同图集工具的判断），要和 Raw 图一样自己压缩。
            importers.AddRange(FilesUnder(ATLAS_FOLDER)
                .Where(path => AtlasConfig.Instance.excludeKeywords.Any(key => path.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0))
                .Select(AssetImporter.GetAtPath).OfType<TextureImporter>());
            var violations = importers.Select(BundleAssetRules.AndroidCompressionViolation).Where(v => v != null).ToList();
            Assert.That(violations, Is.Empty, "加 Android 压缩设置，做法与例外见 asset-import.md：\n" + string.Join("\n", violations));
        }

        [Test]
        public void AutomaticFormatNeedsSidesDivisibleByFour()
        {
            string path = "Assets/Editor/Tests/ImportFixture" + Guid.NewGuid().ToString("N") + ".png";
            var texture = new Texture2D(6, 6);
            try
            {
                File.WriteAllBytes(path, texture.EncodeToPNG());
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.SaveAndReimport();
                Assert.That(BundleAssetRules.AndroidCompressionViolation(importer), Does.Contain(path).And.Contain("6×6"));

                var android = importer.GetPlatformTextureSettings("Android");
                android.overridden = true;
                android.format = TextureImporterFormat.ASTC_6x6;
                importer.SetPlatformTextureSettings(android);
                importer.SaveAndReimport();
                Assert.That(BundleAssetRules.AndroidCompressionViolation(importer), Is.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
                AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void TextureOffConventionIsReportedByField()
        {
            string path = "Assets/Editor/Tests/ImportFixture" + Guid.NewGuid().ToString("N") + ".png";
            var texture = new Texture2D(4, 4);
            try
            {
                File.WriteAllBytes(path, texture.EncodeToPNG());
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100;
                importer.sRGBTexture = true;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.maxTextureSize = 2048;
                importer.SaveAndReimport();
                Assert.That(BundleAssetRules.ImportViolations(importer), Is.Empty);

                importer.mipmapEnabled = true;
                importer.filterMode = FilterMode.Point;
                importer.SaveAndReimport();
                var violations = BundleAssetRules.ImportViolations(importer);
                Assert.That(violations, Has.Count.EqualTo(2));
                Assert.That(violations, Has.Some.Contains(path).And.Contains("mipmapEnabled"));
                Assert.That(violations, Has.Some.Contains(path).And.Contains("filterMode"));

                importer.textureType = TextureImporterType.Default;
                importer.SaveAndReimport();
                Assert.That(BundleAssetRules.ImportViolations(importer), Has.Some.Contains("textureType"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
                AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
