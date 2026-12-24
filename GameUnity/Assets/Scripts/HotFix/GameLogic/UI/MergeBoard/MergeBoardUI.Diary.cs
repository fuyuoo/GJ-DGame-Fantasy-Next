using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    public partial class MergeBoardUI
    {
        private const int TEXT_DIARY_PREVIEW = 51000722;
        internal const int TEXT_DIARY_REMAINING = 51000723;
        private const int TEXT_DIARY_ALBUM = 51000613;
        private const int TEXT_DIARY_CONTINUE = 51000621;

        private CanvasGroup m_diaryDevelop;
        private Sequence m_diaryEntryTween;
        private Vector2 m_diaryPaperRest;
        private Vector2 m_diaryCameraRest;
        private Vector2 m_diarySlipRest;
        private Vector2 m_diarySweepStart;
        private int m_diaryEntryDay;
        private int m_diaryReadyAfterDelivery;
        private int m_diaryPortraitId;
        private Sprite m_diaryPortrait;

        private void InitializeDiary()
        {
            m_diaryDevelop = m_rectDiaryDevelop.GetComponent<CanvasGroup>();
            m_diaryPaperRest = m_imgDiaryPaper.rectTransform.anchoredPosition;
            m_diaryCameraRest = m_imgDiaryPrintCamera.rectTransform.anchoredPosition;
            m_diarySlipRest = m_imgDiaryPrintSlip.rectTransform.anchoredPosition;
            m_diarySweepStart = m_imgDiarySweep.rectTransform.anchoredPosition;
        }

        private void TapOrderProgress() =>
            m_viewLogic.TapProgressCard(ShowsDiaryPreview(m_viewData) ? OpenDiaryPreview : null);

        private void LandDiaryOrder(System.Action land)
        {
            int day = m_viewData.Day;
            int previous = m_viewData.ProgressDone;
            land();
            if (m_viewData.Day == day && m_viewData.ProgressHasSchedule &&
                m_viewData.ProgressDone > previous && m_viewData.ProgressDone == m_viewData.ProgressTotal)
                m_diaryReadyAfterDelivery = day;
        }

        private void ShowScheduleEntry(MergeBoardViewData data)
        {
            if (data.ProgressCard != MergeProgressCard.Schedule)
            {
                if (m_rectDiaryEntry.gameObject.activeSelf)
                {
                    StopDiaryEntry();
                    m_rectDiaryEntry.gameObject.SetActive(false);
                }
                return;
            }

            var schedule = ScheduleForDay(data.Day);
            bool pendingPhoto = MergeGame.HasPendingPhoto(m_viewLogic.Session.State);
            bool entering = !m_rectDiaryEntry.gameObject.activeSelf || m_diaryEntryDay != data.Day;
            m_diaryEntryDay = data.Day;
            m_rectDiaryEntry.localScale = m_rectOrders.localScale;
            m_rectDiaryEntry.position = m_rectOrders.TransformPoint(new Vector3(0, 205));
            m_textDiaryTitle.text = G.R(schedule.TitleTextId);
            m_textStarEntry.text = G.R(pendingPhoto ? TEXT_DIARY_CONTINUE : schedule.EntryTextId);
            ShowDiaryPortrait(schedule);
            if (!entering)
                return;

            m_rectDiaryEntry.gameObject.SetActive(true);
            if (m_diaryReadyAfterDelivery == data.Day && !pendingPhoto)
                PlayDiaryEntry();
            else
                StopDiaryEntry();
            m_diaryReadyAfterDelivery = 0;
        }

        private void PlayDiaryEntry()
        {
            StopDiaryEntry();
            var camera = m_imgDiaryPrintCamera.rectTransform;
            var source = m_orderBar.DiaryCamera;
            var start = m_rectDiaryEntry.InverseTransformPoint(source.position);
            var paper = m_imgDiaryPaper.rectTransform;
            var slip = m_imgDiaryPrintSlip.rectTransform;
            var sweep = m_imgDiarySweep.rectTransform;
            var button = m_btnStarEntry.transform;

            camera.anchoredPosition = new Vector2(Mathf.Clamp(start.x, -425, 425), start.y);
            camera.localScale = Vector3.one * (source.rect.width / camera.rect.width);
            m_imgDiaryPrintCamera.color = Color.white;
            camera.gameObject.SetActive(true);
            paper.gameObject.SetActive(false);
            paper.anchoredPosition = new Vector2(0, 37);
            paper.localScale = Vector3.one * .185f;
            m_diaryDevelop.alpha = 0;
            m_goDiaryPrintSlot.SetActive(true);
            m_btnStarEntry.interactable = false;
            m_btnStarEntry.gameObject.SetActive(false);

            m_diaryEntryTween = DOTween.Sequence().SetTarget(m_rectDiaryEntry).SetLink(gameObject)
                .Insert(.10f, camera.DOAnchorPos(m_diaryCameraRest, .35f).SetEase(Ease.InOutCubic))
                .Insert(.10f, camera.DOScale(1, .35f).SetEase(Ease.OutBack))
                .Insert(.37f, m_imgDiaryFlash.DOFade(.34f, .10f))
                .Insert(.47f, m_imgDiaryFlash.DOFade(0, .19f))
                .Insert(.46f, slip.DOAnchorPosY(-23, .27f).SetEase(Ease.OutCubic))
                .Insert(.61f, camera.DOAnchorPosY(m_diaryCameraRest.y + 45, .23f).SetEase(Ease.InSine))
                .Insert(.61f, m_imgDiaryPrintCamera.DOFade(0, .23f))
                .InsertCallback(.71f, () =>
                {
                    m_goDiaryPrintSlot.SetActive(false);
                    paper.gameObject.SetActive(true);
                })
                .Insert(.71f, paper.DOAnchorPos(m_diaryPaperRest, .35f).SetEase(Ease.OutCubic))
                .Insert(.71f, paper.DOScale(1, .35f).SetEase(Ease.OutBack))
                .Insert(.76f, m_diaryDevelop.DOFade(1, .36f))
                .Insert(.77f, m_imgDiarySweep.DOFade(.78f, .11f))
                .Insert(.77f, sweep.DOAnchorPosX(-m_diarySweepStart.x, .35f).SetEase(Ease.InOutSine))
                .Insert(.99f, m_imgDiarySweep.DOFade(0, .16f))
                .InsertCallback(1.10f, () =>
                {
                    button.localScale = Vector3.one * .86f;
                    m_btnStarEntry.gameObject.SetActive(true);
                    m_btnStarEntry.interactable = true;
                })
                .Insert(1.10f, button.DOScale(1, .18f).SetEase(Ease.OutBack))
                .OnComplete(() =>
                {
                    m_diaryEntryTween = null;
                    m_imgDiaryPrintCamera.gameObject.SetActive(false);
                });
        }

        private void StopDiaryEntry()
        {
            m_diaryEntryTween?.Kill();
            m_diaryEntryTween = null;
            m_imgDiaryPrintCamera.gameObject.SetActive(false);
            m_goDiaryPrintSlot.SetActive(false);
            m_imgDiaryPrintSlip.rectTransform.anchoredPosition = m_diarySlipRest;
            m_imgDiaryFlash.color = new Color(1, .93f, .98f, 0);
            m_imgDiaryPaper.gameObject.SetActive(true);
            m_imgDiaryPaper.rectTransform.anchoredPosition = m_diaryPaperRest;
            m_imgDiaryPaper.rectTransform.localScale = Vector3.one;
            m_diaryDevelop.alpha = 1;
            m_imgDiarySweep.rectTransform.anchoredPosition = m_diarySweepStart;
            m_imgDiarySweep.color = new Color(1, 1, 1, 0);
            m_btnStarEntry.gameObject.SetActive(true);
            m_btnStarEntry.interactable = true;
            m_btnStarEntry.transform.localScale = Vector3.one;
        }

        private void CompleteDiaryAnimations()
        {
            m_diaryReadyAfterDelivery = 0;
            StopDiaryEntry();
            m_goDiaryPreview.SetActive(false);
        }

        private void OpenDiaryPreview()
        {
            m_goDiaryPreview.SetActive(true);
            RefreshDiaryPreview(m_viewData);
        }

        private partial void OnClickDiaryDismissBtn() => m_goDiaryPreview.SetActive(false);
        private partial void OnClickDiaryPreviewCloseBtn() => OnClickDiaryDismissBtn();

        private partial void OnClickStarAlbumBtn()
        {
            if (!CanOpenStarAlbum())
                return;
            OnClickDiaryDismissBtn();
            ShowSchedule(true);
        }

        private bool CanOpenStarAlbum()
        {
            var session = m_viewLogic.Session;
            var state = session.State;
            return session.PendingCount == 0 && state != null && state.Photos.Count > 0 && state.Photos[0].Day < state.Day;
        }

        private static bool ShowsDiaryPreview(MergeBoardViewData data) =>
            data is { ProgressCard: MergeProgressCard.InProgress, ProgressHasSchedule: true } &&
            data.ProgressDone < data.ProgressTotal;

        private void RefreshDiaryPreview(MergeBoardViewData data)
        {
            if (!m_goDiaryPreview.activeSelf)
                return;
            if (!ShowsDiaryPreview(data))
            {
                m_goDiaryPreview.SetActive(false);
                return;
            }

            var viewport = rectTransform.rect;
            m_rectDiaryPreviewPanel.localScale = Vector3.one * Mathf.Min(viewport.width / 1080f, viewport.height / 2150f);
            m_textDiaryPreviewTitle.text = G.R(TEXT_DIARY_PREVIEW);
            m_textDiaryPreviewDay.text = data.Day.ToString();
            m_btnStarAlbum.gameObject.SetActive(CanOpenStarAlbum());
            m_textDiaryPreviewAlbum.text = G.R(TEXT_DIARY_ALBUM);
            m_textDiaryPreviewLine.text = G.R(TEXT_DIARY_REMAINING, data.ProgressTotal - data.ProgressDone);
            m_textDiaryPreviewProgress.text = $"{data.ProgressDone}/{data.ProgressTotal}";
            m_imgDiaryPreviewFill.fillAmount = Mathf.Clamp01((float)data.ProgressDone / data.ProgressTotal);
        }

        private void ShowDiaryPortrait(MergeScheduleConfig schedule)
        {
            if (m_diaryPortraitId == schedule.Id)
                return;
            ReleaseDiaryPortrait();
            m_diaryPortraitId = schedule.Id;
            // 头像取该日程某个镜头的原画（镜头表），裁切位置和底色是入口卡片的版式。Left、Span 是横向起点和宽度占原画的比例，默认整幅。
            (MergeShotStage? Stage, float Left, float Span, float Top, float Size, Color32 Tint) look = schedule.Template switch
            {
                MergeScheduleTemplate.Concert => (MergeShotStage.Huddle, 0, 1, .215f, 629f, new Color32(239, 229, 255, 255)),
                MergeScheduleTemplate.Toast => (MergeShotStage.Chat, 0, 1, .308f, 629f, new Color32(255, 240, 223, 255)),
                MergeScheduleTemplate.Signing => (MergeShotStage.Fan, 0, 1, .251f, 550f, new Color32(255, 231, 241, 255)),
                MergeScheduleTemplate.Campaign => (MergeShotStage.Reveal, 0, 1, .208f, 550f, new Color32(231, 247, 255, 255)),
                MergeScheduleTemplate.FanMeeting => (MergeShotStage.Welcome, 0, 1, .13f, 629f, new Color32(255, 231, 241, 255)),
                // 四格排练图左上格的三张脸，图片 1256 见方。
                MergeScheduleTemplate.EncoreConcert => (MergeShotStage.Huddle, 70 / 1256f, 520 / 1256f, 8 / 1256f, 629f, new Color32(239, 229, 255, 255)),
                _ => (null, 0, 1, 0f, 629f, new Color32(239, 229, 255, 255))
            };
            var asset = TbMergeShotConfig.DataList.FirstOrDefault(s => s.ScheduleId == schedule.Id && s.Stage == look.Stage)?.Image;
            m_diaryPortrait = string.IsNullOrEmpty(asset) ? null : GameModule.ResourceModule.LoadAsset<Sprite>(asset);
            SetDiaryPortrait(m_rimgDiaryPortrait, m_imgDiaryTint, m_imgDiaryFade, look.Left, look.Span, look.Top, look.Size, look.Tint);
        }

        private void SetDiaryPortrait(RawImage picture, Image background, Image fade, float left, float span, float top, float width, Color tint)
        {
            background.color = fade.color = tint;
            picture.gameObject.SetActive(m_diaryPortrait != null);
            fade.gameObject.SetActive(m_diaryPortrait != null);
            if (m_diaryPortrait == null)
                return;

            var source = m_diaryPortrait.texture;
            picture.texture = source;
            float scale = background.rectTransform.rect.height / 252f;
            float height = Mathf.Min(1 - top, source.width * span * 252f / (width * source.height));
            picture.uvRect = new Rect(left, 1 - top - height, span, height);
            picture.rectTransform.sizeDelta = new Vector2(width * scale, 252 * scale);
            picture.rectTransform.anchoredPosition = new Vector2((width - 1289) * .5f * scale, 0);
            fade.rectTransform.anchoredPosition = new Vector2((width - 698) * scale, 0);
        }

        private void ReleaseDiaryPortrait()
        {
            m_diaryPortraitId = 0;
            if (m_diaryPortrait == null)
                return;
            m_rimgDiaryPortrait.texture = null;
            GameModule.ResourceModule.UnloadAsset(m_diaryPortrait);
            m_diaryPortrait = null;
        }
    }
}
