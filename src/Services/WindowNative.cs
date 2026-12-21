using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MyCalender;

public partial class MainWindow
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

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

