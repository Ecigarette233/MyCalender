using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private sealed class BatchRow(int fieldCount=1)
    {
        public readonly TextBox Title=new(), Date=new(), Time=new();
        public readonly TextBox[] Extra=Enumerable.Range(0,fieldCount).Select(_=>new TextBox()).ToArray();
        public TextBox[] Inputs => [Title,Date,Time,..Extra];
        public string DefaultTime="";
        public bool Empty => string.IsNullOrWhiteSpace(Title.Text) &&
            (string.IsNullOrWhiteSpace(Time.Text) || Time.Text==DefaultTime)
            && Extra.All(box=>string.IsNullOrWhiteSpace(box.Text));
        public readonly Button Color=new() { Content="■", Padding=new Thickness(4), FontSize=18, ToolTip="单独选择颜色" };
        public string? Ink;

        public static TimeSpan? ParseTime(string time,bool required)
        {
            if(time.Length==0 && !required) return null;
            if(!DateTime.TryParseExact(time.Replace('：',':'),"H:mm",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out var parsed)) throw new FormatException("请填写有效时间，例如 09:30");
            return parsed.TimeOfDay;
        }

        public Todo? Read(string prefix,string? common,int lead)
        {
            if (Empty) return null;
            string title=Title.Text.Trim(), time=Time.Text.Trim();
            if (title.Length==0) throw new FormatException("请填写任务名称");
            if (!DateTime.TryParseExact(Date.Text.Trim().Replace('/','-'),"yyyy-M-d",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out var date) || date.Year is <1901 or >2199)
                throw new FormatException("请输入有效日期，例如 2027-01-08");
            var at=ParseTime(time,lead>=0);
            if (prefix.Length>0) title=prefix+" · "+title;
            string detail=string.Join(" · ",Extra.Select(f=>f.Text.Trim()).Where(v=>v.Length>0));
            if (detail.Length>0) title+="（"+detail+"）";
            return new Todo(date,title) { Time=at, Lead=lead, Ink=Ink ?? common };
        }
    }

    private void BatchEdit(DateTime day,TaskTemplate? template=null)
    {
        if (privateMode) return;
        var preset=template ?? new TaskTemplate();
        var window=Sheet(this,template==null ? "批量添加任务" : "批量添加 · "+preset.Name,706,456);
        var frame=Frame(window,window.Title);
        var rows=new List<BatchRow>();
        var list=new StackPanel();
        var scroll=new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto };
        var prefix=new TextBox { Text=preset.Prefix,Width=110,ToolTip="例如：考试。留空则只显示任务名称。" };
        var lead=ReminderChoice(preset.Lead);
        lead.Width=120;
        string? common=preset.Ink;
        var status=Label("",12,Paint("#FFAB96"));
        frame.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>status.Text=""));
        var commonColor=new Button { Content="■  整批颜色",Foreground=Paint(common ?? prefs.Text) };
        commonColor.Click+=(_,_)=>Choose(null);
        var top=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,6,0,16) };
        top.Children.Add(Label("统一前缀  ",13,Muted));
        top.Children.Add(prefix);
        top.Children.Add(Label("      提醒  ",13,Muted));
        top.Children.Add(lead);
        top.Children.Add(commonColor);
        var bold=new CheckBox { Content="粗体",IsChecked=preset.Bold,Margin=new Thickness(6,0,14,0) };
        var countdown=new CheckBox { Content="倒数日",IsChecked=preset.Countdown };
        top.Children.Add(bold);
        top.Children.Add(countdown);
        DockPanel.SetDock(top,Dock.Top);
        frame.Children.Add(top);
        string defaultDate=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        string defaultTime="";
        var date=new DatePicker { SelectedDate=day,Width=152,DisplayDateStart=new DateTime(1901,1,1),
            DisplayDateEnd=new DateTime(2199,12,31) };
        var time=new TextBox { Width=80,ToolTip="24 小时制，如 09:30，留空表示全天" };
        var schedule=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,12) };
        schedule.Children.Add(Label("统一日期  ",13,Muted));
        schedule.Children.Add(date);
        schedule.Children.Add(Label("      时间  ",13,Muted));
        schedule.Children.Add(time);
        var apply=Button("应用到全部",ApplySchedule,"覆盖所有行的日期与时间，新增行也沿用此设置");
        apply.Foreground=Accent;
        schedule.Children.Add(apply);
        DockPanel.SetDock(schedule,Dock.Top);
        frame.Children.Add(schedule);
        void ApplySchedule()
        {
            if(date.SelectedDate is not DateTime selected) { status.Text="请选择日期"; return; }
            try
            {
                var at=BatchRow.ParseTime(time.Text.Trim(),false);
                defaultTime=at?.ToString(@"hh\:mm",CultureInfo.InvariantCulture) ?? "";
                time.Text=defaultTime;
                defaultDate=selected.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                foreach(var row in rows)
                {
                    row.Date.Text=defaultDate;
                    row.Time.Text=row.DefaultTime=defaultTime;
                }
                status.Text="";
            }
            catch(FormatException error) { status.Text=error.Message; }
        }
        var bottom=new DockPanel { Margin=new Thickness(0,10,0,2) };
        var save=Button("添加任务",Save,"Ctrl+Enter");
        save.Background=Primary;
        DockPanel.SetDock(save,Dock.Right);
        bottom.Children.Add(save);
        bottom.Children.Add(Button("＋  新增一行",()=>{ AddRow().Title.Focus(); scroll.ScrollToEnd(); }));
        bottom.Children.Add(status);
        DockPanel.SetDock(bottom,Dock.Bottom);
        frame.Children.Add(bottom);

        Grid Line(Panel parent,params FrameworkElement[] fields)
        {
            var grid=new Grid { Margin=new Thickness(0,0,0,4) };
            int[] widths=[0,122,72,..Enumerable.Repeat(112,preset.Fields.Length),38,32];
            grid.MinWidth=widths.Sum()+162;
            for (int i=0;i<widths.Length;i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width=i==0 ? new GridLength(1,GridUnitType.Star) : new GridLength(widths[i]) });
                if (i>=fields.Length) continue;
                fields[i].Margin=new Thickness(0,0,4,0);
                Add(grid,fields[i],i);
            }
            parent.Children.Add(grid);
            return grid;
        }
        var hint=Label("应用后可逐行修改。支持按列粘贴表格，开启提醒需填写时间。",12,Muted);
        hint.Margin=new Thickness(0,0,0,12);
        DockPanel.SetDock(hint,Dock.Top);
        frame.Children.Add(hint);
        Line(list,[Label(preset.TitleLabel),Label("日期"),Label("时间"),..preset.Fields.Select(s=>Label(s)),Label("颜色")]);
        frame.Children.Add(scroll);
        void Choose(BatchRow? item)
        {
            PickColor(item?.Ink ?? common ?? prefs.Text,hex=>{
                if (item!=null) { item.Ink=hex; item.Color.Foreground=Paint(hex); }
                else
                {
                    common=hex;
                    commonColor.Foreground=Paint(hex);
                    foreach (var row in rows) { row.Ink=null; row.Color.Foreground=Paint(hex); }
                }
            });
        }
        BatchRow AddRow()
        {
            var row=new BatchRow(preset.Fields.Length);
            row.Date.Text=defaultDate;
            row.Time.Text=row.DefaultTime=defaultTime;
            row.Color.Foreground=Paint(common ?? prefs.Text);
            row.Color.Click+=(_,_)=>Choose(row);
            var remove=new Button { Content="×",Padding=new Thickness(0),ToolTip="移除此行" };
            var line=Line(list,[..row.Inputs,row.Color,remove]);
            rows.Add(row);
            remove.Click+=(_,_)=>{
                list.Children.Remove(line);
                rows.Remove(row);
                if (rows.Count==0) AddRow();
            };
            DataObject.AddPastingHandler(row.Title,(_,e)=>{
                if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text || text.IndexOfAny(['\n','\r','\t'])<0) return;
                e.CancelCommand();
                var lines=text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Split('\t')).ToArray();
                int columns=3+preset.Fields.Length;
                if (lines.Any(cols=>cols.Length>columns)) { status.Text=$"最多粘贴 {columns} 列，请检查表格。";return; }
                int start=rows.IndexOf(row);
                if (rows.Skip(start).Take(lines.Length).Any(r=>!r.Empty))
                { status.Text="请从空白行粘贴，避免覆盖已有内容。";return; }
                status.Text="";
                foreach (var cols in lines)
                {
                    var target=start<rows.Count ? rows[start] : AddRow();
                    var inputs=target.Inputs;
                    for (int i=0;i<cols.Length;i++) inputs[i].Text=cols[i].Trim();
                    start++;
                }
            });
            return row;
        }
        void Save()
        {
            if(date.SelectedDate?.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)!=defaultDate ||
                time.Text.Trim()!=defaultTime)
            {
                status.Text="统一日期或时间已修改，请先点击「应用到全部」。";
                apply.Focus();
                return;
            }
            var items=new List<Todo>();
            var seen=agenda.Tasks.Select(t=>(t.Date,t.Time,t.Title)).ToHashSet();
            foreach (var row in rows)
            {
                try
                {
                    var task=row.Read(prefix.Text.Trim(),common,Leads[lead.SelectedIndex]);
                    if (task==null) continue;
                    if (!seen.Add((task.Date,task.Time,task.Title))) throw new FormatException("相同日期和时间已有此任务");
                    items.Add(task with { Bold=bold.IsChecked==true,Countdown=countdown.IsChecked==true,
                        Card=countdown.IsChecked==true ? DefaultCard() : null });
                }
                catch (FormatException error)
                {
                    status.Text=$"第 {rows.IndexOf(row)+1} 行，{error.Message}";
                    row.Title.BringIntoView();
                    return;
                }
            }
            if (items.Count==0) { status.Text="请至少填写一项任务。";return; }
            if (!Commit(agenda with { Tasks=[..agenda.Tasks,..items] })) return;
            window.Close();
            ShowSavedDate(items[0].Date);
        }
        for (int i=0;i<3;i++) AddRow();
        window.Loaded+=(_,_)=>rows[0].Title.Focus();
        window.PreviewKeyDown+=(_,e)=>{
            if (e.Key==Key.Escape) window.Close();
            else if (e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control) Save();
            else return;
            e.Handled=true;
        };
        window.ShowDialog();
    }
}
