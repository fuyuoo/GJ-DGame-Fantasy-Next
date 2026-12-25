using System;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    /// <summary>按经营日存放的成片，缩略图、大图和导出共用同一张。日程窗口持有，关窗时 <see cref="Dispose"/>。</summary>
    internal sealed class StarPrints : IDisposable
    {
        private readonly Dictionary<int, (SchedulePhoto Record, Texture2D Image)> m_images = new();

        /// <summary>这张照片的成片，没有合成过为空。</summary>
        public Texture2D Find(SchedulePhoto record) =>
            m_images.TryGetValue(record.Day, out var print) && print.Record.Equals(record) ? print.Image : null;

        public void Add(SchedulePhoto record, Texture2D image)
        {
            Release(record.Day);
            m_images[record.Day] = (record, image);
        }

        /// <summary>只留下 <paramref name="keeps"/> 认可的日子，返回释放掉的。</summary>
        public int[] Trim(Func<int, bool> keeps)
        {
            var gone = m_images.Keys.Where(day => !keeps(day)).ToArray();
            foreach (int day in gone) Release(day);
            return gone;
        }

        public void Dispose() => Trim(_ => false);

        private void Release(int day)
        {
            if (m_images.Remove(day, out var print)) UnityEngine.Object.Destroy(print.Image);
        }
    }
}
