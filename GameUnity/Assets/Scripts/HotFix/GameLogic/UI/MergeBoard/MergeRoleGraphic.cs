using Spine;
using Spine.Unity;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 角色骨骼节点，订单角色和引导的阿律共用。比 <see cref="SkeletonGraphic"/> 多两件事：
    /// 用到裁剪的角色在第一次裁剪前把输出数组一次留够；被 RectMask2D 整个挡在外面时动作照常推进、不更新网格，露出来的当帧补画。
    /// </summary>
    internal sealed class MergeRoleGraphic : SkeletonGraphic
    {
        private (int Vertices, int Indices)? m_reserve;

        /// <summary>各网格生成器的裁剪输出数组现在能装多少项，合计。只供测试观察有没有再增长。</summary>
        internal int ClipCapacity
        {
            get
            {
                int capacity = 0;
                for (int i = 0; i < meshGenerators.Count; i++)
                {
                    var clipping = meshGenerators.Items[i].SkeletonClipping;
                    capacity += clipping.ClippedVertices.Items.Length + clipping.ClippedUVs.Items.Length + clipping.ClippedTriangles.Items.Length;
                }
                return capacity;
            }
        }

        protected override void Awake()
        {
            // 看不看得见是按节点矩形判断的，默认的 100×100 比画面小，角色还露着半边就会停。矩形盖住整个画面，原点不动，画面位置不变。
            // 骨骼资源按 0.01 读入，画到每单位 100 像素的画布上，骨骼数据的坐标就是界面坐标。
            var area = MergeRoleSkeleton.DrawnArea(skeletonDataAsset.GetSkeletonData(true));
            rectTransform.sizeDelta = new Vector2(area.Width, area.Height);
            rectTransform.pivot = new Vector2(-area.X / area.Width, -area.Y / area.Height);
            base.Awake();
            // 放在 base.Awake 之后：它把当前的更新方式也设成这个值，一直看得见的角色等不到“露出来”的通知，网格就再也不更新。
            updateWhenInvisible = UpdateMode.EverythingExceptMesh;
        }

        public override void LateUpdateImplementation(bool calledFromMainThread = true)
        {
            base.LateUpdateImplementation(calledFromMainThread);
            // 看不见时子节点仍按动作增减：露出来的通知是 RectMask2D 遍历子节点时发的，那时补画再增减子节点会让遍历报错。
            // 开了 Spine 多线程时会从工作线程进来，节点只能在主线程增减。
            if (calledFromMainThread && valid && updateMode != UpdateMode.FullUpdate)
                PrepareInstructionsAndRenderers();
        }

        protected override bool FillBuffersFromSubmeshInstructions(ExposedList<SubmeshInstruction> workingSubmeshInstructions,
            MeshRendererBuffers.SmartMesh currentSmartMesh, bool updateTriangles)
        {
            // 每页一个网格生成器，各有各的裁剪输出。
            EnsureGeneratorCount(workingSubmeshInstructions.Count);
            for (int i = 0; i < workingSubmeshInstructions.Count; i++)
            {
                if (workingSubmeshInstructions.Items[i].hasClipping)
                    Reserve(meshGenerators.Items[i].SkeletonClipping);
            }
            return base.FillBuffersFromSubmeshInstructions(workingSubmeshInstructions, currentSmartMesh, updateTriangles);
        }

        // Spine 每裁一个三角形就把数组加长一点并整份复制，留够之后不再加长。
        // 直接换数组，不调列表自己的加长方法：Spine 不在补充元数据里，热更代码调它的泛型方法，要看旧安装包里有没有编译过那一种。
        private void Reserve(SkeletonClipping clipping)
        {
            var (vertices, indices) = m_reserve ??= MergeRoleSkeleton.ClipReserve(skeleton.Data);
            if (clipping.ClippedVertices.Items.Length >= vertices * 2)
                return;
            clipping.ClippedVertices.Items = new float[vertices * 2];
            clipping.ClippedUVs.Items = new float[vertices * 2];
            clipping.ClippedTriangles.Items = new int[indices];
        }
    }
}
