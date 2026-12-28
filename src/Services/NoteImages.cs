using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace MyCalender;

// Only content identifiers are stored in notes. Never resolve a path supplied by an archive.
internal static class NoteImages
{
    private const int MaxBytes=24*1024*1024;
    private static readonly Regex Key=new(@"\A[0-9a-f]{64}\z");
    public static string Name(string id) => Key.IsMatch(id) ? "note-image-"+id+".bin" :
        throw new InvalidDataException("便签图片标识无效。");
    public static string PathFor(string id) => Path.Combine(Storage.Folder,Name(id));
    public static IEnumerable<string> Ids(Agenda agenda) =>
        agenda.Notes.SelectMany(n=>n.Pictures).Select(p=>p.Id).Distinct();

    public static bool ValidRows(StickyNote note)
    {
        if(note.Pictures==null) return false;
        if(note.Pictures.Length==0) return true;
        var lines=note.Text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        int last=-1;
        foreach(var p in note.Pictures)
        {
            if(p==null || p.Id==null || !Key.IsMatch(p.Id) || p.Line<=last || p.Line>=lines.Length ||
                lines[p.Line].Length!=0 || note.CheckedLines.Contains(p.Line)) return false;
            last=p.Line;
        }
        return true;
    }

    public static byte[] Read(Stream stream)
    {
        if(stream.CanSeek && stream.Length>MaxBytes) throw new InvalidDataException("单张图片不能超过 24 MB。");
        using var output=new MemoryStream();
        var buffer=new byte[81920];
        int count;
        while((count=stream.Read(buffer,0,buffer.Length))>0)
        {
            if(output.Length+count>MaxBytes) throw new InvalidDataException("单张图片不能超过 24 MB。");
            output.Write(buffer,0,count);
        }
        return output.ToArray();
    }

    public static byte[] Encode(BitmapSource source)
    {
        CheckSize(source);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(source));
        using var stream=new MemoryStream();
        png.Save(stream);
        if(stream.Length>MaxBytes) throw new InvalidDataException("单张图片不能超过 24 MB。");
        return stream.ToArray();
    }

    private static void CheckSize(BitmapSource image)
    {
        if((long)image.PixelWidth*image.PixelHeight>40000000 || Math.Max(image.PixelWidth,image.PixelHeight)>32768)
            throw new InvalidDataException("图片尺寸太大，请缩小后再试。");
    }

    public static BitmapSource Decode(Stream stream,int edge=0)
    {
        try
        {
            if(stream.Length>MaxBytes) throw new InvalidDataException("单张图片不能超过 24 MB。");
            var signature=(stream.ReadByte()<<8)|stream.ReadByte();
            if(signature is not (0x8950 or 0xffd8 or 0x424d))
                throw new InvalidDataException("请选择 PNG、JPG 或 BMP 图片。");
            stream.Position=0;
            const BitmapCreateOptions options=BitmapCreateOptions.IgnoreColorProfile;
            var frame=BitmapFrame.Create(stream,options,BitmapCacheOption.None);
            CheckSize(frame);
            int w=frame.PixelWidth,h=frame.PixelHeight;
            stream.Position=0;
            var image=new BitmapImage();
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.CreateOptions=options;
            image.StreamSource=stream;
            if(edge>0 && Math.Max(w,h)>edge)
            {
                if(w>=h) image.DecodePixelWidth=edge;
                else image.DecodePixelHeight=edge;
            }
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch(Exception e) when(e is ArgumentException or NotSupportedException or FormatException or
            System.Runtime.InteropServices.COMException or InvalidOperationException or IOException)
        {
            throw new InvalidDataException("无法读取图片，请检查文件是否完整。",e);
        }
    }

    public static BitmapSource Load(string id,int edge=0)
    {
        using var file=File.OpenRead(PathFor(id));
        return Decode(file,edge);
    }

    private static string Hash(byte[] bytes)
    {
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }

    public static string Store(byte[] bytes,string? expected=null)
    {
        string id=Hash(bytes);
        if(expected!=null && expected!=id) throw new InvalidDataException("便签图片校验失败。");
        using(var stream=new MemoryStream(bytes,false)) Decode(stream,128);
        string path=PathFor(id);
        bool repair=false;
        if(File.Exists(path))
        {
            using var existing=File.OpenRead(path);
            if(existing.Length<=MaxBytes && Hash(Read(existing))==id) return id;
            if(expected==null || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("数据目录中的同名图片已损坏。");
            repair=true;
        }
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllBytes(temp,bytes);
            if(repair) File.Replace(temp,path,path+".broken-"+Guid.NewGuid().ToString("N"));
            else File.Move(temp,path);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
        return id;
    }

    // Run only on normal shutdown, after undo/redo is no longer needed. Never prune on recovery.
    internal static void Prune()
    {
        try
        {
            var directory=Storage.Folder;
            if(!Directory.Exists(directory) || !Directory.EnumerateFiles(directory,"note-image-*.bin").Any() ||
                Directory.EnumerateFiles(directory,"tasks.json.broken-*").Any() ||
                !File.Exists(Storage.Items) || !File.Exists(Storage.Items+".bak")) return;
            var keep=Storage.Backups(Storage.Items).Append(Storage.Items).Where(File.Exists)
                .SelectMany(file=>Ids(Storage.Parse<Agenda>(file)))
                .Select(Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var file in new DirectoryInfo(directory).EnumerateFiles("note-image-*.bin"))
            {
                if(keep.Contains(file.Name) || file.Name.Length!=79 || file.Length>MaxBytes ||
                    (file.Attributes & FileAttributes.ReparsePoint)!=0) continue;
                if(file.Name==Name(Hash(File.ReadAllBytes(file.FullName)))) file.Delete();
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Text.Json.JsonException or FormatException) { /* Preserve files if any copy is unreadable. */ }
    }

    public static void Export(Stream output,Agenda agenda)
    {
        using var zip=new ZipArchive(output,ZipArchiveMode.Create,true);
        using(var entry=zip.CreateEntry("tasks.json").Open()) Storage.WriteCalendar(entry,agenda);
        foreach(string id in Ids(agenda))
        {
            using var file=File.OpenRead(PathFor(id));
            var bytes=Read(file);
            if(Hash(bytes)!=id) throw new InvalidDataException("图片校验失败，未能导出存档。");
            using var entry=zip.CreateEntry(Name(id),CompressionLevel.NoCompression).Open();
            entry.Write(bytes,0,bytes.Length);
        }
    }

    public static Agenda? Import(string path,Func<Agenda,bool> confirm)
    {
        using var input=File.OpenRead(path);
        bool packed=input.ReadByte()==0x50 && input.ReadByte()==0x4b;
        input.Position=0;
        if(!packed)
        {
            var plain=Storage.Parse<Agenda>(input,path);
            if(Ids(plain).Any()) throw new InvalidDataException("含图片的便签请使用完整的 ZIP 存档。");
            return confirm(plain) ? plain : null;
        }
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        Stream Open(string name) => zip.GetEntry(name)?.Open() ?? throw new InvalidDataException("存档缺少文件 "+name);
        Agenda incoming;
        using(var file=Open("tasks.json")) incoming=Storage.Parse<Agenda>(file,path);
        if(!confirm(incoming)) return null;
        foreach(string id in Ids(incoming))
        {
            using var file=Open(Name(id));
            Store(Read(file),id);
        }
        return incoming;
    }
}
