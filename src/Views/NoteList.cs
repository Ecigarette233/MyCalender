using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyCalender;

// Only the row being edited needs a text editor. The remaining rows are read-only.
internal sealed class NoteList : StackPanel
{
    private sealed class Row : DockPanel
    {
        internal readonly CheckBox Check = new();
        internal readonly TextBlock Number = new();
        internal readonly TextBlock Label = new() { TextWrapping=TextWrapping.Wrap };
        internal readonly Border Content = new() { Background=Brushes.Transparent };
        internal string Value = "";
        internal string? Picture;

        internal Row()
        {
            Check.VerticalAlignment=VerticalAlignment.Top;
            Children.Add(Check);
            Children.Add(Number);
            Children.Add(Content);
            Content.Child=Label;
        }
    }

    private readonly Action changed;
    private Row? editing;
    private readonly TextBox editor = new()
    {
        BorderThickness=new Thickness(0), Padding=new Thickness(0),
        Background=UI.Paint("#808080",.16), TextWrapping=TextWrapping.Wrap,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
    };
    private Brush ink=Brushes.White;
    private double size=13;
    private NoteMarker marker;
    private bool showChecks=true;
    private System.Collections.Generic.IEnumerable<Row> Rows => Children.Cast<Row>();
    internal string Text => string.Join("\r\n",Rows.Select(row=>row.Value));
    internal int[] CheckedLines => Rows.Select((row,i)=>row.Check.IsChecked==true ? i : -1).Where(i=>i>=0).ToArray();
    internal NotePicture[] Pictures => Rows.Select((r,i)=>r.Picture==null ? null : new NotePicture(i,r.Picture))
        .OfType<NotePicture>().ToArray();
    internal bool Photo => Children.Count==1 && Rows.First().Picture!=null;
    internal Action<string>? ShowPicture;
    internal Action? ToggleHeader;
    internal void FitPhoto(double height)
    {
        foreach(var row in Rows)
            if(row.Picture!=null) row.Height=Photo && height>0 ? height : double.NaN;
    }

    internal NoteList(Action changed)
    {
        this.changed=changed;
        editor.TextChanged+=(_,_)=>{
            if(editing==null || editing.Value==editor.Text) return;
            editing.Value=editor.Text;
            editing.Check.IsEnabled=editing.Value.Length>0;
            if(editing.Value.Length==0) editing.Check.IsChecked=false;
            changed();
        };
        editor.LostKeyboardFocus+=(_,_)=>EndEdit();
        editor.PreviewKeyDown+=KeyPressed;
        DataObject.AddPastingHandler(editor,(_,e)=>{
            if(e.DataObject.GetData(DataFormats.UnicodeText) is not string text ||
                text.IndexOfAny(['\r','\n'])<0) return;
            e.CancelCommand();
            InsertLines(text);
        });
    }

    private static string[] Lines(string text) => text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');

    internal void Load(StickyNote note)
    {
        marker=note.Marker;
        showChecks=note.ShowChecks;
        // An autosave must not replace the active editor or move its caret.
        if(Children.Count>0 && Text==note.Text && CheckedLines.SequenceEqual(note.CheckedLines)
            && Pictures.SequenceEqual(note.Pictures)) return;
        EndEdit();
        Children.Clear();
        var done=note.CheckedLines.ToHashSet();
        int next=0;
        foreach(string line in Lines(note.Text))
        {
            if(next<note.Pictures.Length && note.Pictures[next].Line==Children.Count)
                InsertPicture(Children.Count,note.Pictures[next++].Id);
            else Insert(Children.Count,line,done.Contains(Children.Count));
        }
        Format(size,ink);
    }

    internal void Format(double fontSize,Brush foreground)
    {
        size=fontSize;
        ink=foreground;
        editor.FontSize=size;
        editor.CaretBrush=editor.Foreground=ink;
        var outline=ink.Clone();
        outline.Opacity=.5;
        int i=0;
        foreach(var row in Rows)
        {
            if(row.Picture!=null)
            {
                row.Margin=Photo ? new Thickness(0) : new Thickness(5,4,5,4);
                continue;
            }
            row.Margin=new Thickness(showChecks ? 0 : 6,1,4,1);
            row.Check.Visibility=showChecks ? Visibility.Visible : Visibility.Collapsed;
            row.Number.Text=marker switch { NoteMarker.Numbered=>$"{++i}. ",NoteMarker.Bullet=>"•  ",_=>"" };
            row.Number.Visibility=marker==NoteMarker.None ? Visibility.Collapsed : Visibility.Visible;
            row.Content.MinHeight=Math.Ceiling(size*1.35);
            row.Label.FontSize=row.Number.FontSize=size;
            row.Label.Foreground=row.Number.Foreground=row.Check.Background=ink;
            row.Check.BorderBrush=outline;
            row.Check.Margin=new Thickness(0,Math.Max(0,(size*1.35-12)/2),0,0);
            StyleRow(row);
        }
    }

    private void StyleRow(Row row)
    {
        bool empty=row.Value.Length==0;
        bool done=showChecks && row.Check.IsChecked==true;
        row.Label.Text=empty && Children.Count==1 ? "双击这里开始编辑。" : row.Value;
        row.Label.Opacity=empty || done ? .64 : 1;
        row.Label.TextDecorations=done ? TextDecorations.Strikethrough : null;
        row.Number.Opacity=done ? .64 : 1;
        row.Check.IsEnabled=!empty;
    }

    private void Insert(int index,string text,bool done=false)
    {
        var row=new Row { Value=text };
        row.Check.IsChecked=done && text.Length>0;
        row.Check.Click+=(_,_)=>{ StyleRow(row); changed(); };
        row.MouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount!=2 || editing==row || row.Check.IsMouseOver) return;
            e.Handled=true;
            EditRow(Children.IndexOf(row));
        };
        Children.Insert(index,row);
    }

    private void InsertPicture(int index,string id)
    {
        var row=new Row { Picture=id };
        row.Check.Visibility=row.Number.Visibility=Visibility.Collapsed;
        var image=new Image { Stretch=Stretch.Uniform,Cursor=Cursors.Hand };
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        row.Content.Child=image;
        row.Content.Loaded+=async (_,_)=>{
            if(image.Source!=null || row.Content.Child!=image) return;
            try { image.Source=await Task.Run(()=>NoteImages.Load(id,960)); }
            catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                row.Content.Child=UI.Label("图片不可用 · 右键移除",12,ink);
            }
        };
        row.MouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount!=2) return;
            e.Handled=true;
            ShowPicture?.Invoke(id);
        };
        row.MouseRightButtonUp+=(_,e)=>{
            e.Handled=true;
            var menu=new ContextMenu { PlacementTarget=row };
            UI.MenuItem(menu,"查看原图",()=>ShowPicture?.Invoke(id));
            UI.MenuItem(menu,"在上方添加文字",()=>AddText(Children.IndexOf(row)));
            UI.MenuItem(menu,"在下方添加文字",()=>AddText(Children.IndexOf(row)+1));
            if(Photo) UI.MenuItem(menu,"切换标题栏",()=>ToggleHeader?.Invoke());
            menu.Items.Add(new Separator());
            UI.MenuItem(menu,"移除图片",()=>RemovePicture(Children.IndexOf(row)));
            menu.IsOpen=true;
        };
        Children.Insert(index,row);
    }

    private void AddText(int index)
    {
        EndEdit();
        Insert(index,"");
        Format(size,ink);
        EditRow(index);
        changed();
    }

    internal void RemovePicture(int index)
    {
        if(index<0 || index>=Children.Count || ((Row)Children[index]).Picture==null) return;
        Children.RemoveAt(index);
        if(Children.Count==0) Insert(0,"");
        Format(size,ink);
        changed();
    }

    internal void AddPicture(string id,double? dropY=null)
    {
        int index=Children.Count;
        if(dropY.HasValue)
            index=Rows.TakeWhile(r=>r.TranslatePoint(new Point(0,r.ActualHeight/2),this).Y<dropY).Count();
        else if(editing is Row active)
        {
            index=Children.IndexOf(active);
            if(editor.CaretIndex>0)
            {
                if(editor.CaretIndex<active.Value.Length) InsertLines("\n");
                index++;
            }
        }
        EndEdit();
        if(Children.Count==1 && Rows.First() is { Picture:null,Value:"" })
        {
            Children.Clear();
            index=0;
        }
        else if(index<Children.Count && (Row)Children[index] is { Picture:null,Value:"" }) Children.RemoveAt(index);
        InsertPicture(index,id);
        Format(size,ink);
        ((Row)Children[index]).BringIntoView();
        changed();
    }

    internal void EditRow(int index)
    {
        var row=(Row)Children[index];
        if(row.Picture!=null) { AddText(index+1); return; }
        BeginEdit(row,row.Value.Length);
    }

    private void BeginEdit(Row row,int caret)
    {
        EndEdit();
        editor.IsUndoEnabled=false;
        editor.Text=row.Value;
        editor.IsUndoEnabled=true;
        editing=row;
        row.Content.Child=editor;
        UpdateLayout();
        editor.Focus();
        editor.CaretIndex=caret;
        editor.BringIntoView();
    }

    internal void EndEdit()
    {
        if(editing is not Row row) return;
        editing=null;
        row.Content.Child=row.Label;
        StyleRow(row);
    }

    internal void EditLast()
    {
        if(Rows.Last().Picture!=null) { AddText(Children.Count); return; }
        if(Rows.Last().Value.Length>0)
        {
            Insert(Children.Count,"");
            Format(size,ink);
        }
        EditRow(Children.Count-1);
    }

    internal void InsertLines(string text)
    {
        if(editing is not Row row) return;
        var lines=Lines(text);
        int index=Children.IndexOf(row);
        bool moveCheck=editor.SelectionStart==0 && row.Check.IsChecked==true;
        string tail=editor.Text.Substring(editor.SelectionStart+editor.SelectionLength);
        editor.Text=editor.Text.Substring(0,editor.SelectionStart)+lines[0];
        for(int i=1;i<lines.Length;i++) Insert(++index,lines[i]);
        var last=(Row)Children[index];
        int caret=last.Value.Length;
        last.Value+=tail;
        if(moveCheck && tail.Length>0)
        {
            row.Check.IsChecked=false;
            last.Check.IsChecked=true;
        }
        Format(size,ink);
        BeginEdit(last,caret);
        changed();
    }

    private void KeyPressed(object sender,KeyEventArgs e)
    {
        if(editing is not Row row) return;
        int index=Children.IndexOf(row);
        if(e.Key==Key.Enter) InsertLines("\n");
        else if(e.Key==Key.Escape) EndEdit();
        else if(e.Key==Key.Back && row.Value.Length==0 && Children.Count>1)
        {
            EndEdit();
            Children.RemoveAt(index);
            Format(size,ink);
            int previous=Math.Max(0,index-1);
            if(((Row)Children[previous]).Picture==null) EditRow(previous);
            changed();
        }
        else return;
        e.Handled=true;
    }
}
