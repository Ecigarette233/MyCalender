using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace MyCalender;

public partial class MainWindow : Window
{
    private Settings prefs;
    private Agenda agenda = null!;
    private TaskIndex index = null!;
    private HolidayCalendar holidays = null!;
    private DateTime focus = Dates.Today;
    private DateTime today = Dates.Today;
    private readonly DispatcherTimer saveDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer clock = new();
    private Forms.NotifyIcon? tray;
    private bool dirty;
    private bool closing;

    internal MainWindow(Task<Settings> settings, Task<(Agenda,HolidayCalendar)> items)
    {
        InitializeComponent();
        PictureInput(this);
        ShowActivated = false;
        prefs = settings.GetAwaiter().GetResult();
        noteDelay.Tick+=(_,_)=>SaveNote();
        var area = SystemParameters.WorkArea;
        Width = UI.Clamp(prefs.Width ?? area.Width * .9, MinWidth, Math.Max(MinWidth,area.Width));
        Height = UI.Clamp(prefs.Height ?? area.Height * .88, MinHeight, Math.Max(MinHeight,area.Height));
        Left = prefs.Left ?? area.Left + (area.Width - Width)/2;
        Top = prefs.Top ?? area.Top + (area.Height - Height)/2;
        saveDelay.Tick += (_,_) => SaveSettings();
        clock.Tick += (_,_) => Tick();
        Loaded += Start;
        void Start(object sender, RoutedEventArgs args)
        {
            Loaded -= Start;
            try { (agenda,holidays) = items.GetAwaiter().GetResult(); }
            catch (Exception error) { App.StartupFailed(error); return; }
            holidays.Changed += () => { if (!closing) { Render(); Schedule(); UpdateGoals(); } };
            index = new TaskIndex(agenda.Tasks,holidays);
            Ready();
            if (Storage.Recovery.Length > 0) MessageBox.Show(this,Storage.Recovery, "MyCalender");
        }
        DpiChanged += (_,_) => { if (index != null) Render(); };
        SizeChanged += (_,_) => { UpdateHeader(); RememberBounds(); };
        LocationChanged += (_,_) => RememberBounds();
    }

    private void Ready()
    {
        var point = PointToScreen(new Point(0,0));
        if (!Forms.Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(
            new Drawing.Rectangle((int)point.X,(int)point.Y,200,38))))
        {
            Left = SystemParameters.WorkArea.Left + 10;
            Top = SystemParameters.WorkArea.Top + 10;
        }
        ApplyCalendar();
        Tick(startup:true);
        Dispatcher.InvokeAsync(() =>
        {
            if (closing) return;
            EnsureTray();
            SystemEvents.TimeChanged += TimeChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            UpdateNotes();
            UpdateGoals();
            if (prefs.CheckUpdates) CheckForUpdates();
        },DispatcherPriority.Background);
    }

    // Only an immediately due reminder needs the tray before the first frame.
    private Forms.NotifyIcon EnsureTray()
    {
        if(tray!=null) return tray;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("显示日历",null,(_,_)=>Restore());
        menu.Items.Add("设置",null,(_,_)=>{ Restore(); Preferences(); });
        menu.Items.Add("退出",null,(_,_)=>Close());
        tray=new Forms.NotifyIcon {
            Icon=Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location) ?? Drawing.SystemIcons.Application,
            Text="MyCalender",ContextMenuStrip=menu,Visible=true
        };
        tray.MouseClick+=(_,e)=>{ if(e.Button==Forms.MouseButtons.Left) Restore(); };
        return tray;
    }

    private bool checkingUpdates;
    private async void CheckForUpdates(Window? manual=null)
    {
        if (checkingUpdates)
        {
            if (manual!=null) MessageBox.Show(manual,"正在检查更新，请稍后再试。","MyCalender");
            return;
        }
        checkingUpdates=true;
        var latest=await Task.Run(Updates.Latest);
        checkingUpdates=false;
        if (closing || manual is { IsVisible:false } || manual==null && !prefs.CheckUpdates) return;
        if (latest==null || latest<=Updates.Current)
        {
            if (manual!=null) MessageBox.Show(manual,latest==null ? "暂时无法连接 GitHub，请稍后重试。" : "当前已是最新版本。","检查更新");
            return;
        }
        var owner=manual ?? this;
        if(!owner.IsVisible || OwnedWindows.Cast<Window>().Any(w=>w.IsVisible && w!=manual &&
            !noteViews.Values.Any(n=>n.Sheet==w) && !goalViews.ContainsValue(w))) return;
        ShowUpdate(owner,latest,Updates.Installed);
    }

    private void ShowUpdate(Window owner,Version latest,bool installed)
    {
        var dialog=UI.Sheet(owner,"发现新版本 "+Updates.Tag(latest),380,182);
        var frame=UI.Frame(dialog,dialog.Title);
        var status=UI.Label(installed ? "更新后将自动重启 MyCalender，保留日历、便签和设置。" : "当前为开发版，请前往 GitHub 下载最新安装包。",13,UI.Muted);
        status.TextWrapping=TextWrapping.Wrap;
        var buttons=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right };
        var defer=UI.Button("稍后",dialog.Close);
        var accept=new Button { Content=installed ? "立即更新" : "打开下载页",Background=UI.Primary,Margin=new Thickness(10,0,0,0) };
        buttons.Children.Add(defer);
        buttons.Children.Add(accept);
        DockPanel.SetDock(buttons,Dock.Bottom);
        frame.Children.Add(buttons);
        frame.Children.Add(status);
        bool busy=false;
        dialog.Closing+=(_,e)=>e.Cancel=busy && !closing;
        accept.Click+=async (_,_)=>{
            if(!installed)
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Updates.Releases) { UseShellExecute=true }); dialog.Close(); }
                catch (Win32Exception) { status.Text=Updates.Releases; }
                return;
            }
            if(!SaveNote() || !SaveSettings()) return;
            busy=true;
            buttons.IsEnabled=false;
            status.Text="正在下载并校验安装包…";
            try
            {
                var bytes=await Updates.Download(latest);
                if (closing || !dialog.IsVisible) return;
                if (!SaveNote() || !SaveSettings()) { status.Text="请先保存更改，再重试。"; return; }
                Updates.Start(bytes,latest);
                busy=false;
                dialog.Close();
                Close();
            }
            catch(Exception error)
            {
                status.Text="更新未完成，当前版本仍可使用。\n"+error.Message;
                status.ToolTip=error.Message;
                accept.Content="重试";
            }
            finally { busy=false; buttons.IsEnabled=true; }
        };
        dialog.ShowDialog();
    }

    private void Restore()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Tick();
    }

    private void ApplyCalendar()
    {
        ApplyBlur();
        Render();
        SetTools(!prefs.AutoHide || Bar.IsMouseOver);
    }

    private void ApplySettings()
    {
        ApplyCalendar();
        UpdateNotes();
        UpdateGoals();
        Schedule();
    }

    private void RememberBounds()
    {
        if (!IsLoaded || originalBounds.HasValue || WindowState != WindowState.Normal) return;
        prefs.Left = Left;
        prefs.Top = Top;
        prefs.Width = ActualWidth;
        prefs.Height = ActualHeight;
        DelaySettings();
    }

    private void DelaySettings()
    {
        dirty = true;
        saveDelay.Stop();
        saveDelay.Start();
    }

    private bool SaveSettings()
    {
        saveDelay.Stop();
        if (!dirty) return true;
        try { Storage.Save(Storage.Options,prefs); dirty = false; return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, e.Message, "设置保存失败");
            return false;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!SaveNote()) e.Cancel = true;
        if (!SaveSettings() && MessageBox.Show(this,"设置未保存，仍要退出吗？","MyCalender",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) e.Cancel = true;
        if (!e.Cancel) closing = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        clock.Stop();
        noteDelay.Stop();
        saveDelay.Stop();
        SystemEvents.TimeChanged -= TimeChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        var icon = tray?.Icon;
        tray?.ContextMenuStrip?.Dispose();
        tray?.Dispose();
        icon?.Dispose();
        if(closing && !notesDirty) NoteImages.Prune();
        base.OnClosed(e);
    }

    private void TimeChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(()=>Tick());
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Dispatcher.InvokeAsync(()=>Tick());
    }

    private void SetTools(bool show)
    {
        PrevPage.Visibility = NextPage.Visibility = LeftTools.Visibility = RightTools.Visibility =
            show && !originalBounds.HasValue ? Visibility.Visible : Visibility.Hidden;
    }
    private void Reveal(object sender, MouseEventArgs e) => SetTools(true);
    private void Conceal(object sender, MouseEventArgs e) => SetTools(!prefs.AutoHide);

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (originalBounds.HasValue && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void GoToday(object? sender, RoutedEventArgs? e) => Navigate(Dates.Today);
    private void ToMonth(object sender, RoutedEventArgs e) { if(prefs.View!=1) SwitchView(1); }
    private void ToWeek(object sender, RoutedEventArgs e) { if(prefs.View!=2) SwitchView(2); }
    private void SwitchView(int view)
    {
        prefs.View = view;
        Render();
        DelaySettings();
    }
    private void PrevClick(object sender, RoutedEventArgs e) => Step(-1);
    private void NextClick(object sender, RoutedEventArgs e) => Step(1);
    private void Step(int delta) => Navigate(prefs.View == 1 ? focus.AddMonths(delta) :
        focus.AddDays(delta * (prefs.View == 3 ? 1 : 7)));

    private void Navigate(DateTime date)
    {
        if (date.Year is < 1901 or > 2199) return;
        focus = date;
        Render();
    }

    private void ShowSavedDate(DateTime day)
    {
        if(day==focus || (prefs.View==0 && cells.ContainsKey(day))) return;
        if(prefs.View==1 && day.Year==focus.Year && day.Month==focus.Month) focus=day;
        else Navigate(day);
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        if (originalBounds.HasValue)
        {
            if (e.Key == Key.Escape) CancelBounds(sender,e);
            if (e.Key == Key.Enter) AcceptBounds(sender,e);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.F: Search(sender,e); break;
                case Key.Z: Undo(); break;
                case Key.Y: Redo(); break;
                case Key.N: Edit(Dates.Today, null); break;
                default: return;
            }
        }
        else if (e.Key == Key.PageUp) Step(-1);
        else if (e.Key == Key.PageDown) Step(1);
        else if (e.Key == Key.Home) GoToday(sender,e);
        else return;
        e.Handled = true;
    }
}

