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
        foreach (string name in new[]{"MyCalender.exe","System.Text.Json.dll","Holidays/2026.json",
                     "Holidays/LICENSE","LICENSE","THIRD-PARTY-NOTICES.TXT"})
            if (!File.Exists(Path.Combine(program,name))) throw new Exception("Missing "+name);
        Console.WriteLine("Installer, folder separation, existing data and notices OK");
    }
}
