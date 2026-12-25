using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using Spine.Unity;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 引导对话里的舞台助理阿律：第一次说话时加载骨骼，每句播一次讲解或欢呼，然后循环等待。
    /// 动作之间直接切换，不混合：欢呼与其他动作用不同的整图，混合会让换图那一刻变形。
    /// </summary>
    internal sealed class MergeBoardGuideActor
    {
        public const string SKELETON = "ani_guide_ali_SkeletonData";
        public const string TALK = "guide_talk";
        public const string CHEER = "guide_cheer";
        public const string WAIT = "guide_wait";

        private readonly RectTransform m_mount;
        private readonly Material m_material;
        private readonly CancellationToken m_token;
        private SkeletonDataAsset m_asset;
        private bool m_requested;
        private bool m_cleared;
        private bool m_cheer;

        /// <param name="mount">骨骼节点的父节点。</param>
        /// <param name="material">SkeletonGraphic 材质（直通 alpha、随 CanvasGroup 淡入淡出的 SkeletonGraphicDefault-CanvasGroupStraight），由界面 Prefab 提供。</param>
        /// <param name="token">部件的销毁令牌。</param>
        public MergeBoardGuideActor(RectTransform mount, Material material, CancellationToken token)
        {
            m_mount = mount;
            m_material = material;
            m_token = token;
        }

        /// <summary>骨骼节点；没有加载完成时为 null。公开只为测试观察动作轨道。</summary>
        public SkeletonGraphic Graphic { get; private set; }

        /// <summary>可以说话了：骨骼加载完成，或加载失败、对话里不再有立绘。</summary>
        public bool Ready { get; private set; }

        /// <summary>说一句：从头播讲解或欢呼，播完等待。骨骼还在加载时记下最新的一句，加载完成时播。</summary>
        public void Speak(bool cheer)
        {
            m_cheer = cheer;
            if (Graphic != null)
                Play();
            else if (!m_requested)
                LoadAsync().Forget();
        }

        /// <summary>销毁骨骼节点并归还骨骼数据引用；未完成的加载完成后也会归还。</summary>
        public void Clear()
        {
            m_cleared = true;
            if (Graphic != null)
                Object.Destroy(Graphic.gameObject);
            Graphic = null;
            if (m_asset != null)
                GameModule.ResourceModule.UnloadAsset(m_asset);
            m_asset = null;
        }

        private async UniTaskVoid LoadAsync()
        {
            m_requested = true;
            var asset = await GameModule.ResourceModule.LoadAssetAsync<SkeletonDataAsset>(SKELETON, m_token);
            if (m_cleared || m_token.IsCancellationRequested || m_mount == null)
            {
                if (asset != null)
                    GameModule.ResourceModule.UnloadAsset(asset);
                return;
            }
            Ready = true;
            if (asset == null || asset.GetSkeletonData(true) == null)
            {
                DLogger.Error($"棋盘引导：{SKELETON} 缺失或骨骼数据无效，对话不显示阿律");
                if (asset != null)
                    GameModule.ResourceModule.UnloadAsset(asset);
                return;
            }

            m_asset = asset;
            Graphic = MergeOrderRoleSpine.CreateGraphic("GuideActor", m_mount, m_material, asset);
            // 整层淡入靠 CanvasGroup：材质按顶点 alpha 预乘，网格就不能再预乘一次，否则淡入时先露出一个发白的人影。
            var settings = Graphic.MeshSettings;
            settings.pmaVertexColors = false;
            Graphic.MeshSettings = settings;
            Play();
        }

        private void Play()
        {
            var state = ((SkeletonAnimation)Graphic.Animation).AnimationState;
            state.SetAnimation(0, m_cheer ? CHEER : TALK, false).MixDuration = 0f;
            state.AddAnimation(0, WAIT, true, 0f).SetMixDuration(0f, 0f);
        }
    }
}
