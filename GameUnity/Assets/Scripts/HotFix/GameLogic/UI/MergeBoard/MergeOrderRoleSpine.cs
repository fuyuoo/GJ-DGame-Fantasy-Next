using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using GameProto;
using Spine.Unity;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 订单卡的顾客 Spine：按订单角色配置（<see cref="MergeOrderRoleConfig"/>）经资源模块加载骨骼数据，在挂点下生成
    /// UGUI <see cref="SkeletonGraphic"/>，待机循环，反馈从头播一次后回待机。
    /// 每个实例独立播放并各持一份骨骼数据引用；<see cref="Clear"/> 或下一次 <see cref="LoadAsync"/> 销毁节点并归还引用，
    /// 晚到的旧加载结果直接归还。配置或资源有错时不生成节点，记一条错误：调用方给的上下文（如订单）、角色 ID、字段和值。
    /// </summary>
    public sealed class MergeOrderRoleSpine
    {
        private readonly RectTransform m_mount;
        private readonly Material m_material;
        private SkeletonDataAsset m_asset;
        private int m_request;

        /// <param name="mount">角色节点的父节点，随卡片缩放、遮罩和移动。</param>
        /// <param name="material">SkeletonGraphic 材质（直通 alpha 的 SkeletonGraphicDefault），由界面模板提供。</param>
        /// <remarks>订单卡的两者都取自 <c>m_imgRole</c>：它是一个停用、不绘制的 Image，只作挂点和材质载体。</remarks>
        public MergeOrderRoleSpine(RectTransform mount, Material material)
        {
            m_mount = mount;
            m_material = material;
        }

        /// <summary>当前显示的角色；没有加载完成或已清空时为 null。</summary>
        public MergeOrderRoleConfig Role { get; private set; }

        /// <summary>当前角色的骨骼节点；没有角色时为 null。公开只为测试观察节点和动作轨道。</summary>
        public SkeletonGraphic Graphic { get; private set; }

        /// <summary>
        /// 换成 <paramref name="role"/>：先清掉当前角色，加载完成后循环待机。返回 false 表示配置或资源有错（记一条以
        /// <paramref name="context"/> 开头的错误），或期间又调用了 <see cref="LoadAsync"/> / <see cref="Clear"/>、
        /// <paramref name="token"/> 已取消（不记日志）。
        /// </summary>
        public async UniTask<bool> LoadAsync(MergeOrderRoleConfig role, string context, CancellationToken token)
        {
            Clear();
            int request = m_request;
            var asset = await GameModule.ResourceModule.LoadAssetAsync<SkeletonDataAsset>(role.SkeletonData, token);
            if (request != m_request || token.IsCancellationRequested || m_mount == null)
            {
                if (asset != null)
                    GameModule.ResourceModule.UnloadAsset(asset);
                return false;
            }

            var data = asset != null ? asset.GetSkeletonData(true) : null;
            string error = data == null ? Describe(context, role, nameof(role.SkeletonData), role.SkeletonData, "资源缺失或骨骼数据无效")
                : data.FindAnimation(role.IdleAnimation) == null
                    ? Describe(context, role, nameof(role.IdleAnimation), role.IdleAnimation, $"{role.SkeletonData} 没有这个动作")
                : data.FindAnimation(role.FeedbackAnimation) == null
                    ? Describe(context, role, nameof(role.FeedbackAnimation), role.FeedbackAnimation, $"{role.SkeletonData} 没有这个动作")
                : null;
            if (error != null)
            {
                if (asset != null)
                    GameModule.ResourceModule.UnloadAsset(asset);
                DLogger.Error(error);
                return false;
            }

            m_asset = asset;
            Role = role;
            Graphic = CreateGraphic($"OrderRole{role.Id}", m_mount, m_material, asset);
            Player.AnimationState.SetAnimation(0, role.IdleAnimation, true);
            return true;
        }

        /// <summary>从头播一次反馈动作，播完回待机。没有角色时不播。</summary>
        public void PlayFeedback()
        {
            if (Role == null)
                return;
            var state = Player.AnimationState;
            state.SetAnimation(0, Role.FeedbackAnimation, false);
            state.AddAnimation(0, Role.IdleAnimation, true, 0);
        }

        /// <summary>反馈还没播完时停下，直接回待机循环；已在待机或没有角色时不动（待机不从头重开）。</summary>
        public void StopFeedback()
        {
            if (Role == null || Player.AnimationState.GetTrack(0)?.Animation.Name == Role.IdleAnimation)
                return;
            Player.AnimationState.SetAnimation(0, Role.IdleAnimation, true);
        }

        /// <summary>销毁角色节点并归还骨骼数据引用；未完成的加载完成后也会归还。</summary>
        public void Clear()
        {
            m_request++;
            if (Graphic != null)
                Object.Destroy(Graphic.gameObject);
            Graphic = null;
            Role = null;
            if (m_asset != null)
                GameModule.ResourceModule.UnloadAsset(m_asset);
            m_asset = null;
        }

        // 驱动 SkeletonGraphic 的 Spine 动作播放器（不是 UnityEngine.Animation 组件）。
        private SkeletonAnimation Player => (SkeletonAnimation)Graphic.Animation;

        /// <summary>在 <paramref name="mount"/> 下建一个骨骼节点，订单角色和引导的阿律共用。</summary>
        // 先停用节点再加组件，Awake 时字段已就位：多页角色需要多个 CanvasRenderer，绘制节点不接射线。
        internal static SkeletonGraphic CreateGraphic(string name, Transform mount, Material material, SkeletonDataAsset asset)
        {
            var node = new GameObject(name, typeof(RectTransform));
            node.SetActive(false);
            node.transform.SetParent(mount, false);
            var graphic = node.AddComponent<SkeletonGraphic>();
            graphic.material = material;
            graphic.raycastTarget = false;
            graphic.allowMultipleCanvasRenderers = true;
            graphic.skeletonDataAsset = asset;
            graphic.Animation = node.AddComponent<SkeletonAnimation>();
            node.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
            node.SetActive(true);
            return graphic;
        }

        private static string Describe(string context, MergeOrderRoleConfig role, string field, string value, string reason) =>
            $"{context}：订单角色 {role.Id} 的 {field}=\"{value}\"：{reason}（TbMergeOrderRoleConfig），不显示角色";
    }
}
