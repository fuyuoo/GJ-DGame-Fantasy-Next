using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>应援礼盒入口在发奖期间藏起哪些部分（策划版 supportHud 里 bonus 的两段）。</summary>
    internal enum MergeAssistCover
    {
        None,
        /// <summary>礼盒已经归位，由发奖画面画；进度条照常显示。</summary>
        Gift,
        /// <summary>礼盒在中央，入口整个收起。</summary>
        All
    }

    /// <summary>
    /// 棋盘右上角的应援礼盒：平时是礼盒和进度条，待领时放大发光、带感叹号和领取按钮，按周期轻晃，并露出“应援礼盒到啦”气泡。
    /// 只照 <see cref="Render"/> 传入的参数画；画面逐帧按待领了多久算，公式照策划版 <c>support-motion.js</c> 的 drawReadyGift、drawGiftNotice。
    /// 根节点的轴心是策划版的 (supportX, supportY)。
    /// </summary>
    public partial class MergeAssistEntry
    {
        private const int TEXT_CLAIM = 51000003;
        private const int TEXT_NOTICE = 51000821;
        // 星芒图按半径 20 导出，边长 80。
        private const float GLINT_SIZE = 4f;
        // 气泡尖角到气泡中心的距离：弹出时尖角不动。
        private const float NOTICE_TIP = 211f;
        // 星星落在礼盒中心，比根节点低。
        private const float STAR_TARGET_DROP = 11f;

        private MergeAssistTweenSettings m_settings;
        private Action m_tap;
        private MergeAssistView m_view;
        private int m_day;
        // 待领了多久，负数为还没开始计时。
        private float m_readyAge = -1f;
        private Image[] m_sparks, m_glints, m_noticeGlints;
        private Vector2 m_rest, m_readyGiftRest, m_noticeRest;
        private bool m_folded;
        private MergeAssistCover m_cover;

        /// <summary>待领提醒已经计时的秒数，没有待领或还没开始时为负数；测试读它。</summary>
        internal float ReadyAge => m_readyAge;

        protected override void OnCreate()
        {
            m_settings = GameModule.ResourceModule.LoadAsset<MergeAssistTweenSettings>(nameof(MergeAssistTweenSettings));
            m_sparks = m_tfAssistSparks.GetComponentsInChildren<Image>(true);
            m_glints = m_tfAssistGlints.GetComponentsInChildren<Image>(true);
            m_noticeGlints = m_tfAssistNoticeGlints.GetComponentsInChildren<Image>(true);
            m_rest = rectTransform.anchoredPosition;
            m_readyGiftRest = m_rectAssistReadyGift.anchoredPosition;
            m_noticeRest = ((RectTransform)m_canvasGroupAssistNotice.transform).anchoredPosition;
            m_goAssistStarFly.SetActive(false);
            Render(default, 0);
        }

        protected override void OnDestroy()
        {
            if (m_settings != null)
                GameModule.ResourceModule.UnloadAsset(m_settings);
            m_settings = null;
        }

        /// <param name="tap">点礼盒、领取按钮或气泡。</param>
        internal void Initialize(Action tap) => m_tap = tap;

        /// <summary>换成新的显示；不再待领或换了经营日时，提醒重新开始（策划版 setDay）。</summary>
        internal void Render(in MergeAssistView view, int day)
        {
            if (!view.Ready || day != m_day)
                m_readyAge = -1f;
            m_view = view;
            m_day = day;
            ShowParts();
            if (!view.Ready)
                HideNotice();
            if (!view.Shown)
                return;

            m_textAssistCount.text = $"{view.Stars}/{view.Target}";
            m_textAssistClaim.text = G.R(TEXT_CLAIM);
            m_textAssistNotice.text = G.R(TEXT_NOTICE);
            float fill = Mathf.Clamp01((float)view.Stars / view.Target);
            m_imgAssistFill.gameObject.SetActive(fill > 0f);
            m_imgAssistFill.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                m_rectAssistFillArea.rect.width * fill);
            ShowReady();
        }

        /// <summary>平时的礼盒图：发奖画面里的礼盒回到它的位置和大小。藏起来时位置照样有效。</summary>
        internal RectTransform Gift => m_imgAssistGift.rectTransform;

        /// <summary>发奖期间让出位置，礼盒由发奖画面画。</summary>
        internal void Cover(MergeAssistCover cover)
        {
            m_cover = cover;
            ShowParts();
        }

        private void ShowParts()
        {
            m_goAssistIdle.SetActive(m_view.Shown && !m_view.Ready && m_cover != MergeAssistCover.All);
            m_imgAssistGift.gameObject.SetActive(m_cover == MergeAssistCover.None);
            m_goAssistReady.SetActive(m_view.Shown && m_view.Ready && m_cover == MergeAssistCover.None);
        }

        /// <summary>待领提醒重新开始计时，下一次可以计时时从头露出气泡。</summary>
        internal void RestartReminder() => m_readyAge = -1f;

        /// <summary>每帧推进待领提醒。</summary>
        /// <param name="awake">可以开始计时，见 <see cref="MergeBoardViewLogic.AssistAwake"/>。</param>
        /// <param name="noticeClear">气泡可以露出来，见 <see cref="MergeBoardViewLogic.AssistNoticeClear"/>。</param>
        internal void Tick(float deltaSeconds, bool awake, bool noticeClear)
        {
            if (!m_view.Ready)
                return;
            if (m_readyAge >= 0f)
                m_readyAge += deltaSeconds;
            else if (awake)
                m_readyAge = 0f;
            ShowReady();
            ShowNotice(noticeClear);
        }

        private void ShowReady()
        {
            if (!m_view.Ready)
                return;

            float age = Mathf.Max(0f, m_readyAge);
            float phase = age % TbMergeAssistConfig.Instance.Data.ShakeCycleSeconds;
            float jump = Mathf.Sin(Mathf.PI * Mathf.Clamp01(phase / m_settings.ShakeSeconds));
            jump *= jump;
            m_rectAssistReadyGift.anchoredPosition = m_readyGiftRest + Vector2.up * (m_settings.ShakeRise * jump);
            m_rectAssistReadyGift.localScale = Vector3.one * (1f + m_settings.ShakeScale * jump);
            m_rectAssistReadyGift.localRotation = Clockwise(m_settings.ShakeTilt * jump * Mathf.Sin(phase * m_settings.ShakeSpeed));

            float burst = age / m_settings.BurstSeconds;
            m_imgAssistRing.gameObject.SetActive(burst < 1f);
            m_tfAssistSparks.gameObject.SetActive(burst < 1f);
            if (burst < 1f)
            {
                float spread = 1f - Mathf.Pow(1f - burst, 3f);
                m_imgAssistRing.rectTransform.sizeDelta = Vector2.one * (m_settings.RingFrom + m_settings.RingGrow * spread);
                Fade(m_imgAssistRing, 1f - burst * burst);
                for (int i = 0; i < m_sparks.Length; i++)
                    ShowSpark(m_sparks[i], i, burst, spread);
            }
            for (int i = 0; i < m_glints.Length; i++)
            {
                float shine = 0.65f + 0.35f * Mathf.Sin(5f * age + 2f * i);
                ShowGlint(m_glints[i], 8f + 10f * shine, shine);
            }
        }

        // 策划版 flare：星点按黄金角散开，边飞边落、转动，先大后小。
        private void ShowSpark(Image spark, int index, float progress, float spread)
        {
            float angle = index * 2.4f + 0.43f;
            float radius = spread * m_settings.SparkDistance * (0.48f + 0.7f * Noise(index + 14));
            var rect = spark.rectTransform;
            rect.anchoredPosition = new Vector2(Mathf.Cos(angle) * radius,
                -Mathf.Sin(angle) * radius * 0.77f - 37f * progress * progress);
            rect.localScale = Vector3.one *
                ((0.26f + Noise(index + 90) * 0.54f) * Mathf.Pow(Mathf.Sin(Mathf.PI * progress), 0.55f));
            rect.localRotation = Clockwise(progress * 1.6f + index);
            Fade(spark, 1f - progress * progress);
        }

        private void ShowNotice(bool clear)
        {
            float age = Mathf.Max(0f, m_readyAge);
            float stay = TbMergeAssistConfig.Instance.Data.NoticeSeconds;
            if (!clear || age >= stay)
            {
                HideNotice();
                return;
            }

            var notice = (RectTransform)m_canvasGroupAssistNotice.transform;
            float alpha = Mathf.SmoothStep(0f, 1f, age / m_settings.NoticeFadeInSeconds) *
                Mathf.SmoothStep(0f, 1f, (stay - age) / m_settings.NoticeFadeOutSeconds);
            float scale = Mathf.LerpUnclamped(m_settings.NoticePopFrom, 1f, Spring(Mathf.Clamp01(age / m_settings.NoticePopSeconds)));
            m_canvasGroupAssistNotice.alpha = alpha;
            m_canvasGroupAssistNotice.blocksRaycasts = alpha > 0.5f;
            notice.localScale = Vector3.one * scale;
            notice.anchoredPosition = m_noticeRest + Vector2.right * (NOTICE_TIP * (1f - scale));
            notice.gameObject.SetActive(true);
            float shine = Mathf.Sin(age * 4f);
            ShowGlint(m_noticeGlints[0], 13f + 3f * shine, 1f);
            ShowGlint(m_noticeGlints[1], 10f - 3f * shine, 1f);
            // 缎带上的闪光只在弹出后亮一次。
            float glint = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(0.22f, 0.88f, age));
            ShowGlint(m_noticeGlints[2], 14f * glint, glint);
        }

        private void HideNotice() => m_canvasGroupAssistNotice.gameObject.SetActive(false);

        /// <summary>
        /// 日程入口展开时礼盒让到它旁边，<paramref name="position"/> 是让开后根节点的位置（与静止位置同一坐标）；为空时回到静止位置。
        /// 展开跟着入口的动画，其余情况直接就位。
        /// </summary>
        /// <param name="scale">入口在这档屏幕上的缩放，礼盒跟着缩，保持策划版里两者的比例。</param>
        internal void Fold(Vector2? position, float scale, bool animate)
        {
            bool folded = position != null;
            if (folded == m_folded && (!folded || DOTween.IsTweening(rectTransform)))
                return;

            DOTween.Kill(rectTransform);
            var to = position ?? m_rest;
            float size = folded ? scale : 1f;
            if (folded && !m_folded && animate)
                DOTween.Sequence().SetTarget(rectTransform).SetLink(gameObject)
                    .Insert(m_settings.FoldDelay, rectTransform.DOAnchorPos(to, m_settings.FoldSeconds).SetEase(m_settings.FoldEase))
                    .Insert(m_settings.FoldDelay, rectTransform.DOScale(size, m_settings.FoldSeconds).SetEase(m_settings.FoldEase));
            else
            {
                rectTransform.anchoredPosition = to;
                rectTransform.localScale = Vector3.one * size;
            }
            m_folded = folded;
        }

        /// <summary>让开的移动直接到位（切后台、恢复）。</summary>
        internal void CompleteAnimations() => DOTween.Complete(rectTransform);

        /// <summary>
        /// 交付得到的星星从订单卡飞到礼盒，到达时结束（策划版 drawOrderDelivery）；取消后立即收掉。
        /// </summary>
        /// <param name="layer">飞行层，排在礼盒之下，星星飞到礼盒后面。</param>
        /// <param name="from">卡上星标的世界坐标。</param>
        /// <param name="fromScale">卡片此刻的缩放。</param>
        /// <param name="last">这颗星攒满了可领的一盒：更大、带光。</param>
        internal async UniTask FlyStar(Transform layer, Vector3 from, float fromScale, bool last, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return;

            var star = UnityEngine.Object.Instantiate(m_goAssistStarFly, layer, false);
            var parts = star.GetComponentsInChildren<Image>(true);
            parts[0].gameObject.SetActive(last);
            var start = layer.InverseTransformPoint(from);
            float grow = last ? m_settings.LastStarGrow : m_settings.StarGrow;
            float rise = m_settings.StarRise, size = m_settings.StarSize;
            void Move(float t)
            {
                var end = layer.InverseTransformPoint(rectTransform.position) + Vector3.down * STAR_TARGET_DROP;
                float arc = Mathf.Sin(Mathf.PI * t);
                star.transform.localPosition = new Vector3(Mathf.Lerp(start.x, end.x, t * (2f - t)),
                    Mathf.Lerp(start.y, end.y, t) + rise * arc);
                parts[1].transform.localScale = Vector3.one * (Mathf.Lerp(fromScale, 1f, t) * (size + grow * arc) / size);
            }

            star.SetActive(true);
            Move(0f);
            var arrived = new UniTaskCompletionSource();
            var tween = DOVirtual.Float(0f, 1f, m_settings.StarSeconds, Move).SetEase(Ease.Linear).SetTarget(star).SetLink(gameObject)
                .OnKill(() => arrived.TrySetResult());
            try
            {
                using (token.Register(() => tween.Kill()))
                    await arrived.Task;
            }
            finally
            {
                UnityEngine.Object.Destroy(star);
            }
        }

        private partial void OnClickAssistIdleBtn() => m_tap?.Invoke();
        private partial void OnClickAssistReadyBtn() => m_tap?.Invoke();
        private partial void OnClickAssistNoticeBtn() => m_tap?.Invoke();

        // 以下照策划版 base.js。画布的角度以顺时针为正。
        private static Quaternion Clockwise(float radians) => Quaternion.Euler(0f, 0f, -radians * Mathf.Rad2Deg);

        private static float Spring(float t) => 1f + 2.55f * Mathf.Pow(t - 1f, 3f) + 1.55f * (t - 1f) * (t - 1f);

        private static float Noise(int seed)
        {
            double value = Math.Sin(seed * 345.618 + 15) * 4528.14 % 1;
            return (float)((value + 1) % 1);
        }

        private static void Fade(Image image, float alpha)
        {
            var color = image.color;
            color.a = alpha;
            image.color = color;
        }

        private static void ShowGlint(Image glint, float radius, float alpha)
        {
            glint.rectTransform.sizeDelta = Vector2.one * (radius * GLINT_SIZE);
            Fade(glint, alpha);
        }
    }
}
