using System;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>相册网格的一格：没有照片是带锁的空位，有照片是小一号的相纸。样式取自策划版 game.css 的 .album-lock、.album-card。</summary>
    public partial class StarAlbumSlot
    {
        // 与 900×1042 相纸的比。
        private const float SCALE = 375f / 900;
        // 当天照片往右歪，其余往左。
        private const float TILT = 2.52f, TILT_TODAY = -3.09f;

        private StarLights m_sheet, m_stamp;
        private Action m_open;

        /// <param name="open">点开这张照片，空位点了没有反应。</param>
        internal void Init(int day, MergeIconCache icons, Action open)
        {
            gameObject.name = "AlbumSlot" + day;
            m_open = open;
            m_sheet = m_rectSlotSheet.gameObject.AddComponent<StarLights>();
            m_stamp = m_rectSlotStamp.gameObject.AddComponent<StarLights>();
            m_sheet.raycastTarget = m_stamp.raycastTarget = false;
            m_stamp.Stamp(SCALE, StarLights.StampFace.Album);
            // 格子直接按小尺寸摆，没有再缩放。
            m_rimgSlotThumb.gameObject.AddComponent<StarPhotoEdge>();
            m_btnSlot.targetGraphic = m_sheet;
            m_imgSlotLock.sprite = icons.Get("ci_s_lock");
            m_textSlotDay.text = G.R(StarScheduleUI.TEXT_DAY, day);
            m_textSlotNumber.text = $"NO.{day:000}";
        }

        internal void ShowEmpty()
        {
            Switch(false);
            m_imgSlotSticker.gameObject.SetActive(false);
            m_btnSlot.transform.localRotation = Quaternion.identity;
            m_sheet.EmptySlot(SCALE);
            ShowPrint(null);
        }

        /// <param name="today">当天的照片带入册贴纸和暖光，最后一天领取后仍算当天。</param>
        internal void ShowPhoto(MergeScheduleConfig row, bool today)
        {
            Switch(true);
            m_imgSlotSticker.gameObject.SetActive(today);
            m_btnSlot.transform.localRotation = Quaternion.Euler(0, 0, today ? TILT_TODAY : TILT);
            m_sheet.Paper(SCALE, today);
            StarScheduleUI.StampCard(m_stamp, m_textSlotStamp, row, SCALE);
            m_textSlotTitle.text = G.R(row.PhotoTitleTextId);
        }

        /// <summary>没有成片时藏起缩略图，露出空相框。</summary>
        internal void ShowPrint(Texture print)
        {
            m_rimgSlotThumb.texture = print;
            m_rimgSlotThumb.gameObject.SetActive(print != null);
        }

        private void Switch(bool photo)
        {
            m_btnSlot.interactable = photo;
            m_imgSlotLock.gameObject.SetActive(!photo);
            m_textSlotDay.gameObject.SetActive(!photo);
            m_textSlotTitle.gameObject.SetActive(photo);
            m_textSlotNumber.gameObject.SetActive(photo);
            m_stamp.gameObject.SetActive(photo);
        }

        private partial void OnClickSlotBtn() => m_open();
    }
}
