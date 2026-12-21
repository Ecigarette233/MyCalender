using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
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
            BorderThickness = new Thickness(0), Padding = new Thickness(4), CaretBrush = Brushes.White
        };
        public readonly CheckBox Done = new() { VerticalAlignment=VerticalAlignment.Center };
    }

    private void Edit(DateTime day, FrameworkElement? cell, Guid? selected = null)
    {
        if (privateMode) return;
        var window = Sheet(this,day.ToString("yyyy年M月d日"),242,292);
        if (cell != null) Near(window,cell);
        var originals = OnDay(day);
        var rows = new List<Draft>();
        var accept = Button("✓",Save,"保存  Ctrl+Enter");
        accept.Foreground = Accent;
        var panel = Frame(window, window.Title,accept);
        panel.Margin = new Thickness(9,6,9,5);
        var tools = new System.Windows.Controls.Primitives.UniformGrid { Rows=1, Margin=new Thickness(0,5,0,0) };
        DockPanel.SetDock(tools,Dock.Bottom);
        panel.Children.Add(tools);
        var list = new StackPanel();
        var scroll = new ScrollViewer { Content=list, Background=UI.Panel, Padding=new Thickness(4),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        panel.Children.Add(scroll);
        Draft active = null!;

        void Style(Draft row)
        {
            row.Title.FontWeight = row.Item.Bold ? FontWeights.Bold : FontWeights.Normal;
            row.Title.Foreground = Paint(row.Item.Ink ?? Palette[row.Item.Color]);
            row.Title.TextDecorations = row.Done.IsChecked == true ? TextDecorations.Strikethrough : null;
            row.Title.Background = Brushes.Transparent;
        }

        void ActivateRow(Draft row)
        {
            var previous = active;
            active = row;
            if (previous != null) Style(previous);
            Style(row);
        }

        void Insert(Todo task)
        {
            var row = new Draft(task);
            rows.Add(row);
            var line = new DockPanel();
            row.Done.IsChecked = task.Finished(day);
            row.Done.Visibility = prefs.EditorCheck ? Visibility.Visible : Visibility.Collapsed;
            row.Done.Click += (_,_) => { ActivateRow(row); row.Title.Focus(); };
            row.Title.GotKeyboardFocus += (_,_) => ActivateRow(row);
            row.Title.FontSize = prefs.Size;
            line.Children.Add(row.Done);
            line.Children.Add(Label(Prefix(rows.Count),prefs.Size,Muted));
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

        void Save()
        {
            var edits = agenda.Tasks.ToList();
            foreach (var row in rows)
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
        active = rows.FirstOrDefault(row=>row.Item.Id == selected) ?? rows[^1];
        tools.Children.Add(Button("颜色",Colors));
        var bold = Button("B",Bold,"粗体  Ctrl+B");
        bold.FontWeight=FontWeights.Bold;
        tools.Children.Add(bold);
        tools.Children.Add(Button("完成",()=>{active.Done.IsChecked = active.Done.IsChecked != true; Style(active);}));
        tools.Children.Add(Button("时间",()=>ScheduleEditor(window,active,day),"时间、提醒与重复"));
        tools.Children.Add(Button("＋",NewLine,"新增一行"));
        foreach (Button button in tools.Children)
        {
            button.Padding = new Thickness(2,4,2,4);
            button.Foreground = Muted;
        }
        window.Loaded += (_,_) => { active.Title.Focus(); active.Title.CaretIndex=active.Title.Text.Length; };
        window.PreviewKeyDown += (_,e) =>
        {
            if (e.Key == Key.Escape) window.Close();
            else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control) Bold();
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) Save();
            else if (e.Key == Key.Enter && Keyboard.FocusedElement is TextBox) NewLine();
            else return;
            e.Handled=true;
        };
        window.ShowDialog();
    }

    private static void PickColor(string initial, Action<string> chosen)
    {
        using var picker = new System.Windows.Forms.ColorDialog
        {
            Color=System.Drawing.ColorTranslator.FromHtml(initial), FullOpen=true
        };
        if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            chosen($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
    }
}
