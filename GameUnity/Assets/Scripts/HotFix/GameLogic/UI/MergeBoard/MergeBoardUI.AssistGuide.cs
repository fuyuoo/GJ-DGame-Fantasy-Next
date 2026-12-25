using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;

namespace GameLogic
{
    // 应援教学的接线：走到哪一步由界面逻辑决定（MergeAssistGuide），解锁弹窗是应援弹窗，演出画在发奖画面上，三句话走引导画面。
    public partial class MergeBoardUI
    {
        // 画面上一次照着的步骤。
        private MergeAssistGuideStage m_assistStage;
        // 右上角入口正为演出藏着。
        private bool m_assistEntryHidden;

        /// <summary>应援教学在教；窗口还没创建好时为否。</summary>
        protected bool TeachesAssist => m_viewLogic is { TeachesAssist: true };

        // 在 CreateGuideWatch 之后调用；没有启用引导时不教。
        private MergeAssistGuide CreateAssistGuide()
        {
            if (m_guideWatch == null)
                return null;
            // “跳过”在窗口右下角，不随棋盘摆放，自己让开底部安全区。
            ((RectTransform)m_btnAssistSkip.transform).anchoredPosition += Vector2.up * (Screen.safeArea.yMin * rectTransform.rect.height / Screen.height);
            m_textAssistSkip.text = G.R(TEXT_SKIP);
            var config = BoardGuideConfigMgr.Instance.Config;
            return new MergeAssistGuide(new MergeAssistGuideParameters
            {
                RevealSeconds = config.AssistRevealSeconds, TapDelaySeconds = config.AssistTapDelaySeconds,
                Times = () => m_assist.RevealTimes()
            }, m_guideWatch.Records, new MergeBoardTexts(), (sound, volume) => m_giftShow?.PlayUnlockSound(sound, volume));
        }

        /// <summary>
        /// 照应援教学的进度更新画面：每次整体重算（打断时当场收干净）和每帧各调用一次。
        /// 演出和三句话期间收起底部信息栏、背包入口和右下角的按钮。画面在解锁弹窗开着时载入，还没好时先不画，好了从当时的进度接上。
        /// </summary>
        private void ShowAssistGuide()
        {
            if (m_viewLogic.AssistGuide is not { } guide)
                return;
            if (guide.Stage != m_assistStage)
            {
                m_assistStage = guide.Stage;
                m_rectBottomPart.gameObject.SetActive(!guide.Playing);
                m_goAssistGuideInput.SetActive(guide.Playing);
                m_btnAssistGift.gameObject.SetActive(guide.Stage == MergeAssistGuideStage.Gift);
                if (guide.Stage == MergeAssistGuideStage.Popup)
                    PrepareGiftShow().Forget();
                else if (guide.Stage == MergeAssistGuideStage.Reveal)
                    m_orderBar.SlideTo(new MergeGuideTarget(MergeGuideTargetKind.ProgressCard), m_assist.RailSeconds, Ease.OutCubic);
                else if (!guide.Active)
                    m_giftShow?.EndUnlock(cut: !m_guideWatch.Records.Has(MergeGuideFact.TaughtAssist));
            }
            if (guide.HidesEntry != m_assistEntryHidden)
                m_assist.Cover((m_assistEntryHidden = guide.HidesEntry) ? MergeAssistCover.All : MergeAssistCover.None);
            if (guide.Stage == MergeAssistGuideStage.Gift)
                m_btnAssistGift.transform.position = m_assist.GuideNode.position;
            if (!guide.Playing || m_giftShow is not { Prepared: true })
                return;

            if (!m_giftShow.Unlocking)
            {
                AlignGiftShow();
                m_giftShow.BeginUnlock(m_assist.Gift, m_orderBar.AssistStarSpot);
            }
            // 引导画面第一次说话时才创建，会排到上面去；星标闪动和触区要在它之上。
            m_giftShow.rectTransform.SetAsLastSibling();
            if (guide.Stage == MergeAssistGuideStage.Reveal)
                m_giftShow.DrawUnlock(guide.Plan, guide.Age, m_viewData.Assist.Target);
            else
                m_giftShow.DrawFirstStar(guide.Age, guide.Stage == MergeAssistGuideStage.Order);
        }

        // 教学自己的遮挡：铺满窗口的“继续”挡住棋盘和顶栏，上面只有礼盒（第三句）和“跳过”。
        private partial void OnClickAssistNextBtn() => m_viewLogic.NextAssistLine();

        private partial void OnClickAssistGiftBtn() => m_viewLogic.TapAssistGuideGift();

        private partial void OnClickAssistSkipBtn() => m_viewLogic.SkipAssistGuide();
    }
}
