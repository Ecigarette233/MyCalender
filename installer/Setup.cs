using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MyCalenderSetup
{
    public sealed class Setup : Form
    {
        readonly TextBox program;
        readonly TextBox data;
        readonly Button install;
        readonly CheckBox launch;
        readonly CheckBox shortcut;
        bool installing;

        [STAThread]
        static void Main()
        {
            object release = Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release", 0);
            if (Convert.ToInt32(release) < 528040)
            {
                MessageBox.Show("请先安装 Microsoft .NET Framework 4.8 或更高版本。", "MyCalender");
                return;
            }
            Application.EnableVisualStyles();
            Application.Run(new Setup());
        }

        public Setup()
        {
            Dialog.Header(this,"安装 MyCalender","程序与数据分开存放，安装时自动创建所需文件夹。",382);
            program = PathInput("程序目录","请选择空文件夹",95,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","MyCalender"));
            data = PathInput("数据目录","可沿用原有日历和便签",178,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"MyCalender"));
            shortcut = new CheckBox {Text="创建桌面快捷方式", Location=new Point(28,260),AutoSize=true, Checked=true};
            Controls.Add(shortcut);
            launch = new CheckBox {Text="安装后启动", Location=new Point(198,260),AutoSize=true, Checked=true};
            Controls.Add(launch);
            var version=typeof(Setup).Assembly.GetName().Version;
            Dialog.Caption(this,"v"+version.ToString(version.Build==0 ? 2 : 3)+"    ·    Windows x64",25,331,true);
            CancelButton=Dialog.Action(this,"取消",310,322,90,Color.White);
            CancelButton.DialogResult=DialogResult.Cancel;
            install=Dialog.Action(this,"安装",412,322,108,Dialog.Teal);
            AcceptButton=install;
            install.Click += StartInstall;
            FormClosing += (s,e) => e.Cancel = installing;
            ResumeLayout(true);
        }

        TextBox PathInput(string label,string hint,int y,string initial)
        {
            Dialog.Caption(this,label,25,y,false);
            Dialog.Caption(this,hint,99,y+2,true);
            var box=Dialog.PathBox(this,initial,y+27,398);
            var browse=Dialog.Action(this,"选择…",436,y+27,84,Color.White);
            browse.Click += delegate
            {
                using (var picker = new FolderBrowserDialog {Description=label,SelectedPath=box.Text,ShowNewFolderButton=false})
                    if (picker.ShowDialog(this)==DialogResult.OK)
                    {
                        try { box.Text=SelectFolder(picker.SelectedPath,box==data); }
                        catch(Exception error) { MessageBox.Show(this,error.Message,"请选择可访问的目录"); }
                    }
            };
            return box;
        }

        public static string SelectFolder(string path,bool existingData)
        {
            if (existingData && IsCalendar(path)) return path;
            var dir=new DirectoryInfo(path);
            return dir.Parent==null || (!dir.Name.Equals("MyCalender",StringComparison.OrdinalIgnoreCase)
                && Directory.EnumerateFileSystemEntries(path).Any()) ? Path.Combine(path,"MyCalender") : path;
        }

        static bool IsCalendar(string path)
        {
            return File.Exists(Path.Combine(path,"tasks.json")) || File.Exists(Path.Combine(path,"settings.json"));
        }

        async void StartInstall(object sender, EventArgs e)
        {
            string target=program.Text.Trim(), folder=data.Text.Trim();
            installing=true;
            Enabled=false;
            install.Text="安装中…";
            try
            {
                await Task.Run(()=>Install(target,folder));
            }
            catch (Exception error)
            {
                MessageBox.Show(this,error.Message,"安装未完成");
                return;
            }
            finally
            {
                install.Text="安装";
                Enabled=true;
                installing=false;
            }
            string result="安装已完成。\n\n程序目录\n"+target+"\n\n数据目录\n"+folder;
            if (shortcut.Checked)
            {
                try { Shortcut.Create(Shortcut.Desktop,target); result+="\n\n已创建桌面快捷方式。"; }
                catch(Exception error) { result+="\n\n未创建快捷方式。"+error.Message; }
            }
            MessageBox.Show(this,result,"MyCalender 安装完成",MessageBoxButtons.OK,MessageBoxIcon.Information);
            if (launch.Checked)
            {
                try { Process.Start(Path.Combine(target,"MyCalender.exe")); }
                catch(Exception error) {MessageBox.Show(this,error.Message,"已安装，请手动启动");}
            }
            Close();
        }

        static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || Path.GetPathRoot(path).Length<3 ||
                new DirectoryInfo(path).Parent==null)
                throw new IOException("请指定盘符下的文件夹。");
            return Path.GetFullPath(path).TrimEnd('\\','/')+"\\";
        }

        public static void Install(string program, string data)
        {
            string target=Normalize(program), folder=Normalize(data);
            if (target.StartsWith(folder,StringComparison.OrdinalIgnoreCase) ||
                folder.StartsWith(target,StringComparison.OrdinalIgnoreCase))
                throw new IOException("程序和数据请选择两个互相独立的文件夹。");
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                throw new IOException("程序目录已有文件，请选择新的空目录。");
            bool newData=!Directory.Exists(folder), newProgram=!Directory.Exists(target);
            if (!newData && Directory.EnumerateFileSystemEntries(folder).Any() && !IsCalendar(folder))
                throw new IOException("数据目录请选择空文件夹或已有的 MyCalender 数据目录。");
            var files=new System.Collections.Generic.List<string>();
            try
            {
                Directory.CreateDirectory(folder);
                using (File.Create(Path.Combine(folder,Guid.NewGuid().ToString("N")),4096,FileOptions.DeleteOnClose)) {}
                Directory.CreateDirectory(target);
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("package"))
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                {
                    foreach(var entry in zip.Entries)
                    {
                        if(entry.Name.Length==0) continue;
                        string file=Path.GetFullPath(Path.Combine(target,entry.FullName));
                        if(!file.StartsWith(target,StringComparison.OrdinalIgnoreCase)) throw new IOException("安装文件路径无效。");
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))
                        {
                            files.Add(file);
                            using(var input=entry.Open()) input.CopyTo(output);
                        }
                    }
                }
                using(var config=new StreamWriter(new FileStream(Path.Combine(target,"data.path"),FileMode.CreateNew)))
                {
                    files.Add(Path.Combine(target,"data.path"));
                    config.Write(folder.TrimEnd('\\'));
                }
            }
            catch
            {
                foreach(string file in files) File.Delete(file);
                if(files.Count>0) RemoveEmpty(Path.Combine(target,"Holidays"));
                if(newProgram) RemoveEmpty(target);
                if(newData) RemoveEmpty(folder);
                throw;
            }
        }

        static void RemoveEmpty(string path)
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }
    }
}
