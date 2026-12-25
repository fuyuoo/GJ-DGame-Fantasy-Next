using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 第 1～4 天结算、相册网格和相册大图共用的相纸。相册取自策划版 game.css 的 .album-*，结算取自 index.html 里各天脚本的 result。
    public partial class StarScheduleUI
    {
        // 网格卡片与 900×1042 相纸的比。
        private const float SLOT_SCALE = 375f / 900;
        // 当天照片在网格里往右歪，其余往左。
        private const float SLOT_TILT = 2.52f, SLOT_TILT_TODAY = -3.09f;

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

        sealed class AlbumSlot
        {
            public Button Button;
            public Image Lock, Sticker;
            public Text Title, Day, StampText;
            public RawImage Thumb;
            public StarLights Sheet, Stamp;
        }

        AlbumSlot[] m_slots;
        StarLights m_stamp;

        CardPose Pose => InAlbum ? new CardPose(1086, 937, .019f) : m_row.Template switch
        {
            MergeScheduleTemplate.Concert => new CardPose(930, 812, .04f),
            MergeScheduleTemplate.Toast => new CardPose(938, 820, .055f),
            MergeScheduleTemplate.Signing => new CardPose(957, 831, .058f),
            _ => new CardPose(932, 810, .05f)
        };

        void InitializeSlots()
        {
            AlbumSlot Slot(Button button, Image padlock, Text day, RawImage thumb, RectTransform sheet, RectTransform stamp,
                Text stampText, Text title, Image sticker)
            {
                var slot = new AlbumSlot
                {
                    Button = button, Lock = padlock, Day = day, Thumb = thumb, StampText = stampText, Title = title, Sticker = sticker,
                    Sheet = sheet.gameObject.AddComponent<StarLights>(), Stamp = stamp.gameObject.AddComponent<StarLights>()
                };
                slot.Sheet.raycastTarget = slot.Stamp.raycastTarget = false;
                slot.Stamp.Stamp(SLOT_SCALE);
                button.targetGraphic = slot.Sheet;
                return slot;
            }
            m_slots = new[]
            {
                Slot(m_btnAlbumSlot0, m_imgStarLock0, m_textAlbumDay0, m_rimgThumb0, m_rectAlbumSheet0, m_rectAlbumStamp0, m_textAlbumStamp0, m_textAlbumTitle0, m_imgAlbumSticker0),
                Slot(m_btnAlbumSlot1, m_imgStarLock1, m_textAlbumDay1, m_rimgThumb1, m_rectAlbumSheet1, m_rectAlbumStamp1, m_textAlbumStamp1, m_textAlbumTitle1, m_imgAlbumSticker1),
                Slot(m_btnAlbumSlot2, m_imgStarLock2, m_textAlbumDay2, m_rimgThumb2, m_rectAlbumSheet2, m_rectAlbumStamp2, m_textAlbumStamp2, m_textAlbumTitle2, m_imgAlbumSticker2),
                Slot(m_btnAlbumSlot3, m_imgStarLock3, m_textAlbumDay3, m_rimgThumb3, m_rectAlbumSheet3, m_rectAlbumStamp3, m_textAlbumStamp3, m_textAlbumTitle3, m_imgAlbumSticker3),
                Slot(m_btnAlbumSlot4, m_imgStarLock4, m_textAlbumDay4, m_rimgThumb4, m_rectAlbumSheet4, m_rectAlbumStamp4, m_textAlbumStamp4, m_textAlbumTitle4, m_imgAlbumSticker4),
                Slot(m_btnAlbumSlot5, m_imgStarLock5, m_textAlbumDay5, m_rimgThumb5, m_rectAlbumSheet5, m_rectAlbumStamp5, m_textAlbumStamp5, m_textAlbumTitle5, m_imgAlbumSticker5)
            };
        }

        // 第 2、3 天的右下角有背包，印章放左下。
        static void StampCard(StarLights plate, Text label, MergeScheduleConfig row, float scale)
        {
            bool left = row.Template is MergeScheduleTemplate.Toast or MergeScheduleTemplate.Signing;
            plate.rectTransform.anchoredPosition = new Vector2(left ? -275.4f : 289, -265) * scale;
            label.text = G.R(row.StampTextId);
        }

        // 结算的片名和编号按当天配色，相册里统一用 Prefab 上的颜色。
        void InkCard()
        {
            (int title, int number) = m_row.Template switch
            {
                MergeScheduleTemplate.Concert => (0x513058, 0x614977),
                MergeScheduleTemplate.Toast => (0x433530, 0x386856),
                MergeScheduleTemplate.Signing => (0x492c40, 0x834566),
                _ => (0x43344a, 0x255860)
            };
            m_textPhotoTitle.color = StarLights.Rgb(title);
            m_textPhotoNumber.color = StarLights.Rgb(number);
        }

        void ShowSlot(int index, int day, int capacity)
        {
            var slot = m_slots[index];
            ShowThumb(slot.Thumb, null);
            slot.Button.gameObject.SetActive(day <= capacity);
            if (day > capacity) return;
            int photo = PhotoIndex(index);
            bool locked = photo < 0, today = !locked && day == Session.State.Day;
            slot.Button.interactable = !locked;
            slot.Button.transform.localRotation = Quaternion.Euler(0, 0, locked ? 0 : today ? SLOT_TILT_TODAY : SLOT_TILT);
            slot.Lock.gameObject.SetActive(locked);
            slot.Title.gameObject.SetActive(!locked);
            slot.Stamp.gameObject.SetActive(!locked);
            slot.Sticker.gameObject.SetActive(today);
            slot.Day.GetComponent<Outline>().enabled = locked;
            if (locked)
            {
                slot.Sheet.EmptySlot(SLOT_SCALE);
                slot.Lock.sprite = m_assets.Get("ci_s_lock");
                PlaceDay(Vector2.down * 100, 360, 40, Color.white);
                // 未到的日子有日程就预告日程标题，否则显示第几天。
                slot.Day.text = Session.Rules.Schedules.TryGetValue(day, out var schedule)
                    ? G.R(TbMergeScheduleConfig.DataMap[schedule.Id].TitleTextId) : G.R(TEXT_DAY, day);
                return;
            }
            var record = Session.State.Photos[photo];
            var row = TbMergeScheduleConfig.DataMap[Session.Rules.Schedules[day].Id];
            var image = CachedPrint(record);
            if (image != null) ShowThumb(slot.Thumb, image);
            else m_unprinted.Enqueue((record, row, slot.Thumb));
            slot.Sheet.Paper(SLOT_SCALE, today);
            StampCard(slot.Stamp, slot.StampText, row, SLOT_SCALE);
            slot.Title.text = G.R(row.PhotoTitleTextId);
            PlaceDay(new Vector2(248, -432) * SLOT_SCALE, 117, 23, StarLights.Rgb(0x255860));
            // 最后一天领取后经营日不变，所以预览看照片是否待领取，不看经营日。
            slot.Day.text = today && MergeGame.HasPendingPhoto(Session.State) ? G.R(TEXT_PREVIEW) : $"NO.{day:000}";

            void PlaceDay(Vector2 position, float width, int size, Color color)
            {
                slot.Day.rectTransform.anchoredPosition = position;
                slot.Day.rectTransform.sizeDelta = new Vector2(width, size * 1.8f);
                slot.Day.fontSize = slot.Day.resizeTextMaxSize = size;
                slot.Day.color = color;
            }
        }
    }
}
