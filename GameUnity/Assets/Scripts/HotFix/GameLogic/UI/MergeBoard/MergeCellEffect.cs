using DG.Tweening;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页里一个粒子特效的起停。格子特效第一次显示时从模板同步克隆到挂点下，之后复用，随格子销毁，没显示过时收起、停止都不创建；
    /// 背包按钮和订单卡的光效直接用 Prefab 里的节点。
    /// </summary>
    internal sealed class MergeCellEffect
    {
        private readonly GameObject m_template;
        private readonly Transform m_layer;
        private readonly MergeCellEffect m_below;
        private GameObject m_instance;
        // 一次性播放的收起计时，没在播为空。
        private Tween m_timer;

        /// <param name="template">模板节点（<see cref="MergeCellEffects"/>），克隆后沿用它的节点名。</param>
        /// <param name="layer">挂点，下面只有特效。</param>
        /// <param name="below">同一挂点里画在它下面的那个特效，没有为空；层级由它决定，与创建先后无关。</param>
        public MergeCellEffect(GameObject template, Transform layer, MergeCellEffect below)
        {
            m_template = template;
            m_layer = layer;
            m_below = below;
        }

        /// <param name="instance">Prefab 里已有的特效节点，直接用它，不克隆。</param>
        public MergeCellEffect(GameObject instance) => m_instance = instance;

        /// <summary>一次性粒子播完的秒数：<paramref name="effect"/> 下各粒子系统 起播延迟 + 时长 + 最大寿命 的最大值（来源 BoardItemEffectPresentation）。</summary>
        public static float OnceSeconds(GameObject effect)
        {
            float seconds = 0f;
            foreach (var particle in effect.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particle.main;
                seconds = Mathf.Max(seconds, main.startDelay.constantMax + main.duration + main.startLifetime.constantMax);
            }
            return seconds;
        }

        /// <summary>正在显示。</summary>
        public bool Active => m_instance != null && m_instance.activeSelf;

        /// <summary>显示或收起；粒子启用时自己起播。</summary>
        public void SetActive(bool active)
        {
            if (active && m_instance == null)
                Create();
            if (m_instance != null)
                m_instance.SetActive(active);
        }

        /// <summary>一次性粒子从头起播（来源 ParticlePlayback.Activate：先清再播），<paramref name="seconds"/> 秒后收起；正在播的先停掉。</summary>
        public void PlayOnce(float seconds)
        {
            Stop();
            SetActive(true);
            foreach (var particle in m_instance.GetComponentsInChildren<ParticleSystem>(true))
            {
                particle.Clear(false);
                particle.Play(false);
            }
            m_timer = DOVirtual.DelayedCall(seconds, Stop, false).SetTarget(m_instance).SetLink(m_instance);
        }

        /// <summary>停掉计时、清掉粒子并收起；没在显示时不变。</summary>
        public void Stop()
        {
            m_timer?.Kill();
            m_timer = null;
            if (!Active)
                return;

            foreach (var particle in m_instance.GetComponentsInChildren<ParticleSystem>(true))
                particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            m_instance.SetActive(false);
        }

        // 紧挨在它上面的位置：下面都没创建过时是最底层。
        private int Above => m_instance != null ? m_instance.transform.GetSiblingIndex() + 1 : m_below?.Above ?? 0;

        private void Create()
        {
            int index = Above;
            m_instance = Object.Instantiate(m_template, m_layer, false);
            m_instance.name = m_template.name;
            m_instance.transform.SetSiblingIndex(index);
        }
    }
}
