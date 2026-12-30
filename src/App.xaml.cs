using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace MyCalender;

public partial class App : Application
{
    private Mutex? mutex;

    // The window needs its saved bounds first. Read tasks while WPF lays out the toolbar.
    internal static MainWindow CreateMainWindow()
    {
        var settings = Task.Run(() => Storage.Load(Storage.Options, new Settings()));
        var items = settings.ContinueWith(options => {
            var calendar=new HolidayCalendar();
            var agenda=Storage.Load(Storage.Items,new Agenda { Tasks=[] });
            if(options.Result.Holidays) calendar.Get(Dates.Today);
            return (agenda,calendar);
        },
            TaskContinuationOptions.OnlyOnRanToCompletion);
        return new MainWindow(settings,items);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args is ["--mcp"])
        {
            Shutdown(McpPipe.Relay());
            return;
        }
        if (e.Args is ["--updated",var id] && Guid.TryParseExact(id,"N",out var token))
            _=Task.Run(()=>Updates.Cleanup(token));
        mutex = new Mutex(true, @"Local\MyCalender.Desktop", out bool first);
        if (!first)
        {
            MessageBox.Show("日历已运行，点击托盘图标即可显示。", "MyCalender");
            Shutdown();
            return;
        }
        try
        {
            var calendar = CreateMainWindow();
            MainWindow = calendar;
            MainWindow.Show();
            calendar.Dispatcher.InvokeAsync(calendar.StartAi,System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (Exception error) { StartupFailed(error); }
    }

    internal static void StartupFailed(Exception error)
    {
        MessageBox.Show($"启动失败，请检查数据文件和目录设置。\n{error.GetBaseException().Message}", "MyCalender");
        Current.Shutdown(1);
    }
    protected override void OnExit(ExitEventArgs e)
    {
        mutex?.Dispose();
        base.OnExit(e);
    }
}

