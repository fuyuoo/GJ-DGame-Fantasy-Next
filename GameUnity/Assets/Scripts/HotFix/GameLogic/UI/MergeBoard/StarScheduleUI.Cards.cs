using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 1～4 天结算和相册大图共用的相纸，以及相册页面用到的窗口节点；相册的背景和网格在 StarAlbumPage。
    // 相册取自策划版 game.css 的 .album-*，结算的停放位置由 StarShowSettings 的动作参数得出。
    public partial class StarScheduleUI
    {
        /// <summary>相纸停好时的中心、缩放和倾斜。</summary>
        readonly struct CardPose
        {
            public readonly float Up, Scale, Tilt;

            public CardPose(float y, float width, float radians)
            {
                Up = 1200 - y;
                Scale = width / 900;
                Tilt = radians * Mathf.Rad2Deg;
            }
        }

        StarLights m_stamp;
        // 主按钮文字在演出和结算里的颜色和描边，进相册时换掉，出来还原。
        (Color Fill, Color Edge, Vector2 Spread)? m_actionStyle;

        CardPose Pose => Framed ? PoseAt(float.MaxValue) : new CardPose(1086, 937, .019f);

        // 相册的标题、收录数和返回按钮在相册页面里，窗口只留大图相纸、主按钮和保存提示。
        void StyleAlbum()
        {
            var edge = m_textStarAction.GetComponent<Outline>();
            m_actionStyle ??= (m_textStarAction.color, edge.effectColor, edge.effectDistance);
            bool show = m_view == StarView.Show;
            (m_textStarAction.color, edge.effectColor, edge.effectDistance) =
                show ? m_actionStyle.Value : (Color.white, StarLights.Rgb(0x5c3e9f), new Vector2(2.2f, -2.2f));
            // 策划版的相册是网页文字，比演出画布上的字低一成字号；StarBaseline 按画布校正，这里放低补回来。
            m_textStarAction.rectTransform.anchoredPosition = Vector2.down * (show ? 0 : 6.5f);
            m_textStamp.rectTransform.anchoredPosition = Vector2.down * (show ? 0 : 5);
            if (show) return;
            m_textPhotoTitle.rectTransform.anchoredPosition += Vector2.down * 5;
            m_textPhotoNumber.rectTransform.anchoredPosition += Vector2.down * 5;
            if (m_album == null)
            {
                m_album = CreateWidgetByType<StarAlbumPage>(m_rectAlbumPage);
                m_album.Init(new StarAlbumHost
                {
                    Session = Session, Icons = m_assets, Prints = m_prints, Compose = GetPrint,
                    Open = index => Print(Session.State.Photos[index], true), Back = () => Grid(false),
                    // 从结算进来的要回到结算，当天那张留着。
                    Kept = m_data.Album ? 0 : m_day
                });
                FitViewport();
            }
            m_rig.gameObject.SetActive(false);
            m_imgStarFlash.color = Color.clear;
            m_textSceneTitle.text = m_textSceneCaption.text = m_textSceneLine.text = m_textSceneNote.text = "";
            // 只在素材缺失时写字，保存提示写在返回按钮下面。
            Place(m_textSceneCaption, 540, 480, CAPTION_SIZE);
            m_textSceneNote.rectTransform.anchoredPosition = Vector2.down * 1040;
            bool grid = m_view == StarView.Grid;
            var action = (RectTransform)m_btnStarAction.transform;
            action.sizeDelta = grid ? new Vector2(636, 190) : new Vector2(675, 202);
            action.localPosition = Vector3.down * (grid ? 937 : 672);
        }

        void DrawAlbum()
        {
            var pose = Pose;
            m_imgPrint.rectTransform.anchoredPosition = Vector2.up * pose.Up;
            m_imgPrint.rectTransform.localScale = Vector3.one * pose.Scale;
            m_imgPrint.rectTransform.localRotation = Quaternion.Euler(0, 0, pose.Tilt);
            PulseAction();
        }

        // 第 2、3 天的右下角有背包，印章放左下。
        internal static void StampCard(StarLights plate, Text label, MergeScheduleConfig row, float scale)
        {
            bool left = row.Template is MergeScheduleTemplate.Toast or MergeScheduleTemplate.Signing;
            plate.rectTransform.anchoredPosition = new Vector2(left ? -275.4f : 289, -265) * scale;
            label.text = G.R(row.StampTextId);
        }

        // 结算的片名、编号和印章按当天的配色和字号，相册里统一用 Prefab 上的。
        void InkCard()
        {
            var (title, titleSize, number, numberSize, stampSize) = m_row.Template switch
            {
                MergeScheduleTemplate.Concert => (0x513058, 61, 0x614977, 55, 43),
                MergeScheduleTemplate.Toast => (0x433530, 57, 0x386856, 55, 45),
                MergeScheduleTemplate.Signing => (0x492c40, 58, 0x834566, 54, 44),
                _ => (0x43344a, 59, 0x255860, 55, 44)
            };
            m_textPhotoTitle.color = StarLights.Rgb(title);
            m_textPhotoNumber.color = StarLights.Rgb(number);
            StarFont.Size(m_textPhotoTitle, titleSize);
            StarFont.Size(m_textPhotoNumber, numberSize);
            StarFont.Size(m_textStamp, stampSize);
        }
    }
}
