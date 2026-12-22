using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MyCalender;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public nint Window, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    // Keep desktop surfaces below applications, without changing the z-order of their dialogs.
    private static void DesktopLayer(Window window)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        source?.AddHook(KeepBelowApps);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd,System.Text.StringBuilder name,int capacity);

    private static bool ClickedDesktop()
    {
        // Deactivation also occurs on Alt+Tab and when opening an editor dialog.
        int primary=SystemParameters.SwapButtons ? 2 : 1;
        if (GetAsyncKeyState(primary)>=0) return false;
        var hit=WindowFromPoint(System.Windows.Forms.Cursor.Position);
        var root=GetAncestor(hit,2); // GA_ROOT
        var name=new System.Text.StringBuilder(64);
        return GetClassName(root,name,name.Capacity)>0 && name.ToString() is "Progman" or "WorkerW";
    }

    private static nint KeepBelowApps(nint hwnd,int message,nint wp,nint lp,ref bool handled)
    {
        const int wmWindowPosChanging = 0x46;
        const uint noZOrder = 4, noOwnerZOrder = 0x200;
        if (message != wmWindowPosChanging) return 0;
        var position = Marshal.PtrToStructure<WindowPosition>(lp);
        if ((position.Flags & noZOrder) == 0 && position.After != -1 &&
            HwndSource.FromHwnd(hwnd)?.RootVisual is Window { Topmost:false })
        {
            position.After = 1; // HWND_BOTTOM
            position.Flags |= noOwnerZOrder;
            Marshal.StructureToPtr(position,lp,false);
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int State, Flags, Color, Animation; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionData { public int Attribute; public nint Data; public int Size; }

    [DllImport("user32.dll")]
    private static extern bool SetWindowCompositionAttribute(nint window, ref CompositionData data);

    private void ApplyBlur()
    {
        var policy = new AccentPolicy { State = prefs.Blur ? 3 : 0 };
        var data = new CompositionData { Attribute = 19, Size = Marshal.SizeOf<AccentPolicy>() };
        data.Data = Marshal.AllocHGlobal(data.Size);
        try
        {
            Marshal.StructureToPtr(policy, data.Data, false);
            SetWindowCompositionAttribute(new WindowInteropHelper(this).Handle, ref data);
        }
        catch (EntryPointNotFoundException) { prefs.Blur = false; }
        finally { Marshal.FreeHGlobal(data.Data); }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayer(this);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(ResizeHitTest);
    }

    private nint ResizeHitTest(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int wmNcHitTest = 0x84;
        if (message != wmNcHitTest || (prefs.Locked && !originalBounds.HasValue) || WindowState != WindowState.Normal) return 0;
        return ResizeEdge(this,lParam,ref handled);
    }

    private static nint ResizeEdge(Window window,nint lParam,ref bool handled)
    {
        var point = window.PointFromScreen(new Point((short)lParam, (short)(lParam >> 16)));
        double right = window.ActualWidth - point.X, bottom = window.ActualHeight - point.Y;
        const int edge = 6, corner = 12;
        const int leftEdge=10, rightEdge=11, topEdge=12, topLeft=13, topRight=14;
        const int bottomEdge=15, bottomLeft=16, bottomRight=17;
        int hit = 0;
        if (point.X < corner && point.Y < corner) hit = topLeft;
        else if (right < corner && point.Y < corner) hit = topRight;
        else if (point.X < corner && bottom < corner) hit = bottomLeft;
        else if (right < corner && bottom < corner) hit = bottomRight;
        else if (point.X < edge) hit = leftEdge;
        else if (right < edge) hit = rightEdge;
        else if (point.Y < edge) hit = topEdge;
        else if (bottom < edge) hit = bottomEdge;
        handled = hit != 0;
        return hit;
    }

    private Rect? originalBounds;

    private void AdjustBounds()
    {
        originalBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
        ResizeMode = ResizeMode.CanResize;
        Adjust.Visibility = Visibility.Visible;
        SetTools(false);
        Bar.IsEnabled = false;
        Days.IsEnabled = false;
        Activate();
        Focus();
    }

    private void CancelBounds(object sender, RoutedEventArgs e)
    {
        if (originalBounds is not Rect saved) return;
        Left = saved.Left;
        Top = saved.Top;
        Width = saved.Width;
        Height = saved.Height;
        UpdateLayout();
        AcceptBounds(sender,e);
    }

    private void AcceptBounds(object sender, RoutedEventArgs e)
    {
        originalBounds = null;
        Adjust.Visibility = Visibility.Collapsed;
        SetTools(!prefs.AutoHide || Bar.IsMouseOver);
        Bar.IsEnabled = true;
        Days.IsEnabled = true;
        ResizeMode = prefs.Locked ? ResizeMode.NoResize : ResizeMode.CanResize;
        RememberBounds();
    }
}

