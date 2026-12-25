using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 生成风柱的两张静态网格（前半、后半）。顶点位置都在原点，形状由着色器 <c>DGame/UI/MergeToolCyclone</c> 按通道里的参数算，
/// 类型编号与着色器一致。数量与系数照策划版 <c>v3/motion.js</c> 的 <c>windRibbon</c>、<c>windVeil</c>、<c>windStream</c>、<c>windBase</c>。
/// </summary>
public static class MergeToolCycloneMesh
{
    private const string FOLDER = "Assets/AssetArt/Effects/Meshes/";
    private const int RIBBON_STEPS = 144;
    // 图集底部渐变的行：0/1 薄纱青、粉，2/3 风眼青、粉，4 青缎，5 粉缎，6 金线。
    private const float CYAN_SILK = 4, PINK_SILK = 5, GOLD_SILK = 6;

    private sealed class Builder
    {
        private readonly List<Vector3> m_points = new();
        private readonly List<Color32> m_colors = new();
        private readonly List<Vector4> m_a = new(), m_b = new(), m_c = new();
        private readonly List<int> m_triangles = new();

        public int Add(Vector4 a, Vector4 b, Vector4 c, Color32 color)
        {
            m_points.Add(Vector3.zero);
            m_a.Add(a);
            m_b.Add(b);
            m_c.Add(c);
            m_colors.Add(color);
            return m_points.Count - 1;
        }

        /// <summary>两列等长的点连成带；<paramref name="point"/> 的第二个参数是 -1 或 1。</summary>
        public void Strip(int steps, Func<int, int, int> point)
        {
            int left = 0, right = 0;
            for (int i = 0; i <= steps; i++)
            {
                int nextLeft = point(i, -1), nextRight = point(i, 1);
                if (i > 0)
                    Quad(left, nextLeft, nextRight, right);
                (left, right) = (nextLeft, nextRight);
            }
        }

        public void Sprite(Func<float, float, int> corner) => Quad(corner(-1, -1), corner(1, -1), corner(1, 1), corner(-1, 1));

        private void Quad(int a, int b, int c, int d) => m_triangles.AddRange(new[] { a, b, c, a, c, d });

        public Mesh Build(string name)
        {
            // 画布按顶点包围盒判断遮挡关系：四个角各占一个不参与绘制的点，撑到风柱实际画到的范围。
            foreach (var corner in new[] { new Vector3(-420, -120), new Vector3(420, 700) })
            {
                Add(new Vector4(8, 0, 0, 8), Vector4.zero, Vector4.zero, new Color32(255, 255, 255, 0));
                m_points[^1] = corner;
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(m_points);
            mesh.SetColors(m_colors);
            mesh.SetUVs(0, m_a);
            mesh.SetUVs(1, m_b);
            mesh.SetUVs(2, m_c);
            mesh.SetTriangles(m_triangles, 0);
            return mesh;
        }
    }

    [MenuItem("DGame Tools/二合/生成风柱网格")]
    public static void Generate()
    {
        Save("MergeToolCycloneBack", builder =>
        {
            Base(builder);
            Veil(builder);
            Stream(builder);
        });
        Save("MergeToolCycloneFront", Stream);
        AssetDatabase.SaveAssets();
    }

    // 已有的资源就地更新，保留 GUID。
    private static void Save(string name, Action<Builder> fill)
    {
        var builder = new Builder();
        fill(builder);
        var mesh = builder.Build(name);
        string path = FOLDER + name + ".asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return;
        }
        EditorUtility.CopySerialized(mesh, existing);
        existing.name = name;
        EditorUtility.SetDirty(existing);
    }

    private static void Base(Builder builder)
    {
        Glow(builder, 1, 0, 39, 222, 65, "#381138", "#381138", 0.30f, false);
        Glow(builder, 1, 0, 34, 272, 272, "#75fff3", "#75fff3", 0.8f, false);
        var colors = new[] { Hex("#feffff", 0.80f), Hex("#75ffeb", 0.92f), Hex("#ffe4a6", 0.85f) };
        for (int i = 0; i < 8; i++)
        {
            int ring = i;
            builder.Strip(30, (step, side) => builder.Add(new Vector4(7, ring, step / 30f, side), Vector4.zero, Vector4.zero, colors[ring % 3]));
        }
        Glow(builder, 1, 0, -243, 335, 335, "#52ffea", "#ff84e7", 0.45f, true);
        Glow(builder, 1, -21, -459, 303, 303, "#89fff9", "#ffdb94", 0.49f, true);
    }

    private static void Glow(Builder builder, int cell, float x, float y, float width, float height, string cyan, string pink, float alpha, bool squash)
    {
        var other = Hex(pink, 1);
        builder.Sprite((cx, cy) => builder.Add(new Vector4(8, cx, cy, cell), new Vector4(x, y, width, height),
            new Vector4(other.r / 255f, other.g / 255f, other.b / 255f, squash ? 1 : 0), Hex(cyan, alpha)));
    }

    private static void Veil(Builder builder)
    {
        var white = new Color32(255, 255, 255, 255);
        builder.Strip(42, (i, side) => builder.Add(new Vector4(4, i / 42f, side * 0.5f + 0.5f, 0), Vector4.zero, Vector4.zero, white));
        // 顶盖：上沿鼓起的一条。
        builder.Strip(20, (i, side) => builder.Add(new Vector4(4, 1, i / 20f, side < 0 ? 0 : 1), Vector4.zero, Vector4.zero, white));
        builder.Strip(56, (i, side) => builder.Add(new Vector4(5, i / 56f * Mathf.PI * 2, side < 0 ? 0 : 1, 0), Vector4.zero, Vector4.zero, white));
        for (int j = 0; j < 6; j++)
        {
            int ring = j;
            var color = Hex(ring % 2 == 1 ? "#a4ffff" : "#73e6e7", 1);
            builder.Strip(34, (i, side) => builder.Add(new Vector4(6, ring, i / 34f, side), Vector4.zero, Vector4.zero, color));
        }
    }

    private static void Stream(Builder builder)
    {
        Ribbon(builder, 3.18f, 0.16f, 43, CYAN_SILK, PINK_SILK, 0);
        Ribbon(builder, 2.56f, 2.74f, 22, PINK_SILK, CYAN_SILK, 13);
        Ribbon(builder, 3.18f, 1.74f, 5.1f, GOLD_SILK, GOLD_SILK, 20);
        var white = new Color32(255, 255, 255, 255);
        for (int i = 0; i < 26; i++)
        {
            var path = new Vector4(Rand(i + 83), Rand(i + 143), Rand(i), 25 + 65 * Rand(i + 37));
            var color = Hex(i % 3 == 0 ? "#ffe1a6" : "#c0fcff", 1);
            float width = 2.4f + Rand(i) * 2.8f, size = 0.49f + 0.37f * Rand(i + 43);
            builder.Strip(14, (step, side) => builder.Add(new Vector4(1, step, side, width), path, Vector4.zero, color));
            if (i % 3 == 0)
                builder.Sprite((x, y) => builder.Add(new Vector4(2, x, y, 0), path, new Vector4(size, 0, 0, 0), new Color32(255, 255, 255, 209)));
        }
        var confetti = new[] { Hex("#ff82ba", 1), Hex("#fff5ac", 1), Hex("#b1fff7", 1) };
        for (int i = 0; i < 58; i++)
        {
            bool star = i % 6 == 1;
            var path = new Vector4(Rand(i + 6), 0.3f + 0.36f * Rand(i + 50), 5 + 3 * Rand(i), 26 + 119 * Rand(i + 11));
            var look = new Vector4(i * 3.7f, 0.6f + 0.6f * Rand(i + 52), star ? 1 : 0, 0);
            var color = star ? Hex("#ffef8b", 1) : confetti[i % 3];
            builder.Sprite((x, y) => builder.Add(new Vector4(3, x, y, 0), path, look, color));
        }
    }

    private static void Ribbon(Builder builder, float turns, float offset, float width, float cyanRow, float pinkRow, float expansion) =>
        builder.Strip(RIBBON_STEPS, (i, side) => builder.Add(new Vector4(0, i / (float)RIBBON_STEPS, side, 0),
            new Vector4(turns, offset, width, expansion), new Vector4(cyanRow, pinkRow, 0, 0), new Color32(255, 255, 255, 255)));

    // 策划版的固定伪随机，与 GameLogic 的 MergeToolWindPlan.Random 相同；那边是 internal，这里看不到。
    private static float Rand(int seed)
    {
        double value = Math.Sin(seed * 345.618 + 15) * 4528.14 % 1;
        return (float)((value + 1) % 1);
    }

    private static Color32 Hex(string text, float alpha)
    {
        ColorUtility.TryParseHtmlString(text, out var color);
        color.a = alpha;
        return color;
    }
}
