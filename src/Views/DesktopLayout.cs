using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MyCalender;

public partial class MainWindow
{
    private Display[] displays=[];
    private DisplayLayout layout=null!;
    private readonly DispatcherTimer displayDelay=new() { Interval=TimeSpan.FromMilliseconds(350) };
    private Display PrimaryScreen => displays.First(s=>s.Primary);
    private Display Target(Placement saved) => displays.FirstOrDefault(s=>s.Id==saved.Screen) ?? PrimaryScreen;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);

    private static Rect Pixels(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle,out var r);
        return new Rect(r.Left,r.Top,Math.Max(0,r.Right-r.Left),Math.Max(0,r.Bottom-r.Top));
    }

    private Placement Capture(Window window)
    {
        var rect=Pixels(window);
        var screen=DisplayLayout.Best(displays,rect);
        return screen.Capture(rect.X,rect.Y,rect.Width/screen.Scale,rect.Height/screen.Scale);
    }

    private void Remember(Guid id,Placement saved)
    {
        if(layout.Windows.TryGetValue(id,out var previous) && previous==saved) return;
        layout.Windows[id]=saved;
        DelaySettings();
    }

    private void Place(Window window,Placement saved)
    {
        var screen=Target(saved);
        var rect=saved.Fit(screen,new Size(window.MinWidth,window.MinHeight),window==this);
        // Retain exact logical dimensions when a fractional DPI rounds the native size.
        double width=Math.Round(saved.Width*screen.Scale)==rect.Width ? saved.Width : rect.Width/screen.Scale;
        double height=Math.Round(saved.Height*screen.Scale)==rect.Height ? saved.Height : rect.Height/screen.Scale;
        window.Width=width;
        window.Height=height;
        if(new WindowInteropHelper(window).Handle==IntPtr.Zero)
        {
            window.Left=rect.X/PrimaryScreen.Scale;
            window.Top=rect.Y/PrimaryScreen.Scale;
            window.SourceInitialized+=Position;
        }
        else Position(null,EventArgs.Empty);

        void Position(object? sender,EventArgs args)
        {
            window.SourceInitialized-=Position;
            if(Pixels(window)!=rect)
                SetWindowPos(new WindowInteropHelper(window).Handle,0,(int)rect.X,(int)rect.Y,
                    (int)rect.Width,(int)rect.Height,0x214); // no activation or z-order change
            window.Width=width;
            window.Height=height;
        }
    }

    private Placement Legacy(double x,double y,double width,double height)
    {
        // Old settings hold WPF coordinates without a display identifier.
        var screen=displays.FirstOrDefault(s=>s.Work.Contains(x*s.Scale,y*s.Scale)) ?? PrimaryScreen;
        return screen.Capture(x*screen.Scale,y*screen.Scale,width,height);
    }

    private void InitializeDesktop()
    {
        displays=Displays.Read();
        if(displays.Length==0)
        {
            var area=SystemParameters.WorkArea;
            displays=[new Display("default",area,area,96,true)];
        }
        var previous=prefs.Layouts.FirstOrDefault();
        layout=DisplayLayout.Select(prefs.Layouts,displays);
        if(layout!=previous) DelaySettings();
        if(!layout.Windows.TryGetValue(Guid.Empty,out var main))
        {
            var s=PrimaryScreen;
            double w=prefs.Width ?? s.Width*.9,h=prefs.Height ?? s.Height*.88;
            main=Legacy(prefs.Left ?? s.Work.Left/s.Scale+(s.Width-w)/2,
                prefs.Top ?? s.Work.Top/s.Scale+(s.Height-h)/2,w,h);
            Remember(Guid.Empty,main);
        }
        Place(this,main);
        displayDelay.Tick+=(_,_)=>RefreshDesktop();
        if(PrimaryScreen.Id=="default") QueueDesktop();
    }

    private void QueueDesktop()
    {
        if(closing) return;
        displayDelay.Stop();
        displayDelay.Start();
    }

    // A disconnect can end a native drag before the display notifications settle.
    private bool SameDesktop()
    {
        if(!displayDelay.IsEnabled) return true;
        var before=displays;
        RefreshDesktop();
        return before==displays && displayRetries==0;
    }

    private void RefreshDesktop()
    {
        if(Mouse.LeftButton==MouseButtonState.Pressed) return;
        displayDelay.Stop();
        var screens=Displays.Read();
        if(screens.Length==0)
        {
            if(++displayRetries<=3) displayDelay.Start();
            return;
        }
        displayRetries=0;
        ApplyDesktop(screens);
    }

    private int displayRetries;

    private void ApplyDesktop(Display[] screens)
    {
        if(displays.SequenceEqual(screens)) return;
        if(originalBounds.HasValue) FinishAdjustment();
        displays=screens;
        layout=DisplayLayout.Select(prefs.Layouts,screens);
        DelaySettings();
        void RestoreWindow(Guid id,Window window)
        {
            if(layout.Windows.TryGetValue(id,out var saved)) Place(window,saved);
        }
        RestoreWindow(Guid.Empty,this);
        foreach(var pair in noteViews) RestoreWindow(pair.Key,pair.Value.Sheet);
        foreach(var pair in goalViews) RestoreWindow(pair.Key,pair.Value);
        // Keep open editors and settings reachable without closing their unsaved forms.
        var cards=new HashSet<Window>(goalViews.Values);
        cards.UnionWith(noteViews.Values.Select(v=>v.Sheet));
        foreach(Window dialog in OwnedWindows)
        {
            if(!dialog.IsVisible || dialog.WindowState!=WindowState.Normal || cards.Contains(dialog)) continue;
            var rect=Pixels(dialog);
            var screen=DisplayLayout.Best(displays,rect);
            if(!screen.Work.Contains(rect))
                Place(dialog,screen.Capture(rect.X,rect.Y,dialog.ActualWidth,dialog.ActualHeight));
        }
    }

    private void PruneLayouts()
    {
        if(agenda==null) return;
        var ids=new HashSet<Guid>(agenda.Notes.Select(n=>n.Id)) { Guid.Empty };
        ids.UnionWith(agenda.Goals.Select(g=>g.Id));
        ids.UnionWith(agenda.Tasks.Where(t=>t.Countdown).Select(t=>t.Id));
        foreach(var profile in prefs.Layouts)
            foreach(var id in profile.Windows.Keys.Where(id=>!ids.Contains(id)).ToArray())
                dirty|=profile.Windows.Remove(id);
    }
}
