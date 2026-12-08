using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// BundleAssets 的资源地址与 UIRaw 图片导入约定，见 .agents/skills/dgame-dev/references/asset-import.md。
    /// </summary>
    public static class BundleAssetRules
    {
        public const int SPRITE_PIXELS_PER_UNIT = 100;
        public const int MAX_TEXTURE_SIZE = 2048;

        // 地址是不含扩展名的文件名；大小写不同也视为同名，避免在不区分大小写的文件系统上混淆。
        public static List<string> DuplicateAddresses(IEnumerable<string> assetPaths) =>
            assetPaths.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => "资源地址 " + group.Key + " 重复：" + string.Join("、", group.OrderBy(p => p, StringComparer.Ordinal)))
                .ToList();

        public static List<string> ImportViolations(TextureImporter importer)
        {
            var violations = new List<string>();

            void Expect<T>(string field, T actual, T expected)
            {
                if (!EqualityComparer<T>.Default.Equals(actual, expected))
                    violations.Add(importer.assetPath + "：" + field + " 应为 " + expected + "，实际 " + actual);
            }

            Expect("textureType", importer.textureType, TextureImporterType.Sprite);
            Expect("spriteImportMode", importer.spriteImportMode, SpriteImportMode.Single);
            Expect("spritePixelsPerUnit", importer.spritePixelsPerUnit, SPRITE_PIXELS_PER_UNIT);
            Expect("sRGBTexture", importer.sRGBTexture, true);
            Expect("mipmapEnabled", importer.mipmapEnabled, false);
            Expect("isReadable", importer.isReadable, false);
            Expect("filterMode", importer.filterMode, FilterMode.Bilinear);
            Expect("npotScale", importer.npotScale, TextureImporterNPOTScale.None);
            Expect("maxTextureSize", importer.maxTextureSize, MAX_TEXTURE_SIZE);
            return violations;
        }
    }
}
