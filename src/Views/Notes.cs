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
    private sealed record NoteView(Window Sheet,NoteList Body,Button Pin,Action<bool> Layout);
    private readonly Dictionary<Guid,NoteView> noteViews=[];
    private readonly DispatcherTimer noteDelay=new() { Interval=TimeSpan.FromMilliseconds(650) };
    private bool updatingNotes;
    private bool notesDirty;

    private void NotesClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=(FrameworkElement)sender,Placement=PlacementMode.Bottom };
        MenuItem(menu,"新建便签",NewNote,!privateMode);
        MenuItem(menu,"新建图片便签",()=>ChoosePicture(this),!privateMode);
        MenuItem(menu,"粘贴为图片便签",()=>PastePicture(this,null,true),!privateMode,"Ctrl+V");
        MenuItem(menu,"管理便签",ManageNotes,!privateMode);
        MenuItem(menu,"便签设置",()=>Preferences(SettingsPage.Notes));
        menu.IsOpen=true;
    }

    private void NewNote()
    {
        AddNote(new StickyNote { Locked=prefs.NoteLocked });
    }

    private void AddNote(StickyNote note)
    {
        if(privateMode || !SaveNote()) return;
        if(Commit(agenda with { Notes=[..agenda.Notes,note] })) RevealNote(note.Id);
    }

    private void RevealNote(Guid id)
    {
        if(!prefs.Notes) { prefs.Notes=true; DelaySettings(); UpdateNotes(); }
        if(noteViews.TryGetValue(id,out var view)) view.Sheet.Activate();
    }

    private bool ChangeNote(Guid id,Func<StickyNote,StickyNote?> edit)
    {
        if(!SaveNote()) return false;
        var notes=agenda.Notes.ToList();
        int position=notes.FindIndex(n=>n.Id==id);
        if(position<0) return false;
        var next=edit(notes[position]);
        if(next==notes[position]) return true;
        if(next==null) notes.RemoveAt(position);
        else notes[position]=next;
        return Commit(agenda with { Notes=notes });
    }

    private ContextMenu NoteMenu(Guid id)
    {
        var note=agenda.Notes.First(n=>n.Id==id);
        var sheet=noteViews[id].Sheet;
        var menu=new ContextMenu();
        MenuItem(menu,"插入图片",()=>ChoosePicture(sheet,id));
        MenuItem(menu,"粘贴图片",()=>PastePicture(sheet,id,true),shortcut:"Ctrl+V");
        if(noteViews[id].Body.Photo)
        {
            MenuItem(menu,"添加文字",()=>noteViews[id].Body.EditLast());
            MenuItem(menu,note.HideTitle ? "显示标题栏" : "隐藏标题栏",()=>ToggleNoteHeader(id));
        }
        menu.Items.Add(new Separator());
        MenuItem(menu,"新建便签",NewNote);
        MenuItem(menu,"管理便签",ManageNotes);
        MenuItem(menu,"便签设置",()=>Preferences(SettingsPage.Notes));
        menu.Items.Add(new Separator());
        var styles=new MenuItem { Header="列表样式" };
        menu.Items.Add(styles);
        void Option(string title,NoteMarker marker)
        {
            var item=MenuItem(styles,title,()=>ChangeNote(id,n=>n with { Marker=marker }));
            item.IsChecked=note.Marker==marker;
            item.Icon=new System.Windows.Shapes.Path {
                Data=Geometry.Parse("M1 5 L5 9 L12 1"),Stroke=Accent,StrokeThickness=1.3,
                Margin=new Thickness(0,0,9,0),Visibility=item.IsChecked ? Visibility.Visible : Visibility.Hidden
            };
        }
        Option("无项目符号",NoteMarker.None);
        Option("无序列表",NoteMarker.Bullet);
        Option("有序列表",NoteMarker.Numbered);
        var checks=MenuItem(menu,"显示勾选框",()=>ChangeNote(id,n=>n with { ShowChecks=!n.ShowChecks }),
            shortcut:note.ShowChecks ? "开" : "关");
        checks.IsCheckable=true;
        checks.IsChecked=note.ShowChecks;
        menu.Items.Add(new Separator());
        MenuItem(menu,note.Locked ? "解锁位置和大小" : "锁定位置和大小",
            ()=>ChangeNote(id,n=>n with { Locked=!n.Locked,Left=sheet.Left,Top=sheet.Top }));
        MenuItem(menu,"隐藏这张便签",()=>ChangeNote(id,n=>n with { Hidden=true }));
        return menu;
    }

    private static void SetPin(Window sheet,Button pin,bool pinned)
    {
        sheet.Topmost=pinned;
        ((System.Windows.Shapes.Path)pin.Content).Fill=pinned ? pin.Foreground : Brushes.Transparent;
        pin.ToolTip=pinned ? "取消置顶" : "置顶便签";
    }

    private NoteView CreateNote(StickyNote note)
    {
        var id=note.Id;
        Action? layoutChanged=null;
        var sheet=Sheet(this,"便签",note.Width,note.Height);
        sheet.MinWidth=StickyNote.MinWidth;
        sheet.MinHeight=StickyNote.MinHeight;
        sheet.SourceInitialized+=(_,_)=>WidgetEdges(sheet,()=>noteViews.Values.Select(v=>v.Sheet),
            ()=>prefs.NoteSnap,Changed);
        sheet.WindowStartupLocation=WindowStartupLocation.Manual;
        sheet.ShowActivated=false;
        sheet.BorderThickness=new Thickness(0);
        var frame=new Grid();
        sheet.Content=frame;
        var bar=new Grid { Height=32, VerticalAlignment=VerticalAlignment.Top,Background=Paint("#809AAC",.25) };
        bar.MouseLeftButtonDown+=(_,e)=>{
            if (e.LeftButton==MouseButtonState.Pressed && !agenda.Notes.First(n=>n.Id==id).Locked)
                sheet.DragMove();
        };
        var pin=new Button { HorizontalAlignment=HorizontalAlignment.Left,
            Content=new System.Windows.Shapes.Path { Stroke=Brushes.White,StrokeThickness=1.15,
                Data=Geometry.Parse("M2,1 H12 M4,1 V7 L2,9 V10 H12 V9 L10,7 V1 Z M7,10 V14") } };
        pin.Click+=(_,_)=>{
            SetPin(sheet,pin,!sheet.Topmost);
            Changed();
        };
        var gear=new Button { Content="\uE713",ToolTip="便签菜单",HorizontalAlignment=HorizontalAlignment.Right };
        gear.Click+=(_,_)=>{
            var menu=NoteMenu(id);
            menu.PlacementTarget=gear;
            menu.Placement=PlacementMode.Bottom;
            menu.HorizontalOffset=-124;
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
        var body=new NoteList(Changed) { ShowPicture=key=>PreviewPicture(sheet,key), ToggleHeader=()=>ToggleNoteHeader(id) };
        var paper=new DockPanel { Background=Brushes.Transparent,Margin=new Thickness(4,3,4,5) };
        frame.Children.Add(paper);
        var scroll=new ScrollViewer { Content=body,Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        paper.Children.Add(scroll);
        frame.Children.Add(bar);
        body.VerticalAlignment=VerticalAlignment.Top;
        bool hideTitle=note.HideTitle;
        bool wasPhoto=note.Photo;
        layoutChanged=()=>{ if(wasPhoto!=body.Photo) Layout(hideTitle); };
        void Layout(bool hide)
        {
            hideTitle=hide;
            bool photo=wasPhoto=body.Photo;
            bar.Visibility=photo && hide ? Visibility.Collapsed : Visibility.Visible;
            paper.Margin=photo ? new Thickness(0,hide ? 0 : 32,0,0) : new Thickness(4,35,4,5);
            scroll.VerticalScrollBarVisibility=photo ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            body.FitPhoto(scroll.ActualHeight);
        }
        scroll.SizeChanged+=(_,_)=>body.FitPhoto(scroll.ActualHeight);
        PictureInput(sheet,id,body);
        sheet.MouseLeftButtonDown+=(_,e)=>{
            if(hideTitle && body.Photo && e.ClickCount==1 && e.LeftButton==MouseButtonState.Pressed &&
                sheet.ResizeMode!=ResizeMode.NoResize) sheet.DragMove();
        };
        scroll.PreviewMouseLeftButtonDown+=(_,e)=>{
            var point=e.GetPosition(body);
            if(point.Y<body.ActualHeight || point.X>=body.ActualWidth) return;
            body.EndEdit();
            if(e.ClickCount==2) { body.EditLast(); e.Handled=true; }
        };
        void Changed()
        {
            if(updatingNotes || closing) return;
            layoutChanged?.Invoke();
            notesDirty=true;
            noteDelay.Stop();
            noteDelay.Start();
        }
        sheet.Closing+=(_,e)=>
        {
            if(closing || updatingNotes) return;
            e.Cancel=true;
            Dispatcher.InvokeAsync(()=>ChangeNote(id,n=>n with { Hidden=true }));
        };
        return new NoteView(sheet,body,pin,Layout);
    }

    private bool SaveNote()
    {
        if(!notesDirty || closing) return true;
        noteDelay.Stop();
        var notes=agenda.Notes.Select(n=>{
            if(!noteViews.TryGetValue(n.Id,out var v)) return n;
            var done=v.Body.CheckedLines;
            var pictures=v.Body.Pictures;
            return n with { Text=v.Body.Text,Left=v.Sheet.Left,Top=v.Sheet.Top,Pinned=v.Sheet.Topmost,
                Width=v.Sheet.Width,Height=v.Sheet.Height,
                Pictures=n.Pictures.SequenceEqual(pictures) ? n.Pictures : pictures,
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
                if(view==null) noteViews[note.Id]=view=CreateNote(note);
                var sheet=view.Sheet;
                if(create || !notesDirty)
                {
                    view.Body.Load(note);
                    view.Layout(note.HideTitle);
                    SetPin(sheet,view.Pin,note.Pinned);
                    sheet.ResizeMode=note.Locked ? ResizeMode.NoResize : ResizeMode.CanResize;
                    sheet.Width=Math.Min(note.Width,SystemParameters.WorkArea.Width);
                    sheet.Height=Math.Min(note.Height,SystemParameters.WorkArea.Height);
                    var offset=(i%6)*24;
                    double x=note.Left ?? (i==0 ? prefs.NoteLeft : null) ?? Left+ActualWidth-sheet.Width-offset;
                    double y=note.Top ?? (i==0 ? prefs.NoteTop : null) ?? Top+52+offset;
                    PositionWidget(sheet,x,y);
                }
                var paper=Paint(prefs.NoteColor,Math.Max(.05,prefs.NoteShade/100.0));
                sheet.Background=view.Body.Photo && note.HideTitle ? Paint("#000000",.005) : paper;
                view.Body.Format(prefs.NoteSize,WidgetInk(paper.Color));
                if(!sheet.IsVisible) sheet.Show();
            }
        }
        finally { updatingNotes=false; }
    }

    private void ManageNotes()
    {
        if(privateMode || !SaveNote()) return;
        var window=Sheet(this,"管理便签",424,412);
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
                    if(!ChangeNote(note.Id,n=>n with { Hidden=false })) return;
                    window.Close();
                    RevealNote(note.Id);
                }
                var row=new DockPanel { Background=UI.Panel,Margin=new Thickness(0,0,0,2) };
                var remove=Button("删除",()=>
                {
                    if(MessageBox.Show(window,"删除这张便签？可在日历中按 Ctrl+Z 撤销。","MyCalender",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes &&
                        ChangeNote(note.Id,_=>null)) Refresh();
                });
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                bool hidden=note.Hidden || !prefs.Notes;
                var toggle=Button(hidden ? "显示" : "隐藏",()=>
                {
                    if(hidden) Show();
                    else if(ChangeNote(note.Id,n=>n with { Hidden=true })) Refresh();
                });
                DockPanel.SetDock(toggle,Dock.Right);
                row.Children.Add(toggle);
                var open=Button("",Show);
                string title=note.Text.Trim().Split(['\r','\n'],2)[0];
                if(note.Pictures.Length>0)
                    title=title.Length==0 ? $"图片便签 · {note.Pictures.Length} 张" : "▧  "+title;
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
