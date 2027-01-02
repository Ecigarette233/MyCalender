using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyCalender;

public partial class MainWindow
{
    private static DateTime ToolDate(JsonElement args,string key="date")
    {
        if(DateTime.TryParseExact(args.Text(key),"yyyy-MM-dd",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var date) && date.Year is >=1901 and <=2199) return date;
        throw new ToolError("日期应为 1901 至 2199 年间的 YYYY-MM-DD");
    }

    private static string ToolText(string value,bool multiline=false)
    {
        if(value.Any(c=>char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t') ||
            c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'))
            throw new ToolError("请移除控制字符");
        return value.Trim();
    }

    private static Todo ToolTask(JsonElement args,Todo? original=null)
    {
        var day=ToolDate(args);
        var t=original ?? new Todo(day,"");
        if(args.Text("title") is string title) t=t with { Title=ToolText(title) };
        if(args.Text("newDate")!=null) t=t with { Date=ToolDate(args,"newDate") };
        if(args.Text("time") is string at)
        {
            if(!TimeSpan.TryParseExact(at,@"hh\:mm",CultureInfo.InvariantCulture,out var time))
                throw new ToolError("时间应为 HH:mm");
            t=t with { Time=time };
        }
        if(args.TryGetProperty("reminder",out var lead)) t=t with { Lead=lead.GetInt32() };
        if(t.Lead>=0 && t.Time==null) throw new ToolError("设置提醒需要时间");
        if(args.Text("color") is string color)
        {
            if(!Regex.IsMatch(color,@"\A#[a-fA-F0-9]{6}\z")) throw new ToolError("颜色应为 #RRGGBB");
            t=t with { Ink=color,Color=0 };
        }
        if(args.TryGetProperty("bold",out var bold)) t=t with { Bold=bold.GetBoolean() };
        if(args.Text("repeat") is string rule) t=t with { Repeat=(Repeat)Enum.Parse(typeof(Repeat),rule) };
        if(args.TryGetProperty("interval",out var interval))
        {
            if(t.Repeat is not (Repeat.Daily or Repeat.Weekly or Repeat.Monthly or Repeat.Yearly))
                throw new ToolError("仅按日、周、月、年重复可指定间隔");
            t=t with { Interval=interval.GetInt32() };
        }
        if(args.Text("until")!=null)
        {
            var until=ToolDate(args,"until");
            if(t.Repeat==Repeat.None || until<t.Date) throw new ToolError("请检查重复规则和截止日期");
            t=t with { Until=until };
        }
        return t;
    }

    private static string TaskPreview(Todo t,DateTime? day=null)
    {
        string text=$"{day??t.Date:yyyy-MM-dd}  {t.Time?.ToString(@"hh\:mm")??"全天"}  {t.Title}";
        if(t.Repeat!=Repeat.None)
        {
            string unit=t.Repeat switch {
                Repeat.Daily=>"天",Repeat.Weekly=>"周",Repeat.Monthly=>"月",Repeat.Yearly=>"年",
                Repeat.Weekdays=>"周一至周五",Repeat.Workdays=>"工作日",_=>"学习复习周期"
            };
            text+=unit.Length==1 ? $" · 每 {t.Interval} {unit}" : " · "+unit;
            text+=t.Until is DateTime end ? $" 至 {end:yyyy-MM-dd}" : "";
        }
        if(t.Lead>=0) text+=t.Lead==0 ? " · 准时提醒" : $" · 提前 {t.Lead} 分钟";
        if(t.Ink!=null) text+=" · "+t.Ink;
        if(t.Bold) text+=" · 粗体";
        return text;
    }

    // Called on the WPF dispatcher. Build a complete candidate before asking for a write.
    private object CalendarTool(McpSession session,string name,JsonElement args)
    {
        if(monitor!=null && session.FromTunnel(tunnel)) monitor.LastCall=DateTime.Now;
        bool read=name.StartsWith("get_",StringComparison.Ordinal);
        int epoch=permissionEpoch;
        var launcher=trustedLauncher;
        bool trusted=prefs.TunnelTrust!=Guid.Empty && session.FromTunnel(launcher);
        if(session.PermissionEpoch!=epoch)
        {
            session.Permission=null;
            session.PermissionEpoch=epoch;
        }
        void CheckAccess()
        {
            if(epoch!=permissionEpoch || (trusted && (trustedLauncher!=launcher || launcher!.HasExited)))
                throw new ToolError("权限已变更，请重新授权。");
            if(!session.Connected || closing || privateMode || !prefs.AiAccess || !IsVisible)
                throw new ToolError("日历不可用，请显示日历并重新连接");
            if(!read && (prefs.AiDefault==AiPermission.ReadOnly || session.Permission==AiPermission.ReadOnly))
                throw new ToolError("当前仅允许查看");
            if(aiPrompt || originalBounds.HasValue || updating || !IsEnabled ||
                OwnedWindows.Cast<System.Windows.Window>().Any(w=>w.IsVisible && w!=settingsWindow &&
                !noteViews.Values.Any(n=>n.Sheet==w) && !goalViews.ContainsValue(w)))
                throw new ToolError("日历正在编辑，请稍后再试");
        }
        CheckAccess();
        if(!trusted && session.Permission==null)
        {
            if(!ReviewAi(session,"选择本次连接的权限",
                $"客户端自报名称为 {session.Client}。仅允许你主动发起的连接。\n"+
                "可读取任务、纯文字便签和倒数日，含已隐藏的条目。内容可能发送给 AI 服务。","允许本次连接",authorize:true))
                throw new ToolError("未授权连接");
            CheckAccess();
        }
        if(read)
        {
            if(name=="get_notes" && !SaveNote()) throw new ToolError("请先保存便签");
            return ReadCalendar(name,args);
        }

        if(!SaveNote()) throw new ToolError("请先保存便签");
        var before=agenda;
        var date=today;
        object Save(Agenda next,string action,string preview,object result)
        {
            if((trusted ? prefs.AiDefault : session.Permission)!=AiPermission.Automatic && !ReviewAi(session,action,preview,"确认修改"))
                throw new ToolError("已取消，未修改");
            CheckAccess();
            if(!ReferenceEquals(before,agenda) || notesDirty || today!=date || today!=Dates.Today)
                throw new ToolError("确认期间内容或日期已变更，请重新核对");
            if(!Commit(next)) throw new ToolError("未能保存");
            return result;
        }

        Guid.TryParse(args.Text("id"),out var id);
        switch(name)
        {
            case "add_task":
            case "add_tasks":
            {
                var items=name=="add_task" ? new[]{ToolTask(args)} :
                    args.GetProperty("tasks").EnumerateArray().Select(a=>ToolTask(a)).ToArray();
                return Save(agenda with { Tasks=[..agenda.Tasks,..items] },$"添加 {items.Length} 项任务",
                    string.Join("\n\n",items.Select(t=>TaskPreview(t))),new { ids=items.Select(t=>t.Id).ToArray() });
            }
            case "postpone_tasks":
            {
                var past=agenda.Tasks.Where(Overdue).ToArray();
                if(past.Length==0) return new { count=0 };
                return Save(RolledAgenda(),$"顺延 {past.Length} 项任务到 {today:yyyy-MM-dd}",
                    string.Join("\n",past.Select(t=>TaskPreview(t))),new { count=past.Length });
            }
            case "update_task":
            case "delete_task":
            case "complete_task":
            {
                var day=ToolDate(args);
                var tasks=agenda.Tasks.ToList();
                int i=tasks.FindIndex(t=>t.Id==id && t.Occurs(day,holidays));
                if(i<0) throw new ToolError("未找到该日期的任务");
                var t=tasks[i];
                var preview=TaskPreview(t,day);
                string action;
                if(name=="delete_task")
                {
                    action=t.Repeat==Repeat.None ? "删除任务" : "仅删除本次重复任务";
                    RemoveTask(tasks,i,day);
                }
                else if(name=="complete_task")
                {
                    if(t.Finished(day)) return new {id,done=true};
                    action="标记完成";
                    tasks[i]=t.Toggle(day);
                }
                else
                {
                    if(t.Repeat!=Repeat.None) throw new ToolError("重复系列的改期和修改请在日历中完成");
                    tasks[i]=ToolTask(args,t);
                    if(tasks[i]==t) throw new ToolError("任务没有变化");
                    action="修改任务";
                    preview+="\n\n改为\n"+TaskPreview(tasks[i]);
                }
                return Save(agenda with {Tasks=tasks},action,preview,new {id,success=true});
            }
            case "add_note":
            case "update_note":
            {
                bool add=name=="add_note";
                string text=ToolText(args.Text("text")!,true).Replace("\r\n","\n").Replace('\r','\n');
                var notes=agenda.Notes.ToList();
                int i=notes.FindIndex(n=>n.Id==id && n.Pictures.Length==0);
                if(!add && i<0) throw new ToolError("未找到纯文字便签");
                var note=add ? new StickyNote { Locked=prefs.NoteLocked } : notes[i];
                if(!add && (note.LineStyles.Length!=0 || note.CheckedLines.Length!=0) &&
                    note.Text.Replace("\r\n","\n").Replace('\r','\n').Count(c=>c=='\n')!=text.Count(c=>c=='\n'))
                    throw new ToolError("为保留勾选和行样式，请在便签中调整行数");
                var updated=note with {Text=text.Replace("\n","\r\n")};
                if(add) notes.Add(updated); else notes[i]=updated;
                var result=Save(agenda with {Notes=notes},add ? "新建并显示便签" : "替换便签文字",
                    add ? text : note.Text+"\n\n改为\n"+text,new {id=note.Id});
                if(add) RevealNote(note.Id);
                return result;
            }
            case "add_countdown":
            case "update_countdown":
            {
                bool add=name=="add_countdown";
                var goals=agenda.Goals.ToList();
                int i=goals.FindIndex(g=>g.Id==id);
                if(!add && i<0) throw new ToolError("请选择独立倒数日");
                var old=add ? new Goal(Guid.NewGuid(),today,"",DefaultCard()) : goals[i];
                var goal=old with { Title=args.Text("title") is string title ? ToolText(title) : old.Title,
                    Date=args.Text("date")==null ? old.Date : ToolDate(args) };
                if(goal==old) throw new ToolError("倒数日没有变化");
                if(add) goals.Add(goal); else goals[i]=goal;
                var result=Save(agenda with {Goals=goals},add ? "新建并显示倒数日" : "修改倒数日",
                    (add ? "" : $"{old.Date:yyyy-MM-dd}  {old.Title}\n\n改为\n")+$"{goal.Date:yyyy-MM-dd}  {goal.Title}",new {id=goal.Id});
                if(add) RevealGoals();
                return result;
            }
            default: throw new ToolError("不支持该操作");
        }
    }

    private object ReadCalendar(string name,JsonElement args)
    {
        static string Date(DateTime d)=>d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(name=="get_notes")
            return agenda.Notes.Where(n=>n.Pictures.Length==0).Select(n=>new {id=n.Id,text=n.Text,checkedLines=n.CheckedLines}).ToArray();
        if(name=="get_countdowns")
            return Goals().Select(g=>new { id=g.Id,date=Date(g.Date),title=g.Title,linked=Linked(g) }).ToArray();
        var first=ToolDate(args,"start");
        int days=(ToolDate(args,"end")-first).Days+1;
        if(days is <1 or >62) throw new ToolError("请选择 1 至 62 天的时间段");
        var results=Enumerable.Range(0,days).SelectMany(i=>{
            var day=first.AddDays(i);
            return OnDay(day).Select(t=>new { id=t.Id,title=t.Title,date=Date(day),time=t.Time?.ToString(@"hh\:mm"),
                reminder=t.Lead,done=t.Finished(day),repeat=t.Repeat.ToString(),color=t.Ink??UI.Palette[t.Color],bold=t.Bold });
        }).Take(501).ToArray();
        if(results.Length>500) throw new ToolError("超过 500 项，请缩短日期范围");
        return results;
    }
}
