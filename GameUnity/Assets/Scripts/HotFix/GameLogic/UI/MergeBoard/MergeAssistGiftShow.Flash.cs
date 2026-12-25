using System.Collections.Generic;
using UnityEngine;

namespace GameLogic
{
    // 从临时奖励仓取出的道具落到棋盘：与发奖同一套落地光圈、金色闪光和提示音（策划版 startGiftSequence 的 fromDepot）。
    // 不锁盘，可以几件重叠；发奖正在播时由它一起画。
    public partial class MergeAssistGiftShow
    {
        private readonly List<(MergeBoardCell Cell, float Age)> m_flashes = new();

        /// <summary>有闪光正在播，测试读它。</summary>
        internal bool Flashing => m_flashes.Count > 0;

        /// <summary>一件道具刚落到 <paramref name="cell"/>，先 <see cref="Align"/>。</summary>
        internal void FlashTool(MergeBoardCell cell)
        {
            m_flashes.Add((cell, 0));
            PlaySound(SOUND_TOOL_LAND);
        }

        /// <summary>每帧推进闪光；没有闪光时什么也不做。</summary>
        internal void TickFlashes(float deltaSeconds)
        {
            if (m_flashes.Count == 0)
                return;
            for (int i = m_flashes.Count - 1; i >= 0; i--)
            {
                var (cell, age) = m_flashes[i];
                if (age + deltaSeconds < m_settings.ToolSettleSeconds)
                    m_flashes[i] = (cell, age + deltaSeconds);
                else
                    m_flashes.RemoveAt(i);
            }
            if (m_scene != null)
                return;
            if (m_flashes.Count == 0)
            {
                gameObject.SetActive(false);
                return;
            }
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
                rectTransform.SetAsLastSibling();
                Blank();
            }
            m_spark.Begin();
            DrawFlashes();
            m_spark.End();
        }

        /// <summary>当场收掉闪光（跳到终态）。</summary>
        internal void ClearFlashes()
        {
            if (IsDestroyed || m_flashes.Count == 0)
                return;
            m_flashes.Clear();
            if (m_scene == null)
                gameObject.SetActive(false);
        }

        private void DrawFlashes()
        {
            foreach (var (cell, age) in m_flashes)
            {
                var at = ToStage(cell.RestPosition);
                DrawLandRing(m_spark, at.x, at.y, age);
                DrawToolFlash(at.x, at.y, age);
            }
        }

        // 清掉上一次发奖留在各层的画面。
        private void Blank()
        {
            foreach (var paint in new[] { m_under, m_over, m_trail, m_spark })
            {
                paint.Begin();
                paint.End();
            }
            foreach (var image in new[] { m_imgGiftStar, m_imgGiftSmall, m_imgGiftOpen, m_imgGiftClosed })
                Show(image, 0);
            foreach (var icon in m_icons)
                icon.gameObject.SetActive(false);
            var ink = m_textGiftCaption.color;
            ink.a = 0;
            m_textGiftCaption.color = ink;
        }
    }
}
