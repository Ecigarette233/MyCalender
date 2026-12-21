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
            Text = "安装 MyCalender";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(560, 334);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI",10);
            BackColor = Color.FromArgb(27,38,46);
            ForeColor = Color.White;
            Controls.Add(new Label {Text="MyCalender", Font=new Font(Font.FontFamily,18,FontStyle.Bold),
                Location=new Point(24,18), AutoSize=true});
            program = PathInput("程序目录（空文件夹，不存在时自动创建）",74,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","MyCalender"));
            data = PathInput("数据目录（可选择已有的 MyCalender 数据）",158,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"MyCalender"));
            shortcut = new CheckBox {Text="创建桌面快捷方式", Location=new Point(28,272),AutoSize=true, Checked=true};
            Controls.Add(shortcut);
            launch = new CheckBox {Text="安装后启动", Location=new Point(214,272),AutoSize=true, Checked=true};
            Controls.Add(launch);
            install = new Button {Text="安装",Location=new Point(410,260),Size=new Size(120,42),
                FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(22,105,86)};
            install.Click += StartInstall;
            Controls.Add(install);
            FormClosing += (s,e) => e.Cancel = installing;
        }

        TextBox PathInput(string label, int y, string initial)
        {
            Controls.Add(new Label {Text=label,Location=new Point(25,y),AutoSize=true});
            var box = new TextBox {Text=initial,Location=new Point(28,y+29),Width=414};
            var browse = new Button {Text="选择…",FlatStyle=FlatStyle.Flat,Location=new Point(453,y+26),Size=new Size(77,32)};
            browse.Click += delegate
            {
                using (var picker = new FolderBrowserDialog {Description=label,SelectedPath=box.Text,ShowNewFolderButton=false})
                    if (picker.ShowDialog(this)==DialogResult.OK)
                    {
                        try { box.Text=SelectFolder(picker.SelectedPath,box==data); }
                        catch(Exception error) { MessageBox.Show(this,error.Message,"请选择可访问的目录"); }
                    }
            };
            Controls.Add(box);
            Controls.Add(browse);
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
