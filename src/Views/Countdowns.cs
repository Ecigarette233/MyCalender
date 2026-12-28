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

    // Linked cards derive their text and date from the task, so moving or renaming
    // a task never leaves a second, outdated copy in the archive.
    private IEnumerable<Goal> Goals()
    {
        foreach(var goal in agenda.Goals) yield return goal;
        foreach(var task in agenda.Tasks.Where(t=>t.Countdown && (t.Repeat!=Repeat.None || !t.Done)))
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
        var area=WorkArea(this);
        double gap=prefs.GoalSnap ? 0 : 8;
        double height=style.Height+gap;
        int rows=Math.Max(1,(int)((area.Height-50)/height));
        return new Point(Left+12+(i/rows)*(style.Width+gap),
            Math.Min(Top+52,area.Bottom-rows*height)+(i%rows)*height);
    }

    private void UpdateGoals()
    {
        if(closing || originalBounds.HasValue || !IsLoaded) return;
        var visible=privateMode || !prefs.ShowGoals ? Array.Empty<Goal>() :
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
                sheet=Widget("目标倒数日",CardStyle.MinWidth,CardStyle.MinHeight,
                    ()=>prefs.GoalSnap,RememberCard);
                goalViews.Add(goal.Id,sheet);
                sheet.Closing+=(_,e)=>{
                    if(closing || !goalViews.ContainsKey(goal.Id)) return;
                    e.Cancel=true;
                    if(originalBounds.HasValue) return;
                    Dispatcher.InvokeAsync(()=>{
                        if (sheet.Tag is Goal current && goalViews.ContainsKey(current.Id))
                            SaveGoal(current with { Style=current.Style with { Hidden=true } });
                    });
                };
            }
            var style=goal.Style;
            var point=sheet.Tag==null && !layout.Windows.ContainsKey(goal.Id) ? CardPosition(style,i) : default;
            LayoutWidget(goal.Id,sheet,style.Pinned,style.Locked,style.Width,style.Height,style.Left,style.Top,point);
            if(sheet.Tag as Goal!=goal || sheet.Content is not Grid { Tag:DateTime rendered } || rendered!=today)
                DrawGoal(sheet,goal);
            sheet.Tag=goal;
            if(!sheet.IsVisible) sheet.Show();
        }
    }

    private void RememberCard(Window sheet)
    {
        if(closing || !sheet.IsVisible || sheet.Tag is not Goal goal || goal.Style.Locked) return;
        var style=goal.Style;
        Remember(goal.Id,Capture(sheet));
        var next=style with { Left=sheet.Left,Top=sheet.Top,Width=sheet.ActualWidth,Height=sheet.ActualHeight };
        if(next!=style && !SaveGoal(goal with {Style=next})) UpdateGoals();
    }
    private void DrawGoal(ContentControl sheet,Goal goal)
    {
        var style=goal.Style;
        var background=Paint(style.Background,style.Shade/100.0);
        bool light=WidgetInk(background.Color)!=Brushes.White;
        var ink=light ? Paint("#162D38") : Brushes.White;
        var accent=light ? Paint("#096B63") : Paint("#A1F2DC");
        if(sheet is Window) sheet.Background=background;
        var grid=new Grid { Tag=today,Background=sheet is Window ? Brushes.Transparent : background };
        sheet.Content=grid;
        var column=new ColumnDefinition();
        grid.ColumnDefinitions.Add(column);
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        int days=(goal.Date-today).Days;
        var count=Label("",style.Size,days<0 ? ink : accent);
        count.FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        count.FontWeight=FontWeights.SemiBold;
        count.Inlines.Add(new System.Windows.Documents.Run(days==0 ? "今天" : Math.Abs(days).ToString()));
        var unit=new System.Windows.Documents.Run(days>0 ? "  天" : "  天前") { FontWeight=FontWeights.Normal };
        if(days!=0) count.Inlines.Add(unit);
        var number=new Viewbox { Child=count,StretchDirection=StretchDirection.DownOnly,
            Margin=new Thickness(8,2,8,4),VerticalAlignment=VerticalAlignment.Center };
        grid.Children.Add(number);
        var line=new Border { Background=ink,Opacity=.15,Width=1,HorizontalAlignment=HorizontalAlignment.Right };
        grid.Children.Add(line);
        var info=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
        Add(grid,info,1);
        var title=Label(goal.Title,16,ink);
        title.FontWeight=FontWeights.SemiBold;
        title.TextWrapping=TextWrapping.Wrap;
        title.ToolTip=new ToolTip { Content=goal.Title, PlacementTarget=grid, Placement=PlacementMode.Top };
        var date=Label("",12,ink);
        date.FontFamily=count.FontFamily;
        date.Opacity=light ? .72 : .80;
        info.Children.Add(title);
        info.Children.Add(date);
        void ArrangeCard(double width,double height)
        {
            double scale=Clamp(Math.Min(width/280,height/86),.72,1.65);
            double pad=Clamp(width*.057,11,28);
            column.Width=new GridLength(Clamp(Math.Min(width*.36,height*1.36),72,width*.40));
            count.FontSize=(days==0 ? style.Size*24.0/47 : style.Size)*scale;
            unit.FontSize=Math.Max(10,11.5*scale);
            line.Height=32*scale;
            info.Margin=new Thickness(pad,0,pad*.72,0);
            date.FontSize=Math.Max(11,12*scale);
            date.Margin=new Thickness(0,Clamp(height*.065,4,12),0,0);
            double available=width-column.Width.Value-info.Margin.Left-info.Margin.Right;
            date.Text=goal.Date.ToString(available<date.FontSize*10 ? "MM月dd日  ·  ddd" : "yyyy.MM.dd  ·  ddd",language);
            // Reserve the gear's column even while hidden so hover never reflows the title.
            title.Margin=new Thickness(0,0,sheet is Window ? Math.Max(0,38-info.Margin.Right) : 0,0);
            title.FontSize=Math.Max(14,16*scale);
            title.LineHeight=Math.Ceiling(title.FontSize*1.35);
            title.MaxHeight=title.LineHeight*(height>=title.LineHeight*2+date.FontSize*1.5+date.Margin.Top+10 ? 2 : 1);
        }
        ArrangeCard(sheet.Width,sheet.Height);
        grid.SizeChanged+=(_,e)=>ArrangeCard(e.NewSize.Width,e.NewSize.Height);
        if(sheet is not Window desktop) return;
        void Menu() => GoalMenu(desktop,goal).IsOpen=true;
        var gear=Button("\uE713",Menu);
        System.Windows.Automation.AutomationProperties.SetName(gear,"倒数日设置");
        gear.FontFamily=new FontFamily("Segoe MDL2 Assets");
        gear.Foreground=ink;
        gear.HorizontalAlignment=HorizontalAlignment.Right;
        gear.VerticalAlignment=VerticalAlignment.Top;
        gear.Width=gear.Height=28;
        gear.FontSize=14;
        gear.Padding=new Thickness(0);
        gear.Margin=new Thickness(0,6,6,0);
        gear.Opacity=0;
        Add(grid,gear,1);
        void ShowGear() => gear.Opacity=!originalBounds.HasValue && (grid.IsMouseOver || gear.IsKeyboardFocused) ? 1 : 0;
        grid.MouseEnter+=(_,_)=>ShowGear();
        grid.MouseLeave+=(_,_)=>ShowGear();
        gear.IsKeyboardFocusedChanged+=(_,_)=>ShowGear();
        grid.MouseRightButtonUp+=(_,_)=>Menu();
        grid.MouseLeftButtonDown+=(_,e)=>{
            if(e.ClickCount==2) { EditGoal(goal); return; }
            if(style.Locked || e.LeftButton!=MouseButtonState.Pressed) return;
            desktop.DragMove();
        };
    }

    private bool Linked(Goal goal) => agenda.Tasks.Any(t=>t.Id==goal.Id);

    private bool RemoveGoal(Window owner,Goal goal) =>
        ConfirmRemoval(owner,Linked(goal) ? "取消倒数日？关联的日历任务会保留。" : "删除这个倒数日？") &&
        SaveGoal(goal,true);

    private ContextMenu GoalMenu(Window owner,Goal goal)
    {
        var menu=new ContextMenu();
        MenuItem(menu,"编辑倒数日",()=>EditGoal(goal)).Icon=Icon("\uE70F");
        var style=goal.Style;
        void Change(CardStyle next) => SaveGoal(goal with { Style=next });
        WidgetCommands(menu,"倒数日",style.Pinned,style.Locked,
            ()=>Change(style with { Pinned=!style.Pinned }),
            ()=>Change(style with { Locked=!style.Locked }),
            ()=>{
                var size=new Size(CardStyle.DefaultWidth,CardStyle.DefaultHeight);
                if(SaveGoal(goal with { Style=style with { Width=size.Width,Height=size.Height } }))
                    ResetWidget(goal.Id,owner,size);
            },
            ()=>Change(style with { Hidden=true }),()=>RemoveGoal(owner,goal),Linked(goal));
        return menu;
    }

    private CardStyle DefaultCard() => new() { Background=prefs.GoalColor,Shade=prefs.GoalShade,
        Size=prefs.GoalSize,Locked=prefs.GoalLocked };

    private void EditGoal(Goal? original)
    {
        var goal=original ?? new Goal(Guid.NewGuid(),focus,"",DefaultCard());
        bool linked=Linked(goal);
        var window=Sheet(this,original==null ? "新建倒数日" : "编辑倒数日",368,488);
        var frame=Frame(window,window.Title);
        var fields=new StackPanel();
        var title=new TextBox { Text=goal.Title,IsReadOnly=linked };
        var date=new DatePicker { SelectedDate=goal.Date,IsEnabled=!linked,DisplayDateStart=new DateTime(1901,1,1),
            DisplayDateEnd=new DateTime(2199,12,31) };
        var style=goal.Style;
        var color=new Button { Background=Paint(style.Background),Height=26 };
        var shade=new Slider { Minimum=5,Maximum=100,Value=style.Shade,IsSnapToTickEnabled=true,AutoToolTipPlacement=AutoToolTipPlacement.TopLeft };
        var size=new Slider { Minimum=20,Maximum=56,Value=style.Size,IsSnapToTickEnabled=true,AutoToolTipPlacement=AutoToolTipPlacement.TopLeft };
        var sample=new ContentControl { Width=336,Height=86,IsHitTestVisible=false,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch };
        fields.Children.Add(new Border { Child=sample,Margin=new Thickness(0,0,0,14),ClipToBounds=true,
            Background=new LinearGradientBrush(Color.FromRgb(135,159,174),Color.FromRgb(52,78,99),25) });
        void Preview()
        {
            style=style with { Shade=(int)shade.Value,Size=(int)size.Value };
            var draft=goal with { Style=style,Title=title.Text.Trim().Length==0 ? "目标名称" : title.Text.Trim(),
                Date=date.SelectedDate ?? goal.Date };
            DrawGoal(sample,draft);
            if(goalViews.TryGetValue(goal.Id,out var sheet)) DrawGoal(sheet,draft);
        }
        color.Click+=(_,_)=>PickColor(style.Background,hex=>{
            style=style with { Background=hex };
            color.Background=Paint(hex);
            Preview();
        });
        shade.ValueChanged+=(_,_)=>{
            style=style with { Shade=(int)shade.Value };
            var brush=Paint(style.Background,style.Shade/100.0);
            if(sample.Content is Grid grid) grid.Background=brush;
            if(goalViews.TryGetValue(goal.Id,out var sheet)) sheet.Background=brush;
        };
        size.ValueChanged+=(_,_)=>Preview();
        title.TextChanged+=(_,_)=>Preview();
        date.SelectedDateChanged+=(_,_)=>Preview();
        Preview();
        // The window tag tracks committed data, including any changes made while editing.
        window.Closed+=(_,_)=>{
            if(goalViews.TryGetValue(goal.Id,out var sheet) && sheet.Tag is Goal current) DrawGoal(sheet,current);
        };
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
        var locked=new CheckBox { Content="锁定位置和大小",IsChecked=style.Locked,Margin=new Thickness(20,0,0,0) };
        var pin=new CheckBox { Content="置顶",IsChecked=style.Pinned };
        fields.Children.Add(new StackPanel { Orientation=Orientation.Horizontal,Children={pin,locked} });
        var info=Label(linked ? "名称与日期跟随日历任务，取消倒数日会保留任务。" : "独立倒数日不会在日历中额外创建任务。",12,Muted);
        info.TextWrapping=TextWrapping.Wrap;
        info.Margin=new Thickness(0,12,0,0);
        fields.Children.Add(info);
        var footer=new DockPanel { LastChildFill=false,Margin=new Thickness(0,8,0,4) };
        var save=Button("保存",()=>{
            if (title.Text.Trim()=="" || date.SelectedDate==null)
            { info.Text="请填写目标名称和有效日期。";return; }
            var next=style with { Locked=locked.IsChecked==true,Pinned=pin.IsChecked==true };
            if (!SaveGoal(goal with { Title=title.Text.Trim(),Date=date.SelectedDate.Value.Date,Style=next })) return;
            if(original==null) RevealGoals();
            window.Close();
        });
        save.Width=96;
        save.Height=32;
        save.Background=Primary;
        DockPanel.SetDock(save,Dock.Right);
        footer.Children.Add(save);
        if(original!=null)
        {
            var remove=Button(linked ? "取消倒数日" : "删除倒数日",()=>{
                if(RemoveGoal(window,goal)) window.Close();
            });
            remove.Width=save.Width;
            remove.Height=save.Height;
            remove.Foreground=Paint("#F59B96");
            footer.Children.Add(remove);
        }
        DockPanel.SetDock(footer,Dock.Bottom);
        frame.Children.Add(footer);
        frame.Children.Add(new ScrollViewer { Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        window.Loaded+=(_,_)=>title.Focus();
        window.PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Escape) window.Close(); };
        window.ShowDialog();
    }

    private void RevealGoals()
    {
        if(prefs.ShowGoals) return;
        prefs.ShowGoals=true;
        DelaySettings();
        UpdateGoals();
    }

    private void ManageGoals()
    {
        ManageItems("倒数日",()=>EditGoal(null),Items);
        IEnumerable<ManagementRow> Items(Window window)
        {
            foreach(var goal in Goals().OrderBy(g=>g.Date))
            {
                bool hidden=goal.Style.Hidden || !prefs.ShowGoals;
                bool Toggle()
                {
                    bool hide=!hidden;
                    if(goal.Style.Hidden!=hide &&
                        !SaveGoal(goal with { Style=goal.Style with { Hidden=hide } })) return false;
                    if(hidden) RevealGoals();
                    return true;
                }
                yield return new ManagementRow(Label($"{goal.Date:yyyy-MM-dd}    {goal.Title}"),
                    ()=>{window.Close();EditGoal(goal);},()=>RemoveGoal(window,goal),hidden,Toggle,Linked(goal));
            }
        }
    }
}
