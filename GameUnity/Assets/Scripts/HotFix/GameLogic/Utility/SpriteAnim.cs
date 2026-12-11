using System;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 序列帧动画：按 <c>fps</c> 逐帧换同节点 <see cref="Image"/> 的图，循环播放，或 <see cref="PlayOnce"/> 播一次停在最后一帧并回调。
    /// 迁自来源 <c>Utility/Sprite/SpriteAnim.cs</c>，目标从 SpriteRenderer 改为 UGUI Image，去掉了自动播放。
    /// 组件启用即在播：Prefab 上默认不启用，由 <see cref="Play"/> / <see cref="PlayOnce"/> 开始，<see cref="Stop"/> 停下。
    /// </summary>
    [RequireComponent(typeof(Image))]
    public sealed class SpriteAnim : MonoBehaviour
    {
        // 来源字段 frames、fps、loop。
        [SerializeField] private Sprite[] m_frames;
        [SerializeField] private float m_fps = 20;
        [SerializeField] private bool m_loop = true;

        private Image m_image;
        private float m_timer;
        private int m_index;
        private Action m_onComplete;
        // PlayOnce 这一次不循环，不改序列化的 m_loop。
        private bool m_once;

        /// <summary>正在播放：节点激活且组件启用。</summary>
        public bool IsPlaying => isActiveAndEnabled;

        /// <summary>这一次播放的帧率：<see cref="Play()"/> 取序列化的 <c>fps</c>，<see cref="Play(float)"/> 取传入值；不改序列化字段。</summary>
        public float Fps { get; private set; }

        private void Awake() => m_image = GetComponent<Image>();

        private void Update()
        {
            if (m_frames == null || m_frames.Length == 0 || Fps <= 0f)
                return;

            m_timer += Time.deltaTime;
            float frameDuration = 1f / Fps;
            int maxStep = m_frames.Length;
            while (m_timer >= frameDuration && maxStep > 0)
            {
                m_index++;
                m_timer -= frameDuration;
                if (m_index >= m_frames.Length)
                {
                    if (m_loop && !m_once)
                    {
                        m_index = 0;
                    }
                    else
                    {
                        m_index = m_frames.Length - 1;
                        m_image.sprite = m_frames[m_index];
                        enabled = false;
                        var completed = m_onComplete;
                        m_onComplete = null;
                        completed?.Invoke();
                        return;
                    }
                }
                maxStep--;
            }
            m_image.sprite = m_frames[m_index];
        }

        /// <summary>从第一帧播一次，播完最后一帧后停下并调用 <paramref name="onComplete"/>；被 <see cref="Stop"/> 停下时不调用。</summary>
        public void PlayOnce(Action onComplete = null)
        {
            Play();
            m_once = true;
            m_onComplete = onComplete;
        }

        /// <summary>从第一帧开始播放，按 <c>loop</c> 循环或播完停下。</summary>
        public void Play() => Play(m_fps);

        /// <summary>按 <paramref name="fps"/> 从第一帧开始播放（来源 <c>spriteAnim.Play(fps)</c>：奖励飞行按 60 帧覆盖 Prefab 存的值）。</summary>
        public void Play(float fps)
        {
            Fps = fps;
            m_once = false;
            m_onComplete = null;
            m_index = 0;
            m_timer = 0;
            if (m_image == null)
                m_image = GetComponent<Image>();
            if (m_frames != null && m_frames.Length > 0)
                m_image.sprite = m_frames[m_index];
            enabled = true;
        }

        /// <summary>停在当前帧，丢掉完成回调。</summary>
        public void Stop()
        {
            enabled = false;
            m_onComplete = null;
        }
    }
}
