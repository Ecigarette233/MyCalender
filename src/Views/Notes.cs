using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private sealed record NoteView(Window Sheet,NoteList Body,StackPanel Dates,Button Pin);
    private readonly Dictionary<Guid,NoteView> noteViews=[];
    private readonly DispatcherTimer noteDelay=new() { Interval=TimeSpan.FromMilliseconds(650) };
    private bool updatingNotes;
    private bool notesDirty;

    private void NotesClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=(FrameworkElement)sender,Placement=PlacementMode.Bottom };
        MenuItem(menu,"新建便签",NewNote,!privateMode);
        MenuItem(menu,"便签设置",()=>Preferences(3));
        MenuItem(menu,"便签管理",ManageNotes,!privateMode);
        menu.IsOpen=true;
    }

    private void NewNote()
    {
        if(privateMode || !SaveNote()) return;
        var note=new StickyNote();
        if(Commit(agenda with { Notes=[..agenda.Notes,note] })) RevealNote(note.Id);
    }

    private void RevealNote(Guid id)
    {
        if(!prefs.Notes) { prefs.Notes=true; DelaySettings(); UpdateNotes(); }
        if(noteViews.TryGetValue(id,out var view)) view.Sheet.Activate();
    }

    private bool ChangeNote(Guid id,bool hidden,bool delete=false)
    {
        if(!SaveNote()) return false;
        var notes=agenda.Notes.ToList();
        int position=notes.FindIndex(n=>n.Id==id);
        if(position<0) return false;
        if(delete) notes.RemoveAt(position);
        else if(notes[position].Hidden==hidden) return true;
        else notes[position]=notes[position] with { Hidden=hidden };
        return Commit(agenda with { Notes=notes });
    }

    private static void SetPin(Window sheet,Button pin,bool pinned)
    {
        sheet.Topmost=pinned;
        ((System.Windows.Shapes.Path)pin.Content).Fill=pinned ? pin.Foreground : Brushes.Transparent;
        pin.ToolTip=pinned ? "取消置顶" : "置顶便签";
    }

    private NoteView CreateNote(Guid id)
    {
        var sheet=Sheet(this,"便签",218,322);
        sheet.WindowStartupLocation=WindowStartupLocation.Manual;
        sheet.ShowActivated=false;
        sheet.BorderThickness=new Thickness(0);
        var frame=new DockPanel();
        sheet.Content=frame;
        var bar=new Grid { Height=32, Background=Paint("#809AAC",.25) };
        bar.MouseLeftButtonDown+=(_,e)=>{ if(e.LeftButton==MouseButtonState.Pressed) sheet.DragMove(); };
        DockPanel.SetDock(bar,Dock.Top);
        frame.Children.Add(bar);
        var pin=new Button { HorizontalAlignment=HorizontalAlignment.Left,
            Content=new System.Windows.Shapes.Path { Stroke=Brushes.White,StrokeThickness=1.15,
                Data=Geometry.Parse("M2,1 H12 M4,1 V7 L2,9 V10 H12 V9 L10,7 V1 Z M7,10 V14") } };
        pin.Click+=(_,_)=>{
            SetPin(sheet,pin,!sheet.Topmost);
            Changed();
        };
        var gear=new Button { Content="\uE713",ToolTip="便签菜单",HorizontalAlignment=HorizontalAlignment.Right };
        gear.Click+=(_,_)=>{
            var menu=new ContextMenu { PlacementTarget=gear, Placement=PlacementMode.Bottom, HorizontalOffset=-124 };
            MenuItem(menu,"新建便签",NewNote);
            MenuItem(menu,"便签设置",()=>Preferences(3));
            MenuItem(menu,"便签管理",ManageNotes);
            menu.Items.Add(new Separator());
            MenuItem(menu,"隐藏这张便签",()=>ChangeNote(id,true));
            menu.IsOpen=true;
        };
        foreach(var button in new[]{pin,gear})
        {
            button.FontFamily=new FontFamily("Segoe MDL2 Assets");
            button.Width=button.Height=32;
            button.HorizontalContentAlignment=HorizontalAlignment.Center;
            button.FontSize=14;
            button.Padding=new Thickness(0);
            bar.Children.Add(button);
        }
        var body=new NoteList(Changed);
        var paper=new DockPanel { Background=Brushes.Transparent,Margin=new Thickness(4,3,4,5) };
        frame.Children.Add(paper);
        var dates=new StackPanel();
        var header=new ScrollViewer { Content=dates,MaxHeight=84,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        DockPanel.SetDock(header,Dock.Top);
        paper.Children.Add(header);
        var scroll=new ScrollViewer { Content=body,Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        paper.Children.Add(scroll);
        body.VerticalAlignment=VerticalAlignment.Top;
        scroll.PreviewMouseLeftButtonDown+=(_,e)=>{
            var point=e.GetPosition(body);
            if(point.Y<body.ActualHeight || point.X>=body.ActualWidth) return;
            body.EndEdit();
            if(e.ClickCount==2) { body.EditLast(); e.Handled=true; }
        };
        void Changed()
        {
            if(updatingNotes || closing) return;
            notesDirty=true;
            noteDelay.Stop();
            noteDelay.Start();
        }
        sheet.LocationChanged+=(_,_)=>Changed();
        sheet.Closing+=(_,e)=>
        {
            if(closing || updatingNotes) return;
            e.Cancel=true;
            Dispatcher.InvokeAsync(()=>ChangeNote(id,true));
        };
        return new NoteView(sheet,body,dates,pin);
    }

    private bool SaveNote()
    {
        if(!notesDirty || closing) return true;
        noteDelay.Stop();
        var notes=agenda.Notes.Select(n=>{
            if(!noteViews.TryGetValue(n.Id,out var v)) return n;
            var done=v.Body.CheckedLines;
            return n with { Text=v.Body.Text,Left=v.Sheet.Left,Top=v.Sheet.Top,Pinned=v.Sheet.Topmost,
                CheckedLines=n.CheckedLines.SequenceEqual(done) ? n.CheckedLines : done };
        }).ToList();
        notesDirty=false;
        if(notes.SequenceEqual(agenda.Notes) || Commit(agenda with { Notes=notes })) return true;
        notesDirty=true;
        return false;
    }

    private void UpdateNotes()
    {
        if(closing || !IsLoaded || updatingNotes) return;
        updatingNotes=true;
        try
        {
            var visible=agenda.Notes.Where(n=>prefs.Notes && !privateMode && !n.Hidden).ToArray();
            foreach(var id in noteViews.Keys.Except(visible.Select(n=>n.Id)).ToArray())
            {
                if(notesDirty) { noteViews[id].Sheet.Hide(); continue; }
                noteViews[id].Sheet.Close();
                noteViews.Remove(id);
            }
            for(int i=0;i<visible.Length;i++)
            {
                var note=visible[i];
                bool create=!noteViews.TryGetValue(note.Id,out var view);
                if(view==null) noteViews[note.Id]=view=CreateNote(note.Id);
                var sheet=view.Sheet;
                if(create || !notesDirty)
                {
                    view.Body.Load(note);
                    SetPin(sheet,view.Pin,note.Pinned);
                    var offset=(i%6)*24;
                    double x=note.Left ?? (i==0 ? prefs.NoteLeft : null) ?? Left+ActualWidth-sheet.Width-offset;
                    double y=note.Top ?? (i==0 ? prefs.NoteTop : null) ?? Top+52+offset;
                    var dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
                    var area=System.Windows.Forms.Screen.FromPoint(
                        new System.Drawing.Point((int)(x*dpi),(int)(y*dpi))).WorkingArea;
                    sheet.Left=Clamp(x,area.Left/dpi,area.Right/dpi-sheet.Width);
                    sheet.Top=Clamp(y,area.Top/dpi,area.Bottom/dpi-sheet.Height);
                }
                var paper=Paint(prefs.NoteColor,Math.Max(.05,prefs.NoteShade/100.0));
                sheet.Background=paper;
                var color=paper.Color;
                var ink=color.R*.299+color.G*.587+color.B*.114>155 ? Paint("#343638") : Brushes.White;
                view.Body.Format(prefs.NoteSize,ink);
                view.Dates.Children.Clear();
                if(i==0)
                    foreach(var task in agenda.Tasks.Where(t=>t.Countdown && !t.Done).OrderBy(t=>t.Date))
                    {
                        int days=(task.Date-today).Days;
                        string left=days==0 ? "今天" : days<0 ? $"已过 {-days} 天" : $"还有 {days} 天";
                        view.Dates.Children.Add(Label(task.Title+"  ·  "+left,13,ink));
                    }
                if(!sheet.IsVisible) sheet.Show();
            }
        }
        finally { updatingNotes=false; }
    }

    private void ManageNotes()
    {
        if(privateMode || !SaveNote()) return;
        var window=Sheet(this,"便签管理",424,412);
        var frame=Frame(window,window.Title);
        var add=Button("＋  新建便签",()=>{window.Close();NewNote();});
        add.Foreground=Accent;
        DockPanel.SetDock(add,Dock.Bottom);
        frame.Children.Add(add);
        var list=new StackPanel();
        frame.Children.Add(new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        void Refresh()
        {
            list.Children.Clear();
            if(agenda.Notes.Count==0) list.Children.Add(Label("还没有便签",13,Muted));
            foreach(var note in agenda.Notes)
            {
                void Show()
                {
                    if(!ChangeNote(note.Id,false)) return;
                    window.Close();
                    RevealNote(note.Id);
                }
                var row=new DockPanel { Background=UI.Panel,Margin=new Thickness(0,0,0,2) };
                var remove=Button("删除",()=>
                {
                    if(MessageBox.Show(window,"删除这张便签？可在日历中按 Ctrl+Z 撤销。","MyCalender",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes &&
                        ChangeNote(note.Id,true,true)) Refresh();
                });
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                bool hidden=note.Hidden || !prefs.Notes;
                var toggle=Button(hidden ? "显示" : "隐藏",()=>
                {
                    if(hidden) Show();
                    else if(ChangeNote(note.Id,true)) Refresh();
                });
                DockPanel.SetDock(toggle,Dock.Right);
                row.Children.Add(toggle);
                var open=Button("",Show);
                string title=note.Text.Trim().Split(['\r','\n'],2)[0];
                open.Content=Label(title.Length==0 ? "空白便签" : title);
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                row.Children.Add(open);
                list.Children.Add(row);
            }
        }
        Refresh();
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)window.Close();};
        window.ShowDialog();
    }
}
