using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    // 从临时奖励仓取出的各件：飞行、落地光圈和道具闪光与发奖同一套画法（策划版 startGiftSequence 的 fromDepot）。
    // 时刻在 MergeDepotTakes，这里照着画。不锁盘；发奖或解锁演出正在画时由它们一起画，不动它们的节点。
    public partial class MergeAssistGiftShow
    {
        // 各件的飞行图标，次序同 MergeDepotTakes.Gifts。
        private readonly List<Image> m_takeIcons = new();
        private MergeDepotTakes m_takes;
        private Func<int, MergeBoardCell> m_takeCell;
        private Func<int, Vector3> m_takeFrom;
        private Func<int, Sprite> m_takeIcon;
        // 画面上有取出的件，播完要收。
        private bool m_takesShown;

        /// <summary>创建后给出取出的各件。</summary>
        /// <param name="from">飞向某格的那一件从哪里起飞（世界坐标）。</param>
        internal void ShowsTakes(MergeDepotTakes takes, Func<int, MergeBoardCell> cell, Func<int, Vector3> from, Func<int, Sprite> icon)
        {
            m_takes = takes;
            m_takeCell = cell;
            m_takeFrom = from;
            m_takeIcon = icon;
        }

        /// <summary>一件起飞的声音。</summary>
        internal void TakeLaunched() => PlaySound(SOUND_LAUNCH, m_settings.TakeLaunchVolume);

        /// <summary>一件落到 <paramref name="cell"/>、棋子已经显示：放大一下，道具另有提示音。</summary>
        internal void TakeLanded(int cell, bool tool)
        {
            float grow = tool ? m_settings.TakeToolLandGrow : m_settings.LandGrow;
            m_takeCell(cell).PlayTaken(age => LandScale(grow, age), m_settings.LandSeconds);
            if (tool)
                PlaySound(SOUND_TOOL_LAND, m_settings.TakeToolLandVolume);
        }

        /// <summary>每帧画一次，先 <see cref="Align"/>；没有取出的件时收起。</summary>
        internal void DrawTakesFrame()
        {
            if (!m_takes.Active)
            {
                HideTakes();
                return;
            }
            m_takesShown = true;
            if (m_scene != null || Unlocking)
                return;
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
                rectTransform.SetAsLastSibling();
                Blank();
            }
            BeginLayers();
            DrawTakes();
            EndLayers();
        }

        /// <summary>跳到终态：当场收掉取出的画面，并停掉发奖、教学和取出起的全部声音，画面已经收起、声音还没放完的也停。</summary>
        internal void CutTakes()
        {
            if (IsDestroyed)
                return;
            StopSounds();
            if (!m_takes.Active && !m_takesShown)
                return;
            m_takesShown = true;
            HideTakes();
        }

        private void HideTakes()
        {
            if (!m_takesShown)
                return;
            m_takesShown = false;
            foreach (var icon in m_takeIcons)
                icon.gameObject.SetActive(false);
            if (m_scene == null && !Unlocking)
                gameObject.SetActive(false);
        }

        // 画到各层里，由正在画的那一段调用。
        private void DrawTakes()
        {
            for (int i = 0; i < m_takes.Gifts.Count; i++)
            {
                var take = m_takes.Gifts[i];
                if (i == m_takeIcons.Count)
                    m_takeIcons.Add(UnityEngine.Object.Instantiate(m_imgGiftFly, m_tfGiftIcons, false));
                var icon = m_takeIcons[i];
                var to = ToStage(m_takeCell(take.Cell).RestPosition);
                if (m_takes.Landed(i))
                {
                    icon.gameObject.SetActive(false);
                    DrawLandEffects(take, to, m_takes.Age - take.Land);
                    continue;
                }
                icon.sprite = m_takeIcon(take.Piece);
                DrawFlight(icon, take, ToStage(m_takeFrom(take.Cell)), to, m_takes.Age);
            }
        }

        // 清掉上一次发奖留在各层的画面。
        private void Blank()
        {
            BeginLayers();
            EndLayers();
            Show(m_imgGiftStar, 0);
            Show(m_imgGiftSmall, 0);
            Show(m_imgGiftOpen, 0);
            Show(m_imgGiftClosed, 0);
            foreach (var icon in m_icons)
                icon.gameObject.SetActive(false);
            var ink = m_textGiftCaption.color;
            ink.a = 0;
            m_textGiftCaption.color = ink;
        }
    }
}
