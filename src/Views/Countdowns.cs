using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private readonly Dictionary<Guid,Window> goalViews=[];

    private void GoalsClick(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=(FrameworkElement)sender,Placement=PlacementMode.Bottom };
        MenuItem(menu,"新建倒数日",()=>EditGoal(null),!privateMode);
        MenuItem(menu,"管理倒数日",ManageGoals,!privateMode);
        menu.IsOpen=true;
    }

    // Linked cards derive their text and date from the task, so moving or renaming
    // a task never leaves a second, outdated copy in the archive.
    private IEnumerable<Goal> Goals()
    {
        foreach(var goal in agenda.Goals) yield return goal;
        foreach(var task in agenda.Tasks.Where(t=>t.Countdown && !t.Done))
        {
            var date=task.Date;
            if(task.Repeat!=Repeat.None)
            {
                if(date<today) date=today;
                var end=new DateTime(2199,12,31);
                if(task.Until is DateTime until && until<end) end=until;
                if(task.Repeat==Repeat.Study && (end-task.Date).Days>30) end=task.Date.AddDays(30);
                while(date<=end && (!task.Occurs(date,holidays) || task.Finished(date)))
                    date=date.AddDays(1);
                if(date>end) continue;
            }
            yield return new Goal(task.Id,date,task.Title,task.Card ?? new CardStyle());
        }
    }

    private bool SaveGoal(Goal goal,bool delete=false)
    {
        if(!delete && goal.Style.Locked && (goal.Style.Left==null || goal.Style.Top==null))
        {
            var point=goalViews.TryGetValue(goal.Id,out var sheet) ? new Point(sheet.Left,sheet.Top) :
                CardPosition(goal.Style,Goals().Count(g=>!g.Style.Hidden && g.Date<=goal.Date));
            goal=goal with { Style=goal.Style with { Left=point.X,Top=point.Y } };
        }
        var linked=agenda.Tasks.FirstOrDefault(t=>t.Id==goal.Id);
        if(linked!=null)
        {
            var tasks=agenda.Tasks.ToList();
            tasks[tasks.IndexOf(linked)]=linked with { Countdown=!delete,Card=delete ? null : goal.Style };
            return Commit(agenda with { Tasks=tasks });
        }
        var goals=agenda.Goals.ToList();
        int index=goals.FindIndex(g=>g.Id==goal.Id);
        if(delete) goals.RemoveAll(g=>g.Id==goal.Id);
        else if(index<0) goals.Add(goal);
        else goals[index]=goal;
        return Commit(agenda with { Goals=goals });
    }

    private Point CardPosition(CardStyle style,int i)
    {
        var area=SystemParameters.WorkArea;
        double height=118+style.Size*1.4;
        int rows=Math.Max(1,(int)((area.Height-50)/height));
        return new Point(Left+12+(i/rows)*(Math.Max(214,style.Size*5.5)+8),
            Math.Min(Top+52,area.Bottom-rows*height)+(i%rows)*height);
    }

    private void UpdateGoals()
    {
        if(closing || !IsLoaded) return;
        var visible=privateMode ? Array.Empty<Goal>() :
            Goals().Where(g=>!g.Style.Hidden).OrderBy(g=>g.Date).ToArray();
        foreach(var id in goalViews.Keys.Except(visible.Select(g=>g.Id)).ToArray())
        {
            var old=goalViews[id];
            goalViews.Remove(id);
            old.Close();
        }
        for(int i=0;i<visible.Length;i++)
        {
            var goal=visible[i];
            if(!goalViews.TryGetValue(goal.Id,out var sheet))
            {
                sheet=Sheet(this,"目标倒数日",214,140);
                sheet.WindowStartupLocation=WindowStartupLocation.Manual;
                sheet.ShowActivated=false;
                sheet.BorderThickness=new Thickness(0);
                goalViews.Add(goal.Id,sheet);
                sheet.Closing+=(_,e)=>{
                    if(closing || !goalViews.ContainsKey(goal.Id)) return;
                    e.Cancel=true;
                    Dispatcher.InvokeAsync(()=>{
                        if (sheet.Tag is Goal current && goalViews.ContainsKey(current.Id))
                            SaveGoal(current with { Style=current.Style with { Hidden=true } });
                    });
                };
            }
            var style=goal.Style;
            sheet.Tag=goal;
            sheet.Topmost=style.Pinned;
            sheet.Height=110+style.Size*1.4;
            sheet.Width=Math.Max(214,style.Size*5.5);
            var point=CardPosition(style,i);
            PositionWidget(sheet,style.Left ?? point.X,style.Top ?? point.Y);
            DrawGoal(sheet,goal);
            if(!sheet.IsVisible) sheet.Show();
        }
    }

    private void DrawGoal(Window sheet,Goal goal)
    {
        var style=goal.Style;
        var background=Paint(style.Background,style.Shade/100.0);
        var ink=WidgetInk(background.Color);
        sheet.Background=background;
        var grid=new Grid { Background=Brushes.Transparent };
        sheet.Content=grid;
        var content=new StackPanel { VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,6,12,0) };
        grid.Children.Add(content);
        void Center(string text,double size,double opacity=1)
        {
            var label=Label(text,size,ink);
            label.TextAlignment=TextAlignment.Center;
            label.Opacity=opacity;
            label.ToolTip=text;
            content.Children.Add(label);
        }
        int days=(goal.Date-today).Days;
        Center(goal.Title,14);
        var count=Label("",style.Size,ink);
        count.TextAlignment=TextAlignment.Center;
        count.Margin=new Thickness(0,4,0,6);
        if(days==0) count.Text="今天";
        else
        {
            count.Inlines.Add(new System.Windows.Documents.Run(days>0 ? "还有  " : "已过  ") { FontSize=13 });
            count.Inlines.Add(new System.Windows.Documents.Run(Math.Abs(days).ToString()) { FontWeight=FontWeights.SemiBold });
            count.Inlines.Add(new System.Windows.Documents.Run("  天") { FontSize=13 });
        }
        content.Children.Add(count);
        Center(goal.Date.ToString("yyyy年M月d日  dddd",language),12,.78);
        void Menu()
        {
            var menu=new ContextMenu();
            MenuItem(menu,"编辑倒数日",()=>EditGoal(goal));
            void Change(CardStyle next) => SaveGoal(goal with { Style=next });
            MenuItem(menu,style.Pinned ? "取消置顶" : "置顶",()=>Change(style with { Pinned=!style.Pinned }));
            MenuItem(menu,style.Locked ? "解锁位置" : "锁定位置",()=>Change(style with { Locked=!style.Locked }));
            MenuItem(menu,"隐藏倒数日",()=>Change(style with { Hidden=true }));
            menu.IsOpen=true;
        }
        var gear=Button("\uE713",Menu,"倒数日设置");
        gear.FontFamily=new FontFamily("Segoe MDL2 Assets");
        gear.Foreground=ink;
        gear.HorizontalAlignment=HorizontalAlignment.Right;
        gear.VerticalAlignment=VerticalAlignment.Top;
        gear.Padding=new Thickness(7);
        gear.Opacity=0;
        grid.Children.Add(gear);
        grid.MouseEnter+=(_,_)=>gear.Opacity=1;
        grid.MouseLeave+=(_,_)=>gear.Opacity=0;
        grid.MouseRightButtonUp+=(_,_)=>Menu();
        grid.MouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount==2) { EditGoal(goal); return; }
            if(style.Locked || e.LeftButton!=MouseButtonState.Pressed) return;
            var before=new Point(sheet.Left,sheet.Top);
            sheet.DragMove();
            if(before==new Point(sheet.Left,sheet.Top) || !goalViews.ContainsKey(goal.Id)) return;
            var current=(Goal)sheet.Tag;
            if(!SaveGoal(current with { Style=current.Style with { Left=sheet.Left,Top=sheet.Top } })) UpdateGoals();
        };
    }

    private void EditGoal(Goal? original)
    {
        var goal=original ?? new Goal(Guid.NewGuid(),focus,"",new CardStyle());
        bool linked=agenda.Tasks.Any(t=>t.Id==goal.Id);
        var window=Sheet(this,original==null ? "新建倒数日" : "编辑倒数日",368,400);
        var frame=Frame(window,window.Title);
        var fields=new StackPanel();
        var title=new TextBox { Text=goal.Title,IsReadOnly=linked };
        var date=new DatePicker { SelectedDate=goal.Date,IsEnabled=!linked,DisplayDateStart=new DateTime(1901,1,1),
            DisplayDateEnd=new DateTime(2199,12,31) };
        var style=goal.Style;
        var color=new Button { Background=Paint(style.Background),Height=26 };
        color.Click+=(_,_)=>PickColor(style.Background,hex=>{
            style=style with { Background=hex };
            color.Background=Paint(hex);
        });
        var shade=new Slider { Minimum=5,Maximum=100,Value=style.Shade,IsSnapToTickEnabled=true,AutoToolTipPlacement=AutoToolTipPlacement.TopLeft };
        var size=new Slider { Minimum=20,Maximum=56,Value=style.Size,IsSnapToTickEnabled=true,AutoToolTipPlacement=AutoToolTipPlacement.TopLeft };
        void Field(string caption,Control control)
        {
            var row=new DockPanel { Margin=new Thickness(0,0,0,10),MinHeight=32 };
            var label=Label(caption,13,Muted);
            label.Width=100;
            control.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(label);
            row.Children.Add(control);
            fields.Children.Add(row);
        }
        Field("目标名称",title);
        Field("目标日期",date);
        Field("卡片底色",color);
        Field("背景不透明度",shade);
        Field("数字字号",size);
        var locked=new CheckBox { Content="锁定位置",IsChecked=style.Locked,Margin=new Thickness(20,0,0,0) };
        var pin=new CheckBox { Content="置顶",IsChecked=style.Pinned };
        fields.Children.Add(new StackPanel { Orientation=Orientation.Horizontal,Children={pin,locked} });
        var info=Label(linked ? "名称与日期跟随日历任务，移除倒数日会保留任务。" : "独立倒数日不会在日历中额外创建任务。",12,Muted);
        info.TextWrapping=TextWrapping.Wrap;
        info.Margin=new Thickness(0,12,0,0);
        fields.Children.Add(info);
        var footer=new DockPanel { Margin=new Thickness(0,8,0,4) };
        var save=Button("保存",()=>{
            if (title.Text.Trim()=="" || date.SelectedDate==null)
            { info.Text="请填写目标名称和有效日期。";return; }
            var next=style with { Shade=(int)shade.Value,Size=(int)size.Value,Locked=locked.IsChecked==true,Pinned=pin.IsChecked==true };
            if (SaveGoal(goal with { Title=title.Text.Trim(),Date=date.SelectedDate.Value.Date,Style=next })) window.Close();
        });
        save.Background=Primary;
        DockPanel.SetDock(save,Dock.Right);
        footer.Children.Add(save);
        if(original!=null)
            footer.Children.Add(Button("移除倒数日",()=>{
                if (MessageBox.Show(window,"移除这个倒数日？日历任务不会被删除。","MyCalender",MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes && SaveGoal(goal,true)) window.Close();
            }));
        DockPanel.SetDock(footer,Dock.Bottom);
        frame.Children.Add(footer);
        frame.Children.Add(new ScrollViewer { Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        window.Loaded+=(_,_)=>title.Focus();
        window.PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Escape) window.Close(); };
        window.ShowDialog();
    }

    private void ManageGoals()
    {
        var window=Sheet(this,"管理倒数日",412,366);
        var list=new StackPanel();
        Frame(window,window.Title).Children.Add(new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        void Refresh()
        {
            list.Children.Clear();
            foreach(var goal in Goals().OrderBy(g=>g.Date))
            {
                var line=new DockPanel { Background=UI.Panel,Margin=new Thickness(0,0,0,2) };
                var toggle=Button(goal.Style.Hidden ? "显示" : "隐藏",()=>{
                    if(SaveGoal(goal with { Style=goal.Style with { Hidden=!goal.Style.Hidden } })) Refresh();
                });
                DockPanel.SetDock(toggle,Dock.Right);
                line.Children.Add(toggle);
                var edit=Button("",()=>{window.Close();EditGoal(goal);},"编辑或移除倒数日");
                edit.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                edit.Content=Label($"{goal.Date:yyyy-MM-dd}    {goal.Title}");
                line.Children.Add(edit);
                list.Children.Add(line);
            }
            if(list.Children.Count==0) list.Children.Add(Label("暂无倒数日。也可以右键日历任务，选择「设为倒数日」。",12,Muted));
        }
        Refresh();
        window.ShowDialog();
    }
}
