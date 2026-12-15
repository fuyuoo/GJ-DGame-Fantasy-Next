using DG.Tweening;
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
        private readonly GameObject m_dropReady;
        private readonly GameObject m_store;
        // 存入光效播完收起的秒数：各粒子系统 起播延迟 + 时长 + 最大寿命 的最大值。
        private readonly float m_storeSeconds;
        private Tween m_storeTimer;
        private bool m_hover;
        private bool m_backpackOpen;
        private bool m_doorOpen;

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
            m_dropReady = dropReady;
            m_store = store;
            foreach (var particle in store.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particle.main;
                m_storeSeconds = Mathf.Max(m_storeSeconds,
                    main.startDelay.constantMax + main.duration + main.startLifetime.constantMax);
            }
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
            if (!hover)
                StopParticles(m_dropReady);
            m_dropReady.SetActive(hover);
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
            StopStore();
            m_store.SetActive(true);
            foreach (var particle in m_store.GetComponentsInChildren<ParticleSystem>(true))
            {
                particle.Clear(false);
                particle.Play(false);
            }
            m_storeTimer = DOVirtual.DelayedCall(m_storeSeconds, StopStore, false).SetTarget(m_store).SetLink(m_store);
        }

        /// <summary>停掉并收起存入光效；没在播时不变。</summary>
        public void StopStore()
        {
            m_storeTimer?.Kill();
            m_storeTimer = null;
            StopParticles(m_store);
            m_store.SetActive(false);
        }

        private static void StopParticles(GameObject effect)
        {
            foreach (var particle in effect.GetComponentsInChildren<ParticleSystem>(true))
                particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        // 柜门：背包打开着或悬停在按钮上时开门，其余关门；状态不变时不重设图片。
        private void ShowDoor()
        {
            bool open = m_hover || m_backpackOpen;
            if (open == m_doorOpen)
                return;

            m_doorOpen = open;
            m_door.sprite = open ? m_open : m_closed;
        }
    }
}
