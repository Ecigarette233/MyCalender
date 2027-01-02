using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    public static void Run(string root, string package,string? prior=null,bool online=false)
    {
        var payload=File.ReadAllBytes(package);
        var digest=File.ReadAllText(package+".sha256");
        Updates.Verify(payload,digest);
        payload[0]^=1;
        try { Updates.Verify(payload,digest); throw new Exception("Corrupt update accepted"); }
        catch(InvalidDataException) { Console.WriteLine("Release checksum and tamper rejection OK"); }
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
        string client=TunnelFiles.Client(program);
        if(Directory.Exists(Path.Combine(program,"Plugins")) || File.Exists(client) || payload.Length>=1000000)
            throw new Exception("Base installer must stay under 1 MB without optional components");
        Console.WriteLine("Lightweight default installation OK");
        if(online)
        {
            var progress=new Progress<int>();
            System.Threading.Tasks.Task.Run(()=>TunnelPackage.Download(program,progress,default)).GetAwaiter().GetResult();
            using(var file=File.OpenRead(client))
                if(!TunnelFiles.Valid(file)) throw new Exception("Unexpected downloaded file");
            string copy=Path.Combine(root,"official.exe");
            File.Copy(client,copy);
            if(!TunnelFiles.Remove(program) || Directory.Exists(Path.Combine(program,"Plugins")))
                throw new Exception("Component removal failed");
            TunnelPackage.Import(program,copy,default);
            TunnelProfile.Save(program,"tunnel_test","mock-only",AiPermission.ReadOnly);
            if(!File.Exists(copy)) throw new Exception("Import modified source");
            Console.WriteLine("Official component download, verification, removal and local import OK");
        }
        // Simulate a running instance rather than relying on the desktop session.
        bool isolated;
        using(var running=new System.Threading.Mutex(false,@"Local\MyCalender.Desktop",out isolated))
        {
            Reject(data);
        }
        if(isolated) install(program,data);
        Reject(Path.Combine(root,"wrong data"));
        Console.WriteLine("Running instance guard and original data path OK");
        if (setup.Assembly.GetName().Version!=AssemblyName.GetAssemblyName(Path.Combine(program,"MyCalender.exe")).Version)
            throw new Exception("Installer and app versions differ");
        using(var manifest=typeof(InstallerCheck).Assembly.GetManifestResourceStream("plugin.json"))
        using(var plugin=System.Text.Json.JsonDocument.Parse(manifest!))
            if(plugin.RootElement.GetProperty("version").GetString()!=setup.Assembly.GetName().Version!.ToString(3))
                throw new Exception("Installer and local plugin versions differ");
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
        var upgrade=(Action<string,string>)setup.GetMethod("Upgrade")!.CreateDelegate(typeof(Action<string,string>));
        var keep=Path.Combine(program,"custom.txt");
        File.WriteAllText(keep,"keep");
        try { upgrade(program,root); throw new Exception("Mismatched data accepted"); }
        catch(IOException) { }
        var license=Path.Combine(program,"LICENSE");
        File.WriteAllText(license,"old license");
        using (File.OpenRead(Path.Combine(program,"MyCalender.exe")))
        {
            try { upgrade(program,data); throw new Exception("Upgrade accepted a locked file"); }
            catch(IOException) { }
        }
        if (File.ReadAllText(license)!="old license" || Directory.GetDirectories(program,".stage-*").Any())
            throw new Exception("Incomplete upgrade rollback");
        Console.WriteLine("Locked-file rollback OK");
        upgrade(program,data);
        if (File.ReadAllText(license)=="old license" || File.ReadAllText(keep)!="keep" || !File.Exists(link) ||
            File.ReadAllText(tasks)!=sample || File.ReadAllText(settings)!=options ||
            File.ReadAllText(Path.Combine(program,"data.path"))!=data) throw new Exception("Update changed user files");
        Console.WriteLine("In-place upgrade preserves data, settings, shortcut and unrelated files OK");
        if(prior!=null)
        {
            var previous=Assembly.LoadFile(Path.GetFullPath(prior)).GetType("MyCalenderSetup.Setup",true)!;
            var oldInstall=(Action<string,string>)previous.GetMethod("Install")!.CreateDelegate(typeof(Action<string,string>));
            var path=Path.Combine(root,"旧版本 app");
            oldInstall(path,data);
            Directory.CreateDirectory(Path.GetDirectoryName(TunnelFiles.Client(path))!);
            var grant=TunnelProfile.Save(path,"tunnel_"+new string('a',32),"mock-only",AiPermission.ReadOnly);
            var resume=new Settings { ResumeTunnel=true,AiDefault=AiPermission.ReadOnly,TunnelTrust=grant };
            File.WriteAllText(settings,System.Text.Json.JsonSerializer.Serialize(resume));
            var previousProgram=File.ReadAllBytes(Path.Combine(path,"MyCalender.exe"));
            if(select(path,false)!=path) throw new Exception("Old folder not detected");
            upgrade(path,data);
            var restored=Storage.Parse<Settings>(settings);
            if(!restored.ResumeTunnel || TunnelProfile.Load(path) is not {Key:"mock-only"} profile || !profile.Approved(restored))
                throw new Exception("Upgrade lost saved tunnel permission or reconnect preference");
            Console.WriteLine("Encrypted tunnel profile, permission and reconnect preference preserved OK");
            File.WriteAllText(settings,options);
            if(AssemblyName.GetAssemblyName(Path.Combine(path,"MyCalender.exe")).Version!=setup.Assembly.GetName().Version ||
                !File.ReadAllBytes(Path.Combine(path,"MyCalender.exe")).SequenceEqual(File.ReadAllBytes(Path.Combine(program,"MyCalender.exe"))) ||
                File.ReadAllText(tasks)!=sample || File.ReadAllText(Path.Combine(path,"data.path"))!=data)
                throw new Exception("Previous version migration failed");
            if(!previousProgram.SequenceEqual(File.ReadAllBytes(Path.Combine(path,"MyCalender.exe"))))
                Console.WriteLine("Existing executable replaced with verified package contents OK");
            Console.WriteLine("Upgrade from "+previous.Assembly.GetName().Version+" OK");
        }
        using(var stream=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"MyCalender.ico")))
        {
            var ico=new BinaryReader(stream).ReadBytes((int)stream.Length);
            var encoding=System.Text.Encoding.GetEncoding(28591);
            foreach(string exe in new[]{package,Path.Combine(program,"MyCalender.exe"),Path.Combine(program,"Uninstall.exe")})
            {
                var image=encoding.GetString(File.ReadAllBytes(exe));
                int count=BitConverter.ToUInt16(ico,4);
                if(count==0) throw new Exception("Empty icon");
                for(int i=0;i<count;i++)
                {
                    int offset=BitConverter.ToInt32(ico,18+16*i),size=BitConverter.ToInt32(ico,14+16*i);
                    if(!image.Contains(encoding.GetString(ico,offset,size))) throw new Exception("Missing icon frame in "+exe);
                }
                Console.WriteLine(Path.GetFileName(exe)+" "+count+" icon sizes OK");
            }
        }
        var uninstall=Assembly.Load(File.ReadAllBytes(Path.Combine(program,"Uninstall.exe"))).GetType("MyCalenderSetup.Uninstall",true)!;
        var confirm=(Forms.Form)uninstall.GetMethod("Confirm")!.Invoke(null,new object[]{data})!;
        if (((Forms.CheckBox)confirm.Controls["erase"]!).Checked) throw new Exception("Default data removal");
        Preview(confirm,"uninstall");
        var remove=(Action<string,string,string?>)uninstall.GetMethod("Remove")!.CreateDelegate(typeof(Action<string,string,string>));
        File.WriteAllText(Path.Combine(program,"keep.txt"),"keep");
        var picture=Path.Combine(data,NoteImages.Name("039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"));
        File.WriteAllBytes(picture,[1,2,3]);
        var unrelated=Path.Combine(data,NoteImages.Name(new string('a',64)));
        File.WriteAllText(unrelated,"keep");
        if(online && (!File.Exists(client) || TunnelProfile.Load(program) is not {Id:"tunnel_test",Key:"mock-only",Permission:AiPermission.ReadOnly}))
            throw new Exception("Upgrade lost optional component or saved profile");
        if(!online)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(client)!);
            File.WriteAllText(client,"unrelated");
        }
        remove(program,desktop,null);
        if(online ? File.Exists(client) || File.Exists(TunnelFiles.Profile(program)) : File.ReadAllText(client)!="unrelated")
            throw new Exception("Uninstaller did not respect component ownership");
        Console.WriteLine("Selective component cleanup OK");
        if (!File.Exists(picture) || File.Exists(link) || File.Exists(Path.Combine(program,"MyCalender.exe")) ||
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
        foreach(string suffix in new[]{".bak",".bak.2",".bak.3"}) File.WriteAllText(tasks+suffix,sample);
        File.WriteAllText(settings,"{}");
        try { remove(clean,desktop,data); throw new Exception("Unrecognized settings accepted"); }
        catch(IOException) { }
        File.WriteAllText(settings,"{\"NoteColor\":\"#273E48\"}");
        File.WriteAllText(Path.Combine(data,"holidays-2026.json"),"{}");
        remove(clean,desktop,data);
        if (!File.Exists(link) || !File.Exists(export) || File.Exists(picture) || !File.Exists(unrelated) || Directory.GetFiles(data).Length!=2 ||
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
