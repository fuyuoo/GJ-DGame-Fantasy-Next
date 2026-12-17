using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using GameProto;
using UnityEngine;
using UnityEngine.Video;

namespace GameLogic
{
    /// <summary>
    /// 开场视频窗口（spec #472）：本机首次进入棋盘时盖在棋盘之上的全屏视频，带声音。
    /// 视频地址与“跳过”出现的延迟取自功能参数表；画面按“铺满裁切”适配，不写死视频尺寸。
    /// 播完、点跳过、失败（资源缺失、准备超时、解码报错）都走 <see cref="End"/>：写“已播放”标记、恢复音乐音量，
    /// 在开始淡出的同一帧让棋盘开局入场（spec #481）：视频层沿最后一镜的推进方向继续放大并加速淡出，棋盘从略放大收到 1:1，
    /// 观感是镜头穿过收纳盒进入棋盘；等淡出与入场都完成才关窗，期间继续拦截输入；
    /// 窗口被外部关闭（顶号、回登录页）只清理、不写标记，棋盘直接收尾。棋盘先销毁时窗口随之关闭。
    /// 窗口关闭时释放视频、RenderTexture 并恢复音乐音量。
    /// 窗口全屏拦截输入，Esc 与返回键忽略。节点引用来自生成的 <c>OpeningVideoUI_Gen.g.cs</c>。
    /// </summary>
    public partial class OpeningVideoUI
    {
        #region Override

        // 盖在棋盘页及其弹窗之上；不用 FullScreen，避免框架把下面的棋盘隐藏。
        protected override UILayer windowLayer => UILayer.Top;

        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        public override bool CanEscClose => false;

        protected override void OnCreate()
        {
            // 先藏起棋盘再启动任何流程：资源缺失在下面同步失败时，入场要接在藏起来之后。
            // 棋盘已销毁时这里抛出，框架关窗；此时还没改音量也没建流程，OnDestroy 只做棋盘收尾。
            m_board = (MergeBoardUI)UserData;
            m_board.HideForIntro();

            m_flow = new OpeningVideoFlow();
            m_textSkipOpening.text = G.R(TEXT_SKIP);
            m_rimgOpeningVideo.enabled = false;
            m_canvasGroupSkipOpening.gameObject.SetActive(false);
            SetUIFit(m_rectOpeningSafe);

            // 视频自带声音不走音乐类：播放期间把音乐音量压到最小，结束时恢复。
            var audio = GameModule.AudioModule;
            m_musicVolume = audio.MusicVolume;
            m_musicLowered = true;
            audio.MusicVolume = 0f;

            PlayAsync(gameObject.GetCancellationTokenOnDestroy()).Forget();
        }

        protected override void OnUpdate()
        {
            // 棋盘先被销毁（顶号、回登录页）：窗口随之关闭，不卡在等入场上。
            if (m_board.IsDestroyed)
            {
                Close();
                return;
            }
            if (m_windowSize != rectTransform.rect.size)
                FitVideo();
        }

        protected override void OnDestroy()
        {
            // 先让棋盘收尾；窗口加载失败或 OnCreate 中途失败时棋盘没有被藏起来，这里是无操作。
            m_board?.FinishIntro();
            if (m_flow == null)
                return;

            // 外部关闭：还没结束就按被打断处理，不写标记。
            m_flow.End(OpeningVideoEnd.Interrupted);
            RestoreMusic();
            ReleaseVideo();
        }

        #endregion

        #region 字段

        // 准备（解码器就绪、出第一帧）的期限，从资源加载完成后开始计时，超过按失败处理；属于技术约束，不进配置。
        private const float PREPARE_TIMEOUT_SECONDS = 10f;
        private const int TEXT_SKIP = 51000006;
        // 表现参数，只在窗口里。
        private const float SKIP_FADE_IN_SECONDS = 0.3f;
        // 结束时窗口淡出（正弦缓入，越到后面越快）的时长；棋盘入场在淡出开始的同一帧起播。
        internal const float FADE_OUT_SECONDS = 0.5f;
        // 淡出同时视频层沿最后一镜的推进方向匀速放大到的倍数；最后一镜本身推进很快，缓入会在衔接处顿一下。
        internal const float VIDEO_PUSH_SCALE = 1.3f;
        // 兜底：淡出加入场总时长上限再加余量，仍没等到两者完成就直接关窗。
        internal const float CLOSE_TIMEOUT_SECONDS = FADE_OUT_SECONDS + MergeBoardIntroPlan.TOTAL_LIMIT + 1f;

        private OpeningVideoFlow m_flow;
        private MergeBoardUI m_board;
        private VideoClip m_clip;
        private VideoPlayer m_player;
        private RenderTexture m_renderTexture;
        private float m_musicVolume;
        private bool m_musicLowered;
        private bool m_fadeDone;
        private bool m_error;
        private bool m_reachedEnd;
        private bool m_skipShown;
        private Vector2 m_videoSize;
        private Vector2 m_windowSize;

        #endregion

        #region 函数

        private async UniTaskVoid PlayAsync(CancellationToken token)
        {
            try
            {
                if (!await StartAsync(token))
                {
                    End(OpeningVideoEnd.Failed);
                    return;
                }
                await WatchAsync(token);
            }
            catch (OperationCanceledException)
            {
                // 窗口已销毁，清理在 OnDestroy。
            }
            catch (Exception exception)
            {
                DLogger.Error($"开场视频播放出错：{exception}");
                End(OpeningVideoEnd.Failed);
            }
        }

        /// <summary>加载、准备并开始播放，出第一帧后才显示画面；任何一步失败或超时返回 false。</summary>
        private async UniTask<bool> StartAsync(CancellationToken token)
        {
            string address = TbFuncParamConfig.OpeningVideoAddress;
            if (string.IsNullOrEmpty(address) || !GameModule.ResourceModule.CheckLocationValid(address))
            {
                DLogger.Warning($"开场视频资源不存在：[{address}]");
                return false;
            }

            var clip = await GameModule.ResourceModule.LoadAssetAsync<VideoClip>(address, token);
            if (token.IsCancellationRequested)
            {
                if (clip != null)
                    GameModule.ResourceModule.UnloadAsset(clip);
                token.ThrowIfCancellationRequested();
            }
            if (clip == null)
                return false;
            m_clip = clip;

            m_videoSize = new Vector2(clip.width, clip.height);
            m_renderTexture = new RenderTexture((int)clip.width, (int)clip.height, 0, RenderTextureFormat.ARGB32)
                { name = "OpeningVideoRT" };
            m_player = m_rimgOpeningVideo.gameObject.AddComponent<VideoPlayer>();
            m_player.playOnAwake = false;
            m_player.isLooping = false;
            m_player.renderMode = VideoRenderMode.RenderTexture;
            m_player.targetTexture = m_renderTexture;
            m_player.audioOutputMode = VideoAudioOutputMode.Direct;
            m_player.source = VideoSource.VideoClip;
            m_player.clip = clip;
            m_player.errorReceived += (_, message) =>
            {
                DLogger.Warning($"开场视频解码出错：{message}");
                m_error = true;
            };
            m_player.loopPointReached += _ => m_reachedEnd = true;

            // 期限从加载完成之后起算，不含上面的资源加载。
            float deadline = Time.realtimeSinceStartup + PREPARE_TIMEOUT_SECONDS;
            m_player.Prepare();
            while (!m_player.isPrepared)
            {
                if (m_error || Time.realtimeSinceStartup > deadline)
                    return false;
                await UniTask.NextFrame(token);
            }

            m_player.Play();
            while (!m_player.isPlaying || m_player.frame < 1)
            {
                if (m_error || Time.realtimeSinceStartup > deadline)
                    return false;
                await UniTask.NextFrame(token);
            }

            m_rimgOpeningVideo.texture = m_renderTexture;
            m_rimgOpeningVideo.enabled = true;
            FitVideo();
            return true;
        }

        /// <summary>播放中逐帧看：解码出错按失败结束，到点显示“跳过”，播完（含切后台回来后发现已停止）按播完结束。</summary>
        private async UniTask WatchAsync(CancellationToken token)
        {
            int skipDelay = TbFuncParamConfig.OpeningVideoSkipDelay;
            while (!m_flow.Ended)
            {
                if (m_error)
                {
                    End(OpeningVideoEnd.Failed);
                    return;
                }
                if (!m_skipShown && OpeningVideoFlow.SkipVisible((long)(m_player.time * 1000), skipDelay))
                    ShowSkip();
                if (m_reachedEnd || (!m_player.isPlaying && !m_player.isPaused))
                {
                    End(OpeningVideoEnd.Completed);
                    return;
                }
                await UniTask.NextFrame(token);
            }
        }

        /// <summary>画面按“铺满裁切”适配窗口：等比放大到两个方向都盖住，超出的部分裁掉。</summary>
        private void FitVideo()
        {
            m_windowSize = rectTransform.rect.size;
            if (m_videoSize.x <= 0 || m_videoSize.y <= 0)
                return;
            float cover = Mathf.Max(m_windowSize.x / m_videoSize.x, m_windowSize.y / m_videoSize.y);
            m_rimgOpeningVideo.rectTransform.sizeDelta = m_videoSize * cover;
        }

        private void ShowSkip()
        {
            m_skipShown = true;
            m_canvasGroupSkipOpening.alpha = 0f;
            m_canvasGroupSkipOpening.gameObject.SetActive(true);
            m_canvasGroupSkipOpening.DOFade(1f, SKIP_FADE_IN_SECONDS).SetUpdate(true).SetLink(gameObject);
        }

        /// <summary>
        /// 播完、跳过、失败三种结束的统一出口：第一次结束写“已播放”标记、恢复音乐音量，
        /// 窗口开始淡出的同一帧让棋盘入场，淡出与入场都完成后关窗。
        /// </summary>
        private void End(OpeningVideoEnd reason)
        {
            if (!m_flow.End(reason))
                return;
            var save = LoginSaveData.Get;
            save.OpeningVideoPlayed = 1;
            save.Save();
            if (m_player != null)
                m_player.Pause();
            m_btnSkipOpening.interactable = false;
            RestoreMusic();
            var intro = m_board.PlayIntro();
            m_rimgOpeningVideo.rectTransform.DOScale(VIDEO_PUSH_SCALE, FADE_OUT_SECONDS).SetEase(Ease.Linear).SetUpdate(true).SetLink(gameObject);
            m_canvasGroupOpening.DOFade(0f, FADE_OUT_SECONDS).SetEase(Ease.InSine).SetUpdate(true).SetLink(gameObject)
                .OnComplete(() => m_fadeDone = true);
            CloseWhenDoneAsync(intro, gameObject.GetCancellationTokenOnDestroy()).Forget();
        }

        /// <summary>淡出与入场都完成才关窗（窗口淡出到透明后仍拦截输入）；超时直接关。窗口先被关闭时取消。</summary>
        private async UniTaskVoid CloseWhenDoneAsync(UniTask intro, CancellationToken token)
        {
            float deadline = Time.realtimeSinceStartup + CLOSE_TIMEOUT_SECONDS;
            try
            {
                while ((!m_fadeDone || intro.Status == UniTaskStatus.Pending) && Time.realtimeSinceStartup < deadline)
                    await UniTask.NextFrame(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            Close();
        }

        /// <summary>把音乐音量还原为播放前的值；只还原一次，没压过音量时不动。</summary>
        private void RestoreMusic()
        {
            if (!m_musicLowered)
                return;
            m_musicLowered = false;
            GameModule.AudioModule.MusicVolume = m_musicVolume;
        }

        private void ReleaseVideo()
        {
            if (m_player != null)
            {
                m_player.Stop();
                m_player.targetTexture = null;
                UnityEngine.Object.Destroy(m_player);
            }
            m_player = null;
            if (m_rimgOpeningVideo != null)
                m_rimgOpeningVideo.texture = null;
            if (m_renderTexture != null)
            {
                m_renderTexture.Release();
                UnityEngine.Object.Destroy(m_renderTexture);
            }
            m_renderTexture = null;
            if (m_clip != null)
                GameModule.ResourceModule.UnloadAsset(m_clip);
            m_clip = null;
        }

        #endregion

        #region 事件

        private partial void OnClickSkipOpeningBtn() => End(OpeningVideoEnd.Skipped);

        #endregion
    }
}
