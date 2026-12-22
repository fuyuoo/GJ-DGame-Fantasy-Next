using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.SharedGameplay
{
    /// <summary>明星日程表的一行：某个经营日的日程，玩家从 <see cref="Choices"/> 里选一项拍照，签名日必须带笔迹。</summary>
    public sealed class MergeSchedule
    {
        public int Id { get; }
        public int Day { get; }
        public bool RequiresInk { get; }
        public IReadOnlyList<int> Choices { get; }

        public MergeSchedule(int id, int day, IReadOnlyList<int> choices, bool requiresInk = false)
        {
            RequiresInk = requiresInk;
            Id = id;
            Day = day;
            Choices = Array.AsReadOnly(choices.ToArray());
        }

        /// <summary>照片是这一天的、选项在表里、笔迹有无与“签名必填”一致。</summary>
        public bool Matches(SchedulePhoto photo) => photo.Day == Day && Choices.Contains(photo.Choice) &&
            RequiresInk == (photo.Ink != null);
    }

    /// <summary>快门时冻结。当前日的照片待领取，换日后同一份记录成为收藏。日程由经营日在明星日程表里查。</summary>
    public readonly struct SchedulePhoto
    {
        public readonly int Day, Choice;
        public readonly ScheduleInk Ink;

        internal SchedulePhoto(int day, int choice, ScheduleInk ink)
        {
            Ink = ink;
            Day = day;
            Choice = choice;
        }
    }
}
