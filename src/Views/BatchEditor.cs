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
    private sealed class BatchRow
    {
        public readonly TextBox Title=new(), Date=new(), Time=new(), Place=new();
        public readonly Button Color=new() { Content="■", Padding=new Thickness(4), FontSize=18, ToolTip="单独选择颜色" };
        public string? Ink;

        public Todo? Read(string prefix,string? common,int lead)
        {
            string title=Title.Text.Trim(), place=Place.Text.Trim(), time=Time.Text.Trim();
            if (title.Length==0 && place.Length==0 && time.Length==0) return null;
            if (title.Length==0) throw new FormatException("请填写任务名称");
            if (!DateTime.TryParseExact(Date.Text.Trim().Replace('/','-'),"yyyy-M-d",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out var date) || date.Year is <1901 or >2199)
                throw new FormatException("请输入有效日期，例如 2027-01-08");
            TimeSpan? at=null;
            if (time.Length>0 || lead>=0)
            {
                if (!DateTime.TryParseExact(time.Replace('：',':'),"H:mm",CultureInfo.InvariantCulture,
                    DateTimeStyles.None,out var parsed)) throw new FormatException("请填写有效时间，例如 09:30");
                at=parsed.TimeOfDay;
            }
            if (prefix.Length>0) title=prefix+" · "+title;
            if (place.Length>0) title+="（"+place+"）";
            return new Todo(date,title) { Time=at, Lead=lead, Ink=Ink ?? common };
        }
    }

    private void BatchEdit(DateTime day)
    {
        if (privateMode) return;
        var window=Sheet(this,"批量添加任务",684,418);
        var frame=Frame(window,window.Title);
        var rows=new List<BatchRow>();
        var list=new StackPanel();
        var scroll=new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        var prefix=new TextBox { Width=125,ToolTip="例如：考试。留空则只显示任务名称。" };
        var lead=ReminderChoice(-1);
        lead.Width=136;
        string? common=null;
        var status=Label("",12,Paint("#FFAB96"));
        frame.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler((_,_)=>status.Text=""));
        var commonColor=new Button { Content="■  整批颜色" };
        commonColor.Click+=(_,_)=>Choose(null);
        var top=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,6,0,16) };
        top.Children.Add(Label("统一前缀  ",13,Muted));
        top.Children.Add(prefix);
        top.Children.Add(Label("      提醒  ",13,Muted));
        top.Children.Add(lead);
        top.Children.Add(commonColor);
        DockPanel.SetDock(top,Dock.Top);
        frame.Children.Add(top);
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
            int[] widths=[0,122,72,128,38,32];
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
        var hint=Label("每行一项。可从表格粘贴下方四列，时间和地点可留空。",12,Muted);
        hint.Margin=new Thickness(0,0,0,12);
        DockPanel.SetDock(hint,Dock.Top);
        frame.Children.Add(hint);
        var header=Line(frame,Label("任务名称"),Label("日期"),Label("时间"),Label("地点"),Label("颜色"));
        header.Margin=new Thickness(0,0,9,6);
        DockPanel.SetDock(header,Dock.Top);
        scroll.Padding=new Thickness(0,0,9,0);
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
            var row=new BatchRow();
            row.Date.Text=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            row.Color.Foreground=Paint(common ?? prefs.Text);
            row.Color.Click+=(_,_)=>Choose(row);
            var remove=new Button { Content="×",Padding=new Thickness(0),ToolTip="移除此行" };
            var line=Line(list,row.Title,row.Date,row.Time,row.Place,row.Color,remove);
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
                if (lines.Any(cols=>cols.Length>4)) { status.Text="最多粘贴四列，请检查表格。";return; }
                int start=rows.IndexOf(row);
                if (rows.Skip(start).Take(lines.Length).Any(r=>r.Title.Text!="" || r.Place.Text!="" || r.Time.Text!=""))
                { status.Text="请从空白行粘贴，避免覆盖已有内容。";return; }
                status.Text="";
                foreach (var cols in lines)
                {
                    var target=start<rows.Count ? rows[start] : AddRow();
                    TextBox[] inputs=[target.Title,target.Date,target.Time,target.Place];
                    for (int i=0;i<cols.Length;i++) inputs[i].Text=cols[i].Trim();
                    start++;
                }
            });
            return row;
        }
        void Save()
        {
            var items=new List<Todo>();
            var seen=agenda.Tasks.Select(t=>(t.Date,t.Time,t.Title)).ToHashSet();
            foreach (var row in rows)
            {
                try
                {
                    var task=row.Read(prefix.Text.Trim(),common,Leads[lead.SelectedIndex]);
                    if (task==null) continue;
                    if (!seen.Add((task.Date,task.Time,task.Title))) throw new FormatException("相同日期和时间已有此任务");
                    items.Add(task);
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
            Navigate(items[0].Date);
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
