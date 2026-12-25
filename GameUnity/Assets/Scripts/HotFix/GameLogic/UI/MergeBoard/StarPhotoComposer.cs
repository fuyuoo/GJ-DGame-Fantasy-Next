using System;
using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>StarPhoto.shader 的 Pass 序号和多处用到的属性。</summary>
    internal static class StarBrush
    {
        internal const int CONCERT = 0, LIPS = 1, ENCORE = 2, JEWEL = 3, CARD_INK = 4, POCKET_INK = 5, DEVELOP_INK = 6;

        internal static readonly int Size = Shader.PropertyToID("_Size"), Tone = Shader.PropertyToID("_Tone"),
            Light = Shader.PropertyToID("_Light"), Deep = Shader.PropertyToID("_Deep");
    }

    /// <summary>
    /// 用显卡画日程照片、试妆镜和水晶星，不读回像素。日程窗口持有，画出来的图都归它管：
    /// 切后台丢了内容由 <see cref="Restore"/> 重画，关窗时 <see cref="Dispose"/> 全部释放。
    /// 引擎接口只用安装包里没有裁掉的，新增调用前先核对。
    /// </summary>
    internal sealed class StarPhotoComposer : IDisposable
    {
        /// <summary>着色材质的资源地址，遮罩挂在材质上。</summary>
        internal const string ART = "StarPhoto";
        private const int SIZE = 1254;

        private readonly Dictionary<RenderTexture, Action<RenderTexture>> m_works = new();
        // 从资源材质复制出来的，改颜色不影响资源。
        private readonly Material m_brush;
        private readonly Mesh m_ink = new();

        /// <param name="art">地址为 <see cref="ART"/> 的材质，由调用方加载和卸载。</param>
        public StarPhotoComposer(Material art) => m_brush = new Material(art);

        internal static Color Hue(string hex)
        {
            if (!ColorUtility.TryParseHtmlString("#" + hex, out var result))
                throw new System.IO.InvalidDataException("TbMergeScheduleConfig invalid palette " + hex);
            return result;
        }

        public RenderTexture Compose(Sprite plate, MergeScheduleConfig row, SchedulePhoto photo) =>
            Compose(plate, row, photo.Choice, photo.Ink);

        /// <summary>显示与导出共用一张不含界面元素的照片。按相同模板着色，颜色取日程行。</summary>
        public RenderTexture Compose(Sprite plate, MergeScheduleConfig row, int option, ScheduleInk ink)
        {
            int choice = row.Choices.IndexOf(option);
            var negative = plate.texture;
            return Develop(SIZE, SIZE, row.Template switch
            {
                MergeScheduleTemplate.Concert => image =>
                    Paint(negative, image, StarBrush.CONCERT, Hue(row.Tones[choice]), Hue(row.Lights[choice]), Hue(row.Deeps[choice])),
                MergeScheduleTemplate.Signing or MergeScheduleTemplate.FanMeeting => image =>
                    StarSigningPrint.Paint(m_brush, m_ink, negative, image, ink, row),
                MergeScheduleTemplate.Campaign => image => StarLipColor.Paint(m_brush, negative, image, row, choice, choice, 1, false),
                // 生活照使用原底片，不在饮料上叠加首演星棒。
                MergeScheduleTemplate.Toast => image => Graphics.Blit(negative, image),
                MergeScheduleTemplate.EncoreConcert => image =>
                    Paint(negative, image, StarBrush.ENCORE, Hue(row.Tones[choice]), Hue(row.Lights[choice]), Color.clear),
                _ => throw new System.IO.InvalidDataException("Unknown photo template " + row.Template)
            });
        }

        /// <summary>
        /// 试妆镜，唇色从 <paramref name="from"/> 过渡到 <paramref name="to"/>，色号是日程行里的下标，-1 是没涂的原唇；
        /// <paramref name="progress"/> 从 0 到 1。给出 <paramref name="mirror"/> 时画在原来那张上，每帧调用也不新建图。
        /// </summary>
        public RenderTexture Mirror(Sprite plate, MergeScheduleConfig row, int from, int to, float progress, RenderTexture mirror = null)
        {
            var bare = plate.texture;
            void Draw(RenderTexture image) => StarLipColor.Paint(m_brush, bare, image, row, from, to, progress, true);
            if (mirror == null) return Develop(StarLipColor.MIRROR_WIDTH, StarLipColor.MIRROR_HEIGHT, Draw);
            Repaint(mirror, m_works[mirror] = Draw);
            return mirror;
        }

        /// <summary>后台那颗水晶星的贴片，<paramref name="anchor"/> 为它在原画里的范围，0～1。</summary>
        public RenderTexture Jewel(Texture wings, RectInt area, Rect anchor, Color tone, Color light, Color deep) =>
            Develop(area.width, area.height, image =>
            {
                m_brush.SetVector(StarJewel.ANCHOR, new Vector4(anchor.x, anchor.y, anchor.width, anchor.height));
                Paint(wings, image, StarBrush.JEWEL, tone, light, deep);
            });

        private void Paint(Texture plate, RenderTexture image, int pass, Color tone, Color light, Color deep)
        {
            m_brush.SetVector(StarBrush.Size, new Vector4(image.width, image.height, 0, 0));
            m_brush.SetColor(StarBrush.Tone, tone);
            m_brush.SetColor(StarBrush.Light, light);
            m_brush.SetColor(StarBrush.Deep, deep);
            Graphics.Blit(plate, image, m_brush, pass);
        }

        // 画一张新的，记住画法，丢了照原样重画。
        private RenderTexture Develop(int width, int height, Action<RenderTexture> draw)
        {
            var image = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            m_works.Add(image, draw);
            Repaint(image, draw);
            return image;
        }

        // 画的过程会换掉当前目标，画完还原。
        private static void Repaint(RenderTexture image, Action<RenderTexture> draw)
        {
            var previous = RenderTexture.active;
            draw(image);
            RenderTexture.active = previous;
        }

        /// <summary>每帧调用。切后台回来，显存里的图可能没了，重画丢掉的。</summary>
        public void Restore()
        {
            foreach (var work in m_works)
                if (!work.Key.IsCreated()) Repaint(work.Key, work.Value);
        }

        public void Release(RenderTexture image)
        {
            if (!m_works.Remove(image)) return;
            image.Release();
            UnityEngine.Object.Destroy(image);
        }

        /// <summary>读回像素存成图片，只在保存时用。</summary>
        internal static byte[] Encode(RenderTexture image)
        {
            var previous = RenderTexture.active;
            var copy = new Texture2D(image.width, image.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = image;
                copy.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0);
                return copy.EncodeToPNG();
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(copy);
            }
        }

        public void Dispose()
        {
            foreach (var image in new List<RenderTexture>(m_works.Keys)) Release(image);
            UnityEngine.Object.Destroy(m_brush);
            UnityEngine.Object.Destroy(m_ink);
        }
    }
}
