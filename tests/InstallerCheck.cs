using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Forms=System.Windows.Forms;

namespace MyCalender;

internal static class InstallerCheck
{
    static void Preview(Forms.Form form,string name)
    {
        using (form)
        {
            form.ShowInTaskbar=false;
            form.StartPosition=Forms.FormStartPosition.Manual;
            form.Location=new System.Drawing.Point(-32000,-32000);
            form.FormBorderStyle=Forms.FormBorderStyle.None;
            form.Show();
            foreach (Forms.TextBox input in form.Controls.Find("path",true))
                input.Text=input.ReadOnly || input.Text.Contains("Documents") ? @"D:\CalendarData" : @"D:\Apps\MyCalender";
            using var image=new System.Drawing.Bitmap(form.Width,form.Height);
            form.DrawToBitmap(image,form.Bounds with { X=0,Y=0 });
            image.Save(Path.Combine(AppContext.BaseDirectory,name+".png"));
        }
    }

    // Exercise the installer built by this repository without launching its interactive form.
    public static void Run(string root, string package)
    {
        var setup=Assembly.LoadFile(Path.GetFullPath(package)).GetType("MyCalenderSetup.Setup",true)!;
        Forms.Application.EnableVisualStyles();
        Preview((Forms.Form)Activator.CreateInstance(setup)!,"install");
        var install=(Action<string,string>)setup.GetMethod("Install")!.CreateDelegate(typeof(Action<string,string>));
        string program=Path.Combine(root,"app");
        string data=Path.Combine(root,"calendar data");
        Directory.CreateDirectory(data);
        string tasks=Path.Combine(data,"tasks.json");
        const string sample="""{"Version":3,"Tasks":[{"Date":"2027-01-08","Title":"考试","Time":"09:30:00","Color":2}],"Notes":[{"Text":"资料\r\n打印","CheckedLines":[1],"Pinned":true}],"Tints":{"2027-01-08":"#224466"}}""";
        File.WriteAllText(tasks,sample);
        string settings=Path.Combine(data,"settings.json");
        const string options="""{"NoteColor":"#273E48","Size":14}""";
        File.WriteAllText(settings,options);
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
        if (File.ReadAllText(tasks)!=sample || File.ReadAllText(settings)!=options || File.ReadAllText(Path.Combine(program,"data.path"))!=data)
            throw new Exception("Installer changed the existing data or lost its path");
        var calendar=Storage.Parse<Agenda>(tasks);
        if (calendar.Tasks[0].Title!="考试" || calendar.Notes[0].CheckedLines[0]!=1 || !calendar.Notes[0].Pinned ||
            calendar.Tints[new DateTime(2027,1,8)]!="#224466" || !Storage.Parse<Settings>(settings).CheckUpdates)
            throw new Exception("Previous calendar or settings failed to load");
        Console.WriteLine("v1.0.1 calendar, checklist and settings preserved OK");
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
        var confirm=(Forms.Form)uninstall.GetMethod("Confirm")!.Invoke(null,new object[]{data})!;
        if (((Forms.CheckBox)confirm.Controls["erase"]!).Checked) throw new Exception("Default data removal");
        Preview(confirm,"uninstall");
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
        var finish=(Func<string,int,Process>)uninstall.GetMethod("Finish")!.CreateDelegate(typeof(Func<string,int,Process>));
        // Keep a short-lived owner alive until both cleanup workers are waiting.
        using var owner=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sort.exe")) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
        });
        using var empty=finish(clean,owner.Id);
        using var shared=finish(program,owner.Id);
        try
        {
            if (empty.WaitForExit(1200) || !File.Exists(Path.Combine(clean,"Uninstall.exe")))
                throw new Exception("Cleanup did not wait for owner");
        }
        finally { owner.StandardInput.Close(); }
        if (!empty.WaitForExit(20000) || !shared.WaitForExit(20000) || empty.ExitCode!=0 || shared.ExitCode!=0 ||
            Directory.Exists(clean) || File.Exists(Path.Combine(program,"Uninstall.exe")) || !File.Exists(Path.Combine(program,"keep.txt")))
            throw new Exception("Automatic cleanup or unrelated-file preservation failed");
        Console.WriteLine("Automatic uninstaller cleanup OK");
    }
}
