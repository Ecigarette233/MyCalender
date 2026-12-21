using System;
using System.Threading;
using System.Windows;

namespace MyCalender;

public partial class App : Application
{
    private Mutex? mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--updated",var id] && Guid.TryParseExact(id,"N",out var token)) _=Updates.Cleanup(token);
        mutex = new Mutex(true, @"Local\MyCalender.Desktop", out bool first);
        if (!first)
        {
            MessageBox.Show("日历已运行，点击托盘图标即可显示。", "MyCalender");
            Shutdown();
            return;
        }
        try
        {
            var settings = Storage.Load(Storage.Options, new Settings());
            var agenda = Storage.Load(Storage.Items, new Agenda { Tasks = [] });
            if (Storage.Recovery.Length > 0) MessageBox.Show(Storage.Recovery, "MyCalender");
            MainWindow = new MainWindow(settings, agenda);
            MainWindow.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show($"启动失败，请检查数据文件和目录设置。\n{error.GetBaseException().Message}", "MyCalender");
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        mutex?.Dispose();
        base.OnExit(e);
    }
}

