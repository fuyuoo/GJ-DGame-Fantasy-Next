using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页左下角的背包按钮：柜门两态、拖入悬停光效与存入光效。背包窗口打开着、或拖着棋子悬停在按钮上时开门，
    /// 悬停时还显示循环的悬停光效，其余为关门；存入成功时播一次存入光效。两个光效是 Prefab 里默认隐藏的 UI 粒子实例，
    /// 循环与时长写在资源里，这里只管显隐与重播。节点由窗口的生成字段传入。
    /// </summary>
    internal sealed class MergeBagButton
    {
        /// <summary>开门柜体图的地址；关门图是 Prefab 里柜体的默认图。</summary>
        public const string DOOR_OPEN = "i_s_bag02";

        private readonly Image m_door;
        private readonly Sprite m_closed;
        private readonly Sprite m_open;
        private readonly MergeCellEffect m_dropReady;
        private readonly MergeCellEffect m_store;
        private readonly float m_storeSeconds;
        private bool m_hover;
        private bool m_backpackOpen;

        /// <summary>按钮与背包入口替身共用的计数文字：已用 / 已解锁；没有背包格时为空。</summary>
        public static string CountText(int count, int capacity) => capacity > 0 ? $"{count}/{capacity}" : string.Empty;

        /// <param name="button">背包按钮：棋子拖到它的矩形上是入包。</param>
        /// <param name="door">柜体图，按柜门状态换图。</param>
        /// <param name="open">开门柜体图。</param>
        /// <param name="dropReady">悬停光效（循环）。</param>
        /// <param name="store">存入光效（不循环）。</param>
        public MergeBagButton(RectTransform button, Image door, Sprite open, GameObject dropReady, GameObject store)
        {
            Rect = button;
            m_door = door;
            m_closed = door.sprite;
            m_open = open;
            m_dropReady = new MergeCellEffect(dropReady);
            m_store = new MergeCellEffect(store);
            m_storeSeconds = MergeCellEffect.OnceSeconds(store);
        }

        /// <summary>背包按钮的矩形，悬停与松手入包都按它判定。</summary>
        public RectTransform Rect { get; }

        /// <summary>拖着棋子悬停在按钮上：进入时开门并显示悬停光效，离开时关门并收起；状态不变时不重播。</summary>
        public void Hover(bool hover)
        {
            if (hover == m_hover)
                return;

            m_hover = hover;
            // 循环粒子启用时自己起播（预热，一出现就是完整的一圈）。
            if (hover)
                m_dropReady.SetActive(true);
            else
                m_dropReady.Stop();
            ShowDoor();
        }

        /// <summary>背包窗口打开、关闭时由窗口回调：打开期间开门。</summary>
        public void SetBackpackOpen(bool open)
        {
            m_backpackOpen = open;
            ShowDoor();
        }

        /// <summary>存入成功：先收起悬停，再从头播一次存入光效，播完收起；正在播时从头重播。</summary>
        public void PlayStore()
        {
            Hover(false);
            m_store.PlayOnce(m_storeSeconds);
        }

        /// <summary>停掉并收起存入光效；没在播时不变。</summary>
        public void StopStore() => m_store.Stop();

        // 柜门：背包打开着或悬停在按钮上时开门，其余关门；Image.sprite 赋同一张图时不标脏。
        private void ShowDoor() => m_door.sprite = m_hover || m_backpackOpen ? m_open : m_closed;
    }
}
