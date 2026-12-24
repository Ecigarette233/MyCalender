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
        internal int? CustomSize;
        internal string? CustomInk;
        internal bool Bold;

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
    private ContextMenu? lineMenu;
    internal Action<bool>? EditingChanged;
    private readonly TextBox editor = new()
    {
        BorderThickness=new Thickness(0), Padding=new Thickness(0),
        Background=UI.Paint("#808080",.16), TextWrapping=TextWrapping.Wrap,
        // Match the two-DIP text inset of the WPF TextBox to the read-only label.
        Margin=new Thickness(-2,0,-2,0),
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
    internal NoteLineStyle[] LineStyles => Rows.Select((row,index)=>
        row.CustomSize==null && row.CustomInk==null && !row.Bold ? null : new NoteLineStyle(index,row.CustomSize,row.CustomInk,row.Bold))
        .OfType<NoteLineStyle>().ToArray();
    internal bool Photo => Children.Count==1 && Rows.First().Picture!=null;
    internal Action<string>? ShowPicture;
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
        editor.LostKeyboardFocus+=(_,_)=>{ if(lineMenu==null) EndEdit(); };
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
            && Pictures.SequenceEqual(note.Pictures) && LineStyles.SequenceEqual(note.LineStyles)) return;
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
        foreach(var style in note.LineStyles)
        {
            var row=(Row)Children[style.Line];
            row.CustomSize=style.Size;
            row.CustomInk=style.Ink;
            row.Bold=style.Bold;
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
            double font=row.CustomSize ?? size;
            var brush=row.CustomInk==null ? ink : UI.Paint(row.CustomInk);
            row.Content.MinHeight=Math.Ceiling(font*1.35);
            row.Label.FontSize=row.Number.FontSize=font;
            row.Label.FontWeight=row.Number.FontWeight=row.Bold ? FontWeights.Bold : FontWeights.Normal;
            row.Label.Foreground=row.Number.Foreground=row.Check.Background=brush;
            row.Check.BorderBrush=outline;
            row.Check.Margin=new Thickness(0,Math.Max(0,(font*1.35-12)/2),0,0);
            if(editing==row) StyleEditor(row);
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

    private void StyleEditor(Row row)
    {
        editor.FontSize=row.Label.FontSize;
        editor.FontWeight=row.Label.FontWeight;
        editor.Foreground=editor.CaretBrush=row.Label.Foreground;
    }

    private void SetStyle(Row row,int? font,string? color,bool bold)
    {
        if(!Children.Contains(row)) return;
        row.CustomSize=font;
        row.CustomInk=color;
        row.Bold=bold;
        Format(size,ink);
        changed();
    }

    internal ContextMenu FormatMenu(int index,bool includeEditing=true)
    {
        var row=(Row)Children[index];
        var menu=new ContextMenu();
        void Apply(int? font,string? color) => SetStyle(row,font,color,row.Bold);
        var bold=UI.MenuItem(menu,row.Bold ? "取消加粗" : "本行加粗",
            ()=>SetStyle(row,row.CustomSize,row.CustomInk,!row.Bold),shortcut:editing==row ? "Ctrl+B" : "");
        bold.Icon=UI.Icon("\uE8DD");
        var fonts=new MenuItem { Header="本行字号",Icon=UI.Icon("\uE8E9") };
        menu.Items.Add(fonts);
        UI.MenuItem(fonts,"跟随便签",()=>Apply(null,row.CustomInk)).IsChecked=row.CustomSize==null;
        foreach(int font in new[]{10,12,13,14,16,18,20,24,28,32})
            UI.MenuItem(fonts,font.ToString(),()=>Apply(font,row.CustomInk)).IsChecked=row.CustomSize==font;
        var colors=new MenuItem { Header="本行颜色",Icon=UI.Icon("\uE790") };
        menu.Items.Add(colors);
        UI.MenuItem(colors,"跟随便签",()=>Apply(row.CustomSize,null));
        string[] names=["白","红","橙","绿","蓝","黄","紫","粉"];
        for(int i=0;i<UI.Palette.Length;i++)
        {
            string hex=UI.Palette[i];
            UI.MenuItem(colors,names[i],()=>Apply(row.CustomSize,hex)).Icon=
                new Border { Width=12,Height=12,Background=UI.Paint(hex),Margin=new Thickness(0,0,9,0) };
        }
        UI.MenuItem(colors,"更多颜色…",()=>MainWindow.PickColor(row.CustomInk ?? UI.Palette[0],hex=>Apply(row.CustomSize,hex)));
        menu.Items.Add(new Separator());
        UI.MenuItem(menu,"恢复默认样式",()=>SetStyle(row,null,null,false),row.CustomSize!=null || row.CustomInk!=null || row.Bold)
            .Icon=UI.Icon("\uE777");
        if(includeEditing && editing==row)
        {
            menu.Items.Add(new Separator());
            UI.MenuItem(menu,"剪切",editor.Cut,editor.SelectionLength>0,"Ctrl+X");
            UI.MenuItem(menu,"复制",editor.Copy,editor.SelectionLength>0,"Ctrl+C");
            UI.MenuItem(menu,"粘贴",editor.Paste,shortcut:"Ctrl+V");
            UI.MenuItem(menu,"全选",editor.SelectAll,shortcut:"Ctrl+A");
        }
        return menu;
    }

    internal void ShowFormat(FrameworkElement anchor)
    {
        if(editing!=null) OpenFormat(editing,anchor);
    }

    private void OpenFormat(Row row,FrameworkElement? anchor=null)
    {
        var menu=FormatMenu(Children.IndexOf(row),includeEditing:anchor==null);
        menu.PlacementTarget=anchor ?? row;
        if(anchor!=null) menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        if(row==editing)
        {
            lineMenu=menu;
            menu.Closed+=(_,_)=>{
                lineMenu=null;
                if(editing==row && Window.GetWindow(this)?.IsActive==true) editor.Focus();
            };
        }
        menu.IsOpen=true;
    }

    private void Insert(int index,string text,bool done=false)
    {
        var row=new Row { Value=text };
        row.Check.IsChecked=done && text.Length>0;
        row.PreviewMouseRightButtonUp+=(_,e)=>{
            e.Handled=true;
            OpenFormat(row);
        };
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
                row.Content.Child=UI.Label("图片不可用 · 右键处理",12,ink);
            }
        };
        row.MouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount!=2) return;
            e.Handled=true;
            ShowPicture?.Invoke(id);
        };
        row.MouseRightButtonUp+=(_,e)=>{
            if(Photo) return;
            e.Handled=true;
            var menu=new ContextMenu { PlacementTarget=row };
            UI.MenuItem(menu,"查看原图",()=>ShowPicture?.Invoke(id));
            UI.MenuItem(menu,"在上方添加文字",()=>AddText(Children.IndexOf(row)));
            UI.MenuItem(menu,"在下方添加文字",()=>AddText(Children.IndexOf(row)+1));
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
        EditingChanged?.Invoke(true);
        StyleEditor(row);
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
        EditingChanged?.Invoke(false);
        row.Content.Child=row.Label;
        StyleRow(row);
    }

    internal void EditFirst()
    {
        int index=Rows.TakeWhile(r=>r.Picture!=null).Count();
        if(index<Children.Count) EditRow(index);
        else EditLast();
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
        bool moveStyle=editor.SelectionStart==0 && lines.Length>1;
        bool moveCheck=moveStyle && row.Check.IsChecked==true;
        string tail=editor.Text.Substring(editor.SelectionStart+editor.SelectionLength);
        editor.Text=editor.Text.Substring(0,editor.SelectionStart)+lines[0];
        for(int i=1;i<lines.Length;i++) Insert(++index,lines[i]);
        var last=(Row)Children[index];
        int caret=last.Value.Length;
        last.Value+=tail;
        if(tail.Length>0 && last!=row)
        {
            last.CustomSize=row.CustomSize;
            last.CustomInk=row.CustomInk;
            last.Bold=row.Bold;
            if(moveStyle) { row.CustomSize=null; row.CustomInk=null; row.Bold=false; }
        }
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
        if(e.Key==Key.B && Keyboard.Modifiers==ModifierKeys.Control)
        {
            if(!e.IsRepeat) SetStyle(row,row.CustomSize,row.CustomInk,!row.Bold);
        }
        else if(e.Key==Key.Enter) InsertLines("\n");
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
