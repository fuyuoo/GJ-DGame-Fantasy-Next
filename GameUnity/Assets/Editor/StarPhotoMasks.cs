using System;
using System.Collections.Generic;
using System.IO;
using GameLogic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把日程照片的着色范围烤成遮罩图，连同范围写进材质 StarPhoto。轮廓改了才要重新生成：菜单 DGame Tools/日程/生成照片遮罩。
/// 轮廓取自策划版首演脚本和 performance.js 的 photo，坐标是图上像素，左上为原点。
/// </summary>
public static class StarPhotoMasks
{
    private const string TEXTURES = "Assets/AssetArt/Effects/Textures/StarPhoto_";
    private const string MATERIAL = "Assets/BundleAssets/Materials/StarPhoto.mat";
    private const int PHOTO = 1254;

    // 第 1 天合影里的星棒。
    private static readonly Vector2[] s_crystal = StarOutline.Flatten("M 648 748 Q 657 748 660 759 L 703 855 L 816 873 Q 834 876 820 893 L 741 965 " +
        "L 755 1060 Q 758 1085 732 1075 L 648 1031 L 560 1073 Q 533 1084 538 1057 L 552 963 L 477 893 Q 466 877 491 873 L 594 856 " +
        "L 636 760 Q 640 748 648 748 Z", 6);

    // 第 6 天顺着三人头发外缘的观众席。
    private static readonly Vector2[] s_stands = StarOutline.Flatten("M 0 0 L 1254 0 L 1254 676 L 1046 614 C 1059 520 944 431 868 434 " +
        "C 813 435 728 476 707 550 Q 628 486 547 536 Q 468 422 406 521 L 388 516 C 365 407 182 451 222 588 L 203 615 L 0 682 Z", 12);

    // 第 6 天的星形灯罩，以灯心为原点。
    private static readonly Vector2[] s_lamp = StarOutline.Flatten("M -4 -108 Q 0 -113 4 -108 L 33 -40 L 107 -31 Q 114 -30 107 -24 L 52 24 L 67 89 " +
        "Q 69 95 61 92 L 0 61 L -61 92 Q -69 95 -67 89 L -52 24 L -107 -24 Q -114 -30 -107 -31 L -33 -40 Z", 3);
    private static readonly Vector2 s_lampCenter = new(640, 1010);

    // 第 4 天的嘴唇：品牌大片、试妆镜。
    private static readonly Vector2[] s_coverLips = StarOutline.Flatten("M 668 497 C 712 504 745 466 768 471 Q 773 472 780 465 Q 787 457 801 451 " +
        "C 799 473 798 495 783 505 C 744 532 708 506 668 497 Z", 24);
    private static readonly Vector2[] s_mirrorLips = StarOutline.Flatten("M 430 785 C 456 805 489 776 510 779 Q 518 783 532 774 C 548 767 565 776 582 754 " +
        "C 573 769 565 805 542 817 Q 513 833 483 819 C 462 809 450 795 430 785 Z", 24);

    // 第 1 天选色的水晶星。
    private static readonly Vector2[] s_jewel =
    {
        new(420, 317), new(450, 393), new(537, 395), new(471, 442), new(492, 522),
        new(420, 473), new(350, 522), new(369, 441), new(305, 395), new(391, 393)
    };

    [MenuItem("DGame Tools/日程/生成照片遮罩")]
    public static void Generate()
    {
        var crystalArea = new RectInt(470, 744, 362, 344);
        var crystal = Cover(s_crystal, crystalArea);
        var crystalEdge = Ring(s_crystal, crystalArea, 1.7f);
        // 观众席在这一行以上整行都是，不用存。
        var standsArea = new RectInt(0, 420, PHOTO, 262);
        var stands = Cover(s_stands, standsArea);
        var lampArea = new RectInt(522, 894, 236, 216);
        var lampLine = Around(s_lamp, s_lampCenter, 0);

        var material = AssetDatabase.LoadAssetAtPath<Material>(MATERIAL);
        if (material == null)
        {
            material = new Material(Shader.Find("DGame/StarPhoto"));
            AssetDatabase.CreateAsset(material, MATERIAL);
        }
        Save(material, "Crystal", crystalArea, crystal, crystalEdge);
        Save(material, "Stands", standsArea, stands);
        Save(material, "Lamp", lampArea, Cover(lampLine, lampArea), Ring(lampLine, lampArea, 2));
        SaveLips(material, "Lip", s_coverLips, StarLipColor.CoverArea);
        SaveLips(material, "MirrorLip", s_mirrorLips, StarLipColor.MirrorArea);
        // 水晶星连轮廓也按到边的距离算，描边宽 3.4 像素。
        var jewel = Distances(s_jewel, StarJewel.Area);
        Save(material, "Jewel", StarJewel.Area, Stroke(jewel, 0), Stroke(Array.ConvertAll(jewel, Mathf.Abs), 3.4f));
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);
    }

    // 策划版沿唇线描 7 像素和 3 像素两道，先烤好，着色还没用。
    private static void SaveLips(Material material, string name, Vector2[] outline, RectInt area)
    {
        var away = Array.ConvertAll(Distances(outline, area), Mathf.Abs);
        Save(material, name, area, Cover(outline, area), Stroke(away, 7), Stroke(away, 3));
    }

    // 依次放进红、绿、蓝三个通道。
    private static void Save(Material material, string name, RectInt area, float[] red, float[] green = null, float[] blue = null)
    {
        string path = TEXTURES + name + ".png";
        var image = new Texture2D(area.width, area.height, TextureFormat.RGB24, false);
        var pixels = new Color[area.width * area.height];
        for (int i = 0; i < pixels.Length; i++)
        {
            // 数组首行在上，纹理首行在下。
            int row = area.height - 1 - i / area.width;
            pixels[row * area.width + i % area.width] = new Color(red[i], green?[i] ?? 0, blue?[i] ?? 0);
        }
        image.SetPixels(pixels);
        File.WriteAllBytes(path, image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);
        AssetDatabase.ImportAsset(path);

        // 覆盖比例要原样取到：不压缩、不缩放、不插值。
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = false;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.mipmapEnabled = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        foreach (string platform in new[] { "Standalone", "Android" })
        {
            var settings = importer.GetPlatformTextureSettings(platform);
            settings.overridden = true;
            settings.format = green == null ? TextureImporterFormat.R8 : blue == null ? TextureImporterFormat.RG16 : TextureImporterFormat.RGB24;
            importer.SetPlatformTextureSettings(settings);
        }
        importer.SaveAndReimport();

        material.SetTexture($"_{name}Mask", AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        if (material.HasProperty($"_{name}Area")) material.SetVector($"_{name}Area", new Vector4(area.x, area.y, area.width, area.height));
    }

    /// <summary>整圈移到 <paramref name="center"/>，再外扩 <paramref name="grow"/> 像素，负数是内缩。轮廓按画面上的顺时针给出。</summary>
    private static Vector2[] Around(Vector2[] outline, Vector2 center, float grow)
    {
        int count = outline.Length;
        var moved = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            var along = (outline[(i + 1) % count] - outline[(i + count - 1) % count]).normalized;
            moved[i] = outline[i] + new Vector2(center.x + along.y * grow, center.y - along.x * grow);
        }
        return moved;
    }

    // 描边是外扩和内缩两圈之间的部分。
    private static float[] Ring(Vector2[] outline, RectInt area, float width)
    {
        float[] wide = Cover(Around(outline, Vector2.zero, width), area), narrow = Cover(Around(outline, Vector2.zero, -width), area);
        for (int i = 0; i < wide.Length; i++) wide[i] = Mathf.Max(0, wide[i] - narrow[i]);
        return wide;
    }

    // 各像素被多边形盖住的比例，每行四条子扫描线，首行在上。轮廓超出范围就报错，免得少画一角；只有观众席越过上边。
    private static float[] Cover(Vector2[] outline, RectInt area)
    {
        // 贴着图边的直线折点会有极小误差。
        const float SLACK = .01f;
        foreach (var point in outline)
            if (point.x < area.xMin - SLACK || point.x > area.xMax + SLACK || point.y > area.yMax + SLACK || point.y < area.yMin - SLACK && outline != s_stands)
                throw new InvalidOperationException($"轮廓点 {point} 超出遮罩范围 {area}");
        var cover = new float[area.width * area.height];
        var hits = new List<float>();
        for (int row = 0; row < area.height; row++)
            for (int sub = 0; sub < 4; sub++)
            {
                float line = area.y + row + (sub + .5f) / 4;
                hits.Clear();
                var a = outline[^1];
                foreach (var b in outline)
                {
                    if (a.y > line != b.y > line) hits.Add(a.x + (b.x - a.x) * (line - a.y) / (b.y - a.y) - area.x);
                    a = b;
                }
                hits.Sort();
                for (int i = 1; i < hits.Count; i += 2)
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(hits[i - 1])); x < hits[i] && x < area.width; x++)
                        cover[row * area.width + x] += .25f * (Mathf.Min(x + 1, hits[i]) - Mathf.Max(x, hits[i - 1]));
            }
        return cover;
    }

    // 离边线 width / 2 以内算盖住，边上一个像素宽的过渡。
    private static float[] Stroke(float[] distances, float width) =>
        Array.ConvertAll(distances, distance => Mathf.Clamp01(width * .5f + .5f - distance));

    // 各像素中心到轮廓的距离，里面为负，首行在上。
    private static float[] Distances(Vector2[] outline, RectInt area)
    {
        var distances = new float[area.width * area.height];
        for (int i = 0; i < distances.Length; i++)
        {
            var p = new Vector2(area.x + i % area.width + .5f, area.y + i / area.width + .5f);
            bool inside = false;
            float nearest = float.MaxValue;
            var a = outline[^1];
            foreach (var b in outline)
            {
                var side = b - a;
                float along = Mathf.Clamp01(Vector2.Dot(p - a, side) / side.sqrMagnitude);
                nearest = Mathf.Min(nearest, (p - a - side * along).sqrMagnitude);
                if (a.y > p.y != b.y > p.y && p.x < a.x + side.x * (p.y - a.y) / side.y) inside = !inside;
                a = b;
            }
            distances[i] = Mathf.Sqrt(nearest) * (inside ? -1 : 1);
        }
        return distances;
    }
}
