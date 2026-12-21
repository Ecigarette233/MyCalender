using System;
using System.IO;

namespace MyCalenderSetup
{
    public static class Shortcut
    {
        public static string Desktop
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); }
        }

        static string Link(string desktop)
        {
            if (!Directory.Exists(desktop)) throw new IOException("找不到桌面文件夹。");
            return Path.Combine(desktop,"MyCalender.lnk");
        }

        static dynamic Open(string file)
        {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            return shell.CreateShortcut(file);
        }

        public static void Create(string desktop,string program)
        {
            string file=Link(desktop);
            string target=Path.GetFullPath(Path.Combine(program,"MyCalender.exe"));
            dynamic link=Open(file);
            if (File.Exists(file))
            {
                if (string.Equals((string)link.TargetPath,target,StringComparison.OrdinalIgnoreCase)) return;
                throw new IOException("桌面已有同名快捷方式，已保留原文件。");
            }
            link.TargetPath=target;
            link.WorkingDirectory=Path.GetDirectoryName(target);
            link.Description="MyCalender";
            link.Save();
            if (!File.Exists(file)) throw new IOException("无法写入桌面。");
        }

        public static void Remove(string desktop,string program)
        {
            if (!Directory.Exists(desktop)) return;
            string file=Link(desktop);
            if (File.Exists(file) && string.Equals((string)Open(file).TargetPath,
                Path.Combine(program,"MyCalender.exe"),StringComparison.OrdinalIgnoreCase)) File.Delete(file);
        }
    }
}
