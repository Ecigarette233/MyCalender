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
    private void Preferences(int page = 0)
    {
        var window = Sheet(this,"MyCalender 设置",782,610);
        var frame = Frame(window,window.Title);
        var sidebar = new DockPanel { Width=152, Margin=new Thickness(0,44,16,0) };
        var nav = new StackPanel();
        frame.Children.Add(sidebar);
        var body = new StackPanel();
        var scroll = new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        frame.Children.Add(scroll);
        string[] names = ["日历","单元格","字体和颜色","便签","高级","关于"];
        string[] symbols = ["\uE787","\uECA5","\uE8D2","\uE70B","\uE9E9","\uE946"];
        var tabs=new Button[names.Length];
        void Apply()
        {
            ApplySettings();
            DelaySettings();
        }

        void Line(string name, FrameworkElement control)
        {
            var line = new DockPanel { Margin=new Thickness(0,0,0,1), Background=UI.Panel, MinHeight=43 };
            control.VerticalAlignment=VerticalAlignment.Center;
            control.Margin=new Thickness(8,4,12,4);
            DockPanel.SetDock(control,Dock.Right);
            line.Children.Add(control);
            var label=Label(name);
            label.Margin=new Thickness(12,0,0,0);
            line.Children.Add(label);
            body.Children.Add(line);
        }

        void Section(string title)
        {
            body.Children.Add(new Border {
                Margin=new Thickness(0,12,0,1), Padding=new Thickness(11,7,0,7), Background=UI.Panel,
                BorderThickness=new Thickness(2,0,0,0), BorderBrush=Accent, Child=Label(title,13)
            });
        }

        void Flag(string name, bool value, Action<bool> change)
        {
            var check = new CheckBox { IsChecked=value, Style=(Style)window.FindResource("Switch"),
                Foreground=Muted, Content=value ? "开" : "关" };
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

        void Previews(string[] labels,int selected,Action<int> select)
        {
            var choices = new UniformGrid { Rows=1, Background=UI.Panel, Margin=new Thickness(0,0,0,1) };
            for(int i=0;i<labels.Length;i++)
            {
                int index=i;
                var button=Button(labels[i],()=>{select(index);Apply();Open(page);});
                var content=new StackPanel();
                var ink=i==selected ? Accent : Muted;
                var tile=new Border { Width=68,Height=48,Background=Paint("#36383F"),BorderThickness=new Thickness(1),
                    BorderBrush=i==selected ? Accent : Brushes.Transparent,Padding=new Thickness(6) };
                if(page==0)
                {
                    int rows=i<2 ? 4 : 1;
                    var grid=new UniformGrid { Rows=rows, Columns=5 };
                    for(int j=0;j<rows*5;j++)
                    {
                        bool dim=i switch { 0=>j<5 || j>=15, 1=>j<2 || j>17, 3=>j==0 || j==4, _=>false };
                        grid.Children.Add(new Border { Background=ink,Margin=new Thickness(1),Opacity=dim ? .18 : .8 });
                    }
                    tile.Child=grid;
                }
                else
                {
                    var lines=new UniformGrid { Columns=1 };
                    for(int j=1;j<=3;j++)
                    {
                        var line=new DockPanel();
                        if(i>0) line.Children.Add(Label(i==1 ? j+"  " : "•  ",9,ink));
                        line.Children.Add(new Border { Height=3,Background=ink,Margin=new Thickness(0,0,j==3 ? 12 : 0,0) });
                        lines.Children.Add(line);
                    }
                    tile.Child=lines;
                }
                content.Children.Add(tile);
                var title=Label(labels[i],12,ink);
                title.HorizontalAlignment=HorizontalAlignment.Center;
                title.Margin=new Thickness(0,7,0,0);
                content.Children.Add(title);
                button.Content=content;
                button.Padding=new Thickness(2,12,2,12);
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
            var swatch=new Button { Width=84,Height=23, Background=Paint(color), ToolTip=color };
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

        void OpacityField(int value, Action<int> change)
        {
            var slider = new Slider { Minimum=0,Maximum=100,Value=value,Width=175, IsSnapToTickEnabled=true,
                TickFrequency=1,AutoToolTipPlacement=System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
            slider.ValueChanged+=(_,_)=>{change((int)slider.Value);Apply();};
            Line("背景不透明度",slider);
        }

        void Describe(string text)
        {
            var label=Label(text,14,Muted);
            label.TextWrapping=TextWrapping.Wrap;
            label.Margin=new Thickness(0,8,0,10);
            body.Children.Add(label);
        }

        void Open(int index)
        {
            page=index;
            body.Children.Clear();
            scroll.ScrollToHome();
            for (int i=0;i<tabs.Length;i++)
            {
                tabs[i].Background=i==page ? Paint("#35383F") : UI.Panel;
                tabs[i].Foreground=i==page ? Accent : Muted;
            }
            var heading=Label(names[page],22);
            heading.FontWeight=FontWeights.SemiBold;
            body.Children.Add(heading);
            switch(page)
            {
                case 0:
                    Section("视图样式");
                    Previews(["浮动月份","完整月份","固定单行","浮动单行"],prefs.View,i=>prefs.View=i);
                    if (prefs.View==0)
                    {
                        Number("显示行数",1,8,prefs.Rows,v=>prefs.Rows=v);
                        Number("保留已过周数",0,7,prefs.Past,v=>prefs.Past=v);
                    }
                    if (prefs.View==3) Number("连续天数",1,14,prefs.Columns,v=>prefs.Columns=v);
                    Section("显示效果");
                    if (prefs.View!=3)
                    {
                        Flag("显示自然周数",prefs.WeekNumbers,v=>prefs.WeekNumbers=v);
                        Flag("显示教学周数",prefs.TeachingWeeks,v=>prefs.TeachingWeeks=v);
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
                        Line("教学周起始日（所在周为第 1 周）",term);
                        Line("教学周截止日（含当周，留空不限）",end);
                        Flag("只看周一至周五",prefs.WeekdaysOnly,v=>prefs.WeekdaysOnly=v);
                        Flag("周日为每周第一天",prefs.Sunday,v=>prefs.Sunday=v);
                    }
                    if (prefs.View==1) Flag("月初和月末留空",prefs.MonthGap,v=>prefs.MonthGap=v);
                    Flag("显示节假日与调休",prefs.Holidays,v=>prefs.Holidays=v);
                    Flag("自动隐藏工具栏",prefs.AutoHide,v=>prefs.AutoHide=v);
                    Flag("毛玻璃（取决于系统支持）",prefs.Blur,v=>prefs.Blur=v);
                    Flag("阴影",prefs.Shadow,v=>prefs.Shadow=v);
                    Line("窗口",Button("调整位置和大小",()=>{window.Close(); AdjustBounds();}));
                    break;
                case 1:
                    Section("任务列表");
                    Previews(["无项目符号","数字编号","圆点"],prefs.Bullet,v=>prefs.Bullet=v);
                    Number("单元格间隙",0,10,prefs.Gap,v=>prefs.Gap=v);
                    Number("任务行距",0,12,prefs.Spacing,v=>prefs.Spacing=v);
                    Flag("编辑框显示勾选框",prefs.EditorCheck,v=>prefs.EditorCheck=v);
                    Flag("单元格显示勾选框",prefs.CellCheck,v=>prefs.CellCheck=v);
                    Flag("任务只显示一行",prefs.OneLine,v=>prefs.OneLine=v);
                    Section("已完成任务");
                    Flag("显示已完成任务",prefs.ShowDone,v=>prefs.ShowDone=v);
                    Flag("显示完成标记",prefs.DoneMark,v=>prefs.DoneMark=v);
                    Flag("删除线",prefs.Strike,v=>prefs.Strike=v);
                    Flag("淡化文字",prefs.Fade,v=>prefs.Fade=v);
                    Flag("已完成任务排到最后",prefs.Sink,v=>prefs.Sink=v);
                    break;
                case 2:
                    Section("文字");
                    var fonts=Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(name=>name).ToArray();
                    Choice("字体",fonts,Array.IndexOf(fonts,prefs.Font),v=>prefs.Font=fonts[v]);
                    Number("日期字号",11,30,prefs.DaySize,v=>prefs.DaySize=v);
                    Number("任务字号",10,30,prefs.Size,v=>prefs.Size=v);
                    Section("色彩");
                    OpacityField(prefs.Shade,v=>prefs.Shade=v);
                    ColorField("日历底色",prefs.Background,v=>prefs.Background=v);
                    ColorField("文字",prefs.Text,v=>prefs.Text=v);
                    ColorField("今日边框",prefs.Highlight,v=>prefs.Highlight=v);
                    Number("今日边框粗细（像素）",1,4,prefs.TodayBorder,v=>prefs.TodayBorder=v);
                    break;
                case 3:
                    Section("独立便签");
                    Flag("显示便签",prefs.Notes,v=>
                    {
                        prefs.Notes=v;
                        if (v && agenda.Notes.Count==0) NewNote();
                    });
                    Number("字号",10,30,prefs.NoteSize,v=>prefs.NoteSize=v);
                    ColorField("底色",prefs.NoteColor,v=>prefs.NoteColor=v);
                    OpacityField(prefs.NoteShade,v=>prefs.NoteShade=v);
                    break;
                case 4:
                    Section("行为");
                    Flag("锁定日历位置和大小",prefs.Locked,v=>prefs.Locked=v);
                    Flag("本机提醒",prefs.Reminders,v=>prefs.Reminders=v);
                    Describe("请保持日历运行并允许 Windows 通知。隐藏日历内容时暂停提醒。");
                    Flag("启动或跨天时顺延未完成的单次任务",prefs.Rollover,v=>prefs.Rollover=v);
                    Section("中国大陆节假日");
                    Flag("联网更新放假安排",prefs.Online,v=>prefs.Online=v);
                    var status=Label(holidays.Status,13,Muted);
                    var refresh=Button("更新当前年份",()=>{});
                    refresh.Click+=async (_,_)=>{
                        if(!prefs.Online) {status.Text="请先开启联网更新";return;}
                        refresh.IsEnabled=false;
                        status.Text="正在更新…";
                        await holidays.Refresh(focus.Year,true);
                        refresh.IsEnabled=true;
                        status.Text=holidays.Status;
                    };
                    body.Children.Add(refresh);
                    body.Children.Add(status);
                    Section("日历数据");
                    Describe(Storage.Folder);
                    body.Children.Add(Button("将数据复制到新文件夹并切换",()=>{ChangeFolder(window);Open(4);}));
                    break;
                case 5:
                    Section("MyCalender   "+Updates.Tag(Updates.Current));
                    Flag("启动软件时检查 GitHub 更新",prefs.CheckUpdates,v=>prefs.CheckUpdates=v);
                    Line("软件更新",Button("检查更新",()=>CheckForUpdates(window)));
                    Describe(Updates.Installed ? "仅检查正式版。点击「立即更新」后自动下载、校验并重启，保留原数据目录。" : "开发版仅提供 GitHub 下载链接。安装版可一键更新。");
                    Section("使用说明");
                    Describe("双击日期编辑任务，回车新增一行，Ctrl+B 切换粗体，Ctrl+Enter 保存，Esc 取消。拖动任务可改期，右键查看更多操作。");
                    Describe("Ctrl+F 搜索   ·   Ctrl+Z 撤销   ·   Ctrl+Y 重做\nPage Up / Page Down 翻页   ·   Home 回到今天");
                    Describe("MIT 许可   ·   节假日数据来自 NateScarlet / holiday-cn，按年份缓存。提醒需要程序运行并允许 Windows 通知。");
                    break;
            }
        }
        for (int i=0;i<names.Length;i++)
        {
            int index=i;
            tabs[i]=Button(names[i],()=>Open(index));
            tabs[i].Tag=symbols[i];
            tabs[i].ContentTemplate=(DataTemplate)window.FindResource("NavLabel");
            tabs[i].HorizontalContentAlignment=HorizontalAlignment.Left;
            tabs[i].Height=40;
            tabs[i].Margin=new Thickness(0,0,0,6);
            nav.Children.Add(tabs[i]);
        }
        var reset=Button("恢复默认设置",()=>
        {
            if (MessageBox.Show(window,"重置外观和行为设置？","MyCalender",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
            prefs=new Settings { Left=Left,Top=Top,Width=ActualWidth,Height=ActualHeight };
            Apply();
            Open(page);
        });
        reset.Foreground=Accent;
        reset.HorizontalAlignment=HorizontalAlignment.Left;
        DockPanel.SetDock(reset,Dock.Bottom);
        sidebar.Children.Add(reset);
        sidebar.Children.Add(nav);
        Open(page);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)window.Close();};
        window.ShowDialog();
    }
}
