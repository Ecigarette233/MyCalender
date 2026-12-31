using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private readonly Dictionary<DateTime,Border> cells = [];
    private readonly SolidColorBrush?[] inks = new SolidColorBrush?[Palette.Length];
    private readonly CultureInfo language = CultureInfo.GetCultureInfo("zh-CN");
    private bool privateMode,hideCompleted;
    private SolidColorBrush glass = null!;
    private SolidColorBrush foreground = Brushes.White;
    private DateTime visibleStart,visibleEnd;
    private IEnumerable<Todo> OnDay(DateTime day) => index.OnDay(day);

    private void Render(bool paging=false)
    {
        if(prefs.View<2) monthView=prefs.View;
        else weekView=prefs.View;
        var layout = Dates.Layout(focus, prefs);
        int rows = layout.GetLength(0), columns = layout.GetLength(1);
        visibleStart=layout[0,0];
        visibleEnd=layout[rows-1,columns-1];
        bool full = prefs.View == 1;
        bool teaching=prefs.TeachingWeeks && prefs.Semester!=null;
        bool showWeek = (prefs.WeekNumbers || teaching) && prefs.View != 3;
        int offset = showWeek ? 1 : 0;
        if(!paging)
        {
            glass = new SolidColorBrush((Color)ColorConverter.ConvertFromString(prefs.Background)) { Opacity=Math.Max(.004,prefs.Shade/100.0) };
            inks[0] = foreground = Paint(prefs.Text);
            Bar.Background = glass;
            foreach (var button in ControlsInBar()) button.Foreground = foreground;
            System.Windows.Documents.TextElement.SetFontFamily(Days,new FontFamily(prefs.Font));
            Days.Effect = prefs.Shadow ? new DropShadowEffect { BlurRadius=10,ShadowDepth=2,Opacity=.35 } : null;
        }
        // Only consecutive floating pages share dates with unchanged styling and event targets.
        var previous=paging && prefs.View is 0 or 3 ? new Dictionary<DateTime,Border>(cells) : null;
        // A plain day number is identical across full months. Reuse only empty,
        // ordinary cells; task rows and holiday headers carry date-specific state.
        Border?[]? plain=null;
        if(paging && full && prefs.MonthGap)
        {
            plain=new Border?[32];
            foreach(var pair in cells)
                if(pair.Value.Child is TextBlock && pair.Key!=today && !pair.Value.IsMouseOver)
                    plain[pair.Key.Day]=pair.Value;
        }
        foreach(var cell in cells.Values)
            if(cell.ToolTip is ToolTip {IsOpen:true} open) open.IsOpen=false;
        cells.Clear();
        // The first children are weekday captions. Only the sliding day view shifts them on paging.
        if(previous!=null && prefs.View==0 && Days.ColumnDefinitions.Count==columns+offset)
        {
            // Retain overlapping weeks in the visual tree, moving only their grid rows.
            for(int i=Days.Children.Count-1;i>=columns;i--)
                if(Days.Children[i] is not Border {Tag:DateTime d} || d<visibleStart || d>visibleEnd)
                    Days.Children.RemoveAt(i);
        }
        else if(paging && prefs.View!=3 && Days.ColumnDefinitions.Count==columns+offset)
            Days.Children.RemoveRange(columns,Days.Children.Count-columns);
        else
        {
            Days.Children.Clear();
            Days.ColumnDefinitions.Clear();
            Days.RowDefinitions.Clear();
            hairline = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
            // A fractional header offset can round alternating grid gaps to zero and two pixels.
            GridLength Snapped(double value) => new(Math.Round(value/hairline)*hairline);
            Days.RowDefinitions.Add(new RowDefinition { Height = Snapped(25) });
            var weekWidth=Snapped(showWeek ? (teaching ? 40 : 32) : 0);
            if (showWeek) Days.ColumnDefinitions.Add(new ColumnDefinition { Width=weekWidth });
            Bar.Margin=new Thickness(weekWidth.Value+CellMargin(offset,0).Left,0,0,4);
            for (int c=0;c<columns;c++)
            {
                Days.ColumnDefinitions.Add(new ColumnDefinition());
                var name = layout[0,c].ToString(columns > 7 ? "ddd" : "dddd",language);
                var caption=Caption(name,12,c+offset,0);
                if(layout[0,c].DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) caption.Child.Opacity=.78;
                Add(Days,caption,c+offset);
            }
        }
        UpdateHeader();
        while(Days.RowDefinitions.Count>rows+1) Days.RowDefinitions.RemoveAt(rows+1);
        while(Days.RowDefinitions.Count<rows+1) Days.RowDefinitions.Add(new RowDefinition());
        for (int r=0;r<rows;r++)
        {
            if (showWeek)
            {
                var start=layout[r,0];
                var labels=new StackPanel { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
                if (prefs.WeekNumbers) labels.Children.Add(Label(Dates.WeekNumber(start),12,foreground));
                if (teaching && Dates.TeachingWeek(start,prefs) is int week)
                {
                    var text=Label("教"+week,11,foreground);
                    text.Opacity=prefs.WeekNumbers ? .78 : 1;
                    labels.Children.Add(text);
                }
                foreach(TextBlock line in labels.Children) line.HorizontalAlignment=HorizontalAlignment.Center;
                Add(Days,new Border { Child=labels,Background=glass,Margin=CellMargin(0,r+1),ClipToBounds=true },0,r+1);
            }
            for (int c=0;c<columns;c++)
            {
                var date = layout[r,c];
                if (full && prefs.MonthGap && date.Month != focus.Month)
                {
                    if (date.Day == 1 && date.Year <= 2199)
                    {
                        var next = UI.Button(date.ToString("MMMM",language),()=>Navigate(date),"下个月");
                        next.Background = glass;
                        next.Foreground = foreground;
                        next.FontSize = 12;
                        next.Padding = new Thickness(0,2,0,2);
                        next.Margin = CellMargin(c+offset,r+1);
                        next.VerticalAlignment = VerticalAlignment.Bottom;
                        Add(Days,next,c+offset,r+1);
                    }
                    continue;
                }
                if(previous!=null && previous.TryGetValue(date,out var existing))
                {
                    existing.Margin=CellMargin(c+offset,r+1);
                    cells.Add(date,existing);
                    if(existing.Parent==Days) Grid.SetRow(existing,r+1);
                    else Add(Days,existing,c+offset,r+1);
                    continue;
                }
                if(plain?[date.Day] is Border reused && date!=today &&
                    (!prefs.Holidays || holidays.Get(date)==null) && (privateMode || agenda.Tasks.Count==0 || !OnDay(date).Any()))
                {
                    reused.Tag=date;
                    reused.Margin=CellMargin(c+offset,r+1);
                    reused.Background=CellBackground(date);
                    cells.Add(date,reused);
                    Add(Days,reused,c+offset,r+1);
                    continue;
                }
                var cell = NewCell(date,c+offset,r+1);
                cells.Add(date,cell);
                Add(Days,cell,c+offset,r+1);
                Fill(cell,date);
            }
        }
        if (prefs.Online && !refreshQueued)
        {
            refreshQueued=true;
            Dispatcher.InvokeAsync(()=>{refreshQueued=false; RefreshHolidays();},System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void UpdateHeader()
    {
        double available=ActualWidth-Bar.Margin.Left;
        bool compact=available<590;
        bool full=prefs.View==1;
        Heading.FontSize=compact ? 12 : 14;
        Heading.Width=compact ? 92 : 182;
        if(prefs.View==0)
        {
            string endFormat=visibleStart.Year==visibleEnd.Year ? "MM.dd" : "yyyy.MM.dd";
            string range=visibleStart.ToString("yyyy.MM.dd",language)+" – "+visibleEnd.ToString(endFormat,language);
            var middle=visibleStart.AddDays((visibleEnd-visibleStart).Days/2);
            Heading.Content=focus==today && today>=visibleStart && today<=visibleEnd
                ? today.ToString(compact ? "M月d日 ddd" : "M月d日  dddd",language)
                : middle.ToString("yyyy年M月",language);
            Heading.ToolTip=range+" · 单击选择日期 · 双击回到今天";
        }
        else
        {
            Heading.Content=full && (focus.Year!=today.Year || focus.Month!=today.Month)
                ? focus.ToString("yyyy年M月",language) : focus.ToString(compact ? "M月d日 ddd" : "yyyy年M月d日  dddd",language);
            Heading.ToolTip="单击选择日期 · 双击回到今天";
        }
        PrevPage.ToolTip=prefs.View switch { 1=>"上个月  Page Up",3=>"前一天  Page Up",_=>"上一周  Page Up" };
        NextPage.ToolTip=prefs.View switch { 1=>"下个月  Page Down",3=>"后一天  Page Down",_=>"下一周  Page Down" };
        foreach(Button mode in LeftTools.Children)
        {
            bool active=(mode==MonthMode)==(prefs.View<2);
            mode.Opacity=active ? 1 : .65;
            mode.FontSize=compact ? 12 : 13;
            mode.Padding=new Thickness(compact ? 4 : 8,5,compact ? 4 : 8,5);
            mode.FontWeight=active ? FontWeights.SemiBold : FontWeights.Normal;
            mode.BorderThickness=new Thickness(0,0,0,active ? 1 : 0);
        }
        double room=(available-Heading.Width)/2-RightTools.Margin.Right-PrevPage.Margin.Left;
        double toolWidth=Clamp(Math.Floor(room/hairline/RightTools.Children.Count)*hairline,20,compact ? 24 : 32);
        foreach(Button tool in RightTools.Children)
        {
            tool.Width=toolWidth;
            tool.Height=30;
            tool.Padding=new Thickness(0);
            tool.HorizontalContentAlignment=HorizontalAlignment.Center;
        }
    }

    private bool refreshQueued;
    private void RefreshHolidays()
    {
        if (!closing && prefs.Online && (prefs.Holidays || index.UsesWorkdays))
            foreach (int year in cells.Keys.Select(d=>d.Year).Distinct()) _ = holidays.Refresh(year);
    }

    private Brush CellBackground(DateTime date) =>
        agenda.Tints.TryGetValue(date,out var tint) ? Paint(tint,.65) : glass;

    private IEnumerable<Button> ControlsInBar() =>
        LeftTools.Children.OfType<Button>().Append(Heading).Concat(RightTools.Children.OfType<Button>());

    private double hairline=1;
    private Thickness CellMargin(int column, int row) =>
        new(column == 0 ? 0 : prefs.Gap*hairline, row == 0 ? 0 : row == 1 ? 4 : prefs.Gap*hairline, 0, 0);

    private Border Caption(string text, double size, int column, int row)
    {
        var title = Label(text,size,foreground);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Background=glass, Child=title, Margin=CellMargin(column,row) };
    }

    private Border NewCell(DateTime date, int column, int row)
    {
        bool current = date == today;
        var cell = new Border
        {
            Tag=date, Background = CellBackground(date),
            Margin = CellMargin(column,row),
            ClipToBounds = true, AllowDrop = true
        };
        cell.MouseLeftButtonDown += (_,e) =>
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            Edit((DateTime)cell.Tag,cell);
        };
        cell.MouseRightButtonUp += (_,e) => { e.Handled = true; DayMenu((DateTime)cell.Tag,cell); };
        // Keep the outline inside the cell without reserving a transparent border on normal days.
        void Outline(Brush? color)
        {
            double edge = color == null ? 0 : (current ? prefs.TodayBorder : 1)*hairline;
            cell.BorderThickness = new Thickness(edge);
            cell.Padding = new Thickness(Math.Max(0,4-edge),Math.Max(0,2-edge),Math.Max(0,4-edge),Math.Max(0,3-edge));
            cell.BorderBrush = color;
        }
        var normal = current ? Paint(prefs.Highlight) : null;
        Outline(normal);
        cell.DragOver += (_,e) =>
        {
            if (dragged == null) return;
            Outline(Accent);
            e.Effects = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey) ? DragDropEffects.Copy : DragDropEffects.Move;
            e.Handled = true;
        };
        cell.DragLeave += (_,_) => Outline(normal);
        cell.PreviewDrop += (_,_) => Outline(normal);
        cell.Drop += (_,e) =>
        {
            if (dragged != null) Move(dragged,dragDate,(DateTime)cell.Tag,null,e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
            e.Handled = true;
        };
        return cell;
    }

    private void Fill(Border cell, DateTime day)
    {
        if(cell.ToolTip is ToolTip old) old.IsOpen=false;
        cell.ToolTip=null;
        var label = Label(day.Day.ToString(),prefs.DaySize,foreground);
        if (prefs.View == 1 && day.Month != focus.Month) label.Opacity = .55;
        if (day==today) label.FontWeight=FontWeights.Bold;
        FrameworkElement header=label;
        var holiday=prefs.Holidays ? holidays.Get(day) : null;
        bool monthStart=day.Day==1 && prefs.View!=1;
        if (holiday!=null || monthStart)
        {
            var top = new DockPanel { LastChildFill=false,HorizontalAlignment=HorizontalAlignment.Left };
            top.Children.Add(label);
            header=top;
            string? caption=monthStart ? day.ToString("M月",language) : null;
            bool festival=false;
            if(holiday!=null)
            {
                var tag=new Border {
                    Background=Paint(holiday.IsOffDay ? "#169857":"#C5623D"), Padding=new Thickness(3,0,3,1),
                    Margin=new Thickness(5,0,0,0), VerticalAlignment=VerticalAlignment.Center,
                    Child=Label(holiday.IsOffDay ? "休" : "班",11), ToolTip=holiday.Name+(holiday.IsOffDay ? "放假" : "调休上班")
                };
                DockPanel.SetDock(tag,Dock.Right);
                top.Children.Add(tag);
                var previous=holidays.Get(day.AddDays(-1));
                festival=holiday.IsOffDay && (previous?.IsOffDay!=true || previous.Name!=holiday.Name);
                if(festival) caption=holiday.Name;
            }
            if(caption!=null)
            {
                var name=Label(caption,Math.Min(festival ? 13 : 11,prefs.DaySize),festival ? Brushes.Gold : foreground);
                if(!festival) name.Opacity=.74;
                name.Margin = new Thickness(6,0,0,0);
                name.MaxWidth=70;
                top.Children.Add(name);
            }
        }
        header.VerticalAlignment=VerticalAlignment.Top;
        cell.Child=header;
        if (privateMode || agenda.Tasks.Count==0) return;
        var tasks = OnDay(day).Where(t=>(prefs.ShowDone && !hideCompleted) || !t.Finished(day));
        if (prefs.Sink) tasks = tasks.OrderBy(t=>t.Finished(day));
        StackPanel? list=null;
        foreach (var task in tasks)
        {
            list ??= new StackPanel();
            list.Children.Add(Row(task,day,list.Children.Count+1,cell));
        }
        if (list==null) return;
        var preview=new ToolTip {Content=" ",MaxWidth=380,Padding=new Thickness(12,8,12,8),
            Background=Paint("#F9FBFC"),Foreground=Paint("#20323D"),BorderBrush=Paint("#CFDADF")};
        preview.Opened+=(_,_)=>{
            if(privateMode) { preview.IsOpen=false; return; }
            if(preview.Content is string) preview.Content=DayPreview(list);
        };
        cell.ToolTip=preview;
        ToolTipService.SetShowDuration(cell,30000);
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        cell.Child=body;
        header.Margin=new Thickness(0,0,0,2);
        Add(body,header,0);
        // A focusable ScrollViewer consumes clicks in the space below the last task.
        var scroll=new ScrollViewer { Content=list, Focusable=false, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Hidden };
        scroll.PreviewMouseWheel+=(_,e)=>{if(scroll.ScrollableHeight<=0) PageWheel(scroll,e);};
        Add(body,scroll,0,1);
    }

    private static TextBlock DayPreview(StackPanel list)
    {
        var lines=list.Children.Cast<DockPanel>().Select(row=>((TextBlock)row.Children[row.Children.Count-1]).Text);
        return new TextBlock {Text=string.Join("\n",lines),TextWrapping=TextWrapping.Wrap,FontSize=13,LineHeight=21};
    }

    private string Prefix(int index) => prefs.Bullet switch { 1 => index+". ", 2 => "•  ", _ => "" };

    private DockPanel Row(Todo task, DateTime day, int index, Border cell)
    {
        bool done = task.Finished(day);
        var row = new DockPanel { Opacity=done && prefs.Fade ? .56 : 1,
            Margin = new Thickness(0,0,0,prefs.Spacing), Background=Brushes.Transparent };
        if (prefs.CellCheck)
        {
            var check = new CheckBox { IsChecked=done, VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(0,4,0,0) };
            check.Click += (_,_) => Replace(task,task.Toggle(day));
            row.Children.Add(check);
        }
        string time = task.Time is TimeSpan at ? at.ToString(@"hh\:mm") + " " : "";
        var text = Label(Prefix(index)+(done && prefs.DoneMark ? "✓ " : "")+time+task.Title,
            prefs.Size,task.Ink == null ? (inks[task.Color] ??= Paint(Palette[task.Color])) : Paint(task.Ink));
        text.TextWrapping = prefs.OneLine ? TextWrapping.NoWrap : TextWrapping.Wrap;
        text.FontWeight = task.Bold ? FontWeights.Bold : FontWeights.Normal;
        if (done && prefs.Strike) text.TextDecorations = TextDecorations.Strikethrough;
        row.Children.Add(text);
        row.MouseRightButtonUp += (_,e) => { e.Handled = true; TaskMenu(task,day,cell); };
        Point? origin = null;
        row.MouseLeftButtonDown += (_,e) =>
        {
            if (e.ClickCount == 2) { e.Handled = true; Edit(day,cell,task.Id); }
            else if(e.LeftButton==MouseButtonState.Pressed && row.CaptureMouse()) origin=e.GetPosition(row);
        };
        row.LostMouseCapture+=(_,_)=>origin=null;
        row.MouseLeftButtonUp+=(_,_)=>{ if(row.IsMouseCaptured) row.ReleaseMouseCapture(); };
        row.MouseMove += (_,e) =>
        {
            if(origin is not Point start || e.LeftButton!=MouseButtonState.Pressed) return;
            var delta=e.GetPosition(row)-start;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance) return;
            origin=null;
            row.ReleaseMouseCapture();
            dragged = task;
            dragDate = day;
            try { DragDrop.DoDragDrop(row,new DataObject("MyCalender.Task",task.Id.ToString()),DragDropEffects.Move | DragDropEffects.Copy); }
            finally { dragged = null; }
        };
        row.Drop += (_,e) =>
        {
            if (dragged == null) return;
            e.Handled = true;
            Move(dragged,dragDate,day,task,e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
        };
        return row;
    }
}
