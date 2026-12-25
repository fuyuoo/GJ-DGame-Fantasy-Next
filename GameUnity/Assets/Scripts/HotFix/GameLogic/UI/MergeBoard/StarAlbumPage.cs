using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>日程窗口给相册页面的东西。</summary>
    internal sealed class StarAlbumHost
    {
        public IMergeBoardSession Session;
        public MergeIconCache Icons;
        public StarPrints Prints;
        /// <summary>取成片，没有就当场合成；素材缺失为空。</summary>
        public Func<SchedulePhoto, MergeScheduleConfig, RenderTexture> Compose;
        /// <summary>点开某张照片，参数是它在照片列表里的序号。</summary>
        public Action<int> Open;
        /// <summary>从大图回网格。</summary>
        public Action Back;
        /// <summary>离得再远也不释放成片的日子，没有为 0。</summary>
        public int Kept;
    }

    /// <summary>
    /// 日程窗口里的相册页面：背景、标题、已收录数和上下滚动的网格。大图的相纸、主按钮和保存提示仍是窗口的，画在本页上面。
    /// 尺寸取自策划版 game.css 的 .album-*，单位是 1080 × 2400 设计坐标。
    /// </summary>
    public partial class StarAlbumPage
    {
        // 网格上下边缘的渐隐。策划版上 32、下 43，遮罩两边只能一样宽。
        private const float FADE = 38;

        private readonly List<StarAlbumSlot> m_slots = new();
        private StarAlbumHost m_host;
        private StarAlbumSky m_sky;
        private StarAlbumRows m_rows;
        // 还没有成片的照片。素材缺失的只试一次。
        private readonly Dictionary<int, SchedulePhoto> m_unprinted = new();
        private bool m_grid;
        // 停在这个滚动位置时，该释放和该合成的都做完了；刚铺好网格时没有。
        private float m_settledAt = float.NaN;

        private float Scrolled => m_scrollAlbum.content.anchoredPosition.y;

        protected override void OnCreate()
        {
            // 模板先换算好字号，克隆出来的格子就不用再算。
            foreach (var label in gameObject.GetComponentsInChildren<Text>(true)) StarFont.Size(label, label.resizeTextMaxSize);
            m_sky = m_rectSky.gameObject.AddComponent<StarAlbumSky>();
            m_sky.raycastTarget = false;
            m_rows = new StarAlbumRows(m_gridAlbum.padding.top, m_gridAlbum.cellSize.y, m_scrollAlbum.viewport.rect.height);
            m_textAlbumTitle.text = G.R(StarScheduleUI.TEXT_ALBUM);
            m_textAlbumBack.text = G.R(StarScheduleUI.TEXT_BACK_TO_ALBUM);
        }

        internal void Init(StarAlbumHost host) => m_host = host;

        /// <param name="view">画面可见范围，设计坐标。</param>
        /// <param name="scale">设计坐标到画布的缩放，遮罩的渐隐宽度按画布算。</param>
        internal void Fit(Vector2 view, float scale)
        {
            m_rectSky.sizeDelta = view;
            m_imgAlbumScene.rectTransform.sizeDelta = new Vector2(1080, 2400) * Mathf.Max(view.x / 1080, view.y / 2400);
            m_rectAlbumView.GetComponent<RectMask2D>().softness = new Vector2Int(0, Mathf.RoundToInt(FADE * scale));
        }

        /// <param name="fromTop">刚打开相册，从顶部看起；从大图返回停在原位。</param>
        internal void ShowGrid(bool fromTop)
        {
            ShowPage(true);
            m_settledAt = float.NaN;
            var state = m_host.Session.State;
            int capacity = TbGameConfig.AlbumCapacity;
            int before = m_slots.Count;
            AdjustItemNum(m_slots, capacity, m_gridAlbum.transform, m_itemAlbumSlot);
            for (int i = before; i < capacity; i++)
            {
                int day = i + 1;
                m_slots[i].Init(day, m_host.Icons, () => Open(day));
            }
            m_textAlbumCount.text = $"{G.R(StarScheduleUI.TEXT_COLLECTED)}\u3000{state.Photos.Count} / {capacity}";
            m_unprinted.Clear();
            var photos = state.Photos.ToDictionary(photo => photo.Day);
            for (int i = 0; i < capacity; i++)
            {
                int day = i + 1;
                if (!photos.TryGetValue(day, out var photo))
                {
                    m_slots[i].ShowEmpty();
                    continue;
                }
                m_slots[i].ShowPhoto(Row(photo), day == state.Day);
                var print = m_host.Prints.Of(photo);
                m_slots[i].ShowPrint(print);
                if (print == null) m_unprinted[day] = photo;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(m_scrollAlbum.content);
            if (fromTop) m_scrollAlbum.content.anchoredPosition = Vector2.zero;
        }

        internal void ShowLarge() => ShowPage(false);

        /// <summary>每帧调用。停在网格时释放滚远的成片，再从上往下给看得到的照片合成一张。</summary>
        internal void Tick(float clock)
        {
            m_sky.Tick(clock);
            if (!m_grid) return;
            float scroll = Scrolled;
            if (scroll == m_settledAt) return;
            foreach (int gone in m_host.Prints.Trim(day => day == m_host.Kept || m_rows.Keeps(day, scroll)))
            {
                if (gone > m_slots.Count) continue;
                m_slots[gone - 1].ShowPrint(null);
                m_unprinted[gone] = m_host.Session.State.Photos.First(photo => photo.Day == gone);
            }
            int next = m_unprinted.Keys.Where(day => m_rows.Near(day, scroll, 0)).DefaultIfEmpty().Min();
            if (!m_unprinted.Remove(next, out var record))
            {
                m_settledAt = scroll;
                return;
            }
            m_slots[next - 1].ShowPrint(m_host.Compose(record, Row(record)));
        }

        // 网格和大图共用背景，取当前经营日的底色，不随所看的照片变。当天没有日程时取最近一个有日程的日子。
        private void ShowPage(bool grid)
        {
            m_grid = grid;
            m_goStarGrid.SetActive(grid);
            m_btnAlbumBack.gameObject.SetActive(!grid);
            var schedules = m_host.Session.Rules.Schedules;
            int today = m_host.Session.State.Day;
            var row = TbMergeScheduleConfig.DataMap[schedules[schedules.Keys.Where(day => day <= today).Max()].Id];
            m_imgAlbumScene.sprite = m_host.Icons.Get(row.BlurBackdrop);
            var shade = row.BackdropGradient;
            m_sky.Paint(StarPhotoComposer.Hue(shade.Top), StarPhotoComposer.Hue(shade.Middle), StarPhotoComposer.Hue(shade.Bottom),
                StarPhotoComposer.Hue(row.AlbumTint));
        }

        private void Open(int day)
        {
            var photos = m_host.Session.State.Photos;
            for (int i = 0; i < photos.Count; i++)
                if (photos[i].Day == day) m_host.Open(i);
        }

        private MergeScheduleConfig Row(SchedulePhoto photo) =>
            TbMergeScheduleConfig.DataMap[m_host.Session.Rules.Schedules[photo.Day].Id];

        private partial void OnClickAlbumBackBtn() => m_host.Back();
    }
}
