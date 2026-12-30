using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private void ShowMenu(object sender,RoutedEventArgs args)
    {
        var menu=MainMenu((FrameworkElement)sender,args);
        menu.IsOpen=true;
    }

    private ContextMenu MainMenu(FrameworkElement sender,RoutedEventArgs args)
    {
        var menu=new ContextMenu { MinWidth=208 };
        void Command(string glyph,string title,Action action,bool enabled=true,string shortcut="")
        {
            MenuItem(menu,title,action,enabled,shortcut).Icon=Icon(glyph);
        }
        Command("\uE721","搜索任务",()=>Search(sender,args),!privateMode,"Ctrl+F");
        Command("\uE787","选择日期",()=>PickDate(sender,args));
        Command("\uE8D1","回到今天",()=>Navigate(Dates.Today),focus!=Dates.Today,"Home");
        menu.Items.Add(new Separator());
        Command("\uE823","顺延逾期任务到今天",ConfirmRollover,!privateMode && agenda.Tasks.Any(Overdue));
        Command("\uE7A7","撤销",Undo,history.Count>0,"Ctrl+Z");
        Command("\uE7A6","重做",Redo,future.Count>0,"Ctrl+Y");
        menu.Items.Add(new Separator());
        Command("\uE7C2","调整桌面布局",AdjustBounds);
        if(prefs.ShowDone && !privateMode)
            Command("\uE71C",hideCompleted ? "恢复显示已完成任务" : "暂时隐藏已完成任务",
                ()=>{hideCompleted=!hideCompleted;Render();});
        Command(privateMode ? "\uE890" : "\uED1A",privateMode ? "显示日历内容" : "隐藏日历内容",
            ()=>{if(!SaveNote())return;privateMode=!privateMode;StartAi();ApplySettings();});
        menu.Items.Add(new Separator());
        var archive=new MenuItem { Header="存档与打印", Icon=Icon("\uE8B7") };
        MenuItem(archive,"导出存档",()=>Export(this));
        MenuItem(archive,"导入存档",()=>Import(this));
        archive.Items.Add(new Separator());
        MenuItem(archive,"打印当前视图",Print);
        menu.Items.Add(archive);
        Command("\uE713","日历设置",()=>Preferences());
        menu.Items.Add(new Separator());
        Command("\uE921","隐藏到托盘",Hide);
        Command("\uE7E8","退出 MyCalender",Close);
        menu.PlacementTarget=sender;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.HorizontalOffset = sender.ActualWidth - menu.MinWidth;
        return menu;
    }

    private void ConfirmRollover()
    {
        if(privateMode || !SaveNote()) return;
        var target=today;
        int count=agenda.Tasks.Count(Overdue);
        if(count==0) return;
        string message=$"将 {count} 项逾期未完成的任务顺延到今天（{target:M月d日}）？\n\n保留原时间和提醒。重复任务和倒数日不变。可按 Ctrl+Z 撤销。";
        if(MessageBox.Show(this,message,"顺延逾期任务",MessageBoxButton.OKCancel,
            MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK &&
            target==today && target==Dates.Today && RollOverdue()) ShowSavedDate(target);
    }

    private void PickDate(object sender,RoutedEventArgs args)
    {
        var window=Sheet(this,"选择日期",295,268);
        var calendar=new Calendar { SelectedDate=focus,DisplayDate=focus,
            FirstDayOfWeek=DayOfWeek.Monday,DisplayDateStart=new DateTime(1901,1,1),DisplayDateEnd=new DateTime(2199,12,31) };
        calendar.SelectedDatesChanged+=(_,_)=>{
            if(calendar.SelectedDate is DateTime selected) { Navigate(selected.Date);window.Close(); }
        };
        Frame(window,window.Title).Children.Add(calendar);
        window.ShowDialog();
    }

    private void Search(object sender,RoutedEventArgs args)
    {
        if (privateMode) return;
        var window=Sheet(this,"搜索任务",468,454);
        var frame=Frame(window,window.Title);
        var input=new TextBox { Margin=new Thickness(0,0,0,10) };
        DockPanel.SetDock(input,Dock.Top);
        frame.Children.Add(input);
        if(agenda.Tasks.Any(t=>t.Repeat!=Repeat.None))
        {
            var hint=Label("重复任务按当前视图逐日列出，视图外的系列只列首次。",12,Muted);
            hint.Margin=new Thickness(0,0,0,8);
            DockPanel.SetDock(hint,Dock.Top);
            frame.Children.Add(hint);
        }
        var results=new ListBox { Background=System.Windows.Media.Brushes.Transparent, BorderThickness=new Thickness(0),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,ItemTemplate=(DataTemplate)window.FindResource("SearchRow") };
        ScrollViewer.SetHorizontalScrollBarVisibility(results,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(results,VirtualizationMode.Recycling);
        var empty=Label("没有匹配的任务",13,Muted);
        frame.Children.Add(new Grid { Children={results,empty} });
        results.AddHandler(System.Windows.Controls.Button.ClickEvent,new RoutedEventHandler((_,e)=>
        {
            if(e.OriginalSource is not Button { DataContext: SearchHit task }) return;
            window.Close();
            Navigate(task.Date);
            UpdateLayout();
            cells.TryGetValue(task.Date,out var cell);
            Edit(task.Date,cell,task.Id);
        }));
        var ordered=index.SearchRows(cells.Keys).OrderBy(t=>t.Date).ToArray();
        void ShowResults()
        {
            string query=input.Text.Trim();
            results.ItemsSource=query.Length==0 ? ordered :
                ordered.Where(t=>t.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            empty.Visibility=results.HasItems ? Visibility.Collapsed : Visibility.Visible;
        }
        input.TextChanged+=(_,_)=>ShowResults();
        window.Loaded+=(_,_)=>input.Focus();
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)window.Close();};
        ShowResults();
        window.ShowDialog();
    }

    private void ChangeFolder(Window owner)
    {
        if (!SaveNote()) return;
        using var picker=new System.Windows.Forms.FolderBrowserDialog { Description="选择空的数据目录，原目录保留为备份" };
        if (picker.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
        try {Storage.Relocate(picker.SelectedPath,agenda,prefs,history.Concat(future).ToArray());StartAi();}
        catch(Exception e) {MessageBox.Show(owner,e.Message,"迁移未完成");}
    }

    private void Export(Window owner)
    {
        if (!SaveNote()) return;
        bool pictures=NoteImages.Ids(agenda).Any();
        var dialog=new SaveFileDialog { Filter=pictures ? "MyCalender 图文存档|*.zip" : "MyCalender 存档|*.json",
            DefaultExt=pictures ? ".zip" : ".json",FileName=$"MyCalender-{DateTime.Today:yyyyMMdd}" };
        if(dialog.ShowDialog(owner)!=true) return;
        try
        {
            if (Path.GetDirectoryName(dialog.FileName)!.Equals(Storage.Folder,StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择数据目录以外的位置存放备份。");
            Storage.Export(dialog.FileName,agenda);
        }
        catch(Exception e) {MessageBox.Show(owner,e.Message,"导出失败");}
    }

    private void Import(Window owner)
    {
        if (!SaveNote()) return;
        var dialog=new OpenFileDialog { Filter="MyCalender 存档|*.json;*.zip" };
        if(dialog.ShowDialog(owner)!=true)return;
        try
        {
            var incoming=NoteImages.Import(dialog.FileName,a=>MessageBox.Show(owner,
                $"用存档中的 {a.Tasks.Count} 条任务、{a.Notes.Count} 张便签、{NoteImages.Ids(a).Count()} 张图片、{a.Goals.Count} 个独立倒数日、{a.Templates.Count} 个模板和日期底色替换当前内容？可用 Ctrl+Z 撤销。",
                "导入存档",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes);
            if(incoming!=null && Commit(incoming)) StartAi();
        }
        catch(Exception e) { MessageBox.Show(owner,e.Message,"无法读取备份"); }
    }

    private void Print()
    {
        var dialog=new PrintDialog();
        if(dialog.ShowDialog()!=true)return;
        var paper=new Grid { Width=dialog.PrintableAreaWidth,Height=dialog.PrintableAreaHeight,Background=Brushes.White };
        var view=new System.Windows.Shapes.Rectangle { Fill=new VisualBrush(Surface){Stretch=Stretch.Uniform} };
        paper.Children.Add(view);
        paper.Measure(new Size(paper.Width,paper.Height));
        paper.Arrange(new Rect(0,0,paper.Width,paper.Height));
        try {dialog.PrintVisual(paper,"MyCalender");}
        catch(Exception e) { MessageBox.Show(this,e.Message,"打印失败"); }
    }
}
