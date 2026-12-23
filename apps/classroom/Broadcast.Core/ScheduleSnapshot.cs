namespace Broadcast.Core;

public enum ScheduleView { Connecting, Offline, Unavailable, EmptyWeek, EmptyDay, Untimed, Grid }

// An absent snapshot means startup. A null server schedule must clear previously visible data.
public sealed record ScheduleSnapshot(bool Available, DaySchedule[] Days)
{
    public static ScheduleView View(ScheduleSnapshot? snapshot, DateOnly today, bool dayOnly, bool offline)
    {
        if (snapshot is null) return offline ? ScheduleView.Offline : ScheduleView.Connecting;
        if (!snapshot.Available) return ScheduleView.Unavailable;
        if (!snapshot.Days.Any(day => day.Lessons.Length > 0)) return ScheduleView.EmptyWeek;
        var rows = snapshot.Days.Where(day => !dayOnly || day.Date == today).SelectMany(day => day.Lessons).ToArray();
        if (rows.Length == 0) return ScheduleView.EmptyDay;
        return rows.Any(Timed) ? ScheduleView.Grid : ScheduleView.Untimed;
    }

    public static bool Timed(Lesson lesson) => lesson is { Start: { } start, End: { } end } && start < end;
}
