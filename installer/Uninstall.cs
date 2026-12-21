using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace MyCalenderSetup
{
    public static class Uninstall
    {
        const string Title="卸载 MyCalender";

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
                using (var form=new Form { Text=Title,ClientSize=new Size(520,248),Font=new Font("Microsoft YaHei UI",10),
                    BackColor=Color.FromArgb(27,38,46),ForeColor=Color.White,FormBorderStyle=FormBorderStyle.FixedDialog,
                    StartPosition=FormStartPosition.CenterScreen,MaximizeBox=false,MinimizeBox=false })
                {
                    var erase=new CheckBox { Text="同步删除本地数据",Location=new Point(24,66),AutoSize=true,Enabled=data!=null };
                    var cancel=new Button { Text="取消",DialogResult=DialogResult.Cancel,Location=new Point(278,188),
                        Size=new Size(96,36),FlatStyle=FlatStyle.Flat };
                    form.Controls.AddRange(new Control[] {
                        new Label { Text="将移除程序和桌面快捷方式，默认保留日历和便签。",AutoSize=true,Location=new Point(22,22) },
                        erase,
                        new TextBox { Text=data ?? "找不到独立数据目录，仅移除程序。",ReadOnly=true,Multiline=true,
                            BackColor=form.BackColor,ForeColor=Color.LightGray,BorderStyle=BorderStyle.None,
                            Location=new Point(26,100),Size=new Size(465,68),ScrollBars=ScrollBars.Vertical },
                        cancel,
                        new Button { Text="卸载",DialogResult=DialogResult.OK,Location=new Point(394,188),
                            Size=new Size(96,36),FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(156,66,65) }
                    });
                    form.CancelButton=cancel;
                    form.ActiveControl=cancel;
                    if (form.ShowDialog()!=DialogResult.OK) return;
                    if (erase.Checked && MessageBox.Show("将永久删除此目录中的日历、便签、设置、自动备份和节假日缓存。\n\n"+
                        data+"\n\n此操作无法撤销。确认删除并卸载？",Title,MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;

                    bool first;
                    using (var mutex=new Mutex(true,@"Local\MyCalender.Desktop",out first))
                    {
                        if (!first) throw new IOException("请先从系统托盘退出 MyCalender，再重新卸载。");
                        Remove(program,Shortcut.Desktop,erase.Checked ? data : null);
                    }
                    string result=erase.Checked ? "卸载已完成，已删除本地数据。" : "卸载已完成，未删除本地数据。";
                    // The running image can be moved to the Recycle Bin, but cannot be unlinked in place.
                    try
                    {
                        Environment.CurrentDirectory=Path.GetDirectoryName(program);
                        FileSystem.DeleteFile(Application.ExecutablePath,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin);
                        RemoveEmpty(program);
                    }
                    catch (Exception) { result+="\n请关闭此窗口后检查安装目录，手动移除剩余的卸载程序。"; }
                    MessageBox.Show(result,Title);
                }
            }
            catch (Exception error) { MessageBox.Show(error.Message,"卸载未完成"); }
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
                var owned=new Regex(@"\A(?:(?:tasks|settings)\.json(?:\.bak|\.broken-[a-f0-9]{32}|\.[a-f0-9]{32}\.tmp)?|holidays-[0-9]{4}\.json(?:\.tmp)?)\z");
                foreach (var file in new DirectoryInfo(confirmedData).GetFiles())
                    if (owned.IsMatch(file.Name) && (file.Attributes & FileAttributes.ReparsePoint)==0) file.Delete();
                RemoveEmpty(confirmedData);
            }
            File.Delete(Path.Combine(program,"data.path"));
        }
    }
}
