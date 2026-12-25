using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>一次发奖要显示的内容和回调。</summary>
    internal sealed class MergeAssistGiftScene
    {
        /// <summary>某张在场订单卡上星标的世界坐标；没有这张卡或卡上没有星标时返回 false。</summary>
        public delegate bool OrderStarAt(int index, out Vector3 position);

        public MergeAssistGiftPlan Plan;
        /// <summary>右上角入口里的礼盒图，礼盒回到它的位置和大小。</summary>
        public RectTransform Home;
        /// <summary>临时奖励仓的栈顶图标，入仓件飞向它；订单栏滑动时跟着走。</summary>
        public Transform Depot;
        /// <summary>某格：发到棋盘的一件落在这里，落地后它的棋子放大一下。</summary>
        public Func<int, MergeBoardCell> Cell;
        public Func<int, Sprite> PieceIcon;
        public OrderStarAt OrderStar;
        /// <summary>礼盒回到右上角。</summary>
        public Action Docked;
        /// <summary>某一件（<see cref="MergeAssistGiftPlan.Gift.Event"/>）落地。</summary>
        public Action<int> Land;
        /// <summary>播完时粉丝欢呼。</summary>
        public bool Cheers;
    }

    /// <summary>
    /// 领取应援礼盒后的整段画面与声音，照策划版 <c>support-motion.js</c>：礼盒在中央打开、回到右上角，奖励逐件飞向棋盘和临时奖励仓，
    /// 道具落地闪光。只管画面，棋盘内容经 <see cref="MergeAssistGiftScene"/> 的回调改。
    /// 舞台节点用策划版画布坐标（每格 148 像素、向下为正），整体按本工程格距缩放后对齐棋盘。画法在 <c>MergeAssistGiftShow.Draw.cs</c>。
    /// </summary>
    public partial class MergeAssistGiftShow
    {
        private const int TEXT_BEFORE = 51000834;
        private const int TEXT_AFTER = 51000835;
        private const int SOUND_CLAIM = 1100061;
        private const int SOUND_OPEN = 1100207;
        private const int SOUND_LAUNCH = 1100025;
        private const int SOUND_TOOL_LAND = 1100029;
        private const int SOUND_CHEER = 1100204;
        // 策划版画布：每格 148，第 0 格中心在 (96, 900)。
        private const float CELL = 148f, FIRST_X = 96f, FIRST_Y = 900f;
        private const float FAR_DISTANCE = 1700f;
        // 发奖的和应援解锁演出的，后者另有两处与发奖共用。
        private static readonly int[] s_sounds =
        {
            SOUND_CLAIM, SOUND_OPEN, SOUND_LAUNCH, SOUND_TOOL_LAND, SOUND_CHEER, MergeAssistRevealPlan.SOUND_STAR, MergeAssistRevealPlan.SOUND_CHIME
        };

        private readonly List<Image> m_icons = new();
        private readonly Dictionary<int, AudioClip> m_clips = new();
        // 这里起的声音和它的片段名，中断、跳到终态或销毁时停掉还没播完的。
        private readonly List<(AudioSourceAgent Agent, string Clip)> m_playing = new();
        private MergeAssistPaint m_under, m_over, m_trail, m_spark;
        private MergeAssistTweenSettings m_settings;
        private MergeAssistGiftScene m_scene;
        private MergeAssistGiftPlan m_plan;
        // 备好图标、已经起飞、已经落地的件数。
        private int m_prepared, m_launched, m_landed;
        private bool m_opened, m_docked, m_finished;

        /// <summary>领取后的秒数，没在播时小于 0；测试与取图读它。</summary>
        internal float Age { get; private set; } = -1;

        /// <summary><see cref="Prepare"/> 已做完；测试读它。</summary>
        internal bool Prepared { get; private set; }

        internal MergeAssistGiftPlan Plan => m_plan;
        /// <summary>已经起飞、落地的件数。</summary>
        internal int Launched => m_launched;
        internal int Landed => m_landed;
        /// <summary>礼盒此刻的中心，策划版画布坐标。</summary>
        internal Vector2 GiftCenter { get; private set; }

        protected override void OnCreate()
        {
            m_settings = GameModule.ResourceModule.LoadAsset<MergeAssistTweenSettings>(nameof(MergeAssistTweenSettings));
            m_under = m_rectGiftUnder.GetComponent<MergeAssistPaint>();
            m_over = m_rectGiftOver.GetComponent<MergeAssistPaint>();
            m_trail = m_rectGiftTrail.GetComponent<MergeAssistPaint>();
            m_spark = m_rectGiftSpark.GetComponent<MergeAssistPaint>();
            m_imgGiftFly.gameObject.SetActive(false);
        }

        // 关棋盘时部件先于表现的取消销毁，End 那时已不再执行，声音在这里停。
        protected override void OnDestroy()
        {
            StopSounds();
            foreach (var clip in m_clips.Values)
                GameModule.ResourceModule.UnloadAsset(clip);
            m_clips.Clear();
            if (m_settings != null)
                GameModule.ResourceModule.UnloadAsset(m_settings);
            m_settings = null;
        }

        /// <summary>待领时提前做：声音解码、字幕的字放进字体图集。分帧做，领取那一帧不再停顿。中途出错可以再调，已载入的声音不重复载入。</summary>
        internal async UniTask Prepare(CancellationToken token)
        {
            foreach (int sound in s_sounds)
            {
                if (m_clips.ContainsKey(sound))
                    continue;
                var clip = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(SoundConfigMgr.Instance.GetOrDefault(sound).Location, token);
                // 载入期间关页时资源模块返回空、不抛取消。
                if (token.IsCancellationRequested && clip != null)
                    GameModule.ResourceModule.UnloadAsset(clip);
                token.ThrowIfCancellationRequested();
                if (clip == null)
                    continue;
                m_clips[sound] = clip;
                clip.LoadAudioData();
                await UniTask.Yield(token);
            }
            Warm(m_textGiftCaption, G.R(TEXT_BEFORE));
            await UniTask.Yield(token);
            Warm(m_textGiftCaption, G.R(TEXT_AFTER));
            Prepared = true;
        }

        /// <summary>把 <paramref name="content"/> 用到的字先放进动态字体图集：图集重建会让全部文字重新排版。</summary>
        internal static void Warm(Text text, string content) =>
            text.cachedTextGenerator.Populate(content, text.GetGenerationSettings(text.rectTransform.rect.size));

        /// <summary>把舞台对齐到棋盘：第一格、同一行最后一格的位置定出格距。在排期前调用。</summary>
        internal void Align(RectTransform first, RectTransform lastInRow, int columns)
        {
            var parent = (RectTransform)rectTransform.parent;
            Vector2 from = parent.InverseTransformPoint(first.TransformPoint(first.rect.center));
            Vector2 to = parent.InverseTransformPoint(lastInRow.TransformPoint(lastInRow.rect.center));
            float scale = (to.x - from.x) / (CELL * (columns - 1));
            m_rectGiftStage.localScale = new Vector3(scale, scale, 1);
            m_rectGiftStage.localPosition = new Vector2(from.x - FIRST_X * scale, from.y + FIRST_Y * scale);
        }

        /// <summary>世界坐标换成策划版画布坐标，先 <see cref="Align"/>。</summary>
        internal Vector2 ToStage(Vector3 world)
        {
            var point = m_rectGiftStage.InverseTransformPoint(world);
            return new Vector2(point.x, -point.y);
        }

        /// <summary>按配置表的时刻和此刻的动效参数给出时间。</summary>
        internal MergeAssistGiftTimes Times(GameProto.MergeAssistConfig config) => new()
        {
            Open = config.OpenSeconds, Dock = config.DockSeconds, Launch = config.LaunchSeconds, Interval = config.LaunchIntervalSeconds,
            Return = m_settings.GiftReturnSeconds, Flight = m_settings.FlightSeconds, FlightFar = m_settings.FlightFarSeconds,
            FarDistance = FAR_DISTANCE, Settle = m_settings.SettleSeconds, ToolSettle = m_settings.ToolSettleSeconds
        };

        internal float RailSeconds => m_settings.RailSeconds;

        /// <summary>
        /// 从头播到结束，先 <see cref="Align"/>。取消时抛 <see cref="OperationCanceledException"/>；画面由 <see cref="End"/> 收起，
        /// 没落地的件由调用方处理。
        /// </summary>
        internal async UniTask Play(MergeAssistGiftScene scene, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            m_scene = scene;
            m_plan = scene.Plan;
            m_prepared = m_launched = m_landed = 0;
            m_opened = m_docked = m_finished = false;
            m_textGiftCaption.text = G.R(TEXT_BEFORE);
            foreach (var icon in m_icons)
                icon.gameObject.SetActive(false);
            gameObject.SetActive(true);
            rectTransform.SetAsLastSibling();
            PlaySound(SOUND_CLAIM);
            for (Age = 0; ; Age += Time.deltaTime)
            {
                Advance();
                if (Age >= m_plan.End)
                    break;
                Draw(Age);
                // 开盒期间每帧备一枚图标，起飞时不再加载。
                if (m_prepared < m_plan.Gifts.Count)
                    PrepareIcon();
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
            m_finished = true;
            if (scene.Cheers)
                PlaySound(SOUND_CHEER);
        }

        /// <summary>收起画面；中断时停掉还在播的声音，正常播完的让它自己放完。重复调用无效。</summary>
        internal void End()
        {
            if (IsDestroyed || m_scene == null)
                return;
            ResetLanded();
            if (!m_finished)
                StopSounds();
            Age = -1;
            m_scene = null;
            gameObject.SetActive(false);
        }

        // 停掉这里起的、还没播完的声音。
        private void StopSounds()
        {
            ForgetEndedSounds();
            foreach (var (agent, _) in m_playing)
                agent.Stop();
            m_playing.Clear();
        }

        private AudioSourceAgent PlaySound(int sound)
        {
            var agent = MergeSounds.Play(sound, DGame.AudioType.Sound);
            ForgetEndedSounds();
            // 资源地址带扩展时是“文件名.片段名”，最后一段就是片段名。
            string location = SoundConfigMgr.Instance.GetOrDefault(sound).Location;
            m_playing.Add((agent, location[(location.LastIndexOf('.') + 1)..]));
            return agent;
        }

        // 播完的不再管：声道播完后会给别的声音用。片段为空是还在载入，载入完会响。
        private void ForgetEndedSounds() => m_playing.RemoveAll(item => item.Agent == null || item.Agent.IsFree ||
            item.Agent.AudioSource.clip is var clip && clip != null && clip.name != item.Clip);

        // volume 是策划版的绝对音量，按音效表的音量折算。
        private void PlaySound(int sound, float volume)
        {
            if (PlaySound(sound) is { } agent)
                agent.Volume *= volume / SoundConfigMgr.Instance.GetOrDefault(sound).VolumeMax;
        }

        private void PrepareIcon()
        {
            if (m_prepared == m_icons.Count)
                m_icons.Add(UnityEngine.Object.Instantiate(m_imgGiftFly, m_tfGiftIcons, false));
            m_icons[m_prepared].sprite = m_scene.PieceIcon(m_plan.Gifts[m_prepared].Piece);
            m_prepared++;
        }

        private void Advance()
        {
            var times = m_plan.Times;
            if (!m_opened && Age >= times.Open)
            {
                m_opened = true;
                m_textGiftCaption.text = G.R(TEXT_AFTER);
                PlaySound(SOUND_OPEN);
            }
            if (!m_docked && Age >= times.Dock)
            {
                m_docked = true;
                m_scene.Docked();
            }
            while (m_launched < m_plan.Gifts.Count && Age >= m_plan.Gifts[m_launched].Launch)
            {
                if (m_prepared == m_launched)
                    PrepareIcon();
                PlaySound(SOUND_LAUNCH);
                m_launched++;
            }
            // 间隔大于飞行时长的差，先起飞的先落地。
            while (m_landed < m_launched && Age >= m_plan.Gifts[m_landed].Land)
            {
                var gift = m_plan.Gifts[m_landed];
                m_icons[m_landed].gameObject.SetActive(false);
                m_landed++;
                m_scene.Land(gift.Event);
                if (gift.Tool)
                    PlaySound(SOUND_TOOL_LAND);
            }
        }
    }
}
