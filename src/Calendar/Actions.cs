using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private readonly List<Agenda> history = [];
    private readonly Stack<Agenda> future = new();
    private Todo? copied;
    private Todo? dragged;
    private DateTime dragDate;

    private bool Commit(Agenda next, bool remember = true)
    {
        try { Storage.Save(Storage.Items,next); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this,e.Message,"保存失败");
            return false;
        }
        if (remember)
        {
            history.Add(agenda);
            if (history.Count > 40) history.RemoveAt(0);
            future.Clear();
        }
        var previous=agenda;
        agenda=next;
        if (previous.Tasks != next.Tasks)
        {
            var before=index;
            index=new TaskIndex(next.Tasks,holidays);
            foreach(var day in index.ChangedDays(before,cells.Keys)) Fill(cells[day],day);
            if (index.UsesWorkdays && !before.UsesWorkdays) RefreshHolidays();
            Schedule();
        }
        if (previous.Tints != next.Tints)
            foreach(var pair in cells) pair.Value.Background=CellBackground(pair.Key);
        if (previous.Notes != next.Notes) UpdateNotes();
        if (previous.Tasks != next.Tasks || previous.Goals != next.Goals) UpdateGoals();
        return true;
    }

    private void Undo()
    {
        if (!SaveNote() || history.Count == 0) return;
        var old = agenda;
        if (!Commit(history[^1],false)) return;
        history.RemoveAt(history.Count-1);
        future.Push(old);
    }

    private void Redo()
    {
        if (!SaveNote() || future.Count == 0) return;
        var old = agenda;
        if (!Commit(future.Peek(),false)) return;
        future.Pop();
        history.Add(old);
    }

    private void Replace(Todo old, Todo replacement)
    {
        var list = agenda.Tasks.ToList();
        int index = list.FindIndex(t=>t.Id == old.Id);
        if (index < 0) return;
        list[index] = replacement;
        Commit(agenda with { Tasks=list });
    }

    private static Todo Skip(Todo item, DateTime date) => item with { Skipped = [..item.Skipped,date] };

    private bool Overdue(Todo task) =>
        task.Date<today && !task.Done && task.Repeat==Repeat.None && !task.Countdown;

    private Agenda RolledAgenda() => agenda with {
        Tasks=agenda.Tasks.Select(t=>Overdue(t) ? t with { Date=today } : t).ToList()
    };

    private bool RollOverdue()
    {
        if(!agenda.Tasks.Any(Overdue)) return false;
        return Commit(RolledAgenda());
    }

    // Both the day editor and the task menu remove one occurrence by default.
    private static void RemoveTask(List<Todo> tasks,int index,DateTime day,bool series=false)
    {
        var task=tasks[index];
        if(series || task.Repeat==Repeat.None) tasks.RemoveAt(index);
        else tasks[index]=Skip(task,day);
    }

    private void Move(Todo task, DateTime from, DateTime to, Todo? before,bool copy=false)
    {
        if (task == before && !copy) return;
        var list = agenda.Tasks.ToList();
        int index = list.IndexOf(task);
        if (index < 0) return;
        var moved = task with { Date=to };
        if (from == to) moved = task;
        if(copy) moved=task.Single(from,to) with { Done=false };
        else if (task.Repeat != Repeat.None && from != to)
        {
            list[index]=Skip(task,from);
            moved=task.Single(from,to);
        }
        else list.RemoveAt(index);
        int target = before == null ? list.Count : list.IndexOf(before);
        list.Insert(target<0 ? list.Count : target,moved);
        Commit(agenda with { Tasks=list });
    }

    private void DayMenu(DateTime day, Border cell)
    {
        var menu = new ContextMenu();
        MenuItem(menu,"编辑当天",()=>Edit(day,cell),!privateMode);
        MenuItem(menu,"批量添加任务",()=>ShowTemplates(day),!privateMode);
        MenuItem(menu,"粘贴任务",()=>
        {
            if (copied != null) Commit(agenda with { Tasks = [..agenda.Tasks,copied with { Date=day,Id=Guid.NewGuid() }] });
        },copied != null && !privateMode);
        void Tint(string? hex)
        {
            var colors = new Dictionary<DateTime,string>(agenda.Tints);
            if (hex == null) colors.Remove(day);
            else colors[day] = hex;
            Commit(agenda with { Tints=colors });
        }
        MenuItem(menu,"日期底色…",()=>PickColor(prefs.Background,hex=>Tint(hex)));
        if (agenda.Tints.ContainsKey(day)) MenuItem(menu,"清除底色",()=>Tint(null));
        MenuItem(menu,"查看这一周",()=>{focus=day;SwitchView(2);});
        MenuItem(menu,"日历设置",()=>Preferences());
        menu.IsOpen=true;
    }

    private void TaskMenu(Todo task, DateTime day, Border cell)
    {
        TaskCommands(task,day,cell).IsOpen=true;
    }

    private ContextMenu TaskCommands(Todo task,DateTime day,Border cell)
    {
        var menu=new ContextMenu();
        MenuItem(menu,"编辑任务",()=>Edit(day,cell,task.Id)).Icon=Icon("\uE70F");
        MenuItem(menu,task.Finished(day) ? "取消完成" : "标为完成",()=>Replace(task,task.Toggle(day))).Icon=Icon("\uE73E");
        MenuItem(menu,task.Countdown ? "取消倒数日" : "设为倒数日",()=>{
            if(task.Countdown) RemoveGoal(this,new Goal(task.Id,day,task.Title,task.Card ?? DefaultCard()));
            else Replace(task,task with { Countdown=true,Card=DefaultCard() });
        }).Icon=Icon("\uE916");
        menu.Items.Add(new Separator());
        MenuItem(menu,"复制任务",()=>copied=task.Single(day,day)).Icon=Icon("\uE8C8");
        MenuItem(menu,"移到明天",()=>Move(task,day,day.AddDays(1),null),day<new DateTime(2199,12,31)).Icon=Icon("\uE72A");
        menu.Items.Add(new Separator());
        void Delete(bool series)
        {
            if(series && !ConfirmRemoval(this,"删除整个重复系列及所有日期的记录？")) return;
            var tasks=agenda.Tasks.ToList();
            int i=tasks.FindIndex(t=>t.Id==task.Id);
            if(i<0) return;
            RemoveTask(tasks,i,day,series);
            Commit(agenda with { Tasks=tasks });
        }
        if(task.Repeat==Repeat.None) MenuItem(menu,"删除任务",()=>Delete(false)).Icon=Icon("\uE74D");
        else
        {
            var remove=new MenuItem { Header="删除任务",Icon=Icon("\uE74D") };
            MenuItem(remove,"仅删除本次",()=>Delete(false));
            MenuItem(remove,"删除整个重复系列",()=>Delete(true));
            menu.Items.Add(remove);
        }
        return menu;
    }
}
