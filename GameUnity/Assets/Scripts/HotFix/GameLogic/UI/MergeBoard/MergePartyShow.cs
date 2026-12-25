using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameLogic
{
    /// <summary>一场升级派对要显示的内容和回调。</summary>
    internal sealed class MergePartyScene
    {
        public MergePartyPlan Plan;
        /// <summary>触发派对的棋子：图标、名字和等级。</summary>
        public Sprite Icon;
        public string Name;
        public int Level;
        /// <summary>低级棋子最高升到的等级，写在横幅说明里。</summary>
        public int TargetLevel;
        /// <summary>第 <c>index</c> 件（<see cref="MergePartyPlan.Response.Index"/>）升级前后的图标和新等级。</summary>
        public Func<int, (Sprite From, Sprite To, int Level)> PieceOf;
        /// <summary>声波到达第 <c>index</c> 件，从这时起由本部件画它，棋盘格收起棋子。</summary>
        public Action<int> Lift;
        /// <summary>第 <c>index</c> 件播完，棋盘格显示新棋子。</summary>
        public Action<int> Land;
        /// <summary>已升级件数增加。</summary>
        public Action<int> Counted;
    }

    /// <summary>
    /// 升级派对的整段画面与声音，照策划版 <c>src/v3/motion.js</c> 的 <c>drawParty</c>：舞台横幅横切到前景再移到订单区，
    /// 光束从话筒落到触发格，声波扫过棋盘，沿途棋子依次升级。只管画面，棋盘内容经 <see cref="MergePartyScene"/> 的回调改。
    /// 舞台节点用策划版画布坐标（每格 148 像素、向下为正），整体按本工程格距缩放后对齐棋盘；横幅另按棋盘上方的空间缩放。
    /// 棋盘一侧的画法在 <c>MergePartyShow.Board.cs</c>，横幅在 <c>MergePartyShow.Banner.cs</c>。节点引用来自 <c>MergePartyShow_Gen.g.cs</c>。
    /// </summary>
    public partial class MergePartyShow
    {
        private const int SOUND_PARTY = 1100330;

        // 每件升级的棋子一个，几场派对共用，只增不减。
        private readonly List<MergePartyPiece> m_pieces = new();
        private MergePartyShowSettings m_settings;
        private MergePartyPaint m_wave, m_under, m_over, m_sky;
        private MergePartyPaint m_bannerBack, m_bannerFront, m_bannerTop, m_bannerEdge;
        private MergePartyTitle m_title;
        private StarTitle m_first, m_counter;
        // 派对音乐，第一次开派对时载入，留到关页。
        private AudioClip m_sound;
        private MergePartyScene m_scene;
        private MergePartyPlan m_plan;
        private bool[] m_lifted, m_landed;
        private int m_count;

        /// <summary>派对开始后的秒数，没在播时小于 0；测试与取证读它。</summary>
        internal float Age { get; private set; } = -1;

        /// <summary>已升级件数。</summary>
        internal int Count => m_count;

        /// <summary>动效参数，测试按它推算棋子落回的时刻。</summary>
        internal MergePartyShowSettings Settings => m_settings;

        protected override void OnCreate()
        {
            m_settings = GameModule.ResourceModule.LoadAsset<MergePartyShowSettings>(nameof(MergePartyShowSettings));
            m_wave = m_rectPartyWave.GetComponent<MergePartyPaint>();
            m_under = m_rectPartyUnder.GetComponent<MergePartyPaint>();
            m_over = m_rectPartyOver.GetComponent<MergePartyPaint>();
            m_sky = m_rectPartySky.GetComponent<MergePartyPaint>();
            m_bannerBack = m_rectPartyBannerBack.GetComponent<MergePartyPaint>();
            m_bannerFront = m_rectPartyBannerFront.GetComponent<MergePartyPaint>();
            m_bannerTop = m_rectPartyBannerTop.GetComponent<MergePartyPaint>();
            m_bannerEdge = m_rectPartyBannerEdge.GetComponent<MergePartyPaint>();
            m_title = m_textPartyTitle.GetComponent<MergePartyTitle>();
            m_first = m_textPartyFirst.GetComponent<StarTitle>();
            m_counter = m_textPartyCount.GetComponent<StarTitle>();
            m_itemPartyPiece.SetActive(false);
        }

        protected override void OnDestroy()
        {
            if (m_sound != null)
                GameModule.ResourceModule.UnloadAsset(m_sound);
            m_sound = null;
            if (m_settings != null)
                GameModule.ResourceModule.UnloadAsset(m_settings);
            m_settings = null;
        }

        /// <summary>把舞台对齐到棋盘：第一格、最后一列第一格的位置定出格距。在起播前调用。</summary>
        internal void Align(RectTransform first, RectTransform lastInRow, int columns)
        {
            var parent = (RectTransform)rectTransform.parent;
            Vector2 from = parent.InverseTransformPoint(first.TransformPoint(first.rect.center));
            Vector2 to = parent.InverseTransformPoint(lastInRow.TransformPoint(lastInRow.rect.center));
            float scale = (to.x - from.x) / (MergePartyPlan.CELL * (columns - 1));
            m_rectPartyStage.localScale = new Vector3(scale, scale, 1);
            m_rectPartyStage.localPosition = new Vector2(from.x - MergePartyPlan.FIRST_X * scale, from.y + MergePartyPlan.FIRST_Y * scale);
            FitBanner(parent.rect, scale);
        }

        /// <summary>
        /// 起播前的准备，画面一直隐藏：填内容、放好文字、画一遍第一帧、解码音乐，分几帧做完，起播那一帧就不再停顿。
        /// </summary>
        internal async UniTask Prepare(MergePartyScene scene, CancellationToken token)
        {
            m_scene = scene;
            m_plan = scene.Plan;
            int count = m_plan.Responses.Count;
            m_lifted = new bool[count];
            m_landed = new bool[count];
            m_count = 0;
            while (m_pieces.Count < count)
                m_pieces.Add(CreateWidgetByPrefab<MergePartyPiece>(m_itemPartyPiece, m_rectPartyPieces, false));
            for (int i = 0; i < count; i++)
            {
                var response = m_plan.Responses[i];
                var (from, to, level) = scene.PieceOf(response.Index);
                m_pieces[i].Init(from, to, level, response.Cell % 2 == 0 ? -1 : 1, m_settings);
            }
            // 上一场可能在棋子跳起时被打断，多出来的几个还开着。
            for (int i = count; i < m_pieces.Count; i++)
                m_pieces[i].gameObject.SetActive(false);
            ShowScene();
            await UniTask.Yield(token);
            WarmTexts();
            await UniTask.Yield(token);
            Draw(0);
            await UniTask.Yield(token);
            if (m_sound == null)
            {
                var sound = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(SoundConfigMgr.Instance.GetOrDefault(SOUND_PARTY).Location, token);
                // 命中对象池时加载不看取消令牌：等的这一帧里关了页，OnDestroy 已经执行过，要在这里归还。
                if (IsDestroyed)
                {
                    if (sound != null)
                        GameModule.ResourceModule.UnloadAsset(sound);
                    throw new OperationCanceledException(token);
                }
                m_sound = sound;
            }
            // 音频设为后台解码，这里只等它完成。
            if (m_sound != null && m_sound.LoadAudioData())
                await UniTask.WaitWhile(() => m_sound.loadState == AudioDataLoadState.Loading, cancellationToken: token);
            token.ThrowIfCancellationRequested();
        }

        /// <summary>
        /// 声音和画面一起从头播到结束，先 <see cref="Prepare"/>。取消时抛 <see cref="OperationCanceledException"/>，
        /// 画面和声音都已收起；没落地的棋子由调用方处理。
        /// </summary>
        internal async UniTask Play(CancellationToken token)
        {
            gameObject.SetActive(true);
            rectTransform.SetAsLastSibling();
            var sound = SoundConfigMgr.Instance.Play(SOUND_PARTY, DGame.AudioType.UISound, false);
            bool finished = false;
            try
            {
                for (Age = 0; Age <= m_plan.Times.Total; Age += Time.deltaTime)
                {
                    Advance();
                    Draw(Age);
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                finished = true;
            }
            finally
            {
                Age = -1;
                m_scene = null;
                if (!finished)
                    sound?.Stop();
                if (!IsDestroyed)
                    gameObject.SetActive(false);
            }
        }

        private void Advance()
        {
            for (int i = 0; i < m_plan.Responses.Count; i++)
            {
                var response = m_plan.Responses[i];
                if (!m_lifted[i] && Age >= response.Arrival)
                {
                    m_lifted[i] = true;
                    m_scene.Lift(response.Index);
                }
                if (!m_landed[i] && Age >= response.Arrival + m_settings.SettleSeconds)
                {
                    m_landed[i] = true;
                    m_scene.Land(response.Index);
                }
            }
            int count = m_plan.CountAt(Age);
            if (count == m_count)
                return;
            m_count = count;
            m_scene.Counted(count);
        }

        private void Draw(float t)
        {
            float focus = m_settings.Focus(t, m_plan.Times), bank = m_settings.Bank(t, m_plan.Times);
            DrawBoard(t, focus, bank);
            DrawBanner(t, focus, bank);
            DrawSky(t, focus);
        }
    }
}
