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

    private void Replace(Todo old, Todo? replacement)
    {
        var list = agenda.Tasks.ToList();
        int index = list.FindIndex(t=>t.Id == old.Id);
        if (index < 0) return;
        if (replacement == null) list.RemoveAt(index);
        else list[index] = replacement;
        Commit(agenda with { Tasks=list });
    }

    private static Todo Skip(Todo item, DateTime date) => item with { Skipped = [..item.Skipped,date] };

    private void Move(Todo task, DateTime from, DateTime to, Todo? before)
    {
        if (task == before) return;
        var list = agenda.Tasks.ToList();
        int index = list.IndexOf(task);
        if (index < 0) return;
        var moved = task with { Date=to };
        if (from == to) moved = task;
        if (task.Repeat != Repeat.None && from != to)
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
        var menu=new ContextMenu();
        MenuItem(menu,"编辑",()=>Edit(day,cell,task.Id));
        MenuItem(menu,task.Countdown ? "取消倒数日" : "设为倒数日",()=>Replace(task,task with {
            Countdown=!task.Countdown,Card=task.Countdown ? null : DefaultCard() }));
        MenuItem(menu,task.Finished(day) ? "取消完成" : "标为完成",()=>Replace(task,task.Toggle(day)));
        MenuItem(menu,"复制任务",()=>copied=task.Single(day,day));
        MenuItem(menu,"移到明天",()=>Move(task,day,day.AddDays(1),null));
        MenuItem(menu,"删除本次",()=>Replace(task,task.Repeat==Repeat.None ? null : Skip(task,day)));
        if (task.Repeat!=Repeat.None) MenuItem(menu,"删除整个重复系列",()=>
        {
            if (MessageBox.Show(this,"删除整个重复系列？","MyCalender",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                Replace(task,null);
        });
        menu.IsOpen=true;
    }
}
