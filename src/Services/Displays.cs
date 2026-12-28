using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace MyCalender;

internal static class Displays
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string name,int index,ref Device info,int flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint CreateWindowEx(int ex,string type,string? title,uint style,
        int x,int y,int width,int height,nint owner,nint menu,nint instance,nint param);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private static int Dpi(Rect work)
    {
        // Query a hidden, unowned native window on the destination before moving any visible UI.
        var handle=CreateWindowEx(0,"STATIC",null,0x80000000,(int)work.X,(int)work.Y,1,1,0,0,0,0);
        if(handle==0) return 0;
        try { return (int)GetDpiForWindow(handle); }
        catch(EntryPointNotFoundException) { return 96; }
        finally { DestroyWindow(handle); }
    }

    public static Display[] Read()
    {
        var result=new List<Display>();
        using var hash=SHA256.Create();
        foreach(var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var b=screen.Bounds;
            var a=screen.WorkingArea;
            if(a.Width<=0 || a.Height<=0) return [];
            var work=new Rect(a.X,a.Y,a.Width,a.Height);
            int dpi=Dpi(work);
            if(dpi==0) return [];
            var info=new Device { Size=Marshal.SizeOf<Device>() };
            string id=screen.DeviceName;
            if(EnumDisplayDevices(screen.DeviceName,0,ref info,1) && !string.IsNullOrEmpty(info.Id))
                id=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(info.Id)),0,8).Replace("-","");
            if(result.Any(s=>s.Id==id)) id=screen.DeviceName;
            result.Add(new Display(id,new Rect(b.X,b.Y,b.Width,b.Height),work,dpi,screen.Primary));
        }
        return result.Any(s=>s.Primary) ? result.OrderBy(s=>s.Id,StringComparer.Ordinal).ToArray() : [];
    }
}
