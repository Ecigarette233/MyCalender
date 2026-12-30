using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace MyCalender;

// Origins are virtual-desktop pixels. Sizes and offsets in saved layouts are local DIPs.
internal sealed record Display(string Id, Rect Bounds, Rect Work, int Dpi, bool Primary)
{
    public double Scale => Dpi/96d;
    public double Width => Work.Width/Scale;
    public double Height => Work.Height/Scale;

    public Placement Capture(double x,double y,double width,double height) =>
        new(Id,Width,Height,(x-Work.X)/Scale,(y-Work.Y)/Scale,width,height);
}

internal readonly record struct Placement(string Screen,double WorkWidth,double WorkHeight,
    double X,double Y,double Width,double Height)
{
    public bool Valid() => !string.IsNullOrEmpty(Screen) && WorkWidth is >=1 and <=1000000 &&
        WorkHeight is >=1 and <=1000000 && Width is >0 and <=1000000 && Height is >0 and <=1000000 &&
        Math.Abs(X)<=1000000 && Math.Abs(Y)<=1000000;

    public Rect Fit(Display target,Size minimum,bool calendar)
    {
        double w=target.Width,h=target.Height;
        double scale=calendar ? 1 : Math.Min(1,Math.Min(w/Width,h/Height));
        double width=Math.Max(minimum.Width,Math.Min(w,calendar ? Width*w/WorkWidth : Width*scale));
        double height=Math.Max(minimum.Height,Math.Min(h,calendar ? Height*h/WorkHeight : Height*scale));
        // Preserve the relative distance between the two possible edge positions.
        static double Offset(double value,double before,double after) =>
            after<=0 ? 0 : before<=0 ? after/2 : Math.Max(0,Math.Min(1,value/before))*after;
        // Anchor in the remaining whole pixels so rounding cannot leave a gap or overhang.
        double pw=Math.Round(width*target.Scale),ph=Math.Round(height*target.Scale);
        double left=Math.Round(Offset(X,WorkWidth-Width,target.Work.Width-pw));
        double top=Math.Round(Offset(Y,WorkHeight-Height,target.Work.Height-ph));
        return new Rect(target.Work.X+left,target.Work.Y+top,pw,ph);
    }
}

internal sealed record DisplayLayout(string Key,Dictionary<Guid,Placement> Windows)
{
    public const int Limit=8;

    public static DisplayLayout Select(List<DisplayLayout> layouts, Display[] screens)
    {
        // Reordering screens or moving the taskbar changes coordinates, not the identity of a layout.
        var key=string.Join("|",screens.Select(s=>$"{s.Id}:{s.Bounds.Width}x{s.Bounds.Height}@{s.Dpi}")
            .OrderBy(x=>x,StringComparer.Ordinal));
        var current=layouts.FirstOrDefault(l=>l.Key==key) ?? new DisplayLayout(key,[]);
        if(layouts.FirstOrDefault()==current) return current;
        if(layouts.Count>0)
            foreach(var pair in layouts[0].Windows)
                if(!current.Windows.ContainsKey(pair.Key)) current.Windows.Add(pair.Key,pair.Value);
        layouts.Remove(current);
        layouts.Insert(0,current);
        if(layouts.Count>Limit) layouts.RemoveRange(Limit,layouts.Count-Limit);
        return current;
    }

    public static Display Best(Display[] screens,Rect pixels)
    {
        double largest=0;
        var result=screens.First(s=>s.Primary);
        foreach(var screen in screens)
        {
            var overlap=Rect.Intersect(screen.Bounds,pixels);
            if(overlap.IsEmpty || overlap.Width*overlap.Height<=largest) continue;
            result=screen;
            largest=overlap.Width*overlap.Height;
        }
        return result;
    }
}
