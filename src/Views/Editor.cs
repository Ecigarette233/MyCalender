using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private sealed class Draft(Todo task)
    {
        public Todo Item = task;
        public readonly TextBox Title = new()
        {
            Text = task.Title, TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0), Padding = new Thickness(1,5,1,5),
            Background = Brushes.Transparent, CaretBrush = Brushes.White
        };
        public readonly TextBlock PrefixLabel=Label("",13,Muted);
        public readonly CheckBox Done = new() { VerticalAlignment=VerticalAlignment.Center };
    }

    private void Edit(DateTime day, FrameworkElement? cell, Guid? selected = null)
    {
        if (privateMode) return;
        var window = Sheet(this,day.ToString("yyyy年M月d日",language),278,292);
        if (cell != null) Near(window,cell);
        var originals = OnDay(day);
        var rows = new List<Draft>();
        var removed = new List<Draft>();
        var accept = Button("保存",Save);
        var panel = Frame(window, window.Title+"   "+day.ToString("ddd",language),accept);
        panel.Margin = new Thickness(12,9,12,1);
        accept.FontSize = 13;
        accept.Padding = new Thickness(10,4,10,4);
        accept.Foreground = Accent;
        accept.Background = Paint("#57C9FC",.10);
        AutomationProperties.SetAcceleratorKey(accept,"Ctrl+Enter");
        var tools = new DockPanel { Margin=new Thickness(-4,1,-4,0), LastChildFill=false };
        DockPanel.SetDock(tools,Dock.Bottom);
        panel.Children.Add(tools);
        var list = new StackPanel();
        var scroll = new ScrollViewer { Content=list, Background=UI.Panel, Padding=new Thickness(12,6,10,6),
            Margin=new Thickness(-12,0,-12,0),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        panel.Children.Add(scroll);
        Draft active = null!;

        Button Tool(string path,string name,string hint)
        {
            // Keep the hit target much larger than the fine-line artwork.
            var icon=new System.Windows.Shapes.Path
            {
                Data=Geometry.Parse(path), Width=14, Height=14, StrokeThickness=1.1,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round
            };
            var button=new Button { Content=icon, Width=36, Height=28 };
            icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
                new System.Windows.Data.Binding(nameof(Foreground)) { Source=button });
            button.Padding=new Thickness(0);
            button.Foreground=Muted;
            button.ToolTip=new ToolTip { Content=hint, Background=UI.Panel, Foreground=Brushes.White,
                BorderBrush=window.BorderBrush, Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
            AutomationProperties.SetName(button,name);
            tools.Children.Add(button);
            return button;
        }
        var color=Tool("M7 1 A6 6 0 1 0 7 13 C9.8 13 6.3 9.5 9.6 9.5 H10.5 C15 9.5 13 1 7 1 Z M4 6 h.45 M6.5 4 h.45 M10 5 h.45","颜色","文字颜色");
        var bold=Tool("M4 2 V12 H8 C12 12 12 7 8 7 H4 M4 2 H7.5 C11.5 2 11.5 7 7.5 7","粗体","粗体  Ctrl+B");
        tools.Children.Add(new Border { Width=1, Height=11, Margin=new Thickness(4,0,4,0), Background=window.BorderBrush });
        var done=Tool("M1.5 1.5 H12.5 V12.5 H1.5 Z M4 7 L6 9 10 5","完成","切换完成状态");
        var time=Tool("M7 1 A6 6 0 1 1 6.99 1 Z M7 3.5 V7 L9.5 8.5","时间","时间、提醒与重复");
        var add=Tool("M1.5 7 H12.5 M7 1.5 V12.5","新增一行","新增一行  Enter");
        DockPanel.SetDock(add,Dock.Right);
        color.Click+=(_,_)=>Colors();
        bold.Click+=(_,_)=>Bold();
        done.Click+=(_,_)=>ToggleDone();
        time.Click+=(_,_)=>Schedule();
        add.Click+=(_,_)=>NewLine();

        void Style(Draft row)
        {
            row.Title.FontWeight = row.Item.Bold ? FontWeights.Bold : FontWeights.Normal;
            row.Title.Foreground = Paint(row.Item.Ink ?? Palette[row.Item.Color]);
            bool finished=row.Done.IsChecked==true;
            row.Title.TextDecorations = finished ? TextDecorations.Strikethrough : null;
            row.Title.Opacity = finished ? .65 : 1;
            if (row!=active) return;
            color.Foreground=row.Title.Foreground;
            bold.Foreground=row.Item.Bold ? Accent : Muted;
            done.Foreground=finished ? Accent : Muted;
            time.Foreground=row.Item.Time!=null || row.Item.Repeat!=Repeat.None ? Accent : Muted;
        }

        void ActivateRow(Draft row)
        {
            active = row;
            Style(row);
        }

        void ToggleDone()
        {
            active.Done.IsChecked=active.Done.IsChecked!=true;
            Style(active);
            active.Title.Focus();
        }

        void Schedule()
        {
            ScheduleEditor(window,active,day);
            Style(active);
            active.Title.Focus();
        }

        void Insert(Todo task)
        {
            var row = new Draft(task);
            rows.Add(row);
            var line = new DockPanel { Margin=new Thickness(0,1,0,1) };
            row.Done.IsChecked = task.Finished(day);
            row.Done.Visibility = prefs.EditorCheck ? Visibility.Visible : Visibility.Collapsed;
            row.Done.Click += (_,_) => { ActivateRow(row); row.Title.Focus(); };
            row.Title.GotKeyboardFocus += (_,_) => ActivateRow(row);
            row.Title.FontSize = prefs.Size;
            var prefix = new StackPanel { Orientation=Orientation.Horizontal,
                VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(0,row.Title.Padding.Top,0,0) };
            prefix.Children.Add(row.Done);
            row.PrefixLabel.Text=Prefix(rows.Count);
            row.PrefixLabel.FontSize=prefs.Size;
            prefix.Children.Add(row.PrefixLabel);
            line.Children.Add(prefix);
            line.Children.Add(row.Title);
            list.Children.Add(line);
            Style(row);
        }

        void NewLine()
        {
            Insert(new Todo(day,""));
            rows[^1].Title.Focus();
            scroll.ScrollToBottom();
        }

        bool allSelected=false;
        void SelectDay(bool selected)
        {
            allSelected=selected;
            foreach(var row in rows)
            {
                row.Title.Background=selected ? Primary : Brushes.Transparent;
                if(selected) row.Title.SelectAll();
                else row.Title.Select(row.Title.CaretIndex,0);
            }
        }

        void RemoveRow(int index)
        {
            var row=rows[index];
            row.Title.Clear();
            removed.Add(row);
            list.Children.RemoveAt(index);
            rows.RemoveAt(index);
        }

        void Backspace(bool clear)
        {
            int index=rows.IndexOf(active);
            if(clear)
            {
                allSelected=false;
                for(int i=rows.Count-1;i>=0;i--) RemoveRow(i);
                NewLine();
                return;
            }
            RemoveRow(index);
            for(int i=index;i<rows.Count;i++) rows[i].PrefixLabel.Text=Prefix(i+1);
            var target=rows[Math.Max(0,index-1)].Title;
            target.Focus();
            target.CaretIndex=target.Text.Length;
        }

        void Save()
        {
            var edits = agenda.Tasks.ToList();
            foreach (var row in removed.Concat(rows))
            {
                var item = row.Item with { Title = row.Title.Text.Trim() };
                int index = edits.FindIndex(t=>t.Id == item.Id);
                if (item.Title.Length == 0)
                {
                    if (index >= 0)
                    {
                        if (edits[index].Repeat == Repeat.None) edits.RemoveAt(index);
                        else edits[index] = Skip(edits[index],day);
                    }
                    continue;
                }
                if (item.Finished(day) != row.Done.IsChecked) item = item.Toggle(day);
                if (index >= 0) edits[index] = item;
                else edits.Add(item);
            }
            if (!edits.SequenceEqual(agenda.Tasks) && !Commit(agenda with { Tasks=edits })) return;
            if (focus!=day)
            {
                if (prefs.View==1 && day.Year==focus.Year && day.Month==focus.Month) focus=day;
                else Navigate(day);
            }
            window.Close();
        }

        void FormatColor(int choice, string? ink)
        {
            active.Item = active.Item with { Color=choice, Ink=ink };
            Style(active);
            active.Title.Focus();
        }

        void Colors()
        {
            var menu = new ContextMenu();
            string[] names = ["默认","红","橙","绿","蓝","黄","紫","粉"];
            for (int i=0;i<Palette.Length;i++)
            {
                int choice=i;
                MenuItem(menu,names[i],()=>FormatColor(choice,null));
                ((MenuItem)menu.Items[i]).Icon = new Border { Width=12,Height=12,Margin=new Thickness(0,0,9,0),Background=Paint(Palette[i]) };
            }
            MenuItem(menu,"更多颜色…",()=>PickColor(active.Item.Ink ?? Palette[active.Item.Color],hex=>FormatColor(0,hex)));
            menu.IsOpen=true;
        }

        void Bold()
        {
            active.Item = active.Item with { Bold = !active.Item.Bold };
            Style(active);
            active.Title.Focus();
        }

        foreach (var item in originals) Insert(item);
        if (rows.Count == 0) Insert(new Todo(day,""));
        ActivateRow(rows.FirstOrDefault(row=>row.Item.Id == selected) ?? rows[^1]);
        window.Loaded += (_,_) => { active.Title.Focus(); active.Title.CaretIndex=active.Title.Text.Length; };
        window.Deactivated += (_,_) =>
        {
            if(allSelected) SelectDay(false);
            if (!ClickedDesktop()) return;
            window.Dispatcher.InvokeAsync(() => { if (window.IsVisible && !window.IsActive) window.Close(); });
        };
        window.PreviewMouseDown+=(_,_)=>{ if(allSelected) SelectDay(false); };
        CommandManager.AddPreviewExecutedHandler(window,(_,e)=>{
            if(e.Command!=ApplicationCommands.SelectAll || rows.Count<2 || e.OriginalSource is not TextBox) return;
            SelectDay(true);
            e.Handled=true;
        });
        window.PreviewKeyDown += (_,e) =>
        {
            if(Keyboard.FocusedElement is TextBox && Keyboard.Modifiers==ModifierKeys.None &&
                (e.Key==Key.Back || (allSelected && e.Key==Key.Delete)) &&
                (allSelected || (rows.Count>1 && active.Title.Text.Length==0)))
            {
                Backspace(allSelected || rows.All(r=>string.IsNullOrWhiteSpace(r.Title.Text)));
                e.Handled=true;
                return;
            }
            if(allSelected && e.Key is not (Key.LeftCtrl or Key.RightCtrl)) SelectDay(false);
            if (e.Key == Key.Escape) window.Close();
            else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control) Bold();
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) Save();
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox) NewLine();
            else return;
            e.Handled=true;
        };
        window.ShowDialog();
    }

    internal static void PickColor(string initial, Action<string> chosen)
    {
        using var picker = new System.Windows.Forms.ColorDialog
        {
            Color=System.Drawing.ColorTranslator.FromHtml(initial), FullOpen=true
        };
        if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            chosen($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
    }
}
