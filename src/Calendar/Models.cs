using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.Json.Serialization;

namespace MyCalender;

internal enum AiPermission { ReadOnly, Confirm, Automatic }

internal sealed record Settings
{
    public List<DisplayLayout> Layouts { get; set; } = [];
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public int View { get; set; } = 1;
    public int Rows { get; set; } = 5;
    public int Past { get; set; } = 1;
    public int Columns { get; set; } = 7;
    public bool WeekNumbers { get; set; } = true;
    public bool TeachingWeeks { get; set; } = true;
    public bool MonthGap { get; set; } = true;
    public bool Shadow { get; set; }
    public bool Blur { get; set; }
    public bool WeekdaysOnly { get; set; }
    public bool Holidays { get; set; } = true;
    public bool Online { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    public bool AutoHide { get; set; }
    public bool Sunday { get; set; }
    public DateTime? Semester { get; set; }
    public DateTime? SemesterEnd { get; set; }
    public int Bullet { get; set; } = 1;
    public int Gap { get; set; } = 1;
    public int Spacing { get; set; } = 1;
    public bool EditorCheck { get; set; } = true;
    public bool CellCheck { get; set; }
    public bool OneLine { get; set; }
    public bool ShowDone { get; set; } = true;
    public bool DoneMark { get; set; } = true;
    public bool Strike { get; set; } = true;
    public bool Fade { get; set; } = true;
    public bool Sink { get; set; }
    public string Font { get; set; } = "Microsoft YaHei UI";
    public int Size { get; set; } = 13;
    public int DaySize { get; set; } = 14;
    public int Shade { get; set; } = 39;
    public string Background { get; set; } = "#16212C";
    public string Text { get; set; } = "#FFFFFF";
    public string Highlight { get; set; } = "#B2F5DB";
    public int TodayBorder { get; set; } = 2;
    public bool Notes { get; set; }
    public bool NoteSnap { get; set; } = true;
    public bool ShowPictures { get; set; } = true;
    public bool PictureSnap { get; set; } = true;
    public bool PictureLocked { get; set; }
    public bool PictureTitle { get; set; }
    public bool NoteLocked { get; set; }
    public bool ShowGoals { get; set; } = true;
    public bool GoalSnap { get; set; } = true;
    public bool GoalLocked { get; set; }
    public int GoalSize { get; set; } = 47;
    public int GoalShade { get; set; } = 84;
    public string GoalColor { get; set; } = "#F9FCFC";
    public int NoteSize { get; set; } = 13;
    public int NoteShade { get; set; } = 84;
    public string NoteColor { get; set; } = "#273E48";
    public double? NoteLeft { get; set; }
    public double? NoteTop { get; set; }
    public bool Reminders { get; set; } = true;
    public bool Rollover { get; set; }
    public bool AiAccess { get; set; } = true;
    public bool ResumeTunnel { get; set; }
    public Guid TunnelTrust { get; set; }
    public AiPermission AiDefault { get; set; } = AiPermission.Confirm;
}

internal enum Repeat { None, Daily, Weekly, Monthly, Yearly, Weekdays, Workdays, Study }

internal sealed record Todo(DateTime Date, string Title, int Color = 0, bool Done = false)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Repeat Repeat { get; init; }
    public int Interval { get; init; } = 1;
    public DateTime? Until { get; init; }
    public TimeSpan? Time { get; init; }
    public int Lead { get; init; } = -1;
    public DateTime[] Completed { get; init; } = [];
    public DateTime[] Skipped { get; init; } = [];
    public bool Countdown { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public CardStyle? Card { get; init; }
    public bool Bold { get; init; }
    public string? Ink { get; init; }
    public bool Finished(DateTime date) => Repeat == Repeat.None ? Done : Completed.Contains(date);

    public bool Occurs(DateTime day, HolidayCalendar holidays)
    {
        if (day < Date || day > Until || Skipped.Contains(day)) return false;
        int days = (day - Date).Days;
        int months = (day.Year - Date.Year) * 12 + day.Month - Date.Month;
        return Repeat switch
        {
            Repeat.Daily => days % Interval == 0,
            Repeat.Weekly => days % (Interval * 7) == 0,
            Repeat.Monthly => months % Interval == 0 && Date.AddMonths(months) == day,
            Repeat.Yearly => (day.Year - Date.Year) % Interval == 0 && Date.AddYears(day.Year - Date.Year) == day,
            Repeat.Weekdays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            Repeat.Workdays => holidays.IsWorkday(day),
            Repeat.Study => days is 0 or 1 or 2 or 4 or 7 or 15 or 30,
            _ => days == 0
        };
    }

    public DateTime? NextOccurrence(DateTime from,HolidayCalendar holidays,bool unfinished=false)
    {
        var end=new DateTime(2199,12,31);
        if(Until is DateTime until && until<end) end=until;
        if(Repeat==Repeat.Study && (end-Date).Days>30) end=Date.AddDays(30);
        for(var day=from<Date ? Date : from;day<=end;day=day.AddDays(1))
            if(Occurs(day,holidays) && (!unfinished || !Finished(day))) return day;
        return null;
    }

    public Todo Toggle(DateTime day) => Repeat == Repeat.None ? this with { Done = !Done } :
        this with { Completed = Finished(day) ? Completed.Where(d => d != day).ToArray() : [.. Completed, day] };

    public Todo Single(DateTime from, DateTime to) => new(to, Title, Color, Finished(from))
        { Time = Time, Lead = Lead, Countdown = Countdown, Bold = Bold, Ink = Ink };
}

internal enum NoteMarker { Numbered, Bullet, None }
internal sealed record NotePicture(int Line,string Id);
internal sealed record NoteLineStyle(int Line,int? Size,string? Ink,bool Bold=false);

internal sealed record StickyNote
{
    public const double MinWidth=160, MinHeight=96;
    public const double DefaultWidth=218, DefaultHeight=322;
    public double Width { get; init; } = DefaultWidth;
    public double Height { get; init; } = DefaultHeight;
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Text { get; init; } = "";
    public int[] CheckedLines { get; init; } = [];
    public NoteMarker Marker { get; init; } = NoteMarker.Numbered;
    public bool ShowChecks { get; init; } = true;
    public NoteLineStyle[] LineStyles { get; init; } = [];
    public NotePicture[] Pictures { get; init; } = [];
    public bool HideTitle { get; init; }
    [JsonIgnore] public bool Photo => Pictures.Length==1 && Text.Length==0;
    public bool Pinned { get; init; }
    public bool Locked { get; init; }
    public bool Hidden { get; init; }
    public double? Left { get; init; }
    public double? Top { get; init; }
}

internal sealed record CardStyle
{
    public bool Pinned { get; init; }
    public bool Locked { get; init; }
    public bool Hidden { get; init; }
    public double? Left { get; init; }
    public double? Top { get; init; }
    public const double DefaultWidth=280, DefaultHeight=86, MinWidth=204, MinHeight=62;
    public double Width { get; init; } = DefaultWidth;
    public double Height { get; init; } = DefaultHeight;
    public string Background { get; init; } = "#F9FCFC";
    public int Shade { get; init; } = 84;
    public int Size { get; init; } = 47;
}

internal sealed record Goal(Guid Id,DateTime Date,string Title,CardStyle Style);

internal sealed record TaskTemplate
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string Prefix { get; init; } = "";
    public string TitleLabel { get; init; } = "任务名称";
    public string[] Fields { get; init; } = ["地点"];
    public int Lead { get; init; } = -1;
    public string? Ink { get; init; }
    public bool Bold { get; init; }
    public bool Countdown { get; init; }
}

internal sealed record Agenda
{
    public const int CurrentVersion=5;
    public int Version { get; init; } = CurrentVersion;
    public required List<Todo> Tasks { get; init; }
    public List<StickyNote> Notes { get; init; } = [];
    public List<Goal> Goals { get; init; } = [];
    public List<TaskTemplate> Templates { get; init; } = [];
    [JsonPropertyName("Note"), JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyNote { get; init; }
    public Dictionary<DateTime,string> Tints { get; init; } = [];
}

internal static class Dates
{
    public static DateTime Today => DateTime.Today;
    public static DateTime WeekStart(DateTime date, bool sunday) =>
        date.AddDays(-(((int)date.DayOfWeek + (sunday ? 0 : 6)) % 7));

    public static DateTime[,] Layout(DateTime focus, Settings s)
    {
        bool sunday = s.Sunday && !s.WeekdaysOnly;
        int columns = s.WeekdaysOnly ? 5 : 7;
        var first = new DateTime(focus.Year, focus.Month, 1);
        var start = WeekStart(focus, sunday);
        int rows = 1;
        switch (s.View)
        {
            case 0:
                rows = s.Rows;
                start = start.AddDays(-7 * Math.Min(s.Past, rows - 1));
                break;
            case 1:
                start = WeekStart(first, sunday);
                rows = ((first.AddMonths(1) - start).Days + 6) / 7;
                break;
            case 3:
                columns = s.Columns;
                start = focus;
                break;
        }
        var dates = new DateTime[rows,columns];
        for (int r=0; r<rows; r++)
            for (int c=0; c<columns; c++) dates[r,c] = start.AddDays(7*r+c);
        return dates;
    }

    public static int? TeachingWeek(DateTime start, Settings s)
    {
        if (s.Semester is not DateTime term) return null;
        bool sunday=s.Sunday && !s.WeekdaysOnly;
        start=WeekStart(start,sunday);
        if(s.SemesterEnd is DateTime end && start>WeekStart(end,sunday)) return null;
        int delta=(start-WeekStart(term.Date,sunday)).Days;
        return delta<0 ? null : 1+delta/7;
    }

    public static string WeekNumber(DateTime start)
    {
        var thursday = WeekStart(start.AddDays(3), false).AddDays(3);
        return ((thursday.DayOfYear - 1) / 7 + 1).ToString();
    }
}

