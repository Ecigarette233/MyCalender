using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private void BatchClick(object sender,RoutedEventArgs e) => ShowTemplates(focus,(FrameworkElement)sender);

    private void ShowTemplates(DateTime day,FrameworkElement? anchor=null)
    {
        if (privateMode) return;
        var menu=new ContextMenu();
        if (anchor!=null) { menu.PlacementTarget=anchor; menu.Placement=PlacementMode.Bottom; }
        MenuItem(menu,"批量添加",()=>BatchEdit(day)).Icon=Icon("\uE8FD");
        if (agenda.Templates.Count>0) menu.Items.Add(new Separator());
        foreach(var template in agenda.Templates)
            MenuItem(menu,template.Name,()=>BatchEdit(day,template));
        menu.Items.Add(new Separator());
        MenuItem(menu,"新建模板",()=>TemplateEditor(null)).Icon=Icon("\uE710");
        MenuItem(menu,"管理模板",ManageTemplates,agenda.Templates.Count>0).Icon=Icon("\uE8A9");
        menu.IsOpen=true;
    }

    private void ManageTemplates()
    {
        ManageItems("模板",()=>TemplateEditor(null),Items);
        IEnumerable<ManagementRow> Items(Window window)
        {
            foreach(var template in agenda.Templates)
                yield return new ManagementRow(Label(template.Name),()=>{window.Close();TemplateEditor(template);},
                    ()=>RemoveTemplate(window,template));
        }
    }

    private bool RemoveTemplate(Window owner,TaskTemplate template) =>
        ConfirmRemoval(owner,"删除此模板？已添加的任务会保留。") && SaveTemplate(template,true);

    private bool SaveTemplate(TaskTemplate item,bool delete=false)
    {
        var templates=agenda.Templates.ToList();
        int i=templates.FindIndex(t=>t.Id==item.Id);
        if (delete) templates.RemoveAll(t=>t.Id==item.Id);
        else if (i<0) templates.Add(item);
        else templates[i]=item;
        return Commit(agenda with { Templates=templates });
    }

    private void TemplateEditor(TaskTemplate? original)
    {
        var preset=original ?? new TaskTemplate();
        var window=Sheet(this,original==null ? "新建任务模板" : "编辑任务模板",422,472);
        var frame=Frame(window,window.Title);
        var fields=new StackPanel();
        var footer=new DockPanel { LastChildFill=false,Margin=new Thickness(0,10,0,4) };
        DockPanel.SetDock(footer,Dock.Bottom);
        frame.Children.Add(footer);
        frame.Children.Add(new ScrollViewer { Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
        var name=new TextBox { Text=preset.Name };
        var prefix=new TextBox { Text=preset.Prefix };
        var title=new TextBox { Text=preset.TitleLabel };
        var extra=new TextBox { Text=string.Join("，",preset.Fields) };
        var reminder=ReminderChoice(preset.Lead);
        var bold=new CheckBox { Content="粗体",IsChecked=preset.Bold };
        var countdown=new CheckBox { Content="生成桌面倒数日",IsChecked=preset.Countdown,Margin=new Thickness(24,0,0,0) };
        string? ink=preset.Ink;
        var color=new Button { Content="■  选择颜色",Foreground=Paint(ink ?? prefs.Text) };
        color.Click+=(_,_)=>PickColor(ink ?? prefs.Text,c=>color.Foreground=Paint(ink=c));
        var reset=Button("跟随日历",()=>{ink=null;color.Foreground=Paint(prefs.Text);});
        void Row(string label,FrameworkElement control)
        {
            var row=new DockPanel { Margin=new Thickness(0,0,0,10),MinHeight=30 };
            var text=Label(label,13,Muted);
            text.Width=98;
            row.Children.Add(text);
            row.Children.Add(control);
            fields.Children.Add(row);
        }
        Row("模板名称",name);
        Row("统一前缀",prefix);
        Row("首列名称",title);
        Row("附加列",extra);
        var hint=Label("例如「考试」可将首列改为「科目」，附加列填「地点，座位号」。日期和时间列固定，附加列可留空。",12,Muted);
        hint.TextWrapping=TextWrapping.Wrap;
        hint.Margin=new Thickness(0,0,0,14);
        fields.Children.Add(hint);
        Row("提醒",reminder);
        Row("任务颜色",new StackPanel { Orientation=Orientation.Horizontal,Children={color,reset} });
        Row("任务选项",new StackPanel { Orientation=Orientation.Horizontal,Children={bold,countdown} });
        var error=Label("",12,Paint("#FFAB96"));
        fields.Children.Add(error);
        var save=Button("保存模板",()=>{
            var labels=extra.Text.Split(['，',',']).Select(s=>s.Trim()).Where(s=>s!="").ToArray();
            if (name.Text.Trim()=="" || title.Text.Trim()=="") { error.Text="请填写模板名称和首列名称。";return; }
            if (agenda.Templates.Any(t=>t.Id!=preset.Id && t.Name.Equals(name.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
            { error.Text="模板名称已存在。";return; }
            var updated=preset with { Name=name.Text.Trim(),Prefix=prefix.Text.Trim(),TitleLabel=title.Text.Trim(),
                Fields=labels,Lead=Leads[reminder.SelectedIndex],Ink=ink,Bold=bold.IsChecked==true,Countdown=countdown.IsChecked==true };
            if (SaveTemplate(updated)) window.Close();
        });
        save.Width=96;
        save.Height=32;
        save.Background=Primary;
        DockPanel.SetDock(save,Dock.Right);
        footer.Children.Add(save);
        if(original!=null)
        {
            var remove=Button("删除模板",()=>{ if(RemoveTemplate(window,original)) window.Close(); });
            remove.Width=save.Width;
            remove.Height=save.Height;
            remove.Foreground=Paint("#F59B96");
            footer.Children.Add(remove);
        }
        window.Loaded+=(_,_)=>name.Focus();
        window.PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Escape) window.Close(); };
        window.ShowDialog();
    }
}
