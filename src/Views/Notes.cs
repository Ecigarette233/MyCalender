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
    private readonly Dictionary<Guid,Rect> noteMoves=[];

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
        bool picture=agenda.Notes.First(n=>n.Id==id).Photo;
        if(!(picture ? prefs.ShowPictures : prefs.Notes))
        {
            if(picture) prefs.ShowPictures=true;
            else prefs.Notes=true;
            DelaySettings();
            UpdateNotes();
        }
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
        if(note.Photo)
        {
            MenuItem(menu,"更换图片",()=>ChoosePicture(sheet,id)).Icon=Icon("\uEB9F");
            MenuItem(menu,"查看原图",()=>PreviewPicture(sheet,note.Pictures[0].Id)).Icon=Icon("\uE8A7");
            MenuItem(menu,note.HideTitle ? "显示标题栏" : "隐藏标题栏",()=>ToggleNoteHeader(id)).Icon=Icon("\uE737");
        }
        else
        {
            MenuItem(menu,"编辑便签",()=>noteViews[id].Body.EditFirst()).Icon=Icon("\uE70F");
            var styles=new MenuItem { Header="列表样式",Icon=Icon("\uE8FD") };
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
            styles.Items.Add(new Separator());
            var checks=MenuItem(styles,"显示勾选框",()=>ChangeNote(id,n=>n with { ShowChecks=!n.ShowChecks }));
            checks.IsCheckable=true;
            checks.IsChecked=note.ShowChecks;
        }
        WidgetCommands(menu,note.Photo ? "图片" : "便签",note.Pinned,note.Locked,
            ()=>ChangeNote(id,n=>n with { Pinned=!n.Pinned }),
            ()=>ChangeNote(id,n=>n with { Locked=!n.Locked,Left=sheet.Left,Top=sheet.Top }),
            ()=>ResetNoteSize(sheet,note),
            ()=>ChangeNote(id,n=>n with { Hidden=true }),
            ()=>RemoveNote(sheet,note));
        return menu;
    }

    private bool RemoveNote(Window owner,StickyNote note) =>
        ConfirmRemoval(owner,note.Photo ? "删除这张桌面图片？原始文件会保留。" : "删除这张便签及其中的内容？") &&
        ChangeNote(note.Id,_=>null);

    private void ResetNoteSize(Window owner,StickyNote note)
    {
        try
        {
            var size=note.Photo ? PictureSize(note.Pictures[0].Id,note.HideTitle) :
                new Size(StickyNote.DefaultWidth,StickyNote.DefaultHeight);
            if(ChangeNote(note.Id,n=>n with { Width=size.Width,Height=size.Height }))
                ResetWidget(note.Id,owner,size);
        }
        catch(Exception e) when(PictureError(e)) { MessageBox.Show(owner,e.Message,"无法读取图片尺寸"); }
    }

    private static void SetPin(Button pin,bool pinned)
    {
        ((System.Windows.Shapes.Path)pin.Content).Fill=pinned ? pin.Foreground : Brushes.Transparent;
        pin.ToolTip=pinned ? "取消置顶" : "置顶";
    }

    private NoteView CreateNote(StickyNote note)
    {
        var id=note.Id;
        Action? layoutChanged=null;
        var sheet=Widget(note.Photo ? "桌面图片" : "便签",StickyNote.MinWidth,StickyNote.MinHeight,
            ()=>noteViews[id].Body.Photo ? prefs.PictureSnap : prefs.NoteSnap,w=>{
                var saved=Capture(w) with { Width=w.Width,Height=w.Height };
                Place(w,saved);
                Remember(id,Capture(w) with { Width=w.Width,Height=w.Height });
                noteMoves[id]=new Rect(w.Left,w.Top,w.Width,w.Height);
                Changed();
            });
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
            ChangeNote(id,n=>n with { Pinned=!n.Pinned });
        };
        var gear=new Button { Content="\uE713",ToolTip="便签菜单",HorizontalAlignment=HorizontalAlignment.Right };
        gear.Click+=(_,_)=>{
            if(!SaveNote() || !noteViews.ContainsKey(id)) return;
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
        var body=new NoteList(Changed) { ShowPicture=key=>PreviewPicture(sheet,key) };
        var format=new Button { Content="Aa",ToolTip="本行格式 · 字号、颜色、加粗",Focusable=false,
            Visibility=Visibility.Collapsed,Width=32,Height=32,Padding=new Thickness(0),
            HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,32,0) };
        format.Click+=(_,_)=>body.ShowFormat(format);
        body.EditingChanged+=editing=>format.Visibility=editing ? Visibility.Visible : Visibility.Collapsed;
        bar.Children.Add(format);
        sheet.MouseRightButtonUp+=(_,e)=>{
            e.Handled=true;
            if(SaveNote() && noteViews.ContainsKey(id)) NoteMenu(id).IsOpen=true;
        };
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
            sheet.Title=photo ? "桌面图片" : "便签";
            gear.ToolTip=sheet.Title+"菜单";
        }
        scroll.SizeChanged+=(_,_)=>body.FitPhoto(scroll.ActualHeight);
        PictureInput(sheet,id,body);
        Point? press=null;
        body.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(body.Photo && sheet.ResizeMode!=ResizeMode.NoResize && e.ClickCount==1)
            {
                press=e.GetPosition(body);
                Mouse.Capture(body,CaptureMode.SubTree);
            }
        };
        body.LostMouseCapture+=(_,_)=>press=null;
        body.PreviewMouseLeftButtonUp+=(_,_)=>{
            if(press.HasValue) body.ReleaseMouseCapture();
            press=null;
        };
        body.PreviewMouseMove+=(_,e)=>{
            if(press is not Point start || e.LeftButton!=MouseButtonState.Pressed) return;
            var delta=e.GetPosition(body)-start;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance) return;
            press=null;
            body.ReleaseMouseCapture();
            sheet.DragMove();
        };
        scroll.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(e.OriginalSource is Image) return;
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
            if(originalBounds.HasValue) return;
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
            var styles=v.Body.LineStyles;
            if(noteMoves.TryGetValue(n.Id,out var move))
                n=n with { Left=move.Left,Top=move.Top,Width=move.Width,Height=move.Height };
            return n with { Text=v.Body.Text,Pinned=v.Sheet.Topmost,
                LineStyles=n.LineStyles.SequenceEqual(styles) ? n.LineStyles : styles,
                Pictures=n.Pictures.SequenceEqual(pictures) ? n.Pictures : pictures,
                CheckedLines=n.CheckedLines.SequenceEqual(done) ? n.CheckedLines : done };
        }).ToList();
        notesDirty=false;
        if(notes.SequenceEqual(agenda.Notes) || Commit(agenda with { Notes=notes }))
        {
            noteMoves.Clear();
            return true;
        }
        notesDirty=true;
        return false;
    }

    private void UpdateNotes()
    {
        if(closing || originalBounds.HasValue || !IsLoaded || updatingNotes) return;
        updatingNotes=true;
        try
        {
            var visible=agenda.Notes.Where(n=>(n.Photo ? prefs.ShowPictures : prefs.Notes) && !privateMode && !n.Hidden).ToArray();
            foreach(var id in noteViews.Keys.Except(visible.Select(n=>n.Id)).ToArray())
            {
                if(notesDirty) { noteViews[id].Sheet.Hide(); continue; }
                noteViews[id].Sheet.Close();
                noteViews.Remove(id);
            }
            if(visible.Length==0) return;
            var paper=Paint(prefs.NoteColor,Math.Max(.05,prefs.NoteShade/100.0));
            var ink=WidgetInk(paper.Color);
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
                    SetPin(view.Pin,note.Pinned);
                    var offset=(i%6)*24;
                    LayoutWidget(note.Id,sheet,note.Pinned,note.Locked,note.Width,note.Height,
                        note.Left ?? (i==0 ? prefs.NoteLeft : null),note.Top ?? (i==0 ? prefs.NoteTop : null),
                        new Point(Left+ActualWidth-note.Width-offset,Top+52+offset));
                    sheet.Tag=note;
                }
                sheet.Background=view.Body.Photo && note.HideTitle ? Paint("#000000",.005) : paper;
                view.Body.Format(prefs.NoteSize,ink);
                if(!sheet.IsVisible) sheet.Show();
            }
        }
        finally { updatingNotes=false; }
    }

    private void UpdateNoteAppearance()
    {
        var paper=Paint(prefs.NoteColor,Math.Max(.05,prefs.NoteShade/100.0));
        foreach(var view in noteViews.Values)
            if(!view.Body.Photo) view.Sheet.Background=paper;
    }

    private void ManageNotes() => ManageCards(false);

    private void ManageCards(bool pictures)
    {
        ManageItems(pictures ? "图片" : "便签",pictures ? ()=>ChoosePicture(this) : NewNote,Items);
        IEnumerable<ManagementRow> Items(Window window)
        {
            int number=0;
            foreach(var note in agenda.Notes.Where(n=>n.Photo==pictures))
            {
                bool Show()
                {
                    if(!ChangeNote(note.Id,n=>n with { Hidden=false })) return false;
                    window.Close();
                    RevealNote(note.Id);
                    return true;
                }
                bool hidden=note.Hidden || !(pictures ? prefs.ShowPictures : prefs.Notes);
                string title=note.Text.Trim().Split(['\r','\n'],2)[0];
                if(note.Pictures.Length>0)
                    title=title.Length==0 ? $"图片便签 · {note.Pictures.Length} 张" : "▧  "+title;
                FrameworkElement caption=Label(pictures ? $"图片 {++number}" : title.Length==0 ? "空白便签" : title);
                if(pictures)
                {
                    var preview=new Image { Width=48,Height=32,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,10,0) };
                    caption=new StackPanel { Orientation=Orientation.Horizontal,Children={preview,caption} };
                    preview.Loaded+=async (_,_)=>{
                        try { preview.Source=await System.Threading.Tasks.Task.Run(()=>NoteImages.Load(note.Pictures[0].Id,96)); }
                        catch(Exception e) when(PictureError(e)) { preview.ToolTip="原图不可用"; }
                    };
                }
                yield return new ManagementRow(caption,()=>Show(),()=>RemoveNote(window,note),hidden,
                    ()=>hidden ? Show() : ChangeNote(note.Id,n=>n with { Hidden=true }));
            }
        }
    }
}
