using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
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
        if(message is 0x7E or 0x1A) QueueDesktop(); // WM_DISPLAYCHANGE, WM_SETTINGCHANGE
        if (message != wmNcHitTest || !originalBounds.HasValue || WindowState != WindowState.Normal) return 0;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenRect
    {
        public int Left,Top,Right,Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd,out ScreenRect rect);

    // WM_MOVING supplies physical screen coordinates, even across monitors.
    private static void WidgetEdges(Window sheet,Func<IEnumerable<Window>> neighbors,Func<bool> snap,Action finished,int snapGap)
    {
        DesktopLayer(sheet);
        var source=HwndSource.FromHwnd(new WindowInteropHelper(sheet).Handle);
        source?.AddHook((nint hwnd,int message,nint wp,nint lp,ref bool handled)=>{
            const int hitTest=0x84,moving=0x216,exitSizeMove=0x232;
            if(sheet.ResizeMode==ResizeMode.NoResize) return IntPtr.Zero;
            if(message==hitTest) return ResizeEdge(sheet,lp,ref handled);
            if(message==exitSizeMove) sheet.Dispatcher.InvokeAsync(finished);
            if(message!=moving || !snap() || (Keyboard.Modifiers & ModifierKeys.Shift)!=0) return IntPtr.Zero;
            var rect=Marshal.PtrToStructure<ScreenRect>(lp);
            if(!SnapEdges(sheet,ref rect,neighbors(),snapGap)) return IntPtr.Zero;
            Marshal.StructureToPtr(rect,lp,false);
            handled=true;
            return new IntPtr(1);
        });
    }

    private static bool SnapEdges(Window sheet,ref ScreenRect rect,IEnumerable<Window> neighbors,int snapGap)
    {
        double scale=System.Windows.Media.VisualTreeHelper.GetDpi(sheet).DpiScaleX;
        int gap=(int)Math.Round(snapGap*scale),limit=(int)Math.Round(12*scale);
        int dx=limit+1,dy=limit+1;
        static void Near(ref int best,int delta)
        {
            if(Math.Abs(delta)<Math.Abs(best)) best=delta;
        }
        foreach(var other in neighbors)
        {
            if(other==sheet || !other.IsVisible ||
                !GetWindowRect(new WindowInteropHelper(other).Handle,out var target)) continue;
            if(rect.Left>target.Right+gap+limit || rect.Right<target.Left-gap-limit ||
               rect.Top>target.Bottom+gap+limit || rect.Bottom<target.Top-gap-limit) continue;
            Near(ref dx,target.Left-rect.Left);
            Near(ref dx,target.Right-rect.Right);
            Near(ref dx,target.Right+gap-rect.Left);
            Near(ref dx,target.Left-gap-rect.Right);
            Near(ref dy,target.Top-rect.Top);
            Near(ref dy,target.Bottom-rect.Bottom);
            Near(ref dy,target.Bottom+gap-rect.Top);
            Near(ref dy,target.Top-gap-rect.Bottom);
        }
        if(dx>limit) dx=0;
        if(dy>limit) dy=0;
        rect.Left+=dx; rect.Right+=dx;
        rect.Top+=dy; rect.Bottom+=dy;
        return dx!=0 || dy!=0;
    }

    private Placement? originalBounds;

    private void AdjustBounds()
    {
        if (originalBounds.HasValue) return;
        originalBounds = Capture(this);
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
        if (originalBounds is not Placement saved) return;
        FinishAdjustment();
        Place(this,saved);
        UpdateLayout();
    }

    private void AcceptBounds(object sender, RoutedEventArgs e)
    {
        if(!SameDesktop()) return;
        FinishAdjustment();
        RememberBounds();
    }

    private void FinishAdjustment()
    {
        originalBounds = null;
        Adjust.Visibility = Visibility.Collapsed;
        SetTools(!prefs.AutoHide || Bar.IsMouseOver);
        Bar.IsEnabled = true;
        Days.IsEnabled = true;
        ResizeMode = ResizeMode.NoResize;
    }
}

