using System;
using System.Collections.Generic;
using System.Linq;

namespace MyCalender;

internal sealed record SearchHit(Guid Id, DateTime Date, string Title);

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

    public IEnumerable<SearchHit> SearchRows(IEnumerable<DateTime> visible)
    {
        foreach(var group in singles)
            foreach(var task in group) yield return new(task.Id,task.Date,task.Title);
        foreach(var task in series)
        {
            bool shown=false;
            foreach(var day in visible)
            {
                if(!task.Occurs(day,holidays)) continue;
                shown=true;
                yield return new(task.Id,day,task.Title);
            }
            // Keep off-screen series searchable, including those whose first day was skipped.
            if(!shown && task.NextOccurrence(task.Date,holidays) is DateTime first)
                yield return new(task.Id,first,task.Title);
        }
    }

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
