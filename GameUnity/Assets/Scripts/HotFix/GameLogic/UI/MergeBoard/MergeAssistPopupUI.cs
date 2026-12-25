using System;
using System.Collections.Generic;
using DG.Tweening;
using DGame;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>棋盘页打开应援弹窗时给的东西。</summary>
    internal sealed class MergeAssistPopupData
    {
        /// <summary>打开时的内容。</summary>
        public MergeAssistPopupView View;
        /// <summary>弹窗打开期间由弹窗设置：棋盘页每次整体重算后用新的内容调用；关闭时清空。</summary>
        public Action<MergeAssistPopupView> Changed;
        /// <summary>提交领取，返回是否被接受；被拒的提示由棋盘页给出。</summary>
        public Func<bool> Claim;
        /// <summary>解锁弹窗点了“看看吧”，关窗之后调用。</summary>
        public Action Look;
    }

    /// <summary>
    /// 应援弹窗，照策划版 <c>panels.js</c> 的 openSupport 与 <c>game.css</c> 的 support 样式：插画、说明、进度条、奖励预览和主按钮。
    /// 主按钮可领取时提交领取，被接受才关窗；其余时候是“知道了”，只关窗。点礼物图标展开或收起奖励预览。
    /// 第 3 天开工的解锁弹窗也是它：标题、说明不同，主按钮是“看看吧”，点了开始应援教学；没点就关掉由界面逻辑当作跳过。
    /// 打开时面板弹出，关闭没有动画；开关不播音效，点主按钮和礼物图标播点击音。点弹窗外、关闭按钮和返回键都只关窗。
    /// 切后台不关；快照恢复与关闭棋盘页时由棋盘页关掉。节点引用来自生成的 <c>MergeAssistPopupUI_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeAssistPopupUI
    {
        private const int TEXT_TITLE = 51000820;
        private const int TEXT_CLAIM = 51000003;
        private const int TEXT_OK = 51000845;
        private const int TEXT_UNLOCK_TITLE = 51000890;
        private const int TEXT_LOOK = 51000892;
        // 说明里变色的几个字比其余大一成，两边各让开一点（策划版 .support-intro em）；让开的距离用小字号的空格撑出来。
        private const float EMPHASIS_SCALE = 1.1f;
        private const float EMPHASIS_SPACE = 0.4f;
        // 奖励预览两组内容的横向间距按 flex 的 space-evenly：三处空隙相等。
        private const float TOOL_GAP = 2.7f;
        // 只有一件道具时图标略大。
        private const float SINGLE_TOOL_SCALE = 1.09f;
        private const float MATERIAL_STEP = 67f;
        private const float LABEL_GAP = 6.5f;
        // 第三个材料图标往下错开，竖线跟着变长。
        private const float THIRD_MATERIAL_DROP = 21.6f;

        private MergeAssistPopupData m_data;
        private MergeAssistTweenSettings m_settings;
        private readonly MergeIconCache m_icons = new();
        private Image[] m_tools, m_materials;

        // 只弹面板，遮罩从第一帧起就盖满棋盘。
        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override void OnCreate()
        {
            // 遮罩只挡射线，方向键和提交键仍会派发给棋盘上选中的按钮。
            EventSystem.current.SetSelectedGameObject(null);
            MergeDesign.Fit(rectTransform, m_rectDesign);
            m_settings = GameModule.ResourceModule.LoadAsset<MergeAssistTweenSettings>(nameof(MergeAssistTweenSettings));
            m_tools = m_tfAssistToolIcons.GetComponentsInChildren<Image>(true);
            m_materials = m_tfAssistMaterialIcons.GetComponentsInChildren<Image>(true);
            m_canvasGroupAssistPreview.gameObject.SetActive(false);
            m_data = (MergeAssistPopupData)UserData;
            m_data.Changed = Show;
            Show(m_data.View);
            Pop(m_canvasGroupAssistPanel, m_settings.PopupSeconds);
            if (m_data.View.Unlock)
                InviteToLook();
        }

        // 解锁时手指一直轻点“看看吧”，按钮背后一直发光，照策划版 guide-tap 与 fan-glint；窗口销毁时随之停下。
        private void InviteToLook()
        {
            var hand = m_imgAssistHand.rectTransform;
            float tap = m_settings.LookTapSeconds * 0.5f;
            var pressed = hand.anchoredPosition;
            hand.anchoredPosition = pressed + new Vector2(m_settings.LookTapDistance, -m_settings.LookTapDistance);
            hand.DOAnchorPos(pressed, tap).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetLink(gameObject);
            hand.DOScale(m_settings.LookTapScale, tap).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetLink(gameObject);
            var glow = m_imgAssistMainGlow.color;
            m_imgAssistMainGlow.color = new Color(glow.r, glow.g, glow.b, m_settings.LookGlowFrom);
            m_imgAssistMainGlow.DOFade(1f, m_settings.LookGlowSeconds * 0.5f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo)
                .SetLink(gameObject);
        }

        protected override void OnDestroy()
        {
            if (m_data != null)
                m_data.Changed = null;
            if (m_settings != null)
                GameModule.ResourceModule.UnloadAsset(m_settings);
            m_icons.Dispose();
        }

        private void Show(MergeAssistPopupView view)
        {
            m_data.View = view;
            int emphasis = Mathf.RoundToInt(m_textAssistIntro.fontSize * EMPHASIS_SCALE);
            string space = $"<size={Mathf.RoundToInt(m_textAssistIntro.fontSize * EMPHASIS_SPACE)}> </size>";
            m_textAssistIntro.text = view.Intro.Replace("<color=", $"{space}<size={emphasis}><color=")
                .Replace("</color>", $"</color></size>{space}");
            m_textAssistProgress.text = $"{view.Stars}/{view.Target}";
            float full = ((RectTransform)m_rectAssistProgress.parent).rect.width;
            m_rectAssistProgress.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                full * Mathf.Clamp01((float)view.Stars / view.Target));
            m_textAssistTitle.text = G.R(view.Unlock ? TEXT_UNLOCK_TITLE : TEXT_TITLE);
            m_textAssistMain.text = G.R(view.Unlock ? TEXT_LOOK : view.Ready ? TEXT_CLAIM : TEXT_OK);
            m_imgAssistHand.gameObject.SetActive(view.Unlock);
            m_imgAssistMainGlow.gameObject.SetActive(view.Unlock);
            ShowRewards(view);
        }

        // 左边道具、右边材料，两组各自的宽度随图标数和文字变，整体等间距排开。
        private void ShowRewards(MergeAssistPopupView view)
        {
            int tools = ShowIcons(m_tools, view.Tools), materials = ShowIcons(m_materials, view.Materials);
            m_textAssistTools.text = view.ToolLabel;
            m_textAssistMaterials.text = view.MaterialLabel;

            m_tfAssistToolIcons.localScale = Vector3.one * (tools == 1 ? SINGLE_TOOL_SCALE : 1f);
            float toolWidth = m_tools[0].rectTransform.rect.width;
            for (int i = 0; i < tools; i++)
                m_tools[i].rectTransform.anchoredPosition = new Vector2((i - (tools - 1) * 0.5f) * (toolWidth + TOOL_GAP),
                    m_tools[i].rectTransform.anchoredPosition.y);
            float left = Mathf.Max(tools * (toolWidth + TOOL_GAP) - TOOL_GAP, LabelWidth(m_textAssistTools));

            var icon = m_materials[0].rectTransform;
            m_imgAssistPreviewLine.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                icon.rect.height + (materials > 2 ? THIRD_MATERIAL_DROP : 0f));
            float iconLeft = icon.anchoredPosition.x - icon.rect.width * 0.5f;
            float start = materials == 0 ? iconLeft : iconLeft + (materials - 1) * MATERIAL_STEP + icon.rect.width + LABEL_GAP;
            var label = m_textAssistMaterials.rectTransform;
            label.anchoredPosition = new Vector2(start, label.anchoredPosition.y);
            float right = start + LabelWidth(m_textAssistMaterials);

            var area = ((RectTransform)m_canvasGroupAssistPreview.transform).rect;
            float gap = (area.width - left - right) / 3f;
            m_tfAssistTools.localPosition = new Vector3(area.xMin + gap + left * 0.5f, 0f);
            m_tfAssistMaterials.localPosition = new Vector3(area.xMax - gap - right, 0f);
        }

        private static float LabelWidth(Text label) => Mathf.Min(label.preferredWidth, label.rectTransform.rect.width);

        // 图标比格子多时只显示前几个，返回显示的个数。
        private int ShowIcons(Image[] slots, IReadOnlyList<int> pieces)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i].gameObject.SetActive(i < pieces.Count);
                if (i < pieces.Count)
                    slots[i].sprite = m_icons.Get(MergeIcons.Piece(pieces[i]));
            }
            return Mathf.Min(slots.Length, pieces.Count);
        }

        // 策划版 @keyframes pop：从略小、半透明弹到原样。
        private void Pop(CanvasGroup target, float seconds)
        {
            DOTween.Kill(target);
            target.alpha = m_settings.PopupFadeFrom;
            target.transform.localScale = Vector3.one * m_settings.PopupFrom;
            DOTween.Sequence().SetTarget(target).SetLink(gameObject)
                .Insert(0f, target.DOFade(1f, seconds).SetEase(m_settings.PopupEase))
                .Insert(0f, target.transform.DOScale(1f, seconds).SetEase(m_settings.PopupEase));
        }

        private partial void OnClickAssistMainBtn()
        {
            MergeSounds.PlayUI(MergeSounds.BuyClick);
            if (m_data.View.Unlock)
            {
                // 先关窗：开始演出会整体重算，开着时内容会换成平时的一瞬间。
                Close();
                m_data.Look();
            }
            else if (!m_data.View.Ready || m_data.Claim())
                Close();
        }

        private partial void OnClickAssistRewardsBtn()
        {
            MergeSounds.PlayUI(MergeSounds.BuyClick);
            var preview = m_canvasGroupAssistPreview.gameObject;
            preview.SetActive(!preview.activeSelf);
            if (preview.activeSelf)
                Pop(m_canvasGroupAssistPreview, m_settings.PreviewSeconds);
        }

        private partial void OnClickCloseAssistBtn() => Close();

        private partial void OnClickAssistDismissBtn() => Close();
    }
}
