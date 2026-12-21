using System;
using System.IO;
using System.Reflection;

namespace MyCalender;

internal static class InstallerCheck
{
    // Exercise the installer built by this repository without launching its interactive form.
    public static void Run(string root, string package)
    {
        var setup=Assembly.LoadFile(Path.GetFullPath(package)).GetType("MyCalenderSetup.Setup",true)!;
        var install=(Action<string,string>)setup.GetMethod("Install")!.CreateDelegate(typeof(Action<string,string>));
        string program=Path.Combine(root,"app");
        string data=Path.Combine(root,"calendar data");
        Directory.CreateDirectory(data);
        string tasks=Path.Combine(data,"tasks.json");
        const string sample="{\"Tasks\":[]}";
        File.WriteAllText(tasks,sample);
        var select=(Func<string,bool,string>)setup.GetMethod("SelectFolder")!.CreateDelegate(typeof(Func<string,bool,string>));
        if (select(root,false)!=Path.Combine(root,"MyCalender") || select(data,true)!=data ||
            Directory.Exists(Path.Combine(root,"MyCalender"))) throw new Exception("Folder selection had side effects");
        void Reject(string folder)
        {
            try { install(program,folder); }
            catch (IOException) { return; }
            throw new Exception("Installer accepted conflicting directories");
        }
        Reject(Path.Combine(program,"data"));
        install(program,data);
        Reject(data);
        if (setup.Assembly.GetName().Version!=AssemblyName.GetAssemblyName(Path.Combine(program,"MyCalender.exe")).Version)
            throw new Exception("Installer and app versions differ");
        if (File.ReadAllText(tasks)!=sample || File.ReadAllText(Path.Combine(program,"data.path"))!=data)
            throw new Exception("Installer changed the existing data or lost its path");
        foreach (string name in new[]{"MyCalender.exe","Uninstall.exe","System.Text.Json.dll","Holidays/2026.json",
                     "Holidays/LICENSE","LICENSE","THIRD-PARTY-NOTICES.TXT"})
            if (!File.Exists(Path.Combine(program,name))) throw new Exception("Missing "+name);
        Console.WriteLine("Installer, folder separation, existing data and notices OK");
        string desktop=Directory.CreateDirectory(Path.Combine(root,"test desktop")).FullName;
        string link=Path.Combine(desktop,"MyCalender.lnk");
        var shortcut=setup.Assembly.GetType("MyCalenderSetup.Shortcut",true)!;
        var create=(Action<string,string>)shortcut.GetMethod("Create")!.CreateDelegate(typeof(Action<string,string>));
        create(desktop,program);
        if (!File.Exists(link)) throw new Exception("Missing shortcut");
        var uninstall=Assembly.Load(File.ReadAllBytes(Path.Combine(program,"Uninstall.exe"))).GetType("MyCalenderSetup.Uninstall",true)!;
        var remove=(Action<string,string,string?>)uninstall.GetMethod("Remove")!.CreateDelegate(typeof(Action<string,string,string>));
        File.WriteAllText(Path.Combine(program,"keep.txt"),"keep");
        remove(program,desktop,null);
        if (File.Exists(link) || File.Exists(Path.Combine(program,"MyCalender.exe")) ||
            !File.Exists(Path.Combine(program,"keep.txt")) || File.ReadAllText(tasks)!=sample)
            throw new Exception("Uninstall should preserve calendar and unrelated files");
        Console.WriteLine("Desktop shortcut and default uninstall OK");
        var other=Path.Combine(root,"app 2");
        install(other,data);
        create(desktop,other);
        var clean=Path.Combine(root,"app 3");
        install(clean,data);
        try { remove(clean,desktop,root); throw new Exception("Wrong data directory accepted"); }
        catch(IOException) { }
        string export=Path.Combine(data,"MyCalender-20261218.json");
        File.WriteAllText(export,sample);
        File.WriteAllText(tasks+".bak",sample);
        string settings=Path.Combine(data,"settings.json");
        File.WriteAllText(settings,"{}");
        try { remove(clean,desktop,data); throw new Exception("Unrecognized settings accepted"); }
        catch(IOException) { }
        File.WriteAllText(settings,"{\"NoteColor\":\"#273E48\"}");
        File.WriteAllText(Path.Combine(data,"holidays-2026.json"),"{}");
        remove(clean,desktop,data);
        if (!File.Exists(link) || !File.Exists(export) || Directory.GetFiles(data).Length!=1 ||
            Directory.GetFiles(clean).Length!=1 || !File.Exists(Path.Combine(clean,"Uninstall.exe")))
            throw new Exception("Selective uninstall failed");
        Console.WriteLine("Opt-in data removal, archive and other shortcut preservation OK");
    }
}
