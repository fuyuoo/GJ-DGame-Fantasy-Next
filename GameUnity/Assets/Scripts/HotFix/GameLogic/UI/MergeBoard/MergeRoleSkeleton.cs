using System;
using System.Collections.Generic;
using Spine;

namespace GameLogic
{
    /// <summary>
    /// 从角色骨骼数据算显示要预先知道的两件事：裁剪输出最多多大、画面最多占多大。不引用 Unity。
    /// </summary>
    internal static class MergeRoleSkeleton
    {
        // 骨骼声明的是原图范围；待机、微笑这些动作会晃出去，实测现有和已做好的新动画最多 36（边长 300）。
        private const float SWING = 1 / 8f;

        /// <summary>
        /// 一次裁剪最多输出多少个顶点、多少个三角形下标；没有用到裁剪时都是 0。
        /// Spine 每裁一个网格就把输出清空重写，所以只看被裁的网格里三角形最多的那个。
        /// </summary>
        /// <remarks>
        /// 三角形被 m 条边的凸多边形裁，每条边最多多出一个顶点，所以最多 3 + m 个；裁剪形状没标成凸的，会拆成最多 m - 2 块，
        /// 每块不超过一个三角形时合计最多，各 6 个顶点。n 个顶点的一块输出 n - 2 个三角形。
        /// 按原始绘制顺序找被裁的网格；转换工具不收改绘制顺序的动画和反向裁剪，收了要一起改这里。
        /// </remarks>
        public static (int Vertices, int Indices) ClipReserve(SkeletonData data)
        {
            var shown = ShownAttachments(data);
            int vertices = 0, indices = 0;
            for (int slot = 0; slot < shown.Length; slot++)
            {
                foreach (var attachment in shown[slot])
                {
                    if (attachment is not ClippingAttachment clip)
                        continue;
                    int end = clip.EndSlot != null && clip.EndSlot.Index > slot ? clip.EndSlot.Index : shown.Length - 1;
                    int triangles = MostTriangles(shown, slot + 1, end);
                    int edges = clip.WorldVerticesLength / 2;
                    int parts = clip.Convex ? 1 : edges - 2;
                    int corners = clip.Convex ? 3 + edges : 6 * parts;
                    vertices = Math.Max(vertices, triangles * corners);
                    indices = Math.Max(indices, triangles * 3 * (corners - 2 * parts));
                }
            }
            return (vertices, indices);
        }

        /// <summary>播任何动作时画面都不超出的范围，骨骼数据的坐标；原点是角色节点的位置。</summary>
        public static (float X, float Y, float Width, float Height) DrawnArea(SkeletonData data)
        {
            float x = data.Width * SWING, y = data.Height * SWING;
            return (data.X - x, data.Y - y, data.Width + 2 * x, data.Height + 2 * y);
        }

        private static int MostTriangles(List<Attachment>[] shown, int first, int last)
        {
            int most = 0;
            for (int slot = first; slot <= last; slot++)
            {
                foreach (var attachment in shown[slot])
                    most = Math.Max(most, attachment is MeshAttachment mesh ? mesh.Triangles.Length / 3 : attachment is RegionAttachment ? 2 : 0);
            }
            return most;
        }

        // 每个槽会显示的附件：一开始挂着的，加上各动作换上的。
        // 不直接遍历皮肤的附件表：那里的条目是包里的结构体，热更代码取它要安装包里有对应的调用桥接，旧包不一定有。
        private static List<Attachment>[] ShownAttachments(SkeletonData data)
        {
            var shown = new List<Attachment>[data.Slots.Count];
            for (int slot = 0; slot < shown.Length; slot++)
            {
                shown[slot] = new List<Attachment>();
                Add(slot, data.Slots.Items[slot].AttachmentName);
            }
            for (int i = 0; i < data.Animations.Count; i++)
            {
                var timelines = data.Animations.Items[i].Timelines;
                for (int j = 0; j < timelines.Count; j++)
                {
                    if (timelines.Items[j] is not AttachmentTimeline timeline)
                        continue;
                    foreach (string name in timeline.AttachmentNames)
                        Add(timeline.SlotIndex, name);
                }
            }
            return shown;

            void Add(int slot, string name)
            {
                var attachment = name != null ? data.DefaultSkin?.GetAttachment(slot, name) : null;
                if (attachment != null && !shown[slot].Contains(attachment))
                    shown[slot].Add(attachment);
            }
        }
    }
}
