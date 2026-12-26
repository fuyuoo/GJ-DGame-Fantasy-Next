using System.Linq;
using GameProto;

namespace GameLogic
{
    /// <summary>明星日程的配置查找：由日程编号或经营日取日程表的行和它的镜头。</summary>
    internal static class StarScheduleBook
    {
        /// <summary>日程表的行；编号为 0（没有日程）时为空。</summary>
        public static MergeScheduleConfig Row(int scheduleId) =>
            scheduleId == 0 ? null : TbMergeScheduleConfig.DataMap[scheduleId];

        /// <summary>这个经营日的日程行；当天没有日程时为空。</summary>
        public static MergeScheduleConfig OnDay(IMergeBoardSession session, int day) =>
            session.Rules.Schedules.TryGetValue(day, out var schedule) ? Row(schedule.Id) : null;

        /// <summary>这个日程的全部镜头，按播放先后。</summary>
        public static MergeShotConfig[] Shots(int scheduleId) =>
            TbMergeShotConfig.DataList.Where(shot => shot.ScheduleId == scheduleId).OrderBy(shot => shot.Id).ToArray();
    }
}
