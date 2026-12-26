using System;
using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 5、6 天的结算。坐标、时刻和颜色取自策划版 performance.js 的 result；前四天的结算见 StarScheduleUI.Prints.cs，相册页面见 StarScheduleUI.Cards.cs。
    public partial class StarScheduleUI
    {
        // 从这一刻起标题和奖励淡入。
        private const float REWARD_AT = 1.02f;

        // 还原相纸、奖励和两个按钮原样的步骤，开窗时按 Prefab 记下。
        readonly List<Action> m_cardRest = new();
        StarLights m_sheet, m_glint;
        StarPhotoEdge m_photoEdge;
        // 刚拍完进的结算才有相纸升起、闪光声和领奖声；重进和从相册回来直接停好，不再响。
        bool m_snapped;
        // 相纸还在动，不能领取也不能进相册。
        bool m_develop;

        bool Polaroid => OwnsFrame && Settling;

        Text[] PrizeNames => new[] { m_textPrizeName0, m_textPrizeName1, m_textPrizeName2 };
        // 结算里一起淡入的标题和奖励。
        Graphic[] m_rewards;

        void InitializeCard()
        {
            m_rewards = new Graphic[]
            {
                m_textSceneTitle, m_textSceneCaption, m_textSceneLine, m_textSceneNote, m_imgPrize0, m_imgPrize1, m_imgPrize2,
                m_textPrize0, m_textPrize1, m_textPrize2, m_textPrizeName0, m_textPrizeName1, m_textPrizeName2
            };
            m_sheet = m_rectSheet.gameObject.AddComponent<StarLights>();
            m_glint = m_rectGlint.gameObject.AddComponent<StarLights>();
            m_stamp = m_rectStamp.gameObject.AddComponent<StarLights>();
            m_sheet.raycastTarget = m_glint.raycastTarget = m_stamp.raycastTarget = false;
            m_stamp.Stamp(1, StarLights.StampFace.Album);
            m_photoEdge = m_rimgPhotograph.gameObject.AddComponent<StarPhotoEdge>();
            InitializePrints();
            foreach (var node in new Graphic[] { m_rimgPhotograph, m_textPhotoTitle, m_textPhotoNumber, m_textStamp, m_textStarAction, m_textStarAlt,
                         m_imgPrize0, m_imgPrize1, m_imgPrize2, m_textPrize0, m_textPrize1, m_textPrize2 })
            {
                var rect = node.rectTransform;
                Vector2 position = rect.anchoredPosition, size = rect.sizeDelta;
                var color = node.color;
                var label = node as Text;
                int font = label ? label.resizeTextMaxSize : 0;
                bool outlined = node.TryGetComponent<Outline>(out var outline) && outline.enabled;
                var (edge, spread) = outline ? (outline.effectColor, outline.effectDistance) : default;
                m_cardRest.Add(() =>
                {
                    rect.anchoredPosition = position;
                    rect.sizeDelta = size;
                    node.color = color;
                    if (label) label.fontSize = label.resizeTextMaxSize = font;
                    if (outline) (outline.enabled, outline.effectColor, outline.effectDistance) = (outlined, edge, spread);
                });
            }
            // 次按钮由 PlaceAlt 挪动，相册页面用 Prefab 的位置。
            var alt = (RectTransform)m_btnStarAlt.transform;
            Vector2 altPosition = alt.anchoredPosition, altSize = alt.sizeDelta;
            m_cardRest.Add(() =>
            {
                alt.anchoredPosition = altPosition;
                alt.sizeDelta = altSize;
            });
        }

        // 换镜头时先还原，再按当天的结算或相册换相纸。
        void StyleCard()
        {
            foreach (var rest in m_cardRest) rest();
            foreach (var node in m_rewards) node.canvasRenderer.SetAlpha(1);
            ResetPrint();
            bool polaroid = Polaroid;
            m_rectGlint.gameObject.SetActive(polaroid);
            m_stamp.gameObject.SetActive(!polaroid);
            float scale = polaroid ? PolaroidScale(1) : m_stage == Stage.Fan ? YESTERDAY_SCALE : Pose.Scale;
            m_photoEdge.Fit(scale);
            if (!polaroid)
            {
                m_sheet.Paper(scale, InAlbum && m_row.Day == Session.State.Day, Framed ? StarLights.Rgb(ResultLook.Plate) : default);
                if (!InAlbum) InkCard();
                return;
            }
            Caption(m_textPhotoTitle, new Vector2(-208, -426), 62, new Color32(67, 52, 74, 255));
            Caption(m_textPhotoNumber, new Vector2(248, -432), 57, new Color32(149, 63, 99, 255));
        }

        static void Caption(Text label, Vector2 position, int size, Color color)
        {
            label.rectTransform.anchoredPosition = position;
            StarFont.Size(label, size);
            label.color = color;
            if (label.TryGetComponent<Outline>(out var outline)) outline.enabled = false;
        }

        void PrepareSettlement()
        {
            // 相纸升起时还不写“第 N 天”，淡入时再写，见 DrawPolaroid。
            if (m_snapped) m_textSceneNote.text = "";
            StyleLine(48, false);
            m_textSceneLine.color = new Color32(255, 238, 201, 255);
            m_textSceneLine.rectTransform.anchoredPosition = Vector2.down * 295;
            m_btnStarAction.transform.localPosition = Vector3.down * 788;
            Caption(m_textStarAlt, m_textStarAlt.rectTransform.anchoredPosition, 44, new Color32(255, 244, 239, 255));
        }

        // 一项奖励：图标、数量，下面是名称。
        void PlacePolaroidPrize(Image icon, Text count, Text name, float x, RewardEntry reward)
        {
            icon.rectTransform.anchoredPosition = new Vector2(x - 48, -421);
            icon.rectTransform.sizeDelta = Vector2.one * 135;
            Caption(count, new Vector2(x + 79, -424), 52, Color.white);
            StarFont.Count(count, 52);
            Caption(name, new Vector2(x, -534), 35, Color.white);
            name.text = G.R(reward.Type == RewardType.Piece
                ? TbMergePieceConfig.DataMap[reward.PieceId].NameTextId
                : MergeIcons.Resource(reward.Type).NameTextId);
        }

        void SetRewardVisible(bool visible)
        {
            m_textSceneTitle.gameObject.SetActive(visible);
            m_textSceneCaption.gameObject.SetActive(visible);
            m_textSceneLine.gameObject.SetActive(visible);
            m_btnStarAction.gameObject.SetActive(visible);
            m_btnStarAlt.gameObject.SetActive(visible);
            ShowPrizes(visible);
        }

        // 第 5、6 天的相纸升起时宽 945，停好后宽 819。
        static float PolaroidScale(float ready) => (945 - 126 * ready) / 900;

        // 相纸从屏幕下方升起，照片显影，再缩小让出奖励；标题和奖励淡入，最后出现按钮。
        void DrawPolaroid()
        {
            float t = m_snapped ? m_seconds : float.MaxValue;
            float rise = 1 - Mathf.Pow(1 - Mathf.Clamp01((t - .03f) / .93f), 3), ready = StarLights.Ease(REWARD_AT, 1.65f, t);
            var card = m_imgPrint.rectTransform;
            card.anchoredPosition = Vector2.up * (1200 - Mathf.Lerp(2880, 1136, rise) + 207 * ready);
            float scale = PolaroidScale(ready);
            card.localScale = Vector3.one * scale;
            card.localRotation = Quaternion.Euler(0, 0, (.36f - .41f * rise + .1f * ready) * Mathf.Rad2Deg);
            m_rimgPhotograph.color = new Color(1, 1, 1, StarLights.Ease(.22f, .88f, t));
            if (m_snapped && m_cuedTo < REWARD_AT && t >= REWARD_AT)
            {
                m_textSceneNote.text = G.R(TEXT_DAY, m_day);
                SetRewardVisible(true);
                ShowButtons(false);
            }
            if (m_develop && ready > .9f)
            {
                m_develop = false;
                ShowButtons(true);
            }
            foreach (var node in m_rewards) node.canvasRenderer.SetAlpha(ready);
            m_frame.Header = ready;
            m_frame.LinkWidth = m_develop ? 0 : m_textStarAlt.preferredWidth;
            m_sheet.Polaroid(m_clock, 1, false, scale);
            m_glint.Polaroid(m_clock, ready, true);
            if (m_snapped)
            {
                Cue(.45f, m_current.LaterSounds[0]);
                Cue(1.55f, m_current.LaterSounds[1]);
            }

            void ShowButtons(bool open)
            {
                m_btnStarAction.gameObject.SetActive(open);
                m_btnStarAlt.gameObject.SetActive(open);
            }
        }
    }
}
