using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Sprites;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.U2D;

namespace DGame
{
    /// <summary>
    /// 串图排查：按当前活动平台打包图名所在的图集，导出包内区域、对齐的源图和元数据。
    /// 编辑模式下 SpriteAtlas.GetSprite 返回未打包的图，包内位置取 SpriteUtility 的图集 UV；
    /// 只读图集与导入设置，打包缓存在 Library 下。经 script_eval 调用。
    /// </summary>
    public static class AtlasRegionExport
    {
        public const string ATLAS_DIR = "Assets/AssetArt/Atlas";

        [Serializable]
        public class RectData
        {
            public int x, y, width, height;
        }

        [Serializable]
        public class BorderData
        {
            public float left, bottom, right, top;
        }

        [Serializable]
        public class Report
        {
            public string sprite;
            public string spritePath;
            public string atlas;
            public string platform;
            public int textureWidth;
            public int textureHeight;
            public string textureFormat;
            /// <summary>包内矩形，图集纹理像素坐标，原点在左下。</summary>
            public RectData rect;
            public string rotation;
            /// <summary>源图像素到包内像素的线性部分 [a, b, c, d]：包内 x = a·源x + b·源y + tx，y = c·源x + d·源y + ty。</summary>
            public int[] transform;
            public string packingMode;
            public string meshType;
            public BorderData border;
            public int padding;
            public int margin;
            /// <summary>矩形内源图 alpha 为 0、包内 alpha &gt; 0 的像素数。</summary>
            public int foreignAny;
            /// <summary>矩形内源图 alpha 为 0、包内 alpha ≥ 128 的像素数。</summary>
            public int foreignOpaque;
            /// <summary>矩形外第一圈里包内 alpha ≥ 128 的像素数。</summary>
            public int outerRingOpaque;
        }

        /// <summary>导出 &lt;图名&gt;-packed.png、&lt;图名&gt;-source.png、&lt;图名&gt;.json 到 outDir，返回摘要文本。</summary>
        public static string Export(string spriteName, string outDir, int margin = 8)
        {
            if (margin < 0)
                throw new ArgumentOutOfRangeException(nameof(margin), margin, "margin 不能为负");

            var (atlasPath, spritePath) = Locate(spriteName);
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
            var target = EditorUserBuildSettings.activeBuildTarget;
            SpriteAtlasUtility.PackAtlases(new[] { atlas }, target, false);

            // 打包后源 Sprite 资源不一定立刻带上图集数据，GetSprite 的副本带（rect、texture 仍是源图）。
            var sprite = atlas.GetSprite(spriteName);
            try
            {
                return Export(sprite, atlas, atlasPath, spritePath, target, outDir, margin);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sprite);
            }
        }

        private static string Export(Sprite sprite, SpriteAtlas atlas, string atlasPath, string spritePath, BuildTarget target, string outDir, int margin)
        {
            var spriteName = Path.GetFileNameWithoutExtension(spritePath);
            var atlasTex = SpriteUtility.GetSpriteTexture(sprite, true);
            if (atlasTex == null || atlasTex == sprite.texture)
                throw new InvalidOperationException($"{spriteName} 打包后没有拿到图集纹理（{atlasPath}，{target}）");

            var (a, b, c, d, tx, ty) = SolveTransform(sprite, atlasTex);
            var rect = TransformRect(sprite.rect, a, b, c, d, tx, ty);

            var packed = ReadPixels(atlasTex);
            var source = ReadPixels(sprite.texture);
            int srcW = sprite.texture.width, atlasW = atlasTex.width, atlasH = atlasTex.height;
            var spriteRect = sprite.rect;

            int canvasW = rect.width + 2 * margin, canvasH = rect.height + 2 * margin;
            var packedCanvas = new Color32[canvasW * canvasH];
            var sourceCanvas = new Color32[canvasW * canvasH];
            int foreignAny = 0, foreignOpaque = 0, outerRingOpaque = 0;

            for (var cy = 0; cy < canvasH; cy++)
            for (var cx = 0; cx < canvasW; cx++)
            {
                int ax = rect.x - margin + cx, ay = rect.y - margin + cy;
                var inAtlas = ax >= 0 && ay >= 0 && ax < atlasW && ay < atlasH;
                var p = inAtlas ? packed[ay * atlasW + ax] : default;
                packedCanvas[cy * canvasW + cx] = p;

                // 包内像素中心反算源像素：线性部分是 ±1 的正交阵，逆为转置。
                float qx = ax + 0.5f - tx, qy = ay + 0.5f - ty;
                var sx = Mathf.FloorToInt(a * qx + c * qy);
                var sy = Mathf.FloorToInt(b * qx + d * qy);
                var inSprite = sx >= spriteRect.xMin && sx < spriteRect.xMax && sy >= spriteRect.yMin && sy < spriteRect.yMax;
                var s = inSprite ? source[sy * srcW + sx] : default;
                sourceCanvas[cy * canvasW + cx] = s;

                bool inRect = ax >= rect.x && ax < rect.x + rect.width && ay >= rect.y && ay < rect.y + rect.height;
                if (inRect)
                {
                    if (s.a == 0 && p.a > 0) foreignAny++;
                    if (s.a == 0 && p.a >= 128) foreignOpaque++;
                }
                else if (inAtlas && ax >= rect.x - 1 && ax <= rect.x + rect.width && ay >= rect.y - 1 && ay <= rect.y + rect.height && p.a >= 128)
                {
                    outerRingOpaque++;
                }
            }

            var importer = (TextureImporter)AssetImporter.GetAtPath(spritePath);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            var packing = atlas.GetPackingSettings();
            var border = sprite.border;
            var report = new Report
            {
                sprite = spriteName,
                spritePath = spritePath,
                atlas = atlasPath,
                platform = target.ToString(),
                textureWidth = atlasW,
                textureHeight = atlasH,
                textureFormat = atlasTex.format.ToString(),
                rect = rect,
                rotation = RotationName(a, b, c, d),
                transform = new[] { a, b, c, d },
                // 运行时 Sprite.packingMode：图集开紧密打包且网格为 Tight 时为 Tight，否则 Rectangle。
                packingMode = (packing.enableTightPacking && settings.spriteMeshType == SpriteMeshType.Tight
                    ? SpritePackingMode.Tight : SpritePackingMode.Rectangle).ToString(),
                meshType = settings.spriteMeshType.ToString(),
                border = new BorderData { left = border.x, bottom = border.y, right = border.z, top = border.w },
                padding = packing.padding,
                margin = margin,
                foreignAny = foreignAny,
                foreignOpaque = foreignOpaque,
                outerRingOpaque = outerRingOpaque,
            };

            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, spriteName + "-packed.png"), EncodePng(packedCanvas, canvasW, canvasH));
            File.WriteAllBytes(Path.Combine(outDir, spriteName + "-source.png"), EncodePng(sourceCanvas, canvasW, canvasH));
            File.WriteAllText(Path.Combine(outDir, spriteName + ".json"), JsonUtility.ToJson(report, true));

            return $"{spriteName} @ {atlasPath} [{report.platform} {report.textureFormat} {atlasW}x{atlasH}] " +
                   $"rect=({rect.x},{rect.y},{rect.width},{rect.height}) rotation={report.rotation} " +
                   $"packingMode={report.packingMode} meshType={report.meshType} padding={report.padding} " +
                   $"foreignAny={foreignAny} foreignOpaque={foreignOpaque} outerRingOpaque={outerRingOpaque} -> {Path.GetFullPath(outDir)}";
        }

        /// <summary>在 ATLAS_DIR 下的图集里按无扩展名文件名找图；找不到或重名时抛错并列出候选。</summary>
        private static (string atlasPath, string spritePath) Locate(string spriteName)
        {
            var entries = new List<(string atlasPath, string spritePath)>();
            foreach (var guid in AssetDatabase.FindAssets("t:SpriteAtlas", new[] { ATLAS_DIR }))
            {
                var atlasPath = AssetDatabase.GUIDToAssetPath(guid);
                var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
                foreach (var packable in atlas.GetPackables())
                {
                    var path = AssetDatabase.GetAssetPath(packable);
                    if (AssetDatabase.IsValidFolder(path))
                        entries.AddRange(AssetDatabase.FindAssets("t:Sprite", new[] { path })
                            .Select(g => (atlasPath, AssetDatabase.GUIDToAssetPath(g))));
                    else
                        entries.Add((atlasPath, path));
                }
            }

            var hits = entries.Where(e => Path.GetFileNameWithoutExtension(e.spritePath) == spriteName).Distinct().ToList();
            if (hits.Count == 1)
                return hits[0];

            if (hits.Count > 1)
                throw new ArgumentException($"图名 {spriteName} 出现在多个图集里：\n" +
                                            string.Join("\n", hits.Select(h => $"  {h.atlasPath} ← {h.spritePath}")));

            var similar = entries
                .Where(e => Path.GetFileNameWithoutExtension(e.spritePath).IndexOf(spriteName, StringComparison.OrdinalIgnoreCase) >= 0
                            || spriteName.IndexOf(Path.GetFileNameWithoutExtension(e.spritePath), StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(20).ToList();
            var hint = similar.Count > 0
                ? "相近的图：\n" + string.Join("\n", similar.Select(h => $"  {h.atlasPath} ← {h.spritePath}"))
                : $"{ATLAS_DIR} 下的图集：" + string.Join("、", entries.Select(e => Path.GetFileNameWithoutExtension(e.atlasPath)).Distinct());
            throw new ArgumentException($"图名 {spriteName} 不在 {ATLAS_DIR} 的任何图集里（按无扩展名文件名精确匹配，区分大小写）。{hint}");
        }

        /// <summary>用网格顶点的源 UV 与图集 UV 求源像素到包内像素的变换；线性部分取整到 ±1 / 0。</summary>
        private static (int a, int b, int c, int d, int tx, int ty) SolveTransform(Sprite sprite, Texture atlasTex)
        {
            var srcSize = new Vector2(sprite.texture.width, sprite.texture.height);
            var dstSize = new Vector2(atlasTex.width, atlasTex.height);
            var src = SpriteUtility.GetSpriteUVs(sprite, false).Select(uv => Vector2.Scale(uv, srcSize)).ToArray();
            var dst = SpriteUtility.GetSpriteUVs(sprite, true).Select(uv => Vector2.Scale(uv, dstSize)).ToArray();

            // 取三点：第 0 点、离它最远的点、与前两点围成面积最大的点。
            var i1 = Enumerable.Range(0, src.Length).OrderByDescending(i => (src[i] - src[0]).sqrMagnitude).First();
            var i2 = Enumerable.Range(0, src.Length).OrderByDescending(i => Mathf.Abs(Cross(src[i1] - src[0], src[i] - src[0]))).First();
            Vector2 p1 = src[i1] - src[0], p2 = src[i2] - src[0], q1 = dst[i1] - dst[0], q2 = dst[i2] - dst[0];
            var det = Cross(p1, p2);
            if (Mathf.Abs(det) < 1e-3f)
                throw new InvalidOperationException($"{sprite.name} 的网格顶点共线，求不出包内变换");

            // [q1 q2] = A [p1 p2]  =>  A = [q1 q2] [p1 p2]^-1
            var a = Mathf.RoundToInt((q1.x * p2.y - q2.x * p1.y) / det);
            var b = Mathf.RoundToInt((q2.x * p1.x - q1.x * p2.x) / det);
            var c = Mathf.RoundToInt((q1.y * p2.y - q2.y * p1.y) / det);
            var d = Mathf.RoundToInt((q2.y * p1.x - q1.y * p2.x) / det);
            var signedPermutation = b == 0 && c == 0 && Mathf.Abs(a) == 1 && Mathf.Abs(d) == 1
                                    || a == 0 && d == 0 && Mathf.Abs(b) == 1 && Mathf.Abs(c) == 1;
            if (!signedPermutation)
                throw new InvalidOperationException($"{sprite.name} 的包内变换不是 1:1（{a},{b},{c},{d}），可能是缩放的变体图集");

            var tx = Mathf.RoundToInt(dst[0].x - (a * src[0].x + b * src[0].y));
            var ty = Mathf.RoundToInt(dst[0].y - (c * src[0].x + d * src[0].y));
            return (a, b, c, d, tx, ty);
        }

        private static float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;

        private static RectData TransformRect(Rect r, int a, int b, int c, int d, int tx, int ty)
        {
            var xs = new List<float>();
            var ys = new List<float>();
            foreach (var p in new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMin, r.yMax), new Vector2(r.xMax, r.yMax) })
            {
                xs.Add(a * p.x + b * p.y + tx);
                ys.Add(c * p.x + d * p.y + ty);
            }

            int x = Mathf.RoundToInt(xs.Min()), y = Mathf.RoundToInt(ys.Min());
            return new RectData { x = x, y = y, width = Mathf.RoundToInt(xs.Max()) - x, height = Mathf.RoundToInt(ys.Max()) - y };
        }

        private static string RotationName(int a, int b, int c, int d)
        {
            if (b == 0 && c == 0)
                return (a == 1 ? d == 1 ? SpritePackingRotation.None : SpritePackingRotation.FlipVertical
                    : d == 1 ? SpritePackingRotation.FlipHorizontal : SpritePackingRotation.Rotate180).ToString();
            // SpritePackingRotation 没有 90° 的枚举值，方向看 transform。
            return "Rotate90";
        }

        /// <summary>经 GPU 拷贝读出像素（压缩、不可读的纹理也可用），RGBA 不做颜色空间转换。</summary>
        private static Color32[] ReadPixels(Texture tex)
        {
            var srgb = GraphicsFormatUtility.IsSRGBFormat(tex.graphicsFormat);
            var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32,
                srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var readback = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, !srgb);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                readback.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0, false);
                readback.Apply(false);
                return readback.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(readback);
            }
        }

        private static byte[] EncodePng(Color32[] pixels, int width, int height)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(false);
                return tex.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
