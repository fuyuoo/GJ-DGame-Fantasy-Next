using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>第 4 天的唇色。试妆镜和品牌原画各有一套嘴唇轮廓，各烤一张遮罩；坐标都是图上像素，左上为原点。</summary>
    internal static class StarLipColor
    {
        internal const int MIRROR_WIDTH = 887, MIRROR_HEIGHT = 1774;

        /// <summary>试妆镜里嘴唇所在的范围。</summary>
        internal static RectInt MirrorArea => new(425, 742, 165, 100);
        /// <summary>品牌大片里嘴唇所在的范围。</summary>
        internal static RectInt CoverArea => new(662, 444, 146, 94);

        private static readonly int s_area = Shader.PropertyToID("_LipArea"), s_mirror = Shader.PropertyToID("_Mirror"),
            s_blend = Shader.PropertyToID("_Blend"), s_layer = Shader.PropertyToID("_Layer"),
            s_fromTone = Shader.PropertyToID("_FromTone"), s_fromLight = Shader.PropertyToID("_FromLight"), s_fromLayer = Shader.PropertyToID("_FromLayer");

        // 主色叠上去的浓度；第二项为 1 时用滤色，0 时用正片叠底；第三项为 1 表示涂了颜色。前三个色号逐色调过，再往后的都用最后一套。
        private static readonly Vector4[] s_layers = { new(.15f, 1, 1, 0), new(.33f, 0, 1, 0), new(.09f, 0, 1, 0) };

        /// <summary>
        /// 从没涂的原图画起，两种唇色按 <paramref name="progress"/>（0～1）混合。色号是 <paramref name="row"/> 里的下标，-1 是没涂的原唇。
        /// </summary>
        internal static void Paint(Material brush, Texture bare, RenderTexture image, MergeScheduleConfig row, int from, int to, float progress, bool mirror)
        {
            var area = mirror ? MirrorArea : CoverArea;
            brush.SetVector(StarBrush.Size, new Vector4(image.width, image.height, 0, 0));
            brush.SetVector(s_area, new Vector4(area.x, area.y, area.width, area.height));
            brush.SetFloat(s_mirror, mirror ? 1 : 0);
            Shade(brush, row, from, s_fromTone, s_fromLight, s_fromLayer);
            Shade(brush, row, to, StarBrush.Tone, StarBrush.Light, s_layer);
            brush.SetFloat(s_blend, progress);
            Graphics.Blit(bare, image, brush, StarBrush.LIPS);
        }

        private static void Shade(Material brush, MergeScheduleConfig row, int shade, int tone, int light, int layer)
        {
            brush.SetVector(layer, shade < 0 ? Vector4.zero : s_layers[Mathf.Min(shade, s_layers.Length - 1)]);
            if (shade < 0) return;
            brush.SetColor(tone, StarPhotoComposer.Hue(row.Tones[shade]));
            brush.SetColor(light, StarPhotoComposer.Hue(row.Lights[shade]));
        }
    }
}
