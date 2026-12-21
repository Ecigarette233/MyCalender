using System;
using System.Collections.Generic;
using System.Linq;

namespace MyCalender;

// A snapshot shares immutable tasks with the agenda. Never expand an unbounded series.
internal sealed class TaskIndex
{
    private readonly ILookup<DateTime,Todo> singles;
    private readonly Todo[] series;
    private readonly HolidayCalendar holidays;
    public bool UsesWorkdays { get; }

    public TaskIndex(IEnumerable<Todo> tasks, HolidayCalendar holidays)
    {
        this.holidays = holidays;
        singles = tasks.Where(t => t.Repeat == Repeat.None).ToLookup(t => t.Date);
        series = tasks.Where(t => t.Repeat != Repeat.None).ToArray();
        UsesWorkdays = series.Any(t => t.Repeat == Repeat.Workdays);
    }

    public IEnumerable<Todo> OnDay(DateTime day) => series.Length == 0 ? singles[day] :
        singles[day].Concat(series.Where(t => t.Occurs(day,holidays)));

    public IEnumerable<DateTime> ChangedDays(TaskIndex previous, IEnumerable<DateTime> visible)
    {
        bool sameSeries = series.SequenceEqual(previous.series);
        foreach (var day in visible)
        {
            bool same = sameSeries ? singles[day].SequenceEqual(previous.singles[day])
                                   : OnDay(day).SequenceEqual(previous.OnDay(day));
            if (!same) yield return day;
        }
    }
}
