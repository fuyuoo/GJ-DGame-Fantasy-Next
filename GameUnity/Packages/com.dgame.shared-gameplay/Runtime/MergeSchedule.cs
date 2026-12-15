using System;
using System.Collections.Generic;
using System.Linq;

namespace DGame.SharedGameplay
{
    public sealed class MergeSchedule
    {
        public int Id { get; }
        public int Day { get; }
        public int AlbumId { get; }
        public int Version { get; }
        public bool RequiresInk { get; }
        public IReadOnlyList<int> Choices { get; }

        public MergeSchedule(int id, int day, int albumId, int version, IReadOnlyList<int> choices, bool requiresInk = false)
        {
            RequiresInk = requiresInk;
            Id = id;
            Day = day;
            AlbumId = albumId;
            Version = version;
            Choices = Array.AsReadOnly(choices.ToArray());
        }

        public bool Matches(SchedulePhoto photo) => photo.Day == Day && photo.ScheduleId == Id &&
            photo.AlbumId == AlbumId && photo.Version == Version && Choices.Contains(photo.Choice) &&
            RequiresInk == (photo.Ink != null);
    }

    /// <summary>快门时冻结。当前日的照片待领取，换日后同一份记录成为收藏。</summary>
    public readonly struct SchedulePhoto
    {
        public readonly int Day, ScheduleId, AlbumId, Version, Choice;
        public readonly ScheduleInk Ink;

        internal SchedulePhoto(int day, int scheduleId, int albumId, int version, int choice, ScheduleInk ink)
        {
            Ink = ink;
            Day = day;
            ScheduleId = scheduleId;
            AlbumId = albumId;
            Version = version;
            Choice = choice;
        }
    }
}
