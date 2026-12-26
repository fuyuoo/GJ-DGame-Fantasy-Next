using System.Collections.Generic;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 1～4 天的结算：相纸升起、显影、扫光、盖章、缩小让位，领取后停留一会儿再回棋盘。
    // 位置、字号和颜色取自策划版 index.html 里各天脚本的 result，时刻、位移和彩带数在 StarShowSettings。
    public partial class StarScheduleUI
    {
        /// <summary>一天结算的摆法，1080 × 2400 设计坐标。</summary>
        readonly struct ResultStyle
        {
            /// <summary>照片显影前露出的底色，奖励标题的颜色。</summary>
            public readonly int Plate, PrizeTone;
            public readonly int CaptionY, CaptionSize, PrizeY, PrizeSize, CountY, CountSize, ActionY, LinkY;
            /// <summary>标题两侧的星星离标题中心的位置。</summary>
            public readonly Vector2 LeftStar, RightStar;
            public readonly StarLights.StampFace Stamp;

            public ResultStyle(int plate, int captionY, int captionSize, int prizeY, int prizeSize, int prizeTone, int countY, int countSize, int actionY, int linkY,
                float left, float right, float drop, in StarLights.StampFace stamp)
            {
                (Plate, PrizeTone) = (plate, prizeTone);
                (CaptionY, CaptionSize, PrizeY, PrizeSize) = (captionY, captionSize, prizeY, prizeSize);
                (CountY, CountSize, ActionY, LinkY) = (countY, countSize, actionY, linkY);
                (LeftStar, RightStar) = (new Vector2(left, 0), new Vector2(right, drop));
                Stamp = stamp;
            }
        }

        const int LINK_SIZE = 44;

        StarLights m_shine, m_flare, m_cometGlow, m_cometSpark, m_actionSpark;
        CanvasGroup m_actionFade, m_altFade, m_cardFade;
        // 点下领取时镜头已经走过的秒数，没有在停留时为负。
        float m_stayAt = -1;
        // 点下领取时连着服务器，停留中掉线就不领取。
        bool m_stayOnline;
        readonly List<Vector2> m_comets = new();

        // 第 1～4 天的结算，不含相册页面。
        bool Framed => Settling && !OwnsFrame;
        bool Staying => m_stayAt >= 0;
        StarShowSettings.Settlement Motion => m_show.SettlementOf(m_row.Template);
        Image[] ClaimPieces => new[] { m_imgClaimPiece0, m_imgClaimPiece1, m_imgClaimPiece2 };

        ResultStyle ResultLook => m_row.Template switch
        {
            MergeScheduleTemplate.Concert => new ResultStyle(0x342043, 358, 43, 1518, 48, 0xffebce, 1661, 55, 1892, 2116, -284, 284, 9,
                new StarLights.StampFace(232, 84, 12, 4, StarLights.Rgb(0x311034, .635f), StarLights.Rgb(0xffebc1))),
            MergeScheduleTemplate.Toast => new ResultStyle(0x302346, 364, 46, 1520, 46, 0xffeba9, 1665, 52, 1894, 2118, -291, 291, -11,
                new StarLights.StampFace(248, 88, 13, 5, StarLights.Rgb(0x3e3428, .44f), StarLights.Rgb(0xffebb8))),
            MergeScheduleTemplate.Signing => new ResultStyle(0x362334, 360, 47, 1530, 49, 0xffeaa9, 1662, 62, 1893, 2118, -318, 318, 9,
                new StarLights.StampFace(232, 88, 12, 5, StarLights.Rgb(0x491637, .525f), StarLights.Rgb(0xffefb8))),
            _ => new ResultStyle(0x103d49, 359, 45, 1529, 48, 0xffeec9, 1663, 51, 1892, 2112, -310, 311, 8, StarLights.StampFace.Album)
        };

        void InitializePrints()
        {
            StarLights Layer(RectTransform node)
            {
                var layer = node.gameObject.AddComponent<StarLights>();
                layer.raycastTarget = false;
                return layer;
            }
            m_shine = Layer(m_rectSweep);
            m_flare = Layer(m_rectFlare);
            m_cometGlow = Layer(m_rectClaimGlow);
            m_cometSpark = Layer(m_rectClaimSpark);
            m_actionSpark = Layer(m_rectActionSpark);
            m_actionFade = m_btnStarAction.gameObject.AddComponent<CanvasGroup>();
            m_altFade = m_btnStarAlt.gameObject.AddComponent<CanvasGroup>();
            m_cardFade = m_imgPrint.gameObject.AddComponent<CanvasGroup>();
        }

        // 换镜头时收掉停留，印章、按钮和奖励标题的描边恢复原样。
        void ResetPrint()
        {
            m_stayAt = -1;
            m_audience.Settling = null;
            m_audience.Alt = null;
            m_goClaim.SetActive(false);
            m_rectSweep.gameObject.SetActive(false);
            m_rectFlare.gameObject.SetActive(false);
            m_actionFade.alpha = m_altFade.alpha = m_cardFade.alpha = 1;
            m_btnStarAlt.interactable = true;
            m_textSceneLine.GetComponent<Outline>().enabled = true;
            DrawStamp(1, 1);
            m_stamp.Stamp(1, StarLights.StampFace.Album);
            StarFont.Size(m_textStamp, 44);
        }

        void DrawStamp(float scale, float alpha)
        {
            m_rectStamp.localScale = Vector3.one * scale;
            m_stamp.canvasRenderer.SetAlpha(alpha);
            m_textStamp.canvasRenderer.SetAlpha(alpha);
        }

        // 入册贴纸。
        void DrawSticker(float scale, float alpha)
        {
            m_imgDiaryCollected.rectTransform.localScale = Vector3.one * scale;
            m_imgDiaryCollected.canvasRenderer.SetAlpha(alpha);
        }

        // 淡入淡出时按钮点不了，但不压暗；等服务器确认时照常压暗。
        void TintAction() => m_btnStarAction.transition =
            Framed && (m_develop || Staying) ? Selectable.Transition.None : Selectable.Transition.ColorTint;

        void PreparePrint()
        {
            TintAction();
            var look = ResultLook;
            Place(m_textSceneCaption, 540, look.CaptionY, look.CaptionSize);
            m_textSceneCaption.color = Color.white;
            m_textSceneCaption.GetComponent<Outline>().enabled = false;
            Place(m_textSceneLine, 540, look.PrizeY, look.PrizeSize);
            m_textSceneLine.GetComponent<Outline>().enabled = false;
            m_btnStarAction.transform.localPosition = Vector3.up * (1200 - look.ActionY);
            var alt = (RectTransform)m_btnStarAlt.transform;
            alt.anchoredPosition = Vector2.up * (1200 - look.LinkY);
            alt.sizeDelta = new Vector2(500, 142);
            Caption(m_textStarAlt, m_textStarAlt.rectTransform.anchoredPosition, LINK_SIZE, StarLights.Rgb(0xfff4ef));
            m_stamp.Stamp(1, look.Stamp);
            foreach (var (_, count) in Prizes)
            {
                Caption(count, count.rectTransform.anchoredPosition, look.CountSize, Color.white);
                StarFont.Count(count, look.CountSize);
            }
        }

        CardPose PoseAt(float t)
        {
            var motion = Motion;
            float rise = 1 - Mathf.Pow(1 - motion.Rise.Linear(t), 3), settle = motion.Settle.Smooth(t);
            return new CardPose(Mathf.Lerp(motion.StartY, motion.RiseY, rise) - motion.Lift * settle, motion.Width - motion.Shrink * settle,
                motion.Tilt + motion.RiseTurn * rise + motion.SettleTurn * settle);
        }

        // t：结算画面出现后的秒数，重进时直接是停好的样子。
        void DrawPrint(float t)
        {
            var motion = Motion;
            var look = ResultLook;
            float ready = motion.Settle.Smooth(t), stay = Staying ? m_seconds - m_stayAt : 0;
            float away = Staying ? motion.Bar.Smooth(stay) : 0, rest = ready * (1 - away);
            var pose = PoseAt(t);
            m_imgPrint.rectTransform.anchoredPosition = Vector2.up * pose.Up;
            m_imgPrint.rectTransform.localScale = Vector3.one * pose.Scale;
            m_imgPrint.rectTransform.localRotation = Quaternion.Euler(0, 0, pose.Tilt);
            m_rimgPhotograph.color = new Color(1, 1, 1, motion.Develop.Smooth(t));
            float stamp = motion.Stamp.Smooth(t), sweep = motion.Sweep.Linear(t);
            DrawStamp(stamp * (1 + motion.StampSwell * Mathf.Sin(Mathf.PI * stamp)), stamp);
            m_rectSweep.gameObject.SetActive(sweep is > 0 and < 1);
            m_shine.Sweep(sweep, motion.SweepTones);

            foreach (var node in m_rewards) node.canvasRenderer.SetAlpha(rest);
            m_textSceneTitle.canvasRenderer.SetAlpha(ready);
            m_textSceneCaption.canvasRenderer.SetAlpha(ready);
            m_textSceneLine.color = StarLights.Rgb(look.PrizeTone);
            m_actionFade.alpha = m_altFade.alpha = rest;
            // 领取按钮在画之前已经设过，两个按钮同一帧放开。
            m_btnStarAlt.interactable = !m_develop && !Staying;
            if (ready > .86f) m_develop = false;

            var shade = m_row.BackdropGradient;
            var title = new Vector2(540, TitlePlace().Y);
            m_audience.Settling = new StarLights.ResultFrame
            {
                Top = StarPhotoComposer.Hue(shade.Top), Middle = StarPhotoComposer.Hue(shade.Middle), Bottom = StarPhotoComposer.Hue(shade.Bottom),
                Confetti = motion.Confetti, ConfettiTime = m_snapped ? m_seconds - motion.ConfettiAt : 0,
                Title = ready, LeftStar = title + look.LeftStar, RightStar = title + look.RightStar,
                Link = rest, LinkY = look.LinkY + 30, LinkWidth = m_textStarAlt.preferredWidth
            };
            if (m_snapped)
            {
                Cue(motion.GlitterAt, m_current.LaterSounds[0]);
                Cue(motion.RewardAt, m_current.LaterSounds[1]);
            }
            float sticker = m_photo != null ? motion.Sticker.Linear(t) : 0;
            m_imgDiaryCollected.gameObject.SetActive(sticker > 0);
            if (sticker > 0) DrawSticker(StarShowSettings.Overshoot(sticker), sticker);
            float flare = motion.Flare.Linear(t);
            m_rectFlare.gameObject.SetActive(flare is > 0 and < 1);
            m_flare.Flare(flare, m_show.Sparkles);
            m_goClaim.SetActive(Staying);
            if (Staying) DrawStay(motion, stay, away);
        }

        // 停留结束才提交领取。没有停留的日子立即领取。
        void Stay()
        {
            if (!Framed || Motion.Stay <= 0) { Claim(); return; }
            m_stayAt = m_seconds;
            m_stayOnline = Session.Status == EMergeSessionStatus.Ready;
            var state = Session.Project();
            void Money(Image icon, Text count, RewardType type, int amount)
            {
                icon.sprite = m_assets.Get(MergeIcons.Resource(type).Icon);
                count.text = amount.ToString();
            }
            Money(m_imgClaimStamina, m_textClaimStamina, RewardType.Stamina, state.Stamina);
            Money(m_imgClaimGold, m_textClaimGold, RewardType.Gold, state.Gold);
            Money(m_imgClaimDiamond, m_textClaimDiamond, RewardType.Diamond, state.Diamond);
            var rewards = Session.Rules.Days[m_day - 1].Rewards;
            var pieces = ClaimPieces;
            bool any = false;
            for (int i = 0; i < pieces.Length; i++)
            {
                bool flies = i < rewards.Count && rewards[i].Type == RewardType.Piece;
                pieces[i].gameObject.SetActive(flies);
                if (!flies) continue;
                pieces[i].sprite = m_assets.Get(MergeIcons.Of(rewards[i]));
                any = true;
            }
            m_imgClaimDepot.gameObject.SetActive(any);
        }

        /// <returns>窗口已经关闭。</returns>
        bool EndStay()
        {
            if (m_stayOnline && Session.Status != EMergeSessionStatus.Ready)
            {
                Close();
                return true;
            }
            if (m_seconds - m_stayAt < Motion.Stay || Pending) return false;
            m_stayAt = -1;
            Claim();
            return m_submitting;
        }

        Color Whiten()
        {
            var tone = Motion.WhiteTone;
            tone.a *= Motion.White.Smooth(m_seconds - m_stayAt);
            return tone;
        }

        // 顶栏和临时奖励仓淡入，奖励棋子从自己的图标飞进仓里。钻石不在这里飞，回棋盘再飞。
        void DrawStay(StarShowSettings.Settlement motion, float stay, float shown)
        {
            m_canvasGroupClaim.alpha = shown;
            float fly = motion.Fly.Linear(stay), go = Mathf.SmoothStep(0, 1, fly), arc = Mathf.Sin(Mathf.PI * fly);
            var pieces = ClaimPieces;
            var prizes = Prizes;
            m_comets.Clear();
            for (int i = 0; i < pieces.Length; i++)
            {
                if (!pieces[i].gameObject.activeSelf) continue;
                var rect = pieces[i].rectTransform;
                rect.anchoredPosition = Vector2.Lerp(prizes[i].Icon.rectTransform.anchoredPosition, m_imgClaimDepot.rectTransform.anchoredPosition, go)
                    + m_show.FlyArc * arc;
                rect.sizeDelta = Vector2.one * (fly < 1 ? m_show.FlySize * (1 + m_show.FlySwell * arc) : m_show.LandSize);
                pieces[i].canvasRenderer.SetAlpha(fly > 0 ? 1 : 0);
                if (fly is > 0 and < 1) m_comets.Add(new Vector2(540, 1200) + new Vector2(rect.anchoredPosition.x, -rect.anchoredPosition.y));
            }
            var centers = m_comets.ToArray();
            m_cometGlow.Comets(centers, m_show.FlySize, false);
            m_cometSpark.Comets(centers, m_show.FlySize, true);
        }
    }
}
