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

        // 不压缩的例外，都是合计约 0.14 MB 的细条和小渐变图；原因见 asset-import.md，增减时两处一起改。
        private static readonly HashSet<string> s_uncompressedRaw = new HashSet<string>
        {
            "StarDiary_Fill", "StarDiary_Fade", "StarDiary_Sweep", "BigBg_lineup", "BigBg_linedown", "cp_s_slider1_new", "cp_s_slider2_new"
        };

        /// <summary>UIRaw/Raw 的图不进图集，Android 上会落成未压缩格式时返回说明，否则返回 null。</summary>
        public static string AndroidCompressionViolation(TextureImporter importer)
        {
            if (s_uncompressedRaw.Contains(Path.GetFileNameWithoutExtension(importer.assetPath))) return null;
            var android = importer.GetPlatformTextureSettings("Android");
            string format = android.format.ToString();
            if (android.overridden && format.StartsWith("ASTC_", StringComparison.Ordinal)) return null;
            // ETC2（含自动格式）只能压边长为 4 的倍数的图，其余会落成 RGBA32。
            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            bool etc = android.overridden
                ? format.StartsWith("ETC", StringComparison.Ordinal)
                : importer.textureCompression != TextureImporterCompression.Uncompressed;
            return etc && width % 4 == 0 && height % 4 == 0
                ? null
                : importer.assetPath + "：" + width + "×" + height + " 在 Android 上没有压缩";
        }
    }
}
