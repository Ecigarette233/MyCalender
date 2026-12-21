using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private sealed record NoteView(Window Sheet,TextBox Body,StackPanel Dates);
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
        if(noteViews.TryGetValue(id,out var view))
        {
            view.Sheet.Activate();
            view.Body.Focus();
            view.Body.CaretIndex=view.Body.Text.Length;
        }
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

    private NoteView CreateNote(Guid id)
    {
        var sheet=Sheet(this,"便签",246,264);
        sheet.WindowStartupLocation=WindowStartupLocation.Manual;
        sheet.ShowActivated=false;
        var frame=Frame(sheet,"便签",Button("×",()=>ChangeNote(id,true),"隐藏便签"));
        frame.Margin=new Thickness(10,6,10,10);
        var dates=new StackPanel();
        var header=new ScrollViewer { Content=dates,MaxHeight=84,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        DockPanel.SetDock(header,Dock.Top);
        frame.Children.Add(header);
        var body=new TextBox { TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(0,4,0,0),
            Background=Brushes.Transparent,BorderThickness=new Thickness(0) };
        frame.Children.Add(body);
        void Changed()
        {
            if(updatingNotes || closing) return;
            notesDirty=true;
            noteDelay.Stop();
            noteDelay.Start();
        }
        body.TextChanged+=(_,_)=>Changed();
        sheet.LocationChanged+=(_,_)=>Changed();
        sheet.Closing+=(_,e)=>
        {
            if(closing || updatingNotes) return;
            e.Cancel=true;
            Dispatcher.InvokeAsync(()=>ChangeNote(id,true));
        };
        return new NoteView(sheet,body,dates);
    }

    private bool SaveNote()
    {
        if(!notesDirty || closing) return true;
        noteDelay.Stop();
        var notes=agenda.Notes.Select(n=>noteViews.TryGetValue(n.Id,out var v)
            ? n with { Text=v.Body.Text,Left=v.Sheet.Left,Top=v.Sheet.Top } : n).ToList();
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
                    if(view.Body.Text!=note.Text) view.Body.Text=note.Text;
                    var offset=(i%6)*24;
                    double x=note.Left ?? (i==0 ? prefs.NoteLeft : null) ?? Left+ActualWidth-sheet.Width-offset;
                    double y=note.Top ?? (i==0 ? prefs.NoteTop : null) ?? Top+52+offset;
                    var dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
                    var area=System.Windows.Forms.Screen.FromPoint(
                        new System.Drawing.Point((int)(x*dpi),(int)(y*dpi))).WorkingArea;
                    sheet.Left=Clamp(x,area.Left/dpi,area.Right/dpi-sheet.Width);
                    sheet.Top=Clamp(y,area.Top/dpi,area.Bottom/dpi-sheet.Height);
                }
                sheet.Background=Paint(prefs.NoteColor,Math.Max(.05,prefs.NoteShade/100.0));
                view.Body.FontSize=prefs.NoteSize;
                view.Dates.Children.Clear();
                if(i==0)
                    foreach(var task in agenda.Tasks.Where(t=>t.Countdown && !t.Done).OrderBy(t=>t.Date))
                    {
                        int days=(task.Date-today).Days;
                        string left=days==0 ? "今天" : days<0 ? $"已过 {-days} 天" : $"还有 {days} 天";
                        view.Dates.Children.Add(Label(task.Title+"  ·  "+left,13,Accent));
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
