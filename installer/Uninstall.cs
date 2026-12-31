using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Security.Cryptography;

namespace MyCalenderSetup
{
    public static class Uninstall
    {
        const string Title="卸载 MyCalender";

        public static Form Confirm(string data)
        {
            var form=new Form();
            Dialog.Header(form,Title,"将移除应用和指向此安装目录的桌面快捷方式。",320);
            Dialog.Caption(form,"当前数据目录",25,96,false);
            var path=Dialog.PathBox(form,data ?? "未找到独立数据目录",124,492);
            path.ReadOnly=true;
            path.BackColor=Color.White;
            var erase=new CheckBox { Name="erase",Text="同步删除本地数据",Location=new Point(28,177),AutoSize=true,Enabled=data!=null };
            form.Controls.Add(erase);
            var hint=Dialog.Caption(form,"默认保留日历、便签和设置。",25,205,true);
            var cancel=Dialog.Action(form,"取消",310,260,90,Color.White);
            cancel.DialogResult=DialogResult.Cancel;
            form.CancelButton=cancel;
            var remove=Dialog.Action(form,"卸载",412,260,108,Dialog.Red);
            remove.DialogResult=DialogResult.OK;
            erase.CheckedChanged+=delegate {
                hint.Text=erase.Checked ? "将永久删除日历、便签、图片、设置及自动备份。" : "默认保留日历、便签、图片和设置。";
                hint.ForeColor=erase.Checked ? Dialog.Red : Dialog.Muted;
            };
            form.ActiveControl=cancel;
            form.ResumeLayout(true);
            return form;
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            string program=Path.GetDirectoryName(Application.ExecutablePath);
            try
            {
                if (!File.Exists(Path.Combine(program,"data.path")) && !File.Exists(Path.Combine(program,"MyCalender.exe")))
                    throw new IOException("请在 MyCalender 安装目录中运行卸载程序。");
                string data=DataFolder(program);
                using (var form=Confirm(data))
                {
                    var erase=(CheckBox)form.Controls["erase"];
                    if (form.ShowDialog()!=DialogResult.OK) return;
                    if (erase.Checked && MessageBox.Show("将永久删除此目录中的日历、便签、便签图片、设置、自动备份和节假日缓存。\n\n"+
                        data+"\n\n此操作无法撤销。确认删除并卸载？",Title,MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;

                    bool first;
                    using (var mutex=new Mutex(true,@"Local\MyCalender.Desktop",out first))
                    {
                        if (!first) throw new IOException("请先从系统托盘退出 MyCalender，再重新卸载。");
                        Remove(program,Shortcut.Desktop,erase.Checked ? data : null);
                    }
                    string result=erase.Checked ? "卸载已完成，已删除本地数据。" : "卸载已完成，未删除本地数据。";
                    Environment.CurrentDirectory=Path.GetDirectoryName(program);
                    using (var cleanup=Finish(program,Process.GetCurrentProcess().Id)) { }
                    MessageBox.Show(result,Title);
                }
            }
            catch (Exception error) { MessageBox.Show(error.Message,"卸载未完成"); }
        }

        // A separate process waits for our executable to be unlocked. No temporary files or interpolated commands.
        public static Process Finish(string program,int owner)
        {
            if (!RegularDirectory(program)) throw new IOException("程序目录已变更。");
            string exe=Path.Combine(program,"Uninstall.exe");
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoLogo -NoProfile -NonInteractive -Command -") {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                WorkingDirectory=Environment.SystemDirectory
            };
            start.EnvironmentVariables["MYCALENDER_DIR"]=program;
            start.EnvironmentVariables["MYCALENDER_OWNER"]=owner.ToString();
            using (var hash=SHA256.Create())
            using (var input=File.OpenRead(exe))
                start.EnvironmentVariables["MYCALENDER_HASH"]=BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
            // Framework's redirected input writer inherits the console preamble, which
            // Windows PowerShell interprets as part of the first command.
            var encoding=Console.InputEncoding;
            bool change=encoding.GetPreamble().Length!=0;
            Process process;
            try
            {
                if (change) Console.InputEncoding=new System.Text.UTF8Encoding(false);
                process=Process.Start(start);
            }
            finally { if (change) Console.InputEncoding=encoding; }
            using (var source=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("finish")))
            using (var writer=process.StandardInput)
            {
                writer.WriteLine(source.ReadToEnd());
                writer.WriteLine();
            }
            return process;
        }

        static bool RegularDirectory(string path)
        {
            var dir=new DirectoryInfo(path);
            if (dir.Parent==null || !dir.Exists) return false;
            for (; dir!=null; dir=dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint)!=0) return false;
            return true;
        }

        public static string DataFolder(string program)
        {
            string config=Path.Combine(program,"data.path");
            if (!File.Exists(config) || (File.GetAttributes(config)&FileAttributes.ReparsePoint)!=0) return null;
            string raw=File.ReadAllText(config).Trim();
            if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathRooted(raw) || Path.GetPathRoot(raw).Length<3) return null;
            string path=Path.GetFullPath(raw).TrimEnd('\\');
            if (path.Length<3 || !RegularDirectory(path) ||
                (path+"\\").StartsWith(program+"\\",StringComparison.OrdinalIgnoreCase) ||
                (program+"\\").StartsWith(path+"\\",StringComparison.OrdinalIgnoreCase)) return null;
            return path;
        }

        static void RemoveEmpty(string path)
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }

        public static void Remove(string program,string desktop,string confirmedData)
        {
            if (!RegularDirectory(program) || !File.Exists(Path.Combine(program,"Uninstall.exe")))
                throw new IOException("请在 MyCalender 安装目录中运行卸载程序。");
            string holidays=Path.Combine(program,"Holidays");
            if (Directory.Exists(holidays) && !RegularDirectory(holidays)) throw new IOException("节假日目录已变更。");
            if (confirmedData!=null)
            {
                if (!string.Equals(DataFolder(program),confirmedData,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("数据目录已变更，已取消卸载。");
                foreach (string name in new[]{"tasks.json","settings.json"})
                {
                    string file=Path.Combine(confirmedData,name);
                    if (!File.Exists(file)) continue;
                    if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0 ||
                        !File.ReadAllText(file).Contains(name=="tasks.json" ? "\"Tasks\"" : "\"NoteColor\""))
                        throw new IOException("无法确认 "+name+" 属于 MyCalender，请取消勾选删除数据后再卸载。");
                }
            }
            try { MyCalender.TunnelFiles.Remove(program); }
            catch(IOException) { /* Leave linked or locked components untouched. */ }
            catch(UnauthorizedAccessException) { }
            Shortcut.Remove(desktop,program);
            // Only the files embedded in this build's manifest belong to the installer.
            using (var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("files")))
            {
                string name;
                while ((name=reader.ReadLine())!=null)
                {
                    string file=Path.Combine(program,name);
                    if (File.Exists(file)) File.Delete(file);
                }
            }
            RemoveEmpty(holidays);
            if (confirmedData!=null)
            {
                var owned=new Regex(@"\A(?:(?:tasks|settings)\.json(?:\.bak|\.broken-[a-f0-9]{32}|\.[a-f0-9]{32}\.tmp)?|tasks\.json\.bak\.[23]|holidays-[0-9]{4}\.json(?:\.tmp)?|note-image-[a-f0-9]{64}\.bin)\z");
                foreach (var file in new DirectoryInfo(confirmedData).GetFiles())
                {
                    if (!owned.IsMatch(file.Name) || (file.Attributes & FileAttributes.ReparsePoint)!=0) continue;
                    if (file.Name.StartsWith("note-image-",StringComparison.Ordinal))
                    {
                        using (var hash=SHA256.Create())
                        using (var input=file.OpenRead())
                            if (file.Name!="note-image-"+BitConverter.ToString(hash.ComputeHash(input)).Replace("-","").ToLowerInvariant()+".bin")
                                continue;
                    }
                    file.Delete();
                }
                RemoveEmpty(confirmedData);
            }
            File.Delete(Path.Combine(program,"data.path"));
        }
    }
}
