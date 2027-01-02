using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private enum SettingsPage { Calendar, Cells, Notes, Goals, Pictures, General, About }
    private Action<SettingsPage>? showSettings;
    private Window? settingsWindow;

    private void Preferences(SettingsPage page = SettingsPage.Calendar)
    {
        if(originalBounds.HasValue) return;
        if(showSettings!=null) { showSettings(page); return; }
        var window = Sheet(this,"MyCalender 设置",782,610);
        var ink=Paint("#1B2C38");
        var muted=Paint("#556979");
        var accent=Paint("#00776F");
        var tint=Paint("#DDF2EF");
        var surface=Brushes.White;
        var rule=Paint("#E4EBEF");
        window.Background=Paint("#F3F6F8");
        window.Foreground=ink;
        window.BorderBrush=Paint("#BFCBD3");
        var theme=window.Resources;
        theme["Accent"]=theme["ButtonInk"]=accent;
        theme["ButtonHover"]=Paint("#10007670");
        theme["ButtonDown"]=Paint("#21007670");
        theme["TextInputFill"]=theme["FieldFill"]=surface;
        theme["FieldInk"]=ink;
        theme["FieldHover"]=tint;
        theme["FieldBorder"]=Paint("#CED9E0");
        theme["ScrollThumb"]=Paint("#BDCCD4");
        theme[SystemParameters.VerticalScrollBarWidthKey]=10.0;
        TextBlock Label(string text,double size=13,Brush? brush=null) => UI.Label(text,size,brush ?? ink);

        var frame = Frame(window,window.Title);
        var sidebar = new DockPanel { Width=146, Margin=new Thickness(0,0,20,0) };
        var nav = new StackPanel();
        frame.Children.Add(sidebar);
        var content=new DockPanel { Background=surface,LastChildFill=true };
        frame.Children.Add(new Border { Child=content,Background=surface,Padding=new Thickness(20,14,6,10),
            BorderBrush=rule,BorderThickness=new Thickness(1) });
        var heading=Label("",21);
        heading.FontWeight=FontWeights.SemiBold;
        DockPanel.SetDock(heading,Dock.Top);
        content.Children.Add(heading);
        var subnav=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,8,0,0) };
        DockPanel.SetDock(subnav,Dock.Top);
        content.Children.Add(subnav);
        var body = new StackPanel { Margin=new Thickness(0,0,12,0) };
        var scroll = new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        content.Children.Add(scroll);
        var pages=new System.Collections.Generic.Dictionary<SettingsPage,Button>();
        bool appearance=false;
        var views=new Button { Content="视图与日期" };
        var layout=new Button { Content="外观与布局" };
        views.Click+=(_,_)=>{appearance=false;Open(SettingsPage.Calendar);};
        layout.Click+=(_,_)=>{appearance=true;Open(SettingsPage.Calendar);};
        subnav.Children.Add(views);
        subnav.Children.Add(layout);
        void Apply()
        {
            switch(page)
            {
                case SettingsPage.Calendar: ApplyCalendar(); break;
                case SettingsPage.Cells: Render(); break;
                case SettingsPage.Notes:
                case SettingsPage.Pictures: UpdateNotes(); break;
                case SettingsPage.Goals: UpdateGoals(); break;
                case SettingsPage.General: Schedule(); break;
            }
            DelaySettings();
        }

        Border Line(string name, FrameworkElement control)
        {
            if (control is not Button { Content: string })
                System.Windows.Automation.AutomationProperties.SetName(control,name);
            var line = new DockPanel { Background=surface, MinHeight=41 };
            control.VerticalAlignment=VerticalAlignment.Center;
            control.Margin=new Thickness(8,4,6,4);
            DockPanel.SetDock(control,Dock.Right);
            line.Children.Add(control);
            var label=Label(name);
            label.Margin=new Thickness(6,0,0,0);
            line.Children.Add(label);
            var row=new Border { Child=line,BorderBrush=rule,BorderThickness=new Thickness(0,0,0,1) };
            body.Children.Add(row);
            return row;
        }

        void Section(string title)
        {
            var section=Label(title,14);
            section.FontWeight=FontWeights.SemiBold;
            section.Margin=new Thickness(0,body.Children.Count==0 ? 16 : 20,0,6);
            body.Children.Add(section);
        }

        void Flag(string name, bool value, Action<bool> change)
        {
            var check = new CheckBox { IsChecked=value, Style=(Style)window.FindResource("Switch"),
                Foreground=muted, Content=value ? "开" : "关" };
            check.Click+=(_,_) =>
            {
                bool enabled=check.IsChecked==true;
                check.Content=enabled ? "开" : "关";
                change(enabled);
                Apply();
            };
            Line(name,check);
        }

        void Choice(string name, string[] values, int value, Action<int> change)
        {
            var combo = new ComboBox { ItemsSource=values,SelectedIndex=value,Width=160,Padding=new Thickness(5) };
            combo.SelectionChanged+=(_,_)=>{if (combo.SelectedIndex<0) return; change(combo.SelectedIndex);Apply();};
            Line(name,combo);
        }

        void Previews(string[] labels,int selected,Action<int> select,int offset=0)
        {
            var choices = new UniformGrid { Rows=1, Background=surface, Margin=new Thickness(0,0,0,1) };
            for(int i=0;i<labels.Length;i++)
            {
                int index=i+offset;
                var button=Button(labels[i],()=>{select(index);Apply();Open(page);});
                var content=new StackPanel { Orientation=page==SettingsPage.Calendar ? Orientation.Horizontal : Orientation.Vertical };
                var iconInk=index==selected ? accent : Paint("#798E9F");
                var tile=new Border { Width=58,Height=40,Background=Brushes.Transparent,Padding=new Thickness(1) };
                if(page==SettingsPage.Calendar)
                {
                    int rows=index<2 ? 4 : 1;
                    var grid=new UniformGrid { Rows=rows, Columns=5 };
                    for(int j=0;j<rows*5;j++)
                    {
                        bool dim=index switch { 0=>j<5 || j>=15, 1=>j<2 || j>17, 3=>j==0 || j==4, _=>false };
                        grid.Children.Add(new Border { Background=iconInk,Margin=new Thickness(1),Opacity=dim ? .18 : .8 });
                    }
                    tile.Child=grid;
                }
                else
                {
                    var lines=new UniformGrid { Columns=1 };
                    for(int j=1;j<=3;j++)
                    {
                        var line=new DockPanel();
                        if(i>0) line.Children.Add(Label(i==1 ? j+"  " : "•  ",9,iconInk));
                        line.Children.Add(new Border { Height=3,Background=iconInk,Margin=new Thickness(0,0,j==3 ? 12 : 0,0) });
                        lines.Children.Add(line);
                    }
                    tile.Child=lines;
                }
                content.Children.Add(tile);
                var description=new StackPanel { VerticalAlignment=VerticalAlignment.Center,
                    Margin=page==SettingsPage.Calendar ? new Thickness(14,0,0,0) : new Thickness(0,6,0,0) };
                var title=Label(labels[i],13,index==selected ? accent : ink);
                title.FontWeight=FontWeights.SemiBold;
                title.HorizontalAlignment=page==SettingsPage.Calendar ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                description.Children.Add(title);
                content.Children.Add(description);
                if(page==SettingsPage.Calendar)
                {
                    string[] tips=["按周滚动，可跨月","从月初排到月末","显示选中日所在周","从选中日连续显示"];
                    var tip=Label(tips[index],12,muted);
                    tip.Margin=new Thickness(0,4,0,0);
                    description.Children.Add(tip);
                }
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                content.HorizontalAlignment=HorizontalAlignment.Center;
                button.Margin=new Thickness(i==0 ? 0 : 4,0,i==labels.Length-1 ? 0 : 4,6);
                button.Padding=new Thickness(0,0,0,0);
                button.Background=index==selected ? Paint("#F2FBF9") : surface;
                button.Content=new Border { Child=content,Padding=new Thickness(6,11,6,11),
                    BorderBrush=index==selected ? accent : rule,BorderThickness=new Thickness(1) };
                System.Windows.Automation.AutomationProperties.SetName(button,labels[i]);
                choices.Children.Add(button);
            }
            body.Children.Add(choices);
        }

        void Number(string name,int min,int max,int value,Action<int> change)
        {
            Choice(name, Enumerable.Range(min,max-min+1).Select(n=>n.ToString()).ToArray(),value-min,i=>change(i+min));
        }

        void ColorField(string name,string color,Action<string> change)
        {
            var swatch=new Button { Width=84,Height=23, Background=Paint(color), ToolTip=color,
                Foreground=Paint("#ACBCC6"),BorderThickness=new Thickness(1),Padding=new Thickness(0) };
            swatch.Click+=(_,_)=> PickColor(color,hex=>
            {
                color=hex;
                swatch.Background=Paint(hex);
                swatch.ToolTip=hex;
                change(hex);
                Apply();
            });
            Line(name,swatch);
        }

        void OpacityField(int value, Action<int> change,int minimum=0)
        {
            var slider = new Slider { Minimum=minimum,Maximum=100,Value=value,Width=175, IsSnapToTickEnabled=true,
                TickFrequency=1,AutoToolTipPlacement=System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
            slider.ValueChanged+=(_,_)=>{
                change((int)slider.Value);
                if(page==SettingsPage.Calendar) glass.Opacity=Math.Max(.004,prefs.Shade/100.0);
                if(page==SettingsPage.Notes) UpdateNoteAppearance();
                DelaySettings();
            };
            Line("背景不透明度",slider);
        }

        void Describe(string text)
        {
            var label=Label(text,12.5,muted);
            label.TextWrapping=TextWrapping.Wrap;
            label.Margin=new Thickness(0,8,0,10);
            body.Children.Add(label);
        }

        void Open(SettingsPage index)
        {
            page=index;
            body.Children.Clear();
            scroll.ScrollToHome();
            heading.Text=(string)pages[page].Content;
            foreach(var item in pages)
            {
                bool selected=item.Key==page;
                item.Value.Background=selected ? tint : Brushes.Transparent;
                item.Value.FontWeight=selected ? FontWeights.SemiBold : FontWeights.Normal;
                item.Value.Padding=new Thickness(12,0,0,0);
                item.Value.Foreground=selected ? accent : muted;
            }
            subnav.Visibility=page==SettingsPage.Calendar ? Visibility.Visible : Visibility.Collapsed;
            foreach(Button tab in subnav.Children)
            {
                bool selected=tab==(appearance ? layout : views);
                tab.Foreground=selected ? accent : muted;
                tab.Padding=new Thickness(0,5,0,5);
                tab.Margin=new Thickness(0,0,22,0);
                tab.BorderThickness=new Thickness(0,0,0,selected ? 2 : 0);
            }
            switch(page)
            {
                case SettingsPage.Calendar when appearance: AppearanceOptions(); break;
                case SettingsPage.Calendar: ViewOptions(); break;
                case SettingsPage.Cells: CellOptions(); break;
                case SettingsPage.Notes: NoteOptions(); break;
                case SettingsPage.Goals: GoalOptions(); break;
                case SettingsPage.Pictures: PictureOptions(); break;
                case SettingsPage.General: GeneralOptions(); break;
                case SettingsPage.About: About(); break;
            }
        }

        void ViewOptions()
        {
            Section("视图样式");
            var modes=new UniformGrid { Rows=1,Margin=new Thickness(0,2,0,8) };
            bool month=prefs.View<2;
            void Mode(string name,bool monthly)
            {
                var button=Button(name,()=>{
                    if(month==monthly) return;
                    prefs.View=monthly ? monthView : weekView;
                    Apply();
                    Open(page);
                });
                button.Foreground=month==monthly ? accent : muted;
                button.Background=month==monthly ? tint : window.Background;
                button.FontWeight=month==monthly ? FontWeights.SemiBold : FontWeights.Normal;
                button.HorizontalContentAlignment=HorizontalAlignment.Center;
                modes.Children.Add(button);
            }
            Mode("月视图",true);
            Mode("周视图",false);
            body.Children.Add(modes);
            if(month) Previews(["浮动月份","完整月份"],prefs.View,i=>{
                prefs.View=i;
                if(i==0) focus=today;
            });
            else Previews(["固定单行","浮动单行"],prefs.View,i=>prefs.View=i,2);
            if (prefs.View==0)
            {
                Number("显示行数",1,8,prefs.Rows,v=>{
                    prefs.Rows=v;
                    prefs.Past=Math.Min(prefs.Past,v-1);
                    focus=today;
                    Open(page);
                });
                Number("保留已过周数",0,prefs.Rows-1,prefs.Past,v=>{
                    prefs.Past=v;
                    focus=today;
                });
            }
            if (prefs.View==3) Number("连续天数",1,14,prefs.Columns,v=>prefs.Columns=v);
            if (prefs.View==1) Flag("月初和月末留空",prefs.MonthGap,v=>prefs.MonthGap=v);
            if (prefs.View!=3)
            {
                Section("星期与周数");
                Flag("显示自然周数",prefs.WeekNumbers,v=>prefs.WeekNumbers=v);
                Border startRow=null!, endRow=null!;
                void ShowTerm(bool show)
                {
                    prefs.TeachingWeeks=show;
                    startRow.Visibility=endRow.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
                }
                Flag("显示教学周数",prefs.TeachingWeeks,ShowTerm);
                var term=new DatePicker { SelectedDate=prefs.Semester,Width=155 };
                var end=new DatePicker { SelectedDate=prefs.SemesterEnd,Width=155,
                    DisplayDateStart=prefs.Semester,IsEnabled=prefs.Semester.HasValue };
                term.SelectedDateChanged+=(_,_)=>{
                    prefs.Semester=term.SelectedDate?.Date;
                    if(prefs.Semester==null || end.SelectedDate<prefs.Semester) end.SelectedDate=null;
                    end.DisplayDateStart=prefs.Semester;
                    end.IsEnabled=prefs.Semester.HasValue;
                    Apply();
                };
                end.SelectedDateChanged+=(_,_)=>{prefs.SemesterEnd=end.SelectedDate?.Date; Apply();};
                startRow=Line("教学周起始日（所在周为第 1 周）",term);
                endRow=Line("教学周截止日（含当周，留空不限）",end);
                ShowTerm(prefs.TeachingWeeks);
                Flag("只看周一至周五",prefs.WeekdaysOnly,v=>prefs.WeekdaysOnly=v);
                Flag("周日为每周第一天",prefs.Sunday,v=>prefs.Sunday=v);
            }
            Section("中国大陆节假日");
            Flag("显示节假日与调休",prefs.Holidays,v=>prefs.Holidays=v);
            Flag("联网更新放假安排",prefs.Online,v=>prefs.Online=v);
            var status=Label(holidays.Status,13,muted);
            var refresh=new Button { Content="更新当前年份" };
            refresh.Click+=async (_,_)=>{
                if(!prefs.Online) {status.Text="请先开启联网更新";return;}
                refresh.IsEnabled=false;
                status.Text="正在更新…";
                await holidays.Refresh(focus.Year,true);
                refresh.IsEnabled=true;
                status.Text=holidays.Status;
            };
            Line("放假安排",refresh);
            status.Margin=new Thickness(0,8,0,4);
            body.Children.Add(status);
        }

        void CellOptions()
        {
            Section("任务列表");
            Previews(["无项目符号","数字编号","圆点"],prefs.Bullet,v=>prefs.Bullet=v);
            Number("单元格间隙",0,10,prefs.Gap,v=>prefs.Gap=v);
            Number("任务行距",0,12,prefs.Spacing,v=>prefs.Spacing=v);
            Flag("编辑框显示勾选框",prefs.EditorCheck,v=>prefs.EditorCheck=v);
            Flag("单元格显示勾选框",prefs.CellCheck,v=>prefs.CellCheck=v);
            Flag("任务只显示一行",prefs.OneLine,v=>prefs.OneLine=v);
            Section("已完成任务");
            Flag("显示已完成任务",prefs.ShowDone,v=>{prefs.ShowDone=v;hideCompleted=false;});
            Flag("显示完成标记",prefs.DoneMark,v=>prefs.DoneMark=v);
            Flag("删除线",prefs.Strike,v=>prefs.Strike=v);
            Flag("淡化文字",prefs.Fade,v=>prefs.Fade=v);
            Flag("已完成任务排到最后",prefs.Sink,v=>prefs.Sink=v);
        }

        void AppearanceOptions()
        {
            Section("字体和颜色");
            var fonts=Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(name=>name).ToArray();
            Choice("字体",fonts,Array.IndexOf(fonts,prefs.Font),v=>prefs.Font=fonts[v]);
            Number("日期字号",11,30,prefs.DaySize,v=>prefs.DaySize=v);
            Number("任务字号",10,30,prefs.Size,v=>prefs.Size=v);
            OpacityField(prefs.Shade,v=>prefs.Shade=v);
            ColorField("日历底色",prefs.Background,v=>prefs.Background=v);
            ColorField("文字",prefs.Text,v=>prefs.Text=v);
            ColorField("今日边框",prefs.Highlight,v=>prefs.Highlight=v);
            Number("今日边框粗细（像素）",1,4,prefs.TodayBorder,v=>prefs.TodayBorder=v);
            Section("布局与窗口");
            Flag("毛玻璃（取决于系统支持）",prefs.Blur,v=>prefs.Blur=v);
            Flag("阴影",prefs.Shadow,v=>prefs.Shadow=v);
            Flag("自动隐藏工具栏",prefs.AutoHide,v=>prefs.AutoHide=v);
            Line("位置和大小",Button("调整桌面布局",AdjustBounds));
        }

        void NoteOptions()
        {
            Section("显示");
            Flag("显示便签",prefs.Notes,v=>
            {
                prefs.Notes=v;
                if (v && !agenda.Notes.Any(n=>!n.Photo)) NewNote();
            });
            Section("外观");
            Number("字号",10,30,prefs.NoteSize,v=>prefs.NoteSize=v);
            ColorField("底色",prefs.NoteColor,v=>prefs.NoteColor=v);
            OpacityField(prefs.NoteShade,v=>prefs.NoteShade=v);
            Describe("外观应用于所有便签。每张便签可单独调整大小、置顶或隐藏。");
            WidgetOptions("便签",prefs.NoteSnap,v=>prefs.NoteSnap=v,prefs.NoteLocked,v=>prefs.NoteLocked=v,ManageNotes);
        }

        void PictureOptions()
        {
            Section("显示");
            Flag("显示图片",prefs.ShowPictures,v=>prefs.ShowPictures=v);
            Section("外观");
            Flag("新图片显示标题栏",prefs.PictureTitle,v=>prefs.PictureTitle=v);
            WidgetOptions("图片",prefs.PictureSnap,v=>prefs.PictureSnap=v,prefs.PictureLocked,v=>prefs.PictureLocked=v,()=>ManageCards(true));
        }

        void GoalOptions()
        {
            Section("显示");
            Flag("显示倒数日",prefs.ShowGoals,v=>prefs.ShowGoals=v);
            Section("新卡片外观");
            Number("数字字号",20,56,prefs.GoalSize,v=>prefs.GoalSize=v);
            ColorField("底色",prefs.GoalColor,v=>prefs.GoalColor=v);
            OpacityField(prefs.GoalShade,v=>prefs.GoalShade=v,5);
            Describe("外观仅用于新倒数日。双击已有卡片可单独调整外观。");
            WidgetOptions("倒数日",prefs.GoalSnap,v=>prefs.GoalSnap=v,prefs.GoalLocked,v=>prefs.GoalLocked=v,ManageGoals);
        }

        void WidgetOptions(string name,bool snap,Action<bool> setSnap,bool locked,Action<bool> setLocked,Action manage)
        {
            Section("位置与大小");
            Flag("拖动时自动吸附",snap,setSnap);
            Flag("锁定新"+name+"的位置和大小",locked,setLocked);
            Section("管理");
            var button=Button("管理"+name,()=>{window.Close();manage();});
            button.IsEnabled=!privateMode;
            Line("桌面"+name,button);
            if(privateMode) Describe("请先在主菜单中显示日历内容。");
        }

        void GeneralOptions()
        {
            Section("启动与提醒");
            Flag("启动软件时检查 GitHub 更新",prefs.CheckUpdates,v=>prefs.CheckUpdates=v);
            Flag("启动或跨天时自动顺延逾期任务",prefs.Rollover,v=>prefs.Rollover=v);
            Describe("仅顺延逾期未完成的单次任务，倒数日除外。也可在主菜单手动顺延。");
            Flag("本机提醒",prefs.Reminders,v=>prefs.Reminders=v);
            Describe("请保持日历运行并允许 Windows 通知。隐藏日历内容时暂停提醒。");
            Section("AI 接入");
            Flag("允许本机 AI 连接",prefs.AiAccess,v=>{prefs.AiAccess=v;StartAi();Open(page);});
            if(prefs.AiAccess)
            {
                Choice("默认权限",AiModes,(int)prefs.AiDefault,i=>{prefs.AiDefault=(AiPermission)i;RevokeTunnelTrust();SaveSettings();});
                var status=Label("",13,muted);
                var configure=new Button {Content="配置 Codex"};
                var chat=new Button {Content="连接 ChatGPT"};
                var test=new Button {Content="测试本机"};
                var activity=Label("",13,muted);
                AiConnections(window,status,activity,configure,test,chat);
                Line("连接状态",status);
                Line("ChatGPT 请求",activity);
                Line("快速接入",new StackPanel {Orientation=Orientation.Horizontal,Children={configure,chat,test}});
                var actions=new StackPanel { Orientation=Orientation.Horizontal };
                actions.Children.Add(Button("复制配置",()=>McpOptions(window)));
                actions.Children.Add(Button("导出插件",()=>ExportPlugin(window)));
                actions.Children.Add(Button("断开连接",()=>{RevokeTunnelTrust();PauseTunnel();StartAi();MessageBox.Show(window,"已断开连接并撤销授权。重新连接后可恢复自动连接。","AI 接入");}));
                Line("私人隧道",Button("撤销信任",()=>{RevokeTunnelTrust();SaveSettings();MessageBox.Show(window,"已撤销信任，保留连接配置。下次请求需重新授权。","AI 接入");}));
                Line("本地 MCP",actions);
                Describe("在「连接 ChatGPT」中管理组件、查看教程。更改权限后下次请求需重新授权。自动执行允许直接修改和删除任务。隐藏日历内容会暂停接入。");
            }
            Section("数据管理");
            Line("数据目录",Button("将数据复制到新文件夹并切换",()=>{ChangeFolder(window);Open(page);}));
            Describe(Storage.Folder);
            var archive=new StackPanel { Orientation=Orientation.Horizontal };
            archive.Children.Add(Button("导出存档",()=>Export(window)));
            archive.Children.Add(Button("导入存档",()=>Import(window)));
            Line("日历存档",archive);
            Describe("自动保留最近 3 次保存前的数据。导入会替换当前内容，建议先导出存档。");
        }

        void About()
        {
            Section("版本与更新");
            Line("MyCalender   "+Updates.Tag(Updates.Current),Button("检查更新",()=>CheckForUpdates(window)));
            Describe(Updates.Installed ? "仅检查正式版。点击「立即更新」后自动下载、校验并重启，保留原数据目录。" : "开发版仅提供 GitHub 下载链接。安装版可一键更新。");
            Section("使用帮助");
            var guide=new UniformGrid { Rows=1,Columns=2 };
            body.Children.Add(guide);
            void Group(string name,params (string action,string key)[] entries)
            {
                var column=new StackPanel { Margin=new Thickness(12,9,12,0) };
                guide.Children.Add(column);
                column.Children.Add(Label(name,13,accent));
                foreach(var (action,key) in entries)
                {
                    var row=new DockPanel { MinHeight=28 };
                    var shortcut=Label(key,12.5,muted);
                    DockPanel.SetDock(shortcut,Dock.Right);
                    row.Children.Add(shortcut);
                    row.Children.Add(Label(action));
                    column.Children.Add(row);
                }
            }
            Group("任务编辑",("编辑任务","双击日期或任务"),("更改日期","拖动任务"),("复制任务","Ctrl + 拖动"),("更多操作","右键任务"),
                ("新增一行","Enter"),("清空当天","Ctrl+A 后按退格"),("切换粗体","Ctrl+B"),("保存","Ctrl+Enter"),("取消编辑","Esc 或点击桌面"));
            Group("日历操作",("编辑今天的任务","Ctrl+N"),("搜索","Ctrl+F"),("撤销","Ctrl+Z"),("重做","Ctrl+Y"),
                ("上一页 / 下一页","Page Up / Page Down"),("回到今天","Home 或双击标题"),("调整桌面布局","Enter 保存，Esc 取消"),("暂停吸附","Shift + 拖动"),("便签行样式","右键文字或点 Aa"));
            Section("提醒与许可");
            void Detail(string label,string text)
            {
                var row=new DockPanel { Margin=new Thickness(12,8,8,0) };
                var caption=Label(label,12.5);
                caption.Width=74;
                row.Children.Add(caption);
                var value=Label(text,12.5,muted);
                value.TextWrapping=TextWrapping.Wrap;
                row.Children.Add(value);
                body.Children.Add(row);
            }
            Detail("本机提醒","保持程序运行并允许 Windows 通知。隐藏日历内容时暂停提醒。");
            Detail("节假日数据","来自 NateScarlet / holiday-cn，按年份缓存。");
            Detail("开源许可","MIT");
        }

        void Page(SettingsPage target,string title,string symbol)
        {
            var tab=Button(title,()=>Open(target));
            tab.Tag=symbol;
            tab.ContentTemplate=(DataTemplate)window.FindResource("NavLabel");
            tab.HorizontalContentAlignment=HorizontalAlignment.Left;
            tab.Height=40;
            tab.Margin=new Thickness(0,0,0,4);
            pages.Add(target,tab);
            nav.Children.Add(tab);
        }
        Page(SettingsPage.Calendar,"日历","\uE787");
        Page(SettingsPage.Cells,"单元格","\uECA5");
        Page(SettingsPage.Notes,"便签","\uE70B");
        Page(SettingsPage.Goals,"倒数日","\uE916");
        Page(SettingsPage.Pictures,"图片","\uEB9F");
        Page(SettingsPage.General,"通用","\uE713");
        Page(SettingsPage.About,"关于","\uE946");
        var reset=Button("恢复默认设置",()=>
        {
            if (MessageBox.Show(window,"重置外观和行为设置？","MyCalender",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
            prefs=new Settings { Left=Left,Top=Top,Width=ActualWidth,Height=ActualHeight,Layouts=prefs.Layouts };
            StartAi();
            weekView=2;
            ApplySettings();
            DelaySettings();
            Open(page);
        });
        reset.Foreground=accent;
        reset.HorizontalAlignment=HorizontalAlignment.Left;
        DockPanel.SetDock(reset,Dock.Bottom);
        sidebar.Children.Add(reset);
        sidebar.Children.Add(new ScrollViewer { Content=nav, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        Open(page);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)window.Close();};
        // Keep a single modeless settings window. Other desktop actions can change these flags.
        showSettings=target=>{Open(target);window.Activate();};
        settingsWindow=window;
        window.Closed+=(_,_)=>{showSettings=null;settingsWindow=null;};
        (int,bool,bool,bool,bool) State() => (prefs.View,prefs.Notes,prefs.ShowGoals,prefs.ShowPictures,privateMode);
        var previous=State();
        window.Deactivated+=(_,_)=>previous=State();
        window.Activated+=(_,_)=>{if(previous!=State()) Open(page);};
        window.Show();
    }
}
