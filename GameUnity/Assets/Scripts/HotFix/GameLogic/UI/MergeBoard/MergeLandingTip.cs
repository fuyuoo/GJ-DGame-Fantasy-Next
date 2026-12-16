using DG.Tweening;
using TMPro;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 特殊落地的分档飘字（来源 UI_FlyTips 的 TipItemTemplate 与 UI_FlyTips_Logic.AddTip）：落点上方的文字，最高档在字上方加皇冠。
    /// 模板 <c>m_itemLandingTip</c> 在棋盘页飞行层里，由棋盘页按需克隆、播完放回复用；不接射线、不挡输入。节点引用来自 <c>MergeLandingTip_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeLandingTip
    {
        // 来源 Tip.CreateAppearTween：0.1 倍放大到 1 倍，0.2 秒 OutBack。
        private const float APPEAR_SECONDS = 0.2f;
        private const float APPEAR_START_SCALE = 0.1f;
        // 来源 UI_FlyTips_Logic：出现的同时 OutCubic 上飘 1 世界单位（出现 + 停留 + 渐隐的时长），出现后停留 10 帧（30 帧每秒），再 0.35 秒渐隐。
        private const float HOLD_SECONDS = 10f / 30f;
        private const float FADE_SECONDS = 0.35f;

        private CanvasGroup m_canvasGroup;
        // 底影颜色按档位改：每个实例一份材质副本，随实例销毁。
        private Material m_material;
        private Sequence m_playing;

        /// <summary>正在播（播完或停下后可复用）。</summary>
        public bool Playing => m_playing != null;

        /// <summary>显示的文字。</summary>
        public string Text => m_tmpLandingTip.text;

        /// <summary>文字颜色。</summary>
        public Color TextColor => m_tmpLandingTip.color;

        /// <summary>底影颜色。</summary>
        public Color UnderlayColor => m_material.GetColor(ShaderUtilities.ID_UnderlayColor);

        /// <summary>皇冠显示着。</summary>
        public bool CrownShown => m_imgLandingCrown.gameObject.activeSelf;

        protected override void OnCreate()
        {
            m_canvasGroup = gameObject.GetComponent<CanvasGroup>();
            m_material = m_tmpLandingTip.fontMaterial;
        }

        /// <summary>
        /// 从飞行层局部坐标 <paramref name="start"/>（落点中心）起播：整体按 <paramref name="scale"/>（棋盘缩放）显示，
        /// 横向整体挪进 [<paramref name="minX"/>, <paramref name="maxX"/>] 不被屏幕截断（来源 AdjustTipHorizontalPosition），
        /// 上飘 <paramref name="rise"/>。播完收起；正在播时从头重播。
        /// </summary>
        public void Play(Vector2 start, float scale, float minX, float maxX, float rise, string text, Color textColor,
            Color underlayColor, bool crown)
        {
            Stop();
            m_tmpLandingTip.text = text;
            m_tmpLandingTip.color = textColor;
            m_material.SetColor(ShaderUtilities.ID_UnderlayColor, underlayColor);
            m_imgLandingCrown.gameObject.SetActive(crown);
            m_canvasGroup.alpha = 1f;

            float half = rectTransform.rect.width * scale / 2f;
            start.x = Mathf.Clamp(start.x, minX + half, Mathf.Max(minX + half, maxX - half));
            rectTransform.anchoredPosition = start;
            rectTransform.localScale = Vector3.one * (scale * APPEAR_START_SCALE);
            rectTransform.SetAsLastSibling();
            gameObject.SetActive(true);

            Sequence sequence = null;
            sequence = m_playing = DOTween.Sequence()
                .Append(rectTransform.DOScale(scale, APPEAR_SECONDS).SetEase(Ease.OutBack))
                .Join(rectTransform.DOAnchorPosY(start.y + rise, APPEAR_SECONDS + HOLD_SECONDS + FADE_SECONDS).SetEase(Ease.OutCubic))
                .AppendInterval(HOLD_SECONDS)
                .Append(m_canvasGroup.DOFade(0f, FADE_SECONDS))
                .SetTarget(rectTransform).SetLink(gameObject)
                .OnKill(() =>
                {
                    if (m_playing != sequence)
                        return;
                    m_playing = null;
                    gameObject.SetActive(false);
                });
        }

        /// <summary>停下并收起；没在播时不变。</summary>
        public void Stop() => m_playing?.Kill();

        protected override void OnDestroy()
        {
            Stop();
            Object.Destroy(m_material);
        }
    }
}
