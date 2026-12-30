using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MyCalender;

public partial class MainWindow
{
    private void CheckDisplays()
    {
        Check(displays.Length>0 && PrimaryScreen.Id!="default" &&
            PrimaryScreen.Dpi>0 && layout.Windows.ContainsKey(Guid.Empty),"native display discovery");
        var laptop=new Display("laptop",new Rect(0,0,1920,1080),new Rect(0,0,1920,1020),144,true);
        var monitor=new Display("desk",new Rect(-2560,-360,2560,1440),new Rect(-2560,-360,2560,1400),96,false);
        Display[] extended=[laptop,monitor];
        var minimum=new Size(460,360);
        var odd=laptop with { Work=new Rect(0,0,1001,777) };
        var edge=odd.Capture(699.5,610.5,201,111).Fit(odd,new Size(160,96),false);
        Check(edge.BottomRight==odd.Work.BottomRight,"fractional DPI rounding keeps widgets inside the work area");
        var settings=new Settings();
        var dual=DisplayLayout.Select(settings.Layouts,extended);
        var calendar=monitor.Capture(-2432,-290,2304,1260);
        var id=Guid.NewGuid();
        var note=monitor.Capture(-300,800,300,240);
        dual.Windows.Add(Guid.Empty,calendar);
        dual.Windows.Add(id,note);
        Check(DisplayLayout.Best(extended,new Rect(-1200,10,1500,640))==monitor &&
            DisplayLayout.Best(extended,new Rect(6000,10,120,100))==laptop,"largest overlap and missing monitor fallback");
        Check(calendar.Fit(monitor,minimum,true)==new Rect(-2432,-290,2304,1260),
            "negative coordinates and original display dimensions");
        var solo=DisplayLayout.Select(settings.Layouts,[laptop]);
        Check(solo.Windows[Guid.Empty].Fit(laptop,minimum,true)==new Rect(96,51,1728,918),
            "calendar scales to laptop work area at 150 percent");
        Check(solo.Windows[id].Fit(laptop,new Size(160,96),false)==new Rect(1470,660,450,360),
            "widget keeps logical size and bottom right anchor");
        solo.Windows[id]=laptop.Capture(75,75,205,100);
        var changed=monitor with { Bounds=new Rect(1920,0,2560,1440),Work=new Rect(1920,0,2560,1360) };
        var again=DisplayLayout.Select(settings.Layouts,[changed,laptop]);
        Check(again==dual && again.Windows[id]==note && note.Fit(changed,new Size(160,96),false)==new Rect(4180,1120,300,240),
            "reconnect after reorder and taskbar change restores the desk profile");
        var scaled=DisplayLayout.Select(settings.Layouts,[monitor with { Dpi=120 },laptop]);
        Check(scaled!=dual && DisplayLayout.Select(settings.Layouts,[monitor with { Id="other" },laptop])!=dual,
            "DPI and same-resolution monitor identities are distinct");
        var portrait=monitor with { Bounds=new Rect(0,-2560,1440,2560),Work=new Rect(0,-2560,1440,2520),Dpi=192 };
        var vertical=DisplayLayout.Select(settings.Layouts,[portrait,laptop]);
        Check(vertical!=dual && portrait.Work.Contains(calendar.Fit(portrait,minimum,true)) &&
            portrait.Work.Contains(monitor.Capture(-5000,9999,1800,1000).Fit(portrait,new Size(160,96),false)),
            "portrait and oversized widgets remain visible at 200 percent");
        var path=Path.Combine(Storage.Folder,"display-test.json");
        dual.Windows[Guid.NewGuid()]=default;
        Storage.Save(path,settings);
        var reloaded=Storage.Parse<Settings>(path);
        var restored=DisplayLayout.Select(reloaded.Layouts,extended);
        Check(restored.Windows.Count==2 && restored.Windows[Guid.Empty]==calendar && restored.Windows[id]==note,
            "layout round trip discards only invalid entries");
        for(int i=0;i<20;i++)
        {
            DisplayLayout.Select(reloaded.Layouts,[laptop with { Dpi=96+i }]);
            DisplayLayout.Select(reloaded.Layouts,extended);
        }
        Check(reloaded.Layouts.Count==DisplayLayout.Limit && reloaded.Layouts[0].Windows[id]==note,
            "layout history is bounded and repeated switching has no drift");
        var actual=displays;
        AdjustBounds();
        ApplyDesktop([PrimaryScreen with { Id="during-adjustment" }]);
        Check(!originalBounds.HasValue && ResizeMode==ResizeMode.NoResize,"switch cancels unconfirmed adjustment");
        ApplyDesktop(actual);
    }

    private void CheckUnifiedLayout(Guid photoId)
    {
        var goal=new Goal(Guid.NewGuid(),today.AddDays(15),"测试",new CardStyle { Locked=true });
        var previous=agenda;
        Commit(agenda with { Goals=[goal] });
        var card=goalViews[goal.Id];
        var photo=noteViews[photoId].Sheet;
        var note=noteViews.First(n=>n.Key!=photoId).Value.Sheet;
        var windows=new[]{this,photo,note,card};
        var bounds=windows.Select(Pixels).ToArray();
        var modes=windows.Select(w=>w.ResizeMode).ToArray();
        var contents=File.ReadAllBytes(Storage.Items);
        AdjustBounds();
        Check(adjustingCards.Count==goalViews.Count+noteViews.Count &&
            windows.All(w=>w.ResizeMode==ResizeMode.CanResize),"layout includes locked goal, photo, notes and calendar");
        Snapshot(this,"adjusting");
        TestSnap(photo,card,v=>prefs.PictureSnap=v);
        foreach(var w in windows)
        {
            w.Width=w.Width>500 ? w.Width-38 : w.Width+22;
            w.UpdateLayout();
            FinishMove(w);
        }
        Check(!notesDirty && File.ReadAllBytes(Storage.Items).SequenceEqual(contents),"dragging does not autosave a draft layout");
        void Press(Window sheet,Key key) => sheet.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(sheet),0,key) { RoutedEvent=Keyboard.PreviewKeyDownEvent });
        Press(photo,Key.Escape);
        Check(windows.Select(Pixels).SequenceEqual(bounds) && windows.Select(w=>w.ResizeMode).SequenceEqual(modes),
            "cancel restores every placement and lock");
        AdjustBounds();
        card.Width+=17;
        card.UpdateLayout();
        var resized=Pixels(card);
        Press(card,Key.Enter);
        var saved=Storage.Parse<Settings>(Storage.Options).Layouts.First().Windows;
        Check(resized!=bounds[3] && Pixels(card)==resized && card.ResizeMode==ResizeMode.NoResize &&
            saved[goal.Id]==Capture(card) && saved[photoId]==Capture(photo) && File.ReadAllBytes(Storage.Items).SequenceEqual(contents),
            "save layout for this desktop only, without modifying card data");
        var screens=displays;
        AdjustBounds();
        card.Width+=32;
        card.UpdateLayout();
        ApplyDesktop([PrimaryScreen with { Id="switch-with-cards" }]);
        ApplyDesktop(screens);
        Check(adjustingCards.Count==0 && !originalBounds.HasValue && Pixels(card)==resized &&
            card.ResizeMode==ResizeMode.NoResize,"display change discards draft card positions");
        Commit(previous);
    }

    private void CheckDisplaySwitch(Guid id,Window note,TextBox editor)
    {
        var before=File.ReadAllBytes(Storage.Items);
        var old=displays;
        var rect=Pixels(note);
        var original=layout;
        var simulation=PrimaryScreen with { Id="simulated",Work=new Rect(PrimaryScreen.Work.Location,
            new Size(PrimaryScreen.Work.Width*.85,PrimaryScreen.Work.Height*.85)) };
        ApplyDesktop([simulation]);
        UpdateLayout();
        Check(simulation.Work.Contains(Pixels(this)) && simulation.Work.Contains(Pixels(note)),
            "switch recovers calendar and open note");
        ApplyDesktop(old);
        UpdateLayout();
        Check(layout==original && Pixels(note)==rect && noteViews[id].Sheet==note &&
            Controls<TextBox>(note).Single()==editor && editor.CaretIndex==4 &&
            File.ReadAllBytes(Storage.Items).SequenceEqual(before),"restore keeps editor focus state and agenda bytes intact");
    }
}
