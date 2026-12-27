using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using GameProto;
using Spine;
using Spine.Unity;
using UnityEngine;
using Object = UnityEngine.Object;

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
        // 把解析好的骨骼数据写回资源：Spine 没有公开的入口。
        private const string INITIALIZE = "InitializeWithData";
        private static readonly MethodInfo s_initialize = typeof(SkeletonDataAsset).GetMethod(INITIALIZE, BindingFlags.Instance | BindingFlags.NonPublic);
        // 正在解析的，解析完就移走；都在主线程读写。
        private static readonly Dictionary<SkeletonDataAsset, UniTaskCompletionSource> s_parsing = new();

        private readonly RectTransform m_mount;
        private readonly Material m_material;
        private SkeletonDataAsset m_asset;
        private int m_request;
        // 最新一次加载还没结束；这期间收到过反馈，加载完成时补播一次。
        private bool m_loading, m_feedbackPending;

        /// <param name="mount">角色节点的父节点，随卡片缩放、遮罩和移动。</param>
        /// <param name="material">SkeletonGraphic 材质（直通 alpha、随 CanvasGroup 淡入淡出的 SkeletonGraphicDefault-CanvasGroupStraight），由界面模板提供。</param>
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
        /// 换成 <paramref name="role"/>：先清掉当前角色，加载完成后循环待机，加载中收到过反馈的当帧补播一次。
        /// 返回 false 表示配置或资源有错（记一条以 <paramref name="context"/> 开头的错误），或期间又调用了 <see cref="LoadAsync"/> / <see cref="Clear"/>、
        /// <paramref name="token"/> 已取消（不记日志）。
        /// </summary>
        public async UniTask<bool> LoadAsync(MergeOrderRoleConfig role, string context, CancellationToken token)
        {
            Clear();
            int request = m_request;
            m_loading = true;
            var asset = await GameModule.ResourceModule.LoadAssetAsync<SkeletonDataAsset>(role.SkeletonData, token);
            var data = asset != null && request == m_request ? await Read(asset) : null;
            if (request != m_request || token.IsCancellationRequested || m_mount == null)
            {
                if (asset != null)
                    GameModule.ResourceModule.UnloadAsset(asset);
                // 被新请求取代的不动它的状态。
                if (request == m_request)
                    m_loading = m_feedbackPending = false;
                return false;
            }

            m_loading = false;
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
                m_feedbackPending = false;
                DLogger.Error(error);
                return false;
            }

            m_asset = asset;
            Role = role;
            Graphic = CreateGraphic($"OrderRole{role.Id}", m_mount, m_material, asset);
            Player.AnimationState.SetAnimation(0, role.IdleAnimation, true);
            if (m_feedbackPending)
                PlayFeedback();
            return true;
        }

        /// <summary>
        /// 骨骼数据，读过的直接返回；几张卡同时要同一个角色时只解析一次，其余等它。资源缺失或骨骼数据无效时返回 null。
        /// 调用方在它返回之前一直持有 <paramref name="asset"/> 的引用，途中清空或关页也等解析完才归还。
        /// </summary>
        private static async UniTask<SkeletonData> Read(SkeletonDataAsset asset)
        {
            if (s_parsing.TryGetValue(asset, out var parsing))
            {
                await parsing.Task;
            }
            else if (!asset.IsLoaded && asset.skeletonJSON != null && !asset.skeletonJSON.name.ToLower().Contains(".skel") &&
                     asset.skeletonDataModifiers.Count == 0 && !asset.blendModeMaterials.RequiresBlendModeMaterials)
            {
                // 二进制骨骼、改骨骼数据的附加资源和混合材质只在 Spine 自己的加载里处理，用到的照旧在主线程加载。
                s_parsing[asset] = parsing = new UniTaskCompletionSource();
                try
                {
                    await Parse(asset);
                }
                catch (Exception exception)
                {
                    DLogger.Warning($"{asset.name} 在工作线程解析失败，改在主线程解析：{exception}");
                }
                finally
                {
                    s_parsing.Remove(asset);
                    parsing.TrySetResult();
                }
            }
            return asset.GetSkeletonData(true);
        }

        /// <summary>
        /// 一份骨骼 JSON 约 1 MB，在主线程解析会卡住两三百毫秒，所以放到工作线程；Unity 的对象只在主线程读写，工作线程只用取出来的文本和图集。
        /// </summary>
        private static async UniTask Parse(SkeletonDataAsset asset)
        {
            if (s_initialize == null)
                throw new MissingMethodException(nameof(SkeletonDataAsset), INITIALIZE);
            var atlases = Array.ConvertAll(asset.atlasAssets, item => item.GetAtlas());
            string text = asset.skeletonJSON.text;
            float scale = asset.scale;
            var data = await UniTask.RunOnThreadPool(() => new SkeletonJson(atlases) { Scale = scale }.ReadSkeletonData(new StringReader(text)));
            // 等的时候别处可能已经加载过：不换掉正在用的骨骼数据。
            if (asset != null && !asset.IsLoaded)
                s_initialize.Invoke(asset, new object[] { data });
        }

        /// <summary>从头播一次反馈动作，播完回待机。加载中只记下，收到几次都在加载完成时补播一次；没有角色时不播。</summary>
        public void PlayFeedback()
        {
            m_feedbackPending = m_loading;
            if (Role == null)
                return;
            var state = Player.AnimationState;
            state.SetAnimation(0, Role.FeedbackAnimation, false);
            state.AddAnimation(0, Role.IdleAnimation, true, 0);
        }

        /// <summary>反馈还没播完时停下，直接回待机循环，并丢掉加载中记下的反馈；已在待机或没有角色时不动（待机不从头重开）。</summary>
        public void StopFeedback()
        {
            m_feedbackPending = false;
            if (Role == null || Player.AnimationState.GetTrack(0)?.Animation.Name == Role.IdleAnimation)
                return;
            Player.AnimationState.SetAnimation(0, Role.IdleAnimation, true);
        }

        /// <summary>销毁角色节点并归还骨骼数据引用，丢掉加载中记下的反馈；未完成的加载完成后也会归还。</summary>
        public void Clear()
        {
            m_request++;
            m_loading = m_feedbackPending = false;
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
            // 淡入淡出靠 CanvasGroup：材质按顶点 alpha 预乘，网格就不能再预乘一次，否则半透明时是一个发白的人影。
            var settings = graphic.MeshSettings;
            settings.pmaVertexColors = false;
            graphic.MeshSettings = settings;
            node.SetActive(true);
            return graphic;
        }

        private static string Describe(string context, MergeOrderRoleConfig role, string field, string value, string reason) =>
            $"{context}：订单角色 {role.Id} 的 {field}=\"{value}\"：{reason}（TbMergeOrderRoleConfig），不显示角色";
    }
}
