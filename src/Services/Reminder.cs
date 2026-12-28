using System;
using System.Linq;

namespace MyCalender;

public partial class MainWindow
{
    private DateTime lastCheck=DateTime.Now.AddMinutes(-1);

    private void Tick(bool startup = false)
    {
        if (closing) return;
        var now=DateTime.Now;
        bool newDay=today!=now.Date;
        if (newDay)
        {
            if (focus==today) focus=now.Date;
            today=now.Date;
            Render();
            UpdateGoals();
        }
        if ((startup || newDay) && prefs.Rollover && agenda.Tasks.Any(Overdue))
            Commit(agenda with { Tasks=agenda.Tasks.Select(t=>Overdue(t) ? t with {Date=today} : t).ToList() });
        bool Overdue(Todo t) => t.Date<today && !t.Done && t.Repeat==Repeat.None && !t.Countdown;
        if (prefs.Reminders && !privateMode)
        {
            var due=Upcoming().Where(t=>t.When>lastCheck && t.When<=now).Select(t=>t.Title).ToArray();
            if (due.Length>0)
                EnsureTray().ShowBalloonTip(8000,due.Length==1 ? "MyCalender" : $"MyCalender · {due.Length} 项提醒",
                    ReminderText(due),System.Windows.Forms.ToolTipIcon.Info);
        }
        lastCheck=now;
        Schedule();
    }

    private static string ReminderText(string[] due)
    {
        string text=string.Join("\n",due.Take(3))+(due.Length>3 ? "\n…" : "");
        if(text.Length<=255) return text;
        return text.Substring(0,char.IsHighSurrogate(text[253]) ? 253 : 254)+"…";
    }

    private System.Collections.Generic.IEnumerable<(DateTime When,string Title)> Upcoming()
    {
        for (int i=-1;i<=1;i++)
        {
            var date=today.AddDays(i);
            foreach (var item in OnDay(date))
                if (!item.Finished(date) && item.Lead>=0 && item.Time is TimeSpan time)
                    yield return (date.Add(time).AddMinutes(-item.Lead),$"{date.Add(time):M月d日 HH:mm}  {item.Title}");
        }
    }

    private void Schedule()
    {
        clock.Stop();
        if (closing) return;
        var now=DateTime.Now;
        var next=now.Date.AddDays(1);
        if (prefs.Reminders && !privateMode)
            foreach (var (when,_) in Upcoming())
                if (when>now && when<next) next=when;
        clock.Interval=next-now+TimeSpan.FromMilliseconds(150);
        clock.Start();
    }
}
