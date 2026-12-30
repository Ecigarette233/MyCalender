using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;

namespace MyCalender;

internal static class Storage
{
    private static readonly string Base = AppContext.BaseDirectory;
    private static readonly string Root = !File.Exists(Path.Combine(Base,"data.path")) &&
        File.Exists(Path.Combine(Base, "../../src/MyCalender.csproj"))
        ? Path.GetFullPath(Path.Combine(Base, "../..")) : Base;
    private static readonly string Location = Path.Combine(Root, "data.path");
    // Resolve data.path on first use, after startup has selected the data directory.
    static Storage() => Folder = ResolveFolder();
    public static string Folder { get; private set; }

    private static string ResolveFolder()
    {
        if (!File.Exists(Location)) return Path.Combine(Root,"data");
        string directory = Path.GetFullPath(Path.Combine(Root,File.ReadAllText(Location).Trim()));
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"找不到数据目录 {directory}，请检查磁盘连接或 data.path。");
        return directory;
    }
    public static string Items => Path.Combine(Folder, "tasks.json");
    public static string Options => Path.Combine(Folder, "settings.json");
    public static string Recovery { get; private set; } = "";
    // Keep calendar dates and tint keys compatible with version 2 archives.
    private sealed class CalendarDateConverter : JsonConverter<DateTime>
    {
        private static string Format(DateTime date) => date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);

        public override DateTime Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {
            if (!DateTime.TryParseExact(reader.GetString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out var date)) throw new JsonException("日期格式无效。");
            return date;
        }

        public override DateTime ReadAsPropertyName(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options) =>
            Read(ref reader,type,options);
        public override void Write(Utf8JsonWriter writer,DateTime value,JsonSerializerOptions options) =>
            writer.WriteStringValue(Format(value));
        public override void WriteAsPropertyName(Utf8JsonWriter writer,DateTime value,JsonSerializerOptions options) =>
            writer.WritePropertyName(Format(value));
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new CalendarDateConverter() } };
    internal static void WriteCalendar(Stream stream,Agenda agenda) => JsonSerializer.Serialize(stream,agenda,Json);

    public static void Export(string path,Agenda agenda)
    {
        if(NoteImages.Ids(agenda).Any()) Write(path,stream=>NoteImages.Export(stream,agenda),false);
        else Save(path,agenda,false);
    }
    public static void Save<T>(string path, T value, bool backup = true)
        => Write(path,file=>{
            // Older versions may still read calendars without pictures.
            if(value is Agenda a && !NoteImages.Ids(a).Any())
                JsonSerializer.Serialize(file,a with { Version=4 },Json);
            else JsonSerializer.Serialize(file,value,Json);
        },backup);

    internal static string[] Backups(string path) => path==Items
        ? [path+".bak",path+".bak.2",path+".bak.3"] : [path+".bak"];

    private static System.Collections.Generic.IEnumerable<(string File,T Value)> ReadBackups<T>(string path)
    {
        foreach(string file in Backups(path).Where(File.Exists))
        {
            T value;
            try { value=Parse<T>(file); }
            catch(Exception e) when(e is JsonException or FormatException or FileNotFoundException) { continue; }
            yield return (file,value);
        }
    }

    private static void Write(string path,Action<Stream> write,bool backup)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
            {
                write(file);
                file.Flush(true);
            }
            if (File.Exists(path))
            {
                if(backup && path==Items && File.Exists(path+".bak"))
                {
                    var files=Backups(path);
                    if(File.Exists(files[1])) File.Replace(files[0],files[1],files[2]);
                    else File.Move(files[0],files[1]);
                }
                File.Replace(temp,path,backup ? path+".bak" : null);
            }
            else
            {
                if (backup && !File.Exists(path+".bak")) File.Copy(temp,path+".bak");
                File.Move(temp,path);
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void ReplaceFile(string path)
    {
        if (File.Exists(path)) File.Replace(path+".tmp",path,null);
        else File.Move(path+".tmp",path);
    }

    public static void Relocate(string folder, Agenda agenda, Settings settings,params Agenda[] undo)
    {
        folder = Path.GetFullPath(folder);
        if (string.Equals(Folder,folder,StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(folder);
        if (Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException("请选择空文件夹，以免覆盖其他数据。");
        var backups=ReadBackups<Agenda>(Items).ToArray();
        var savedImages=backups.SelectMany(entry=>NoteImages.Ids(entry.Value));
        foreach(string id in NoteImages.Ids(agenda).Concat(undo.SelectMany(NoteImages.Ids)).Concat(savedImages).Distinct())
            File.Copy(NoteImages.PathFor(id),Path.Combine(folder,NoteImages.Name(id)));
        foreach(var (file,_) in backups) File.Copy(file,Path.Combine(folder,Path.GetFileName(file)));
        Save(Path.Combine(folder,"tasks.json"),agenda);
        Save(Path.Combine(folder,"settings.json"),settings);
        foreach (string path in Directory.EnumerateFiles(Folder,"holidays-????.json"))
            File.Copy(path, Path.Combine(folder,Path.GetFileName(path)));
        File.WriteAllText(Location+".tmp",folder);
        ReplaceFile(Location);
        Folder = folder;
    }

    public static T Load<T>(string path, T initial)
    {
        Directory.CreateDirectory(Folder);
        if (!File.Exists(path) && !Backups(path).Any(File.Exists)) return initial;
        try { return Parse<T>(path); }
        catch (Exception error) when (error is JsonException or FileNotFoundException or FormatException)
        {
            foreach(var (file,backup) in ReadBackups<T>(path))
            {
                if(File.Exists(path)) File.Move(path,path+".broken-"+Guid.NewGuid().ToString("N"));
                File.Copy(file,path);
                Recovery+=Path.GetFileName(path)+" 已从 "+Path.GetFileName(file)+" 恢复。\n";
                return backup;
            }
            throw new InvalidDataException($"{Path.GetFileName(path)} 无法读取，未找到可用备份。原文件已保留。");
        }
    }

    public static T Parse<T>(string path)
    {
        using var file=File.OpenRead(path);
        return Parse<T>(file,path);
    }

    internal static T Parse<T>(Stream file,string path)
    {
        var result = JsonSerializer.Deserialize<T>(file,Json) ?? throw new JsonException(path);
        if (result is Agenda a)
        {
            if (a.Version > Agenda.CurrentVersion) throw new InvalidDataException("请使用新版MyCalender打开此文件。");
            if (a.Tasks == null || a.Notes == null || a.Tints == null ||
                a.Notes.Any(n=>n==null || n.Text==null || n.Id==Guid.Empty || n.CheckedLines==null ||
                    !Enum.IsDefined(typeof(NoteMarker),n.Marker) || !NoteImages.ValidRows(n) ||
                    n.Width is <StickyNote.MinWidth or >1000000 || n.Height is <StickyNote.MinHeight or >1000000 ||
                    Math.Abs(n.Left??0)>1000000 || Math.Abs(n.Top??0)>1000000) ||
                a.Notes.Select(n=>n.Id).Distinct().Count()!=a.Notes.Count ||
                a.Tasks.Any(t => t == null || t.Id==Guid.Empty || t.Date == default || string.IsNullOrWhiteSpace(t.Title) ||
                    t.Interval is < 1 or > 999 || t.Completed == null || t.Skipped == null ||
                    !Enum.IsDefined(typeof(Repeat),t.Repeat) || t.Color is < 0 or > 7 ||
                    t.Time < TimeSpan.Zero || t.Time >= TimeSpan.FromDays(1) || t.Lead is < -1 or > 1440) ||
                a.Tasks.Select(t => t.Id).Distinct().Count() != a.Tasks.Count)
                throw new JsonException("待办文件无效。");
            if (a.Goals==null || a.Templates==null ||
                a.Goals.Any(g=>g==null || g.Id==Guid.Empty || g.Style==null || g.Date==default || string.IsNullOrWhiteSpace(g.Title)) ||
                a.Goals.Select(g=>g.Id).Concat(a.Tasks.Select(t=>t.Id)).Distinct().Count()!=a.Goals.Count+a.Tasks.Count ||
                a.Templates.Any(t=>t==null || t.Id==Guid.Empty || string.IsNullOrWhiteSpace(t.Name) ||
                    string.IsNullOrWhiteSpace(t.TitleLabel) || t.Prefix==null || t.Fields==null ||
                    t.Fields.Any(string.IsNullOrWhiteSpace) || t.Lead is not (-1 or 0 or 5 or 15 or 30 or 60 or 1440)) ||
                a.Templates.Select(t=>t.Id).Distinct().Count()!=a.Templates.Count)
                throw new JsonException("倒数日或模板无效。");
            foreach(var card in a.Goals.Select(g=>g.Style).Concat(a.Tasks.Select(t=>t.Card).OfType<CardStyle>()))
            {
                ValidateColor(card.Background);
                if(card.Size is <20 or >56 || card.Shade is <5 or >100 ||
                    card.Width is <CardStyle.MinWidth or >1000000 || card.Height is <CardStyle.MinHeight or >1000000 ||
                    Math.Abs(card.Left??0)>1000000 || Math.Abs(card.Top??0)>1000000)
                    throw new JsonException("倒数日样式无效。");
            }
            foreach(var note in a.Notes)
            {
                if(note.LineStyles==null) throw new JsonException("便签样式无效。");
                if(note.LineStyles.Length==0) continue;
                int count=1+note.Text.Replace("\r\n","\n").Count(c=>c is '\r' or '\n');
                int previous=-1;
                foreach(var style in note.LineStyles)
                {
                    if(style==null || style.Line<=previous || style.Line>=count || style.Size is <8 or >48 ||
                        note.Pictures.Any(p=>p.Line==style.Line)) throw new JsonException("便签行样式无效。");
                    if(style.Ink!=null) ValidateColor(style.Ink);
                    previous=style.Line;
                }
            }
            foreach(var template in a.Templates) if(template.Ink!=null) ValidateColor(template.Ink);
            foreach (var color in a.Tints.Values) ValidateColor(color);
            foreach (var task in a.Tasks) if (task.Ink != null) ValidateColor(task.Ink);
            if (a.LegacyNote is { Length: > 0 } text) a.Notes.Insert(0,new StickyNote { Text=text });
            return (T)(object)(a with { Version=Agenda.CurrentVersion,LegacyNote=null });
        }
        if (result is Settings s)
        {
            s.Layouts=(s.Layouts ?? []).Where(l=>l?.Windows!=null && !string.IsNullOrEmpty(l.Key))
                .Take(DisplayLayout.Limit).ToList();
            foreach(var layout in s.Layouts)
                foreach(var id in layout.Windows.Where(p=>!p.Value.Valid()).Select(p=>p.Key).ToArray())
                    layout.Windows.Remove(id);
            if(s.Semester==null || s.SemesterEnd<s.Semester) s.SemesterEnd=null;
            if(!Enum.IsDefined(typeof(AiPermission),s.AiDefault)) s.AiDefault=AiPermission.ReadOnly;
            if (s.Width is <=0 or >1000000 || s.Height is <=0 or >1000000 ||
                Math.Abs(s.Left??0)>1000000 || Math.Abs(s.Top??0)>1000000 ||
                s.View is < 0 or > 3 || s.Rows is < 1 or > 8 || s.Columns is < 1 or > 14 ||
                s.Size is < 8 or > 48 || s.DaySize is < 8 or > 48 || s.Shade is < 0 or > 100 ||
                s.Past is < 0 or > 7 || s.Bullet is < 0 or > 2 || s.Gap is < 0 or > 10 ||
                s.Spacing is < 0 or > 12 || s.NoteSize is < 8 or > 48 || s.NoteShade is < 0 or > 100 ||
                s.GoalSize is <20 or >56 || s.GoalShade is <5 or >100 ||
                s.TodayBorder is <1 or >4 || string.IsNullOrWhiteSpace(s.Font))
                throw new JsonException("设置文件无效。");
            s.Past=Math.Min(s.Past,s.Rows-1);
            foreach (var color in new[]{s.Text,s.Background,s.Highlight,s.NoteColor,s.GoalColor}) ValidateColor(color);
        }
        return result;
    }

    private static void ValidateColor(string color)
    {
        if (color == null || color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))
            throw new JsonException("颜色格式无效。");
    }
}

