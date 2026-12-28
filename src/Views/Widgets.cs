using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private void NotesClick(object sender,RoutedEventArgs e) =>
        WidgetTools(sender,SettingsPage.Notes,"便签",NewNote,ManageNotes);

    private void GoalsClick(object sender,RoutedEventArgs e) =>
        WidgetTools(sender,SettingsPage.Goals,"倒数日",()=>EditGoal(null),ManageGoals);

    private void PicturesClick(object sender,RoutedEventArgs e) =>
        WidgetTools(sender,SettingsPage.Pictures,"图片",()=>ChoosePicture(this),()=>ManageCards(true));

    private void WidgetTools(object sender,SettingsPage page,string name,Action create,Action manage)
    {
        var menu=new ContextMenu { PlacementTarget=(FrameworkElement)sender,Placement=PlacementMode.Bottom };
        bool picture=page==SettingsPage.Pictures;
        MenuItem(menu,(picture ? "添加" : "新建")+name,create,!privateMode).Icon=Icon("\uE710");
        if(picture) MenuItem(menu,"粘贴图片",()=>PastePicture(this,null,true),!privateMode,"Ctrl+V").Icon=Icon("\uE77F");
        menu.Items.Add(new Separator());
        MenuItem(menu,"管理"+name,manage,!privateMode).Icon=Icon("\uE8A9");
        MenuItem(menu,name+"设置",()=>Preferences(page)).Icon=Icon("\uE713");
        menu.IsOpen=true;
    }

    private Window Widget(string title,double minWidth,double minHeight,Func<IEnumerable<Window>> neighbors,
        Func<bool> snap,Action<Window> moved,int snapGap=8)
    {
        var sheet=Sheet(this,title,minWidth,minHeight);
        sheet.MinWidth=minWidth;
        sheet.MinHeight=minHeight;
        sheet.WindowStartupLocation=WindowStartupLocation.Manual;
        sheet.ShowActivated=false;
        sheet.BorderThickness=new Thickness(0);
        sheet.DpiChanged+=(_,_)=>QueueDesktop();
        sheet.SourceInitialized+=(_,_)=>WidgetEdges(sheet,neighbors,snap,()=>{
            if(!closing && sheet.IsVisible && SameDesktop()) moved(sheet);
        },snapGap);
        return sheet;
    }

    private void ResetWidget(Guid id,Window sheet,Size size)
    {
        var saved=Capture(sheet) with { Width=size.Width,Height=size.Height };
        Remember(id,saved);
        Place(sheet,saved);
    }

    private void LayoutWidget(Guid id,Window sheet,bool pinned,bool locked,double width,double height,
        double? left,double? top,Point fallback)
    {
        sheet.Topmost=pinned;
        sheet.ResizeMode=locked ? ResizeMode.NoResize : ResizeMode.CanResize;
        var previous=sheet.Tag switch {
            StickyNote n=>(n.Left,n.Top,n.Width,n.Height),
            Goal { Style:var c }=>(c.Left,c.Top,c.Width,c.Height),
            _=>default
        };
        bool known=layout.Windows.TryGetValue(id,out var saved);
        if(known && sheet.Tag!=null)
        {
            if(previous==(left,top,width,height) || noteMoves.ContainsKey(id)) return;
            // Undo, reset size and picture header changes apply to this layout only.
            if((previous.Left,previous.Top)==(left,top) || (left==sheet.Left && top==sheet.Top))
                saved=Capture(sheet) with { Width=width,Height=height };
            else known=false;
        }
        if(!known)
        {
            var anchor=DisplayLayout.Best(displays,Pixels(this));
            saved=left.HasValue && top.HasValue ? Legacy(left.Value,top.Value,width,height) :
                anchor.Capture(fallback.X*anchor.Scale,fallback.Y*anchor.Scale,width,height);
        }
        Remember(id,saved);
        Place(sheet,saved);
    }

    private static void WidgetCommands(ContextMenu menu,string name,bool pinned,bool locked,
        Action pin,Action toggleLock,Action reset,Action hide,Action remove,bool linked=false)
    {
        menu.Items.Add(new Separator());
        MenuItem(menu,pinned ? "取消置顶" : "置顶",pin).Icon=Icon("\uE718");
        MenuItem(menu,locked ? "解锁位置和大小" : "锁定位置和大小",toggleLock).Icon=Icon("\uE72E");
        MenuItem(menu,"恢复默认尺寸",reset,!locked).Icon=Icon("\uE740");
        menu.Items.Add(new Separator());
        MenuItem(menu,"隐藏"+name,hide).Icon=Icon("\uED1A");
        MenuItem(menu,linked ? "取消倒数日" : "删除"+name,remove).Icon=Icon(linked ? "\uE8A7" : "\uE74D");
    }

    private static bool ConfirmRemoval(Window owner,string question) =>
        MessageBox.Show(owner,question+"\n可在日历中按 Ctrl+Z 撤销。","MyCalender",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;

    private sealed record ManagementRow(FrameworkElement Caption,Action Open,Func<bool> Remove,
        bool Hidden=false,Func<bool>? Toggle=null,bool Linked=false);

    private void ManageItems(string name,Action create,Func<Window,IEnumerable<ManagementRow>> items)
    {
        if(privateMode || !SaveNote()) return;
        var window=Sheet(this,"管理"+name,444,412);
        var frame=Frame(window,window.Title);
        var add=Button(name=="图片" ? "＋  添加图片" : "＋  新建"+name,()=>{window.Close();create();});
        add.Foreground=Accent;
        DockPanel.SetDock(add,Dock.Bottom);
        frame.Children.Add(add);
        var list=new StackPanel();
        frame.Children.Add(new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        void Refresh()
        {
            list.Children.Clear();
            foreach(var item in items(window))
            {
                var row=new DockPanel { Background=UI.Panel,Margin=new Thickness(0,0,0,2) };
                void Command(string label,Func<bool> run,double width)
                {
                    var button=Button(label,()=>{ if(run() && window.IsVisible) Refresh(); });
                    button.Width=width;
                    DockPanel.SetDock(button,Dock.Right);
                    row.Children.Add(button);
                }
                Command(item.Linked ? "取消倒数日" : "删除",item.Remove,name=="倒数日" ? 94 : 58);
                if(item.Toggle!=null) Command(item.Hidden ? "显示" : "隐藏",item.Toggle,58);
                var open=Button("",item.Open);
                open.Content=item.Caption;
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                row.Children.Add(open);
                list.Children.Add(row);
            }
            if(list.Children.Count==0) list.Children.Add(Label("还没有"+name,13,Muted));
        }
        Refresh();
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape) window.Close();};
        window.ShowDialog();
    }
}
