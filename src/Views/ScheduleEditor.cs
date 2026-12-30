using System;
using System.Windows;
using System.Windows.Controls;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    internal static readonly int[] Leads = [-1,0,5,15,30,60,1440];
    private static ComboBox ReminderChoice(int minutes) => new()
    {
        ItemsSource=new[]{"关闭","准时","提前 5 分钟","提前 15 分钟","提前 30 分钟","提前 1 小时","提前 1 天"},
        SelectedIndex=Math.Max(0,Array.IndexOf(Leads,minutes))
    };

    private void ScheduleEditor(Window parent,Draft draft,DateTime day)
    {
        var item = draft.Item;
        var window = Sheet(parent,"时间与重复",338,445);
        var panel = Frame(window,window.Title);
        var stack = new StackPanel();
        panel.Children.Add(stack);
        void Field(string title,Control input)
        {
            stack.Children.Add(Label(title,13,Muted));
            input.Margin=new Thickness(0,4,0,10);
            input.Height=33;
            stack.Children.Add(input);
        }
        var time = new TextBox { Text=item.Time?.ToString(@"hh\:mm") ?? "" };
        var lead = ReminderChoice(item.Lead);
        var repeat = new ComboBox { ItemsSource=new[]{"不重复","每日","每周","每月","每年","周一至周五","工作日（含调休）","复习周期"},
            SelectedIndex=(int)item.Repeat };
        var until = new DatePicker { SelectedDate=item.Until };
        Field("时间（24 小时制，例如 14:30，可留空）",time);
        Field("本机提醒",lead);
        Field("重复方式",repeat);
        Field("重复截止日（可留空）",until);
        var note = new CheckBox { Content="显示为桌面倒数日",IsChecked=item.Countdown };
        stack.Children.Add(note);
        var save = Button("确定",()=>
        {
            TimeSpan? at = null;
            if (DateTime.TryParseExact(time.Text.Trim().Replace('：',':'), "H:mm",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None,
                out var parsed)) at = parsed.TimeOfDay;
            else if (time.Text.Trim().Length>0 || lead.SelectedIndex>0)
            {
                MessageBox.Show(window,"请填写有效时间，例如 14:30。");
                return;
            }
            DateTime? end = until.SelectedDate?.Date;
            if (end < item.Date) { MessageBox.Show(window,"截止日早于开始日。");return; }
            var rule=(Repeat)repeat.SelectedIndex;
            if (rule == Repeat.None && item.Repeat!=Repeat.None) item=item with { Date=day,Completed=[],Skipped=[] };
            draft.Item=item with { Time=at,Lead=Leads[lead.SelectedIndex],Repeat=rule,Done=rule==Repeat.None && item.Done,
                Until=rule==Repeat.None ? null : end,Countdown=note.IsChecked==true,
                Card=note.IsChecked!=true ? null : item.Countdown ? item.Card : DefaultCard() };
            window.Close();
        });
        save.Margin=new Thickness(0,12,0,0);
        save.Background=Primary;
        stack.Children.Add(save);
        window.ShowDialog();
    }
}
