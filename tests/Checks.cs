using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MyCalender;

internal static class Checks
{
    private sealed class TestApp : App
    {
        // Load the real resources without starting a second window or taking the app mutex.
        protected override void OnStartup(StartupEventArgs e) { }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if(args is ["--mcp"]) return McpPipe.Relay();
        try
        {
            var root=Path.Combine(AppContext.BaseDirectory,"checks",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var location=Path.Combine(AppContext.BaseDirectory,"data.path");
            File.WriteAllText(location,root);
            if(Storage.Folder!=root) throw new InvalidOperationException("Test directory was not isolated");
            if (args.Length==0 || args[0]=="--benchmark") Run(root,args.Length>0);
            else if (args[0]=="--check-updates")
            {
                var latest=Updates.Latest().GetAwaiter().GetResult() ?? throw new IOException("GitHub release unavailable");
                Console.WriteLine("GitHub latest stable release: "+Updates.Tag(latest));
                if(args.ElementAtOrDefault(1)=="--verify-download")
                    Console.WriteLine("Verified release bytes: "+Updates.Download(latest).GetAwaiter().GetResult().Length);
            }
            else InstallerCheck.Run(root,args[0],args.ElementAtOrDefault(1),args.ElementAtOrDefault(2)=="--check-tunnel-package");
            // Only the isolated, randomly named test workspace belongs to this run.
            File.Delete(location);
            Directory.Delete(root,true);
            return 0;
        }
        catch (Exception error)
        {
            var cause=error.GetBaseException();
            Console.Error.WriteLine(cause.GetType().Name);
            Console.Error.WriteLine(cause.Message);
            Console.Error.WriteLine(cause.StackTrace);
            return 1;
        }
    }

    static void Run(string root,bool benchmark)
    {
        var app=new TestApp();
        app.InitializeComponent();
        Storage.Save(Storage.Options,new Settings {Online=false,CheckUpdates=false});
        var window=App.CreateMainWindow();
        if(benchmark)
        {
            window.ContentRendered+=(_,_)=>{
                using var process=System.Diagnostics.Process.GetCurrentProcess();
                var elapsed=DateTime.Now-process.StartTime;
                Console.WriteLine("First render (ms): "+(int)elapsed.TotalMilliseconds);
                window.MeasureNavigation();
                window.Dispatcher.InvokeAsync(()=>{
                    using var sample=System.Diagnostics.Process.GetCurrentProcess();
                    Console.WriteLine("Private bytes (MiB): "+sample.PrivateMemorySize64/1048576d);
                    Console.WriteLine("Working set (MiB): "+sample.WorkingSet64/1048576d);
                    app.Shutdown();
                },DispatcherPriority.ApplicationIdle);
            };
            app.Run(window);
            return;
        }
        window.Show();
        window.Verify();
        window.Close();
    }
}

public partial class MainWindow
{
    internal void MeasureNavigation()
    {
        Measure("Full");
        prefs.View=0;
        Render();
        Measure("Floating");
        void Measure(string mode)
        {
            Step(1);
            UpdateLayout();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<40;i++) { Step(i%2==0 ? -1 : 1); UpdateLayout(); }
            Console.WriteLine(mode+" page layout (ms): "+timer.Elapsed.TotalMilliseconds/40);
        }
    }

    private static void Check(bool ok,string test)
    {
        if (!ok) throw new Exception(test);
        Console.WriteLine(test+" OK");
    }

    private static IEnumerable<T> Controls<T>(DependencyObject element) where T:DependencyObject
    {
        if(element is T target) yield return target;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
            foreach(var item in Controls<T>(VisualTreeHelper.GetChild(element,i))) yield return item;
    }

    private static void Click(Window dialog,string label)
    {
        dialog.UpdateLayout();
        var button=Controls<Button>(dialog).First(b=>b.Content?.ToString()==label ||
            System.Windows.Automation.AutomationProperties.GetName(b)==label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void CheckWidgetMenu(ContextMenu menu,string name,bool linked=false)
    {
        var actions=menu.Items.OfType<MenuItem>().ToArray();
        var captions=actions.Select(m=>m.Header as string).ToArray();
        Check(captions[^5] is "置顶" or "取消置顶" &&
              captions[^4] is "解锁位置和大小" or "锁定位置和大小" &&
              captions[^3]=="恢复默认尺寸" && actions[^3].IsEnabled==(captions[^4]=="锁定位置和大小") &&
              captions[^2]=="隐藏"+name && captions[^1]==(linked ? "取消倒数日" : "删除"+name) &&
              actions.All(m=>m.Icon!=null),"consistent menu "+name+(linked ? " linked" : ""));
    }

    private static void DoubleClick(UIElement target)
    {
        var e=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
            { RoutedEvent=Mouse.PreviewMouseDownEvent };
        typeof(MouseButtonEventArgs).GetProperty(nameof(e.ClickCount))!.SetValue(e,2);
        target.RaiseEvent(e);
        if (!e.Handled)
        {
            e.RoutedEvent=Mouse.MouseDownEvent;
            target.RaiseEvent(e);
        }
    }

    private void CheckCellEditing(DateTime day)
    {
        UpdateLayout();
        var cell=cells[day];
        var area=Controls<ScrollViewer>(cell).Single();
        area.MaxHeight=12;
        UpdateLayout();
        Check(area.ScrollableHeight>0 && area.ComputedVerticalScrollBarVisibility==Visibility.Collapsed,
            "overflowing calendar cell hides the scrollbar");
        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120) { RoutedEvent=Mouse.PreviewMouseWheelEvent };
        area.RaiseEvent(wheel);
        wheel.RoutedEvent=Mouse.MouseWheelEvent;
        area.RaiseEvent(wheel);
        UpdateLayout();
        Check(area.VerticalOffset>0 && cells[day]==cell,"wheel still scrolls overflowing tasks within the cell");
        area.ClearValue(MaxHeightProperty);
        UpdateLayout();
        var point=area.TranslatePoint(new Point(area.ActualWidth/2,area.ActualHeight-5),cell);
        var target=(UIElement)cell.InputHitTest(point);
        var edit=Dispatcher.InvokeAsync(()=>{
            var editor=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                var fields=Controls<TextBox>(editor).ToArray();
                Check(fields.Length==2 && fields[1].Text=="选课","double click blank space loads tasks ["+editor.Title+" / "+string.Join("|",fields.Select(f=>f.Text))+"]");
                fields[1].Text="选课确认";
                Click(editor,"保存");
            }
            finally { if(editor.IsVisible) editor.Close(); }
        },DispatcherPriority.ApplicationIdle);
        DoubleClick(target);
        Check(edit.Task.IsCompleted,"double click blank space in populated cell opens editor");
        edit.Task.GetAwaiter().GetResult();
        Check(Storage.Parse<Agenda>(Storage.Items).Tasks[1].Title=="选课确认","blank area edit saved");
        Undo();
        UpdateLayout();
        var task=Controls<TextBlock>(cell).Single(t=>t.Text.Contains("整理笔记"));
        var original=File.ReadAllText(Storage.Items);
        var cancel=Dispatcher.InvokeAsync(()=>{
            var editor=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                var first=Controls<TextBox>(editor).First();
                Check(first.IsKeyboardFocused,"double click text focuses the matching task");
                first.Text="未保存";
                var closeTime=Dispatcher.InvokeAsync(()=>{
                    var dialog=editor.OwnedWindows.Cast<Window>().Single();
                    dialog.Close();
                },DispatcherPriority.ApplicationIdle);
                Click(editor,"时间");
                closeTime.Task.GetAwaiter().GetResult();
                Check(editor.IsVisible && first.Text=="未保存","schedule dialog preserves draft");
                for(int i=0;i<10;i++) Click(editor,"新增一行");
                Snapshot(editor,"editor-long");
                var list=Controls<ScrollViewer>(editor).First();
                Check(list.ScrollableHeight>0,
                    "long task list scrolls without moving the toolbar out of reach");
            }
            finally { if(editor.IsVisible) editor.Close(); }
        },DispatcherPriority.ApplicationIdle);
        DoubleClick(task);
        Check(cancel.Task.IsCompleted,"double click task opens editor");
        cancel.Task.GetAwaiter().GetResult();
        Check(File.ReadAllText(Storage.Items)==original,"cancel preserves saved tasks");
    }

    private static void Snapshot(FrameworkElement window,string name)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var bmp=new RenderTargetBitmap((int)Math.Round(window.ActualWidth*dpi.DpiScaleX),
            (int)Math.Round(window.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        var background=new DrawingVisual();
        using(var context=background.RenderOpen())
            context.DrawRectangle(new LinearGradientBrush(Color.FromRgb(149,176,190), Color.FromRgb(48,85,113),45),
                null,new Rect(0,0,window.ActualWidth,window.ActualHeight));
        bmp.Render(background);
        if(window is Grid { Name:"Bar" })
        {
            var header=new DrawingVisual();
            using(var context=header.RenderOpen())
                context.DrawRectangle(new VisualBrush(window),null,new Rect(window.RenderSize));
            bmp.Render(header);
        }
        else bmp.Render(window);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var file=File.Create(Path.Combine(AppContext.BaseDirectory,name+".png"));
        png.Save(file);
    }

    private void CheckGrid()
    {
        UpdateLayout();
        var slots = Days.Children.OfType<Border>().ToDictionary(b => (Grid.GetColumn(b),Grid.GetRow(b)));
        Check(!slots.ContainsKey((0,0)) && slots.ContainsKey((0,1)) &&
            Math.Abs(Bar.TranslatePoint(new Point(),Surface).X-slots[(1,0)].TranslatePoint(new Point(),Surface).X)<.01,
            "week column starts below the empty corner and toolbar aligns with first weekday");
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var pair in slots)
        {
            var (col,row)=pair.Key;
            var slot=pair.Value;
            var origin=slot.TranslatePoint(new Point(),Days);
            if (row>1 && slots.TryGetValue((col,row-1),out var above) &&
                Math.Abs((origin.Y-above.TranslatePoint(new Point(),Days).Y-above.ActualHeight)*scale-prefs.Gap)>.01)
                throw new Exception("Uneven row gap");
            if (slots.TryGetValue((col-1,row),out var left) &&
                Math.Abs((origin.X-left.TranslatePoint(new Point(),Days).X-left.ActualWidth)*scale-prefs.Gap)>.01)
                throw new Exception("Uneven column gap");
        }
        foreach (var cell in cells.Values)
        {
            var heading = slots[(Grid.GetColumn(cell),0)];
            var week = slots[(0,Grid.GetRow(cell))];
            var corner = cell.TranslatePoint(new Point(),Days);
            if (corner.X != heading.TranslatePoint(new Point(),Days).X || cell.ActualWidth != heading.ActualWidth ||
                corner.Y != week.TranslatePoint(new Point(),Days).Y || cell.ActualHeight != week.ActualHeight)
                throw new Exception("Header and day bounds differ");
            if (cell.BorderBrush == null && cell.BorderThickness != new Thickness(0))
                throw new Exception("Invisible border shrinks the date background");
        }
        Console.WriteLine($"Grid aligned at {ActualWidth} x {ActualHeight}, scale {VisualTreeHelper.GetDpi(this).DpiScaleX:P0}");
    }

    internal void Verify()
    {
        Check(!prefs.Online && !prefs.CheckUpdates && agenda.Tasks.Count==0,"startup settings and empty agenda");
        Check(!ShowActivated,"calendar opens without taking focus");
        CheckDisplays();
        CheckDesktopLayer();
        Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        Check(tray?.Text=="MyCalender","tray tooltip");
        CheckAi();
        CheckMaintenance();
        const string stable="""{"tag_name":"v1.10","draft":false,"prerelease":false}""";
        Check(Updates.Tag(new Version(1,1,0))=="v1.1" && Updates.Tag(new Version(1,1,1))=="v1.1.1" &&
              Updates.StableVersion(stable)>new Version(1,9,9) &&
              Updates.StableVersion(stable.Replace("1.10","1.1"))==new Version(1,1,0) &&
              Updates.StableVersion(stable.Replace("1.10","1.0.1"))==new Version(1,0,1) &&
              Updates.StableVersion(stable.Replace("false","true"))==null &&
              Updates.StableVersion(stable.Replace("1.10","1.1-beta"))==null,"stable version comparison");
        var hotfix=Updates.StableVersion(stable.Replace("1.10","1.2.3.1"));
        Check(hotfix!=null && Updates.Tag(hotfix)=="v1.2.3.1" && hotfix>new Version(1,2,3,0) &&
              hotfix<Updates.StableVersion(stable.Replace("1.10","1.2.4")) &&
              Updates.StableVersion(stable.Replace("1.10","1.2.3.0"))==null &&
              Updates.StableVersion(stable.Replace("1.10","1.2.3.1.2"))==null,"hotfix version and download tag");
        Width = 1092;
        Height = 743.3333333333334;
        Navigate(today);
        CheckGrid();
        Check(Math.Abs(cells[today].BorderThickness.Left/hairline-2)<.01,"two pixel today outline");
        prefs.Semester=new DateTime(2026,8,31);
        var termDay=new DateTime(2026,12,21);
        Navigate(termDay);
        CheckGrid();
        Check(Dates.WeekNumber(termDay)=="52" && Dates.TeachingWeek(termDay,prefs)==17 &&
            Controls<TextBlock>(Days).Any(t=>t.Text=="教17"),"natural and academic weeks");
        Snapshot(this,"weeks");
        prefs.SemesterEnd=new DateTime(2027,1,6);
        var lastWeek=new DateTime(2027,1,4);
        Check(Dates.TeachingWeek(lastWeek,prefs)==19 && Dates.TeachingWeek(lastWeek.AddDays(7),prefs)==null &&
            Dates.TeachingWeek(new DateTime(2026,8,24),prefs)==null,"inclusive cross-year teaching week cutoff");
        var termFile=Path.Combine(Storage.Folder,"term.json");
        Storage.Save(termFile,prefs);
        Check(Storage.Parse<Settings>(termFile).SemesterEnd==prefs.SemesterEnd,"semester end persistence");
        Navigate(lastWeek);
        Check(Controls<TextBlock>(Days).Any(t=>t.Text=="教19") && !Controls<TextBlock>(Days).Any(t=>t.Text=="教20"),"month cutoff");
        Click(this,"周视图");
        Navigate(lastWeek.AddDays(7));
        Check(!Controls<TextBlock>(Days).Any(t=>t.Text.StartsWith("教")) &&
            Controls<TextBlock>(Days).Any(t=>t.Text==Dates.WeekNumber(lastWeek.AddDays(7))),"week cutoff retains natural week");
        Click(this,"月视图");
        Width=MinWidth;
        prefs.Gap=10;
        Navigate(termDay);
        UpdateLayout();
        Check(!Controls<TextBlock>(Days).Any(t=>t.Text=="周次") &&
            Heading.TranslatePoint(new Point(Heading.ActualWidth,0),Bar).X<=RightTools.TranslatePoint(new Point(),Bar).X &&
            MenuButton.TranslatePoint(new Point(MenuButton.ActualWidth,0),Bar).X<=Bar.ActualWidth,
            "narrow toolbar keeps all tools with teaching weeks and maximum gap");
        prefs.Gap=1;
        prefs.SemesterEnd=null;
        prefs.Semester=null;
        prefs.WeekNumbers=false;
        Navigate(today);
        UpdateLayout();
        Check(Bar.Margin.Left==0 && Bar.ActualWidth==Days.ActualWidth,"hidden week column leaves no notch");
        prefs.WeekNumbers=true;
        Width=1092;
        Navigate(today);
        Snapshot(this,"aligned");
        Snapshot(Bar,"navigation");
        foreach(double windowWidth in new[]{MinWidth,589,590,662,900})
        {
            Width=windowWidth;
            UpdateLayout();
            double Edge(FrameworkElement item,double x)=>
                Math.Round(item.TranslatePoint(new Point(x,0),Bar).X/hairline)*hairline;
            double LeftEdge(FrameworkElement item)=>Edge(item,0);
            double RightEdge(FrameworkElement item)=>Edge(item,item.ActualWidth);
            var tools=RightTools.Children.Cast<Button>().ToArray();
            Check(Math.Abs(LeftEdge(Heading)+Heading.ActualWidth/2-Bar.ActualWidth/2)<1 &&
                RightEdge(WeekMode)<=LeftEdge(Heading) && RightEdge(Heading)<=LeftEdge(tools[0]) &&
                tools[^3]==PrevPage && tools[^2]==NextPage && tools[^1]==MenuButton &&
                RightEdge(tools[^4])+7<=LeftEdge(PrevPage) && RightEdge(PrevPage)<=LeftEdge(NextPage) &&
                RightEdge(NextPage)<=LeftEdge(MenuButton) && RightEdge(MenuButton)<=Bar.ActualWidth,
                $"centered title and right navigation at {windowWidth}");
        }
        Width=MinWidth;
        Navigate(new DateTime(2026,12,18));
        CheckGrid();
        Snapshot(Bar,"navigation-compact");
        Snapshot(this,"hotfix-toolbar");
        var arrow=NextPage.TranslatePoint(new Point(),Bar);
        NextPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        Check(focus==new DateTime(2027,1,18) && NextPage.TranslatePoint(new Point(),Bar)==arrow,
            "month navigation stays fixed");
        Check(cells.All(pair=>Equals(pair.Value.Tag,pair.Key)),"reused cells target their new dates");
        PrevPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(focus==new DateTime(2026,12,18),"previous page returns to original month");
        UpdateLayout();
        Click(this,new DateTime(2027,1,1).ToString("MMMM",language));
        Check(focus==new DateTime(2027,1,1),"year boundary link");
        var day=new DateTime(2027,1,1);
        // Start inside the work area so cancel tests restoration, not off-screen recovery.
        var area=UI.WorkArea(this);
        Width=Math.Min(1120,area.Width);
        Height=Math.Min(680,area.Height);
        Left=area.Left+(area.Width-Width)/2;
        Top=area.Top+(area.Height-Height)/2;
        Navigate(day);
        UpdateLayout();
        Check(Enumerable.Range(0,3).All(i=>holidays.Get(day.AddDays(i))?.IsOffDay==true),"January holiday");
        Check(!holidays.IsWorkday(day) && holidays.IsWorkday(new DateTime(2026,1,4)),"adjusted workday");
        Check(Controls<TextBlock>(cells[day]).Any(t=>t.Text=="休"),"holiday label");
        void CheckHolidayRow(DateTime date,string marker)
        {
            UpdateLayout();
            var cell=cells[date];
            var labels=Controls<TextBlock>(cell).ToArray();
            double Center(TextBlock t)=>t.TranslatePoint(new Point(0,t.ActualHeight/2),cell).Y;
            Check(labels.Any(t=>t.Text==marker && t.ActualWidth>0) &&
                labels.All(t=>Center(t)<26 && Math.Abs(Center(t)-Center(labels[0]))<2),
                $"holiday stays beside the date {date:yyyy-MM-dd} view {prefs.View}");
        }
        CheckHolidayRow(day,"休");
        CheckHolidayRow(day.AddDays(1),"休");
        prefs.View=0;
        Navigate(day);
        CheckHolidayRow(day,"休");
        var newYear=Controls<TextBlock>(cells[day]).Select(t=>t.Text).ToArray();
        Check(newYear.Contains("1") && newYear.Contains("元旦") && !newYear.Contains("1月"),
            "New Year keeps a plain day and festival name");
        Navigate(new DateTime(2027,3,1));
        Check(Controls<TextBlock>(cells[focus]).Any(t=>t.Text=="3月"),"subtle month cue on ordinary first day");
        prefs.View=2;
        Navigate(new DateTime(2026,1,4));
        CheckHolidayRow(new DateTime(2026,1,4),"班");
        prefs.View=1;
        Navigate(day);
        UpdateLayout();
        var originalRect=Pixels(this);
        var originalSize=RenderSize;
        double width=cells[day].ActualWidth;
        Check(ResizeMode==ResizeMode.NoResize,"calendar locked on startup");
        AdjustBounds();
        Check(ResizeMode==ResizeMode.CanResize,"resize only in adjustment mode");
        Width=Math.Max(MinWidth,originalSize.Width*0.75);
        Height=Math.Max(MinHeight,originalSize.Height*0.75);
        CheckGrid();
        Check(cells[day].ActualWidth<width && ActualHeight<originalSize.Height,"resizing");
        CancelBounds(this,new RoutedEventArgs());
        Check(ResizeMode==ResizeMode.NoResize,"cancel locks calendar");
        Check(Pixels(this)==originalRect,"cancel restores the original on-screen bounds");
        AdjustBounds();
        AcceptBounds(this,new RoutedEventArgs());
        Check(ResizeMode==ResizeMode.NoResize,"confirm locks calendar");
        var anchor=focus;
        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120) { RoutedEvent=Mouse.MouseWheelEvent };
        Days.RaiseEvent(wheel);
        Check(wheel.Handled && focus!=anchor,"wheel advances the calendar");
        DoubleClick(Heading);
        Check(focus==Dates.Today && headingDelay?.IsEnabled!=true,"double-click title returns to today");
        Navigate(anchor);
        var toggle=MainMenu(MenuButton,new RoutedEventArgs()).Items.OfType<MenuItem>()
            .Single(m=>m.Header as string=="暂时隐藏已完成任务");
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(hideCompleted && prefs.ShowDone,"temporary filter preserves preferences");
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        CheckGrid();
        Check(Math.Abs(ActualWidth-originalSize.Width)<2 && Math.Abs(ActualHeight-originalSize.Height)<2,
            $"restore size (expected {originalSize}, actual {RenderSize})");
        var editCheck=Dispatcher.InvokeAsync(()=>
        {
            var editor=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            var input=Controls<TextBox>(editor).First();
            input.Focus();
            Snapshot(editor,"editor-empty");
            input.Text="整理笔记";
            Click(editor,"粗体");
            Click(editor,"完成");
            var boldTool=Controls<Button>(editor).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="粗体");
            Check(boldTool.ActualWidth>=36 && boldTool.ActualHeight>=28 &&
                boldTool.Content is System.Windows.Shapes.Path { ActualHeight:14 },"fine editor icon with full hit area");
            bool showsBold=boldTool.Foreground==UI.Accent;
            Click(editor,"新增一行");
            editor.UpdateLayout();
            var next=Controls<TextBox>(editor).Last();
            next.Text="示例课程（教学楼 A101）";
            Snapshot(editor,"editor");
            next.Text="整理本周的课程笔记和实验报告，核对所有课程的考试时间与地点";
            Snapshot(editor,"editor-wrap");
            bool wrapped=next.LineCount>1 && next.ActualHeight>input.ActualHeight;
            next.Text="选课";
            bool resetsBold=boldTool.Foreground==UI.Muted;
            Click(editor,"保存");
            Check(showsBold && resetsBold && wrapped,"editor toolbar follows active row and long tasks wrap");
        },DispatcherPriority.ApplicationIdle);
        var initial=cells.ToDictionary(p=>p.Key,p=>p.Value.Child);
        DoubleClick(cells[day]);
        Check(editCheck.Task.IsCompleted,"editor action ran");
        editCheck.Task.GetAwaiter().GetResult();
        Check(agenda.Tasks.Count==2 && agenda.Tasks[0].Bold && agenda.Tasks[0].Done,"editor");
        var preview=(ToolTip)cells[day].ToolTip;
        preview.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.ToolTip.OpenedEvent));
        Check(preview.Content is TextBlock summary && agenda.Tasks.All(t=>summary.Text.Contains(t.Title)) &&
            Controls<TextBlock>(cells[day]).All(t=>t.ToolTip==null),"one day preview covers all visible tasks");
        hideCompleted=true;
        Fill(cells[day],day);
        var pending=(ToolTip)cells[day].ToolTip;
        pending.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.ToolTip.OpenedEvent));
        Check(!((TextBlock)pending.Content).Text.Contains(agenda.Tasks[0].Title),"preview honors completed filter");
        hideCompleted=false;
        privateMode=true;
        Fill(cells[day],day);
        Check(cells[day].ToolTip==null,"private calendar clears preview");
        privateMode=false;
        Fill(cells[day],day);
        Check(cells.Count(p=>p.Value.Child!=initial[p.Key])==1,"single day refresh");
        Check(Storage.Parse<Agenda>(Storage.Items).Tasks[0].Bold,"persistence");
        var single=TaskCommands(agenda.Tasks[0],day,cells[day]).Items.OfType<MenuItem>().Last();
        Check(!single.HasItems && (string)single.Header=="删除任务","direct delete for single task");
        single.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(agenda.Tasks.Count==1,"delete one task");
        Undo();
        Check(agenda.Tasks.Count==2 && agenda.Tasks[0].Bold,"undo single deletion with formatting");
        CheckCellEditing(day);
        var clearDay=Dispatcher.InvokeAsync(()=>{
            var dialog=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                var field=Controls<TextBox>(dialog).First();
                field.Focus();
                void Back() => Keyboard.FocusedElement.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(dialog),0,Key.Back) { RoutedEvent=Keyboard.PreviewKeyDownEvent });
                ApplicationCommands.SelectAll.Execute(null,field);
                Back();
                dialog.UpdateLayout();
                Check(Controls<TextBox>(dialog).Single().Text=="" && agenda.Tasks.Count==2,"clear day edits draft only");
                Click(dialog,"新增一行");
                Click(dialog,"新增一行");
                Back();
                dialog.UpdateLayout();
                Check(Controls<TextBox>(dialog).Count()==1,"one backspace collapses empty rows");
                Click(dialog,"保存");
            }
            finally { if(dialog.IsVisible) dialog.Close(); }
        },DispatcherPriority.ApplicationIdle);
        Edit(day,null);
        clearDay.Task.GetAwaiter().GetResult();
        Check(agenda.Tasks.Count==0,"clear all on save");
        Undo();
        Check(agenda.Tasks.Count==2,"undo clear all");
        var sample = Path.Combine(Storage.Folder,"previous.json");
        File.WriteAllText(sample, """
            {"Version":2,"Tasks":[{"Date":"2026-12-10","Title":"test","Time":"12:30:00",
             "Repeat":2,"Completed":["2026-12-17"],"Skipped":["2026-12-24"]}],
             "Tints":{"2026-12-10":"#FF3344"}}
            """);
        var previous=Storage.Parse<Agenda>(sample);
        var original=previous.Tasks.Single();
        Check(original.Time == new TimeSpan(12,30,0) && original.Finished(original.Date.AddDays(7))
            && !original.Occurs(original.Date.AddDays(14),holidays) && previous.Tints[original.Date]=="#FF3344",
            "legacy version 2 data");
        Storage.Save(sample,previous,backup:false);
        var exported=File.ReadAllText(sample);
        Check(!File.Exists(sample+".bak"),"atomic export without extra backup");
        Check(exported.Contains("\"Date\": \"2026-12-10\"") && exported.Contains("\"Time\": \"12:30:00\"")
            && Storage.Parse<Agenda>(sample).Tints[original.Date]=="#FF3344", "date and time round trip");
        initial=cells.ToDictionary(p=>p.Key,p=>p.Value.Child);
        Move(agenda.Tasks[1],day,day.AddDays(1),null);
        Check(cells.Count(p=>p.Value.Child!=initial[p.Key])==2,"move refreshes only source and destination");
        Check(OnDay(day.AddDays(1)).Count()==1,"move");
        Undo();
        Check(OnDay(day).Count()==2,"undo");
        Redo();
        Click(this,"周视图");
        CheckGrid();
        Check(cells.Count==7 && cells.ContainsKey(day),"week");
        Click(this,"月视图");
        Check(cells.Count==31 && cells.ContainsKey(day),"month");
        var weekly=new Todo(day,"课"){Repeat=Repeat.Weekly};
        var seriesIndex=new TaskIndex([weekly],holidays);
        var changed=new TaskIndex([weekly.Toggle(day)],holidays).ChangedDays(seriesIndex,cells.Keys);
        Check(changed.ToHashSet().SetEquals(cells.Keys.Where(d=>weekly.Occurs(d,holidays))),"series refresh");
        Check(weekly.Occurs(day.AddDays(7),holidays) && !weekly.Toggle(day).Finished(day.AddDays(7)),"recurrence");
        Check(Dates.Layout(new DateTime(2026,3,1),prefs).GetLength(0)==6,"six weeks");
        Snapshot(this,"calendar");
        var batchCheck=Dispatcher.InvokeAsync(()=>{
            var dialog=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                var fields=Controls<TextBox>(dialog).Take(1).Concat(Controls<TextBox>(Controls<ScrollViewer>(dialog)
                    .Single(s=>s.Content is StackPanel))).ToArray();
                fields[0].Text="考试";
                var table=new DataObject(DataFormats.UnicodeText,"数学\t2027-01-08\t09:30\tA101\r\n英语\t2027-02-30\t14:00\tB302");
                fields[1].RaiseEvent(new DataObjectPastingEventArgs(table,false,DataFormats.UnicodeText));
                Check(fields[1].Text=="数学" && fields[8].Text=="B302","paste spreadsheet rows");
                Controls<ComboBox>(dialog).Single().SelectedIndex=4;
                Click(dialog,"添加任务");
                Check(dialog.IsVisible && agenda.Tasks.Count==2,"invalid batch rolls back");
                fields[6].Text="2027-01-10";
                fields[9].Text="计算机组成原理";
                fields[10].Text="2027-01-12";
                fields[11].Text="10:00";
                fields[12].Text="C203";
                fields[9].Focus();
                Snapshot(dialog,"batch");
                Click(dialog,"添加任务");
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        },DispatcherPriority.ApplicationIdle);
        BatchEdit(day);
        batchCheck.Task.GetAwaiter().GetResult();
        Check(agenda.Tasks.Count==5 && agenda.Tasks[2].Title=="考试 · 数学（A101）" &&
              agenda.Tasks[2].Time==new TimeSpan(9,30,0) && agenda.Tasks[3].Lead==30,"batch tasks");
        var sampleRow=new BatchRow();
        sampleRow.Title.Text="测试";
        sampleRow.Date.Text="2027/1/8";
        Check(sampleRow.Read("","#331144",-1)?.Ink=="#331144","batch color");
        sampleRow.Ink="#6789AB";
        Check(sampleRow.Read("","#331144",-1)?.Ink=="#6789AB","row color override");
        Undo();
        Navigate(day);
        Check(agenda.Tasks.Count==2,"undo batch in one step");
        var commonBatch=Dispatcher.InvokeAsync(()=>{
            var dialog=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                Controls<DatePicker>(dialog).Single().SelectedDate=day.AddDays(2);
                var fields=Controls<TextBox>(dialog).Where(t=>t.GetType()==typeof(TextBox)).ToArray();
                fields[1].Text="8:45";
                fields[2].Text="晨读";
                Click(dialog,"添加任务");
                Check(dialog.IsVisible && agenda.Tasks.Count==2,"unapplied schedule cannot silently save");
                Click(dialog,"应用到全部");
                fields[6].Text="背词";
                fields[8].Text="09:15";
                Click(dialog,"添加任务");
            }
            finally { if(dialog.IsVisible) dialog.Close(); }
        },DispatcherPriority.ApplicationIdle);
        BatchEdit(day);
        commonBatch.Task.GetAwaiter().GetResult();
        Check(agenda.Tasks.Count==4 && agenda.Tasks[2].Date==day.AddDays(2) &&
            agenda.Tasks[2].Time==new TimeSpan(8,45,0) && agenda.Tasks[3].Time==new TimeSpan(9,15,0),
            "batch date and time with overrides skips blank rows");
        Undo();
        Navigate(day);
        CheckNewFeatures(day);
        var menu=MainMenu(MenuButton,new RoutedEventArgs());
        menu.IsOpen=true;
        Snapshot(menu,"menu");
        Check(menu.ActualWidth>=190 && menu.ActualHeight>200,"menu layout");
        var commands=menu.Items.OfType<MenuItem>().ToArray();
        Check(commands.Where(m=>m.InputGestureText!="").Select(m=>m.InputGestureText)
            .SequenceEqual(new[]{"Ctrl+F","Home","Ctrl+Z","Ctrl+Y"}),"navigation and edit shortcuts");
        var archiveMenu=commands.Single(m=>m.HasItems);
        archiveMenu.IsSubmenuOpen=true;
        menu.UpdateLayout();
        var popup=(System.Windows.Controls.Primitives.Popup)archiveMenu.Template.FindName("PART_Popup",archiveMenu);
        Check(popup.IsOpen && archiveMenu.Items.OfType<MenuItem>().Select(m=>m.Header)
            .SequenceEqual(new[]{"导出存档","导入存档","打印当前视图"}),"archive and print submenu");
        Snapshot((FrameworkElement)popup.Child,"archive-menu");
        archiveMenu.IsSubmenuOpen=false;
        menu.IsOpen=false;
        var settingsCheck=Dispatcher.InvokeAsync(()=>
        {
            var settings=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                var initialPrefs=System.Text.Json.JsonSerializer.Serialize(prefs);
                var initialData=File.ReadAllText(Storage.Items);
                bool Has(string label)
                {
                    settings.UpdateLayout();
                    return Controls<TextBlock>(settings).Any(t=>t.Text==label);
                }
                Check(Has("联网更新放假安排") && Has("显示教学周数"),"calendar date settings");
                var teaching=Controls<CheckBox>(settings).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="显示教学周数");
                var dates=Controls<DatePicker>(settings).ToArray();
                void ToggleWeek()
                {
                    teaching.IsChecked=teaching.IsChecked!=true;
                    teaching.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    settings.UpdateLayout();
                }
                ToggleWeek();
                Check(dates.Length==2 && dates.All(d=>!d.IsVisible),"collapse both term dates");
                ToggleWeek();
                Check(dates.All(d=>d.IsVisible),"restore both term dates");
                var realToday=today;
                var previousFocus=focus;
                today=new DateTime(2026,12,23);
                Navigate(new DateTime(2026,12,18));
                Click(settings,"浮动月份");
                Check(focus==today && Grid.GetRow(cells[today])==prefs.Past+1,"switch to floating month starts on today");
                ComboBox Option(string name)
                {
                    settings.UpdateLayout();
                    return Controls<ComboBox>(settings).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)==name);
                }
                Option("保留已过周数").SelectedIndex=2;
                Check(prefs.View==0 && focus==today && Grid.GetRow(cells[today])==3 &&
                    cells.Keys.Min()==new DateTime(2026,12,7) && cells.Keys.Max()==new DateTime(2027,1,10),
                    "five rows with two past weeks place today in row three");
                Snapshot(this,"floating-today");
                teaching=Controls<CheckBox>(settings).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="显示教学周数");
                ToggleWeek();
                Snapshot(settings,"settings-light");
                ToggleWeek();
                prefs.Sunday=true;
                Render();
                Check(cells.Keys.Min()==new DateTime(2026,12,6) && Grid.GetRow(cells[today])==3,
                    "two past weeks with Sunday start");
                prefs.WeekdaysOnly=true;
                Render();
                Check(cells.Keys.Max()==new DateTime(2027,1,8) && Heading.Content.ToString()=="12月23日  星期三" &&
                    Heading.ToolTip.ToString().StartsWith("2026.12.07 – 2027.01.08"),
                    "weekday-only range ends on Friday");
                prefs.Sunday=prefs.WeekdaysOnly=false;
                Step(1);
                var retained=cells[today];
                Step(1);
                Check(cells[today]==retained && Grid.GetRow(retained)==1 && retained.Margin.Top==4,
                    "floating page reuses matching cells with correct row and top gap");
                Check(cells.Keys.Min()==new DateTime(2026,12,21) && cells.Keys.Max()==new DateTime(2027,1,24)
                    && Heading.Content.ToString()=="2027年1月" && Heading.ToolTip.ToString().StartsWith("2026.12.21 – 2027.01.24"),
                    "floating month shows central month and retains exact range on hover");
                Snapshot(this,"floating-month");
                var saveVisible=Dispatcher.InvokeAsync(()=>{
                    var editor=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible && w!=settings);
                    try { Click(editor,"保存"); }
                    finally { if(editor.IsVisible) editor.Close(); }
                },DispatcherPriority.ApplicationIdle);
                Edit(today,cells[today]);
                saveVisible.Task.GetAwaiter().GetResult();
                Check(cells.Keys.Min()==new DateTime(2026,12,21),"editing a visible day preserves the visible weeks");
                Option("显示行数").SelectedIndex=0;
                Check(Option("保留已过周数").Items.Count==1 && prefs.Past==0 && cells.Count==7 && focus==today,
                    "one row leaves zero past weeks");
                Option("显示行数").SelectedIndex=4;
                Option("保留已过周数").SelectedIndex=1;
                Check(prefs.View==0 && cells.Count==prefs.Rows*7,"floating month preview");
                today=realToday;
                Navigate(previousFocus);
                Click(settings,"周视图");
                Click(settings,"浮动单行");
                Check(prefs.View==3 && cells.Count==prefs.Columns,"floating row preview");
                Click(settings,"固定单行");
                Check(prefs.View==2 && cells.Count==7,"fixed week preview");
                Click(settings,"月视图");
                Click(settings,"完整月份");
                Check(prefs.View==1 && cells.Count==31,"month preview");
                Click(settings,"单元格");
                Click(settings,"圆点");
                Check(Prefix(1).StartsWith("•"),"bullet preview");
                Click(settings,"数字编号");
                Snapshot(settings,"cell-options");
                Click(settings,"日历");
                Click(settings,"外观与布局");
                Check(Has("字体") && Has("今日边框") && Has("调整桌面布局") && !Has("锁定日历位置和大小"),"calendar appearance settings");
                Snapshot(settings,"appearance");
                var originalCell=cells.First().Value;
                var opacity=Controls<Slider>(settings).Single();
                double old=opacity.Value;
                opacity.Value=56;
                Check(cells.First().Value==originalCell && Math.Abs(Bar.Background.Opacity-.56)<.001,
                    "live opacity retains calendar controls");
                opacity.Value=old;
                Click(settings,"便签");
                Check(Has("显示便签") && Has("管理便签") && Has("拖动时自动吸附"),"note settings");
                Click(settings,"倒数日");
                Check(Has("显示倒数日") && Has("管理倒数日") && Has("拖动时自动吸附"),"countdown settings");
                Click(settings,"图片");
                Check(Has("显示图片") && Has("管理图片") && Has("新图片显示标题栏"),"picture settings");
                Click(settings,"通用");
                Check(Has("允许本机 AI 连接") && Has("复制配置") && Has("导出插件") && Has("断开连接") &&
                    Has("配置 Codex") && Has("连接 ChatGPT") && Has("测试本机"),"local and ChatGPT MCP controls");
                Check(Has("本机提醒") && Has("启动软件时检查 GitHub 更新") && Has("导出存档") && Has("导入存档"),"general settings");
                Snapshot(settings,"general");
                var chatCheck=Dispatcher.InvokeAsync(()=>{
                    var popup=settings.OwnedWindows.Cast<Window>().Single(w=>w.Title=="ChatGPT 连接");
                    try
                    {
                        popup.UpdateLayout();
                        Check(Controls<PasswordBox>(popup).Single().Password.Length==0,"no saved ChatGPT runtime key");
                        bool Visible(string label)=>Controls<Button>(popup).Any(b=>b.IsVisible && (string?)b.Content==label);
                        Check(Visible("下载组件") && Visible("从本地导入") && !Visible("连接 ChatGPT"),"ChatGPT component is opt-in");
                        Snapshot(popup,"ai-chatgpt");
                        Click(popup,"接入教程");
                        popup.UpdateLayout();
                        Check(Visible("管理隧道") && Visible("管理密钥"),"setup guide accessible offline");
                        Snapshot(popup,"ai-guide");
                        Click(popup,"返回连接");
                        Check(!Visible("管理密钥"),"close setup guide");
                    }
                    finally { popup.Close(); }
                },System.Windows.Threading.DispatcherPriority.Loaded);
                ChatSetup(settings);
                chatCheck.Task.GetAwaiter().GetResult();
                Click(settings,"关于");
                Check(Has("检查更新") && Has("使用帮助") && Has("任务编辑") && Has("日历操作") &&
                    Has("Ctrl+Enter") && Has("开源许可"),"version and help");
                Snapshot(settings,"updates");
                Click(settings,"日历");
                Click(settings,"视图与日期");
                Snapshot(settings,"settings");
                Check(System.Text.Json.JsonSerializer.Serialize(prefs)==initialPrefs &&
                    File.ReadAllText(Storage.Items)==initialData,"settings round trip preserves options and data");
            }
            finally { settings.Close(); }
        },DispatcherPriority.ApplicationIdle);
        Preferences();
        Preferences();
        Check(OwnedWindows.Cast<Window>().Count(w=>w.IsVisible)==1 && IsEnabled,"single modeless settings window");
        settingsCheck.Wait();
        Check(settingsCheck.Task.IsCompleted,"settings actions ran");
        settingsCheck.Task.GetAwaiter().GetResult();
        Check(agenda.Tasks.Count==2,"settings");
        var searchCheck=Dispatcher.InvokeAsync(()=>
        {
            var dialog=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
            try
            {
                var results=Controls<ListBox>(dialog).Single();
                Check(results.Items.Count==2,"search initial results");
                var input=Controls<TextBox>(dialog).Single();
                input.Text="  笔记 ";
                dialog.UpdateLayout();
                Check(results.Items.Count==1 && Controls<TextBlock>(results).Any(t=>t.Text=="整理笔记"),"filtered result binding");
                input.Text="no matches";
                Check(results.Items.Count==0,"empty search");
            }
            finally { dialog.Close(); }
        },DispatcherPriority.ApplicationIdle);
        Search(this,new RoutedEventArgs());
        searchCheck.Task.GetAwaiter().GetResult();
        initial=cells.ToDictionary(p=>p.Key,p=>p.Value.Child);
        File.WriteAllText(sample,"""{"Version":2,"Tasks":[],"Note":"旧便签"}""");
        Check(Storage.Parse<Agenda>(sample).Notes.Single() is { Text:"旧便签",Width:218,Height:322,
            Marker:NoteMarker.Numbered,ShowChecks:true },"legacy note");
        NewNote();
        var first=agenda.Notes.Single().Id;
        var sticky=noteViews[first];
        var work=UI.WorkArea(sticky.Sheet);
        sticky.Sheet.Left=work.Right-sticky.Sheet.Width;
        sticky.Sheet.Width=282;
        sticky.Sheet.Height=208;
        sticky.Sheet.UpdateLayout();
        FinishMove(sticky.Sheet);
        Check(DisplayLayout.Best(displays,Pixels(sticky.Sheet)).Work.Contains(Pixels(sticky.Sheet)),
            "resizing a note at the right edge keeps it on screen");
        Check(SaveNote() && Storage.Parse<Agenda>(Storage.Items).Notes[0] is { Width:282, Height:208 },
            "note resize persisted after native move");
        Snapshot(sticky.Sheet,"empty-note");
        Check(Controls<TextBlock>(sticky.Sheet).Any(t=>t.Text=="双击这里开始编辑。") &&
            sticky.Body.Text=="","note placeholder");
        sticky.Body.EditLast();
        sticky.Sheet.UpdateLayout();
        var line=Controls<TextBox>(sticky.Body).Single();
        line.Text="整理资料";
        Check(Controls<CheckBox>(sticky.Body).First().IsEnabled,"typed row can be checked immediately");
        line.CaretIndex=line.Text.Length;
        Check(SaveNote() && Controls<TextBox>(sticky.Body).Single()==line && line.CaretIndex==4,"autosave keeps caret");
        CheckDisplaySwitch(first,sticky.Sheet,line);
        sticky.Body.InsertLines("\r\n复习第二章\n周五交作业");
        sticky.Body.EndEdit();
        sticky.Sheet.UpdateLayout();
        var check=Controls<CheckBox>(sticky.Body).ElementAt(1);
        check.IsChecked=true;
        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        sticky.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(SaveNote() && agenda.Notes[0].Pinned && agenda.Notes[0].CheckedLines.SequenceEqual(new[]{1}),"note completion and pin");
        Check(sticky.Body.Text=="整理资料\r\n复习第二章\r\n周五交作业","paste rows");
        void SetStyle(string group,string option)
        {
            var parent=sticky.Body.FormatMenu(0).Items.OfType<MenuItem>().Single(m=>(string)m.Header==group);
            var command=parent.Items.OfType<MenuItem>().Single(m=>(string)m.Header==option);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        SetStyle("本行字号","18");
        SetStyle("本行颜色","绿");
        Check(SaveNote() && Storage.Parse<Agenda>(Storage.Items).Notes[0].LineStyles.Single()==
            new NoteLineStyle(0,18,UI.Palette[3]),"save line font and ink");
        sticky.Sheet.UpdateLayout();
        var label=Controls<TextBlock>(sticky.Body).Single(t=>t.Text=="整理资料");
        double labelX=label.TranslatePoint(new Point(),sticky.Body).X;
        sticky.Body.EditRow(0);
        sticky.Sheet.UpdateLayout();
        double editX=line.TranslatePoint(line.GetRectFromCharacterIndex(0).TopLeft,sticky.Body).X;
        Check(Math.Abs(editX-labelX)<.9 && line.FontSize==18 && line.Foreground.ToString()==UI.Paint(UI.Palette[3]).ToString(),
            $"note line keeps formatting and position ({labelX} to {editX})");
        void FormatCommand(UIElement target,string command,string? option=null)
        {
            if(target is Button button) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right)
                { RoutedEvent=Mouse.PreviewMouseUpEvent });
            Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var menu=PresentationSource.CurrentSources.OfType<PresentationSource>()
                .Where(p=>p.RootVisual!=null).SelectMany(p=>Controls<ContextMenu>(p.RootVisual))
                .Single(m=>m.IsOpen && m.Items.OfType<MenuItem>().Any(item=>item.Header as string=="本行颜色"));
            try
            {
                var item=menu.Items.OfType<MenuItem>().Single(m=>m.Header as string==command);
                if(option!=null)
                {
                    item.IsSubmenuOpen=true;
                    menu.UpdateLayout();
                    item=item.Items.OfType<MenuItem>().Single(m=>m.Header as string==option);
                }
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            finally { menu.IsOpen=false; }
            Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        }
        var format=Controls<Button>(sticky.Sheet).Single(b=>b.Content as string=="Aa");
        line.Select(1,2);
        Check(format.IsVisible && !format.Focusable,"line format button while editing");
        FormatCommand(line,"本行加粗");
        FormatCommand(format,"本行颜色","蓝");
        FormatCommand(line,"本行字号","20");
        Check(line.FontWeight==FontWeights.Bold && line.FontSize==20 && line.SelectedText=="理资" &&
            line.Foreground.ToString()==UI.Paint(UI.Palette[4]).ToString() && SaveNote() &&
            Storage.Parse<Agenda>(Storage.Items).Notes[0].LineStyles.Single()==new NoteLineStyle(0,20,UI.Palette[4],true),
            "edit menu and toolbar preserve selection and save only the active row");
        Snapshot(sticky.Sheet,"note-editing");
        sticky.Body.EndEdit();
        Check(!format.IsVisible && label.FontWeight==FontWeights.Bold &&
            Controls<TextBlock>(sticky.Body).Single(t=>t.Text=="复习第二章").FontWeight==FontWeights.Normal,
            "bold remains local to one row");
        FormatCommand(label,"恢复默认样式");
        Check(sticky.Body.LineStyles.Length==0 && label.FontWeight==FontWeights.Normal && label.FontSize==prefs.NoteSize,
            "read mode context menu clears all line overrides");
        FormatCommand(label,"本行加粗");
        Check(sticky.Body.LineStyles.Single()==new NoteLineStyle(0,null,null,true),"bold alone creates a style");
        SetStyle("本行字号","18");
        SetStyle("本行颜色","绿");
        Check(SaveNote(),"save bold with existing styles");
        Snapshot(sticky.Sheet,"styled-note");
        var firstText=sticky.Body.Text;
        void Press(Key key) => line.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(line),0,key) { RoutedEvent=Keyboard.PreviewKeyDownEvent });
        sticky.Body.EditRow(1);
        line.CaretIndex=0;
        Press(Key.Enter);
        Check(SaveNote() && sticky.Body.CheckedLines.SequenceEqual(new[]{2}) &&
            sticky.Body.Text=="整理资料\r\n\r\n复习第二章\r\n周五交作业","insert before checked item");
        sticky.Body.EditRow(1);
        Press(Key.Back);
        sticky.Body.EndEdit();
        Check(SaveNote() && sticky.Body.Text==firstText && sticky.Body.CheckedLines.SequenceEqual(new[]{1}),
            "delete empty row without losing completion");
        void NoteCommand(string name)
        {
            var items=NoteMenu(first).Items.OfType<MenuItem>();
            var command=items.Concat(items.SelectMany(m=>m.Items.OfType<MenuItem>())).Single(m=>m.Header as string==name);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            noteViews[first].Sheet.UpdateLayout();
        }
        NoteCommand("无序列表");
        Check(Controls<TextBlock>(sticky.Body).Count(t=>t.Text=="•  ")==3 && sticky.Body.Text==firstText,"note bullets");
        NoteCommand("无项目符号");
        NoteCommand("显示勾选框");
        Snapshot(sticky.Sheet,"note-plain");
        Check(Controls<CheckBox>(sticky.Body).All(c=>c.Visibility==Visibility.Collapsed) &&
            string.Join("\r\n",Controls<TextBlock>(sticky.Body).Where(t=>t.IsVisible).Select(t=>t.Text))==firstText &&
            sticky.Body.CheckedLines.SequenceEqual(new[]{1}),"plain note retains completion");
        Check(Storage.Parse<Agenda>(Storage.Items).Notes[0] is { Marker:NoteMarker.None,ShowChecks:false },
            "persist per-note list and checkbox options");
        NoteCommand("锁定位置和大小");
        CheckWidgetMenu(NoteMenu(first),"便签");
        NoteCommand("解锁位置和大小");
        NoteCommand("恢复默认尺寸");
        Check(sticky.Sheet.Width==StickyNote.DefaultWidth && sticky.Sheet.Height==StickyNote.DefaultHeight,
            "restore note dimensions");
        Undo();
        Undo();
        Check(agenda.Notes[0].Locked && agenda.Notes[0].Left!=null,"lock note position");
        ChangeNote(first,n=>n with { Hidden=true });
        ChangeNote(first,n=>n with { Hidden=false });
        Check(noteViews[first].Sheet is { ResizeMode:ResizeMode.NoResize,Width:282,Height:208 },"reopen locked note size");
        Check(noteViews[first].Sheet.Topmost && agenda.Notes[0].Locked && noteViews[first].Body.CheckedLines.SequenceEqual(new[]{1}),
            "reopen pinned checklist");
        NewNote();
        var second=agenda.Notes.Last().Id;
        Check(agenda.Notes[1] is { Marker:NoteMarker.Numbered,ShowChecks:true } &&
            Controls<CheckBox>(noteViews[first].Body).All(c=>c.Visibility==Visibility.Collapsed),"independent note styles");
        NoteCommand("显示勾选框");
        NoteCommand("有序列表");
        Check(Controls<CheckBox>(noteViews[first].Body).ElementAt(1) is { IsChecked:true,Visibility:Visibility.Visible } &&
            Controls<TextBlock>(noteViews[first].Body).Any(t=>t.Text=="2. " && t.IsVisible),"restore numbered checklist");
        TestSnap(noteViews[second].Sheet,noteViews[first].Sheet,v=>prefs.NoteSnap=v);
        noteViews[second].Body.EditLast();
        noteViews[second].Sheet.UpdateLayout();
        Controls<TextBox>(noteViews[second].Body).Single().Text="第二张";
        Check(SaveNote() && cells.All(p=>p.Value.Child==initial[p.Key]) &&
            Storage.Parse<Agenda>(Storage.Items).Notes[1].Text=="第二张","notes without grid refresh");
        Snapshot(noteViews[first].Sheet,"note");
        ChangeNote(second,n=>n with { Hidden=true });
        Check(noteViews.Count==1 && agenda.Notes.Last().Hidden,"hide note");
        var manageCheck=Dispatcher.InvokeAsync(()=>
        {
            var manager=OwnedWindows.Cast<Window>().Single(w=>w.Title=="管理便签");
            Snapshot(manager,"notes");
            Click(manager,"显示");
        },DispatcherPriority.ApplicationIdle);
        ManageNotes();
        manageCheck.Task.GetAwaiter().GetResult();
        Check(noteViews.Count==2 && noteViews[second].Body.Text=="第二张","reopen note");
        ChangeNote(first,_=>null);
        Check(agenda.Notes.Single().Id==second,"delete note");
        Undo();
        Check(agenda.Notes.Count==2 && noteViews[first].Body.Text==firstText && noteViews[first].Sheet.Topmost &&
            noteViews[first].Body.CheckedLines.SequenceEqual(new[]{1}),"note undo");
        var archive=agenda with {Tints=new Dictionary<DateTime,string>{{day,"#445566"}}};
        Storage.Save(sample,archive,backup:false);
        var restored=Storage.Parse<Agenda>(sample);
        Check(restored.Notes[0].LineStyles.Single()==new NoteLineStyle(0,18,UI.Palette[3],true),"portable note formatting");
        Check(restored.Notes.Count==2 && restored.Notes[0].Text==firstText && restored.Notes[0].Pinned &&
            restored.Notes[0].CheckedLines.SequenceEqual(new[]{1}) && restored.Notes[1].Text=="第二张" &&
            restored.Tasks.Count==2 && restored.Tints[day]=="#445566","portable archive");
        var bad=Path.Combine(Storage.Folder,"bad.json");
        File.WriteAllText(bad,"{");
        try { Storage.Load(bad,new Agenda { Tasks=[] }); throw new Exception("Unreadable calendar accepted"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("bad.json") && File.ReadAllText(bad)=="{","preserve damaged file without backup"); }
        Storage.Save(bad,new Settings { Width=900 });
        Storage.Save(bad,new Settings { Width=-1 });
        Check(Storage.Load(bad,new Settings()).Width==900,"invalid window size recovers backup");
        Storage.Save(bad,new Settings { Gap=-1 });
        try { Storage.Parse<Settings>(bad); throw new Exception("Invalid settings accepted"); }
        catch (System.Text.Json.JsonException) { Console.WriteLine("Settings validation OK"); }
        CheckPictureNotes();
        var oldFolder=Storage.Folder;
        var busy=Path.Combine(oldFolder,"busy");
        Directory.CreateDirectory(busy);
        File.WriteAllText(Path.Combine(busy,"existing.txt"),"existing");
        try { Storage.Relocate(busy,agenda,prefs); throw new Exception("Nonempty directory accepted"); }
        catch (IOException) { Check(Storage.Folder==oldFolder,"reject busy folder"); }
        Storage.Relocate(Path.Combine(Storage.Folder,"new"),agenda,prefs);
        Check(Storage.Parse<Agenda>(Storage.Items).Tasks.Count==2,"relocate");
        Check(NoteImages.Ids(agenda).Any() && NoteImages.Ids(agenda).All(key=>NoteImages.Load(key).PixelWidth==720),
            "pictures move with data folder");
        var kept=NoteImages.Ids(agenda).Single();
        var empty=agenda with { Notes=[] };
        Storage.Save(Storage.Items,empty);
        NoteImages.Prune();
        Check(File.Exists(NoteImages.PathFor(kept)),"backup retains removed pictures");
        Storage.Save(Storage.Items,empty);
        Storage.Save(Storage.Items,empty);
        NoteImages.Prune();
        Check(File.Exists(NoteImages.PathFor(kept)),"third backup keeps its pictures");
        Storage.Save(Storage.Items,empty);
        NoteImages.Prune();
        Check(!File.Exists(NoteImages.PathFor(kept)),"release unused picture after backup rotates");
        File.WriteAllText(Storage.Items,"{");
        File.WriteAllText(Storage.Items+".bak","{");
        File.WriteAllText(Storage.Items+".bak.2","{");
        Check(Storage.Load(Storage.Items,new Agenda { Tasks=[] }).Tasks.Count==2,"backup");
    }

    private void CheckPictureNotes()
    {
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.AliceBlue,null,new Rect(0,0,720,400));
            context.DrawRectangle(Brushes.Teal,null,new Rect(0,0,720,64));
            for(int i=0;i<5;i++)
                for(int j=0;j<3;j++)
                    context.DrawRoundedRectangle(((i+j)%3) switch {
                        0=>Brushes.PowderBlue,1=>Brushes.LightSteelBlue,_=>Brushes.PeachPuff },
                        null,new Rect(14+140*i,80+105*j,128,89),6,6);
        }
        var bitmap=new RenderTargetBitmap(720,400,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bytes=PictureData(new DataObject(DataFormats.Bitmap,bitmap))!;
        var png=new DataObject("PNG",new MemoryStream(bytes));
        Check(PictureData(png)!.SequenceEqual(bytes),"PNG clipboard preserves source bytes");
        Check(PictureData(new DataObject("PNG",bytes))?.SequenceEqual(bytes)==true,"PNG byte-array clipboard");
        Check(PictureData(new DataObject(DataFormats.UnicodeText,"文字"))==null,"leave text paste alone");
        var file=Path.Combine(Storage.Folder,"sample.png");
        File.WriteAllBytes(file,bytes);
        var drop=new DataObject(DataFormats.FileDrop,new[]{file});
        AddPicture(PictureData(drop)!);
        var photo=agenda.Notes.Last();
        string key=photo.Pictures.Single().Id;
        var view=noteViews[photo.Id];
        File.Delete(file);
        prefs.Notes=false;
        UpdateNotes();
        Check(view.Sheet.IsVisible && noteViews.Count==1,"picture survives hiding notes");
        prefs.ShowPictures=false;
        UpdateNotes();
        Check(noteViews.Count==0,"hide desktop pictures independently");
        RevealNote(photo.Id);
        view=noteViews[photo.Id];
        Check(prefs.ShowPictures && !prefs.Notes && view.Sheet.IsVisible,"restore only pictures");
        var managerCheck=Dispatcher.InvokeAsync(()=>{
            var manager=OwnedWindows.Cast<Window>().Single(w=>w.Title=="管理图片");
            try { Check(Controls<Image>(manager).Count()==1 && !Controls<TextBlock>(manager).Any(t=>t.Text=="整理资料"),
                "picture manager excludes text notes"); }
            finally { manager.Close(); }
        },DispatcherPriority.ApplicationIdle);
        ManageCards(true);
        managerCheck.Task.GetAwaiter().GetResult();
        prefs.Notes=true;
        UpdateNotes();
        Check(photo.Photo && NoteImages.Load(key).PixelWidth==720 && NoteImages.Load(key,180).PixelWidth==180,
            "independent picture copy and thumbnail");
        void AwaitPicture(NoteList body)
        {
            var deadline=DateTime.UtcNow.AddSeconds(5);
            while(DateTime.UtcNow<deadline)
            {
                Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                if(Controls<Image>(body).Any(image=>image.Source!=null)) return;
                System.Threading.Thread.Sleep(10);
            }
            throw new Exception("Picture did not load");
        }
        AwaitPicture(view.Body);
        CheckWidgetMenu(NoteMenu(photo.Id),"图片");
        CheckUnifiedLayout(photo.Id);
        var alternate=new RenderTargetBitmap(48,72,96,96,PixelFormats.Pbgra32);
        alternate.Render(visual);
        ReplacePicture(photo.Id,NoteImages.Encode(alternate));
        var changed=agenda.Notes.Single(n=>n.Id==photo.Id);
        Check(changed.Pictures[0].Id!=key && changed.Width==photo.Width && changed.Height==photo.Height &&
            noteViews[photo.Id]==view,"replace picture in place");
        Undo();
        Check(agenda.Notes.Single(n=>n.Id==photo.Id).Pictures[0].Id==key,"undo picture replacement");
        Redo();
        Check(agenda.Notes.Single(n=>n.Id==photo.Id)==changed && NoteImages.Load(changed.Pictures[0].Id).PixelWidth==48,
            "redo uses retained replacement bytes");
        Undo();
        AwaitPicture(view.Body);
        Snapshot(view.Sheet,"picture-note");
        Check(!view.Pin.IsVisible && photo.HideTitle,"new pictures open without note chrome");
        ToggleNoteHeader(photo.Id);
        Check(view.Pin.IsVisible,"picture toolbar can be restored");
        ToggleNoteHeader(photo.Id);
        view.Sheet.UpdateLayout();
        Snapshot(view.Sheet,"picture-only");
        Check(!view.Pin.IsVisible && view.Body.Photo && Controls<Image>(view.Body).Single().ActualHeight>100,
            "borderless standalone picture");
        var previewCheck=Dispatcher.InvokeAsync(()=>{
            var preview=view.Sheet.OwnedWindows.Cast<Window>().Single();
            try
            {
                Click(preview,"查看原始大小");
                Check(Controls<Image>(preview).Single().Source.Width>0,"original image preview");
            }
            finally { preview.Close(); }
        },DispatcherPriority.ApplicationIdle);
        DoubleClick(Controls<Image>(view.Body).Single());
        Check(previewCheck.Task.IsCompleted,"double click opens preview");
        previewCheck.Task.GetAwaiter().GetResult();
        view.Body.EditLast();
        Controls<TextBox>(view.Body).Single().Text="课程表";
        view.Body.EndEdit();
        Check(SaveNote() && !view.Body.Photo && view.Pin.IsVisible,"add caption to photo");
        var first=agenda.Notes.First();
        var mixed=noteViews[first.Id];
        mixed.Body.EditRow(0);
        var originals=Directory.GetFiles(Storage.Folder,"note-image-*.bin").ToHashSet();
        AddPicture(bytes,first.Id);
        AwaitPicture(mixed.Body);
        mixed.Sheet.Height=310;
        Snapshot(mixed.Sheet,"mixed-note");
        Check(mixed.Body.Pictures.Single()==new NotePicture(1,key) && mixed.Body.CheckedLines.SequenceEqual(new[]{2})
            && Controls<TextBlock>(mixed.Body).Count(t=>t.Text=="2. ")==1 &&
            originals.SetEquals(Directory.GetFiles(Storage.Folder,"note-image-*.bin")),"inline picture, numbering, checkmarks and deduplication");
        mixed.Body.RemovePicture(1);
        Check(SaveNote() && mixed.Body.Text==first.Text && mixed.Body.CheckedLines.SequenceEqual(first.CheckedLines),
            "remove only image");
        Undo();
        Check(mixed.Body.Pictures.Single().Id==key,"undo image removal");
        var zip=Path.Combine(Storage.Folder,"sample.zip");
        Storage.Export(zip,agenda);
        Check(NoteImages.Import(zip,_=>false)==null,"decline archive import");
        File.Delete(NoteImages.PathFor(key));
        var incoming=NoteImages.Import(zip,_=>true)!;
        Check(incoming.Notes[0].Pictures.Single().Id==key && File.ReadAllBytes(NoteImages.PathFor(key)).SequenceEqual(bytes)
            && Storage.Parse<Agenda>(Storage.Items).Notes[0].Pictures.Single().Id==key,"single file picture archive round trip");
        string renamed=Path.ChangeExtension(zip,".json");
        File.Copy(zip,renamed);
        Check(NoteImages.Import(renamed,_=>true)!.Notes[0].Pictures.Single().Id==key,"recognize picture archive by content");
        File.WriteAllBytes(NoteImages.PathFor(key),[3,2,1]);
        Check(NoteImages.Import(zip,_=>true)!=null && NoteImages.Load(key).PixelWidth==720,
            "restore damaged local picture from verified archive");
        using(var archive=new System.IO.Compression.ZipArchive(File.Open(zip,FileMode.Open),System.IO.Compression.ZipArchiveMode.Update))
        {
            archive.GetEntry(NoteImages.Name(key))!.Delete();
            using var stream=archive.CreateEntry(NoteImages.Name(key)).Open();
            stream.WriteByte(0);
        }
        try { NoteImages.Import(zip,_=>true); throw new Exception("Damaged image imported"); }
        catch(InvalidDataException) { Check(NoteImages.Load(key).PixelWidth==720,"corrupt archive leaves original intact"); }
        Check(!NoteImages.ValidRows(new StickyNote { Pictures=[new NotePicture(0,"../x")] }) &&
            !NoteImages.ValidRows(first with { Pictures=[new NotePicture(800,key)] }),"reject invalid picture references");
        try { NoteImages.Store([1,2,3]); throw new Exception("Accepted corrupt image"); }
        catch(InvalidDataException) { Check(File.ReadAllBytes(NoteImages.PathFor(key)).SequenceEqual(bytes),"reject non-image"); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd,int command);

    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint SendRect(nint hwnd,int message,nint wp,ref ScreenRect rect);

    private static void FinishMove(Window sheet)
    {
        var rect=new ScreenRect();
        SendRect(new System.Windows.Interop.WindowInteropHelper(sheet).Handle,0x232,0,ref rect);
        sheet.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    }

    private static void TestSnap(Window sheet,Window neighbor,Action<bool> enable,int spacing=8)
    {
        var hwnd=new System.Windows.Interop.WindowInteropHelper(sheet).Handle;
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(neighbor).Handle,out var target);
        int gap=(int)Math.Round(VisualTreeHelper.GetDpi(sheet).DpiScaleX*spacing);
        var rect=new ScreenRect { Left=target.Left+5,Right=target.Right+5,
            Top=target.Bottom+gap+3,Bottom=target.Bottom+gap+203 };
        enable(false);
        SendRect(hwnd,0x216,0,ref rect);
        Check(rect.Left==target.Left+5 && rect.Top==target.Bottom+gap+3,"snap disabled");
        enable(true);
        SendRect(hwnd,0x216,0,ref rect);
        Check(rect.Left==target.Left && rect.Top==target.Bottom+gap && rect.Bottom-rect.Top==200,"live card snap");
        rect=new ScreenRect { Left=target.Right+gap+3,Right=target.Right+gap+303,
            Top=target.Top+2,Bottom=target.Bottom+2 };
        SendRect(hwnd,0x216,0,ref rect);
        Check(rect.Left==target.Right+gap && rect.Top==target.Top && rect.Right-rect.Left==300,"horizontal card snap");
    }

    private void CheckDesktopLayer()
    {
        var other=new Window { Width=120,Height=80,ShowInTaskbar=false };
        try
        {
            other.Show();
            bool Below()
            {
                var target=new System.Windows.Interop.WindowInteropHelper(other).Handle;
                var current=new System.Windows.Interop.WindowInteropHelper(this).Handle;
                for(int i=0;current!=IntPtr.Zero && i<2048;i++)
                {
                    current=GetWindow(current,3); // GW_HWNDPREV
                    if (current==target) return true;
                }
                return false;
            }
            Activate();
            Check(Below(),"calendar activation stays below another window");
            Hide();
            Restore();
            Check(Below(),"tray restore stays below another window");
        }
        finally { other.Close(); }
    }

    private void CheckMaintenance()
    {
        var start=new DateTime(2028,2,28);
        var series=new Todo(start,"阅读") { Repeat=Repeat.Daily,Skipped=[start],Until=start.AddDays(3) };
        var search=new TaskIndex([series],holidays);
        var hits=search.SearchRows(Enumerable.Range(0,5).Select(i=>start.AddDays(i))).ToArray();
        Check(hits.All(h=>h.Id==series.Id) && hits.Select(h=>h.Date).SequenceEqual(
            new[]{new DateTime(2028,2,29),new DateTime(2028,3,1),new DateTime(2028,3,2)}),
            "search expands visible occurrences across leap day and respects skipped dates and end date");
        Check(search.SearchRows([start.AddDays(12)]).Single().Date==start.AddDays(1),
            "off-screen series opens on first actual occurrence");

        var past=today.AddDays(-3);
        var timed=new Todo(past,"复习") { Time=new TimeSpan(23,45,0),Lead=10,Ink="#112233",Bold=true };
        var second=new Todo(past.AddDays(1),"写作");
        var mixed=agenda with { Tasks=[timed,second,new Todo(past,"已完成",Done:true),
            new Todo(past,"每天"){Repeat=Repeat.Daily},new Todo(past,"目标"){Countdown=true},
            new Todo(today,"今天"),new Todo(today.AddDays(1),"明天")] };
        bool Enabled()=>MainMenu(MenuButton,new RoutedEventArgs()).Items.OfType<MenuItem>()
            .Single(m=>Equals(m.Header,"顺延逾期任务到今天")).IsEnabled;
        Commit(mixed);
        Check(Enabled() && RollOverdue() && agenda.Tasks[0]==(timed with { Date=today }) &&
            agenda.Tasks[1]==(second with { Date=today }) && agenda.Tasks.Skip(2).SequenceEqual(mixed.Tasks.Skip(2)),
            "manual rollover only moves overdue unfinished single tasks and preserves metadata");
        Check(!Enabled() && !RollOverdue(),"rollover with nothing due is disabled and does not create history");
        Undo();
        Check(agenda==mixed && Storage.Parse<Agenda>(Storage.Items).Tasks[0].Date==past,"undo entire rollover on disk");
        Redo();
        Check(Storage.Parse<Agenda>(Storage.Items).Tasks.Take(2).All(t=>t.Date==today),"redo entire rollover");
        Undo();
        Undo();
        future.Clear();

        Navigate(today);
        ShowSavedDate(cells.Keys.First(d=>d!=today && d.Month==today.Month));
        Click(this,"周视图");
        Check(focus==today && cells.ContainsKey(today),"editing a visible day keeps the week navigation anchor");
        SwitchView(0);
        Click(this,"周视图");
        Click(this,"月视图");
        Check(prefs.View==0 && focus==today,"switching back restores floating month");
        SwitchView(1);
        Navigate(new DateTime(2021,2,1));
        var monday=Days.Children[0];
        for(int i=0;i<3;i++) Step(1);
        Check(Days.RowDefinitions.Count==7 && cells.Count==31 && monday==Days.Children[0],
            "month paging expands to six weeks without rebuilding weekday captions");
        for(int i=0;i<3;i++) Step(-1);
        Check(Days.RowDefinitions.Count==5 && cells.Count==28 && monday==Days.Children[0],
            "month paging shrinks back to four weeks");
        Navigate(today);
    }

    private void CheckNewFeatures(DateTime day)
    {
        var before=agenda;
        var yesterday=today.AddDays(-1);
        var repeat=new Todo(yesterday,"复习",Done:true) { Repeat=Repeat.Daily,Completed=[yesterday],Countdown=true };
        Commit(agenda with { Tasks=[new Todo(yesterday,"未完成"),repeat] });
        Check(Goals().Single().Date==today,"completed first occurrence keeps next countdown");
        Move(repeat,yesterday,today,null,copy:true);
        Check(agenda.Tasks.Last() is { Repeat:Repeat.None,Done:false,Countdown:true } copy &&
            copy.Date==today && copy.Id!=repeat.Id && agenda.Tasks[1]==repeat,"Ctrl drag copies only one occurrence");
        Undo();
        Check(agenda.Tasks.Count==2 && agenda.Tasks[1]==repeat,"undo copy retains series");
        try { Updates.Download(Updates.Current,new System.Threading.CancellationToken(true)).GetAwaiter().GetResult();
            throw new Exception("Cancelled download started"); }
        catch(OperationCanceledException) { Check(true,"cancel update before network access"); }
        var recurring=TaskCommands(repeat,today,cells.Values.First()).Items.OfType<MenuItem>().Last();
        Check(recurring.Items.OfType<MenuItem>().Select(m=>m.Header).SequenceEqual(new[]{"仅删除本次","删除整个重复系列"}),
            "recurrence deletion scope");
        ((MenuItem)recurring.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Check(!OnDay(today).Any(t=>t.Id==repeat.Id) && Goals().Single().Date==today.AddDays(1),
            "skip one occurrence and advance linked goal");
        Undo();
        Check(Goals().Single().Date==today,"undo skip restores linked countdown");
        prefs.Rollover=true;
        Tick();
        Check(agenda.Tasks[0].Date==yesterday,"ordinary ticks keep overdue task dates");
        Tick(startup:true);
        Check(agenda.Tasks[0].Date==today && agenda.Tasks[1].Date==yesterday,"startup rolls over only single tasks");
        prefs.Rollover=false;
        Commit(before);
        void Dialog(Action show,Action<Window> check)
        {
            var action=Dispatcher.InvokeAsync(()=>{
                var w=OwnedWindows.Cast<Window>().Single(w=>w.IsVisible && !goalViews.ContainsValue(w));
                try { check(w); }
                finally { if(w.IsVisible) w.Close(); }
            },DispatcherPriority.ApplicationIdle);
            show();
            action.Wait();
            action.Task.GetAwaiter().GetResult();
        }
        Dialog(()=>ShowUpdate(this,new Version(1,3,0),true),w=>{
            Snapshot(w,"update");
            Click(w,"稍后");
        });
        Dialog(()=>TemplateEditor(null),w=>{
            var entry=Controls<TextBox>(w).ToArray();
            entry[0].Text=entry[1].Text="考试";
            entry[2].Text="科目";
            entry[3].Text="考场，座位号";
            foreach(var flag in Controls<CheckBox>(w)) flag.IsChecked=true;
            Controls<ComboBox>(w).Single().SelectedIndex=4;
            Snapshot(w,"template");
            Click(w,"保存模板");
        });
        var preset=agenda.Templates.Single();
        Dialog(ManageTemplates,w=>{
            var actions=Controls<Button>(w).Select(b=>b.Content as string).ToList();
            Check(actions.Contains("删除") && !actions.Contains("隐藏"),"template manager deletes without hiding");
        });
        Check(preset.Countdown && preset.Bold && preset.Fields.Length==2 && preset.Lead==30,"save exam template");
        Dialog(()=>BatchEdit(day,preset),w=>{
            var table=new DataObject(DataFormats.UnicodeText,"高等数学\t2027-01-08\t09:30\tA101\t18\r\n英语\t2027-01-10\t14:00\tB302\t27");
            Controls<TextBox>(Controls<ScrollViewer>(w).Single(s=>s.Content is StackPanel)).First().RaiseEvent(new DataObjectPastingEventArgs(table,false,DataFormats.UnicodeText));
            Snapshot(w,"exam-batch");
            Click(w,"添加任务");
        });
        Check(agenda.Tasks.Count==4 && agenda.Tasks[2].Title=="考试 · 高等数学（A101 · 18）" &&
            agenda.Tasks[2].Bold && goalViews.Count==2,"template columns and linked goals");
        Check(SaveTemplate(preset,true) && agenda.Tasks.Count==4 && agenda.Templates.Count==0,"delete template keeps tasks");
        Undo();
        var task=agenda.Tasks[2];
        var at=today.AddDays(1);
        Replace(task,task with { Date=at });
        Check(Upcoming().Any(t=>t.When==at.AddHours(9) && t.Title.Contains("09:30")) &&
            ReminderText([new string('a',300)]).Length==255,"scheduled reminder and notification length");
        var linked=Goals().Single(g=>g.Id==task.Id);
        CheckWidgetMenu(GoalMenu(goalViews[task.Id],linked),"倒数日",true);
        Check(linked.Date==at && SaveGoal(linked,true) && goalViews.Count==1 && agenda.Tasks.Count==4,"detach keeps original task");
        Dialog(()=>EditGoal(null),w=>{
            Controls<TextBox>(w).First().Text="期末考试";
            Controls<DatePicker>(w).Single().SelectedDate=today.AddDays(18);
            foreach(var flag in Controls<CheckBox>(w)) flag.IsChecked=true;
            Snapshot(w,"goal-editor");
            Click(w,"保存");
        });
        var goal=agenda.Goals.Single();
        var card=goalViews[goal.Id];
        CheckWidgetMenu(GoalMenu(card,goal),"倒数日");
        Snapshot(card,"goal");
        var gear=Controls<Button>(card).Single();
        var origin=gear.TranslatePoint(new Point(),card);
        Check(gear.ActualWidth==28 && origin.X>card.ActualWidth-36 && origin.Y<8,"card settings in top right");
        gear.Opacity=1;
        Snapshot(card,"goal-hover");
        Check(card.Topmost && goal.Style.Locked && goal.Style.Left!=null,"standalone pinned locked goal");
        Check(Controls<TextBlock>(card).SelectMany(t=>t.Inlines.OfType<System.Windows.Documents.Run>()).Any(r=>r.Text=="18"),"day count");
        var loaded=Storage.Parse<Agenda>(Storage.Items);
        Check(loaded.Version==Agenda.CurrentVersion && loaded.Templates.Single().Fields[1]=="座位号" && loaded.Goals.Single()==goal,"v4 portable templates and countdowns");
        Dialog(()=>Preferences(SettingsPage.Goals),w=>{
            Snapshot(w,"countdown-settings");
            Check(!Controls<TextBlock>(w).Any(t=>t.Text.Contains(goal.Title)),"preferences separate from goal list");
        });
        Dialog(ManageGoals,w=>{
            w.UpdateLayout();
            var labels=Controls<TextBlock>(w).Select(t=>t.Text).ToList();
            Check(Goals().All(g=>labels.Any(t=>t.EndsWith(g.Title))),"manager shows task and standalone cards");
            var actions=Controls<Button>(w).Select(b=>b.Content as string).ToArray();
            Check(actions.Contains("取消倒数日") && actions.Contains("删除"),"manager distinguishes linked cards");
        });
        var originalFile=File.ReadAllText(Storage.Items);
        Dialog(()=>EditGoal(goal),w=>{
            var sliders=Controls<Slider>(w).ToArray();
            sliders[1].Value=32;
            sliders[0].Value=41;
            Snapshot(w,"goal-preview");
            Check(Controls<Grid>(w).Any(g=>Math.Abs((g.Background?.Opacity??0)-.41)<.001),"embedded card opacity");
            var remove=Controls<Button>(w).Single(b=>b.Content as string=="删除倒数日");
            var save=Controls<Button>(w).Single(b=>b.Content as string=="保存");
            Check(remove.RenderSize==save.RenderSize && save.Width==96,"equal editor actions");
            Check(Math.Abs(card.Background.Opacity-.41)<.001 && File.ReadAllText(Storage.Items)==originalFile,
                "live countdown preview without writes");
        });
        Check(Math.Abs(card.Background.Opacity-goal.Style.Shade/100d)<.001 &&
            File.ReadAllText(Storage.Items)==originalFile,"cancel restores countdown");
        Dialog(()=>EditGoal(goal),w=>{
            Controls<Slider>(w).First().Value=53;
            Click(w,"保存");
        });
        goal=agenda.Goals.Single();
        Check(goal.Style.Shade==53 && Storage.Parse<Agenda>(Storage.Items).Goals.Single().Style.Shade==53,
            "countdown preview saved");
        prefs.ShowGoals=false;
        UpdateGoals();
        Check(goalViews.Count==0 && !agenda.Goals.Single().Style.Hidden,"global visibility preserves per-card state");
        RevealGoals();
        Check(goalViews.Count==2,"restore countdowns");
        privateMode=true;
        ApplySettings();
        Check(goalViews.Count==0,"privacy hides cards");
        Dialog(()=>Preferences(SettingsPage.Goals),w=>{
            w.UpdateLayout();
            Check(!Controls<TextBlock>(w).Any(t=>t.Text.Contains(goal.Title)) &&
                !Controls<Button>(w).Any(b=>b.Content as string=="新建倒数日"),"privacy hides card manager");
            Click(w,"便签");
            w.UpdateLayout();
            Check(!Controls<Button>(w).Single(b=>b.Content as string=="管理便签").IsEnabled,"privacy disables note manager");
        });
        Check(!MainMenu(MenuButton,new RoutedEventArgs()).Items.OfType<MenuItem>()
            .Single(m=>m.InputGestureText=="Ctrl+F").IsEnabled,"privacy disables content search");
        privateMode=false;
        ApplySettings();
        Check(goalViews.Count==2 && SaveGoal(goal with { Style=goal.Style with { Hidden=true } }) &&
            !goalViews.ContainsKey(goal.Id),"hide one card");
        Check(SaveGoal(goal) && agenda.Goals.Single().Style==goal.Style,"reveal preserves locked position");
        var lockedCard=goalViews[goal.Id];
        RememberCard(lockedCard);
        Check(lockedCard.ResizeMode==ResizeMode.NoResize && agenda.Goals.Single().Style==goal.Style,"card lock");
        SaveGoal(goal with { Style=goal.Style with { Locked=false } });
        var resized=goalViews[goal.Id];
        var neighbor=goalViews.Single(p=>p.Key!=goal.Id).Value;
        TestSnap(resized,neighbor,v=>prefs.GoalSnap=v,0);
        var original=CardPosition(goal.Style,0);
        var adjacent=CardPosition(goal.Style,1);
        Check(adjacent.Y-original.Y==goal.Style.Height || adjacent.X-original.X==goal.Style.Width,
            "new countdowns have no default gap");
        var neighborHandle=new System.Windows.Interop.WindowInteropHelper(neighbor).Handle;
        GetWindowRect(neighborHandle,out var edge);
        var dpi=VisualTreeHelper.GetDpi(resized);
        resized.Left=edge.Left/dpi.DpiScaleX;
        resized.Top=edge.Bottom/dpi.DpiScaleY;
        FinishMove(resized);
        var placed=Storage.Parse<Agenda>(Storage.Items).Goals.Single();
        SaveGoal(placed with { Style=placed.Style with { Hidden=true } });
        SaveGoal(placed);
        resized=goalViews[goal.Id];
        GetWindowRect(neighborHandle,out edge);
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(resized).Handle,out var reopened);
        Check(reopened.Top==edge.Bottom && reopened.Left==edge.Left,"countdown edges stay flush on reopen");
        resized.Width=354;
        resized.Height=108;
        resized.UpdateLayout();
        FinishMove(resized);
        var saved=Storage.Parse<Agenda>(Storage.Items).Goals.Single().Style;
        Check(Math.Abs(saved.Width-354)<1 && Math.Abs(saved.Height-108)<1,"resize persists");
        Snapshot(resized,"goal-wide");
        resized.Width=204;
        resized.Height=62;
        resized.UpdateLayout();
        Snapshot(resized,"goal-small");
        var dark=goal with { Title="研究生入学考试报名截止", Date=today.AddDays(128),
            Style=goal.Style with { Background="#102238", Shade=87 } };
        DrawGoal(resized,dark);
        resized.UpdateLayout();
        var compactGear=Controls<Button>(resized).Single();
        compactGear.Opacity=1;
        Snapshot(resized,"goal-compact");
        var caption=Controls<TextBlock>(resized).Single(t=>t.Text==dark.Title);
        Check(caption.TranslatePoint(new Point(caption.ActualWidth,0),resized).X<=
            compactGear.TranslatePoint(new Point(),resized).X,"long title leaves room for card settings");
        resized.Width=280;
        resized.Height=86;
        Snapshot(resized,"goal-dark");
        Check(Commit(before) && goalViews.Count==0,"restore previous calendar");
        Navigate(day);
    }
}
