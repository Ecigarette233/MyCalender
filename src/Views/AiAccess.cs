using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private McpPipe? aiPipe;
    private bool aiPrompt;
    private int permissionEpoch;
    private static readonly string[] AiModes=["仅查看","修改前确认","自动执行"];

    internal void StartAi()
    {
        StopTunnel();
        aiPipe?.Dispose();
        aiPipe=null;
        if(closing || !prefs.AiAccess || privateMode) return;
        aiPipe=new McpPipe((session,line)=>Dispatcher.InvokeAsync(()=>
            session.Handle(line,(name,args)=>CalendarTool(session,name,args))).Task,
            ()=>Dispatcher.InvokeAsync(()=>{
                if(!closing && prefs.AiAccess && !privateMode)
                    MessageBox.Show(this,"无法启动本机连接。请在通用设置中重新开启 AI 接入。","MyCalender");
            }));
        if(prefs.ResumeTunnel) _=ResumeTunnel();
    }

    private bool ReviewAi(McpSession session,string action,string details,string accept,bool authorize=false)
    {
        var dialog=Sheet(settingsWindow ?? this,"MyCalender · AI 请求",440,authorize ? 354 : 292);
        dialog.Topmost=true;
        dialog.Background=Paint("#F3F6F8");
        dialog.Foreground=Paint("#1B2C38");
        dialog.BorderBrush=Paint("#BFCBD3");
        dialog.Resources["ButtonInk"]=Paint("#00776F");
        dialog.Resources["ButtonHover"]=Paint("#16007670");
        dialog.Resources["ButtonDown"]=Paint("#27007670");
        var body=Frame(dialog,dialog.Title);
        var heading=Label(action,16,dialog.Foreground);
        heading.FontWeight=FontWeights.SemiBold;
        heading.Margin=new Thickness(0,2,0,12);
        DockPanel.SetDock(heading,Dock.Top);
        body.Children.Add(heading);
        var cancel=Button("拒绝",dialog.Close);
        cancel.IsCancel=true;
        var allow=Button(accept,()=>dialog.DialogResult=true);
        allow.Foreground=System.Windows.Media.Brushes.White;
        allow.Background=Paint("#00776F");
        allow.Margin=new Thickness(8,0,0,0);
        cancel.Width=allow.Width=112;
        cancel.Height=allow.Height=32;
        var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
            Margin=new Thickness(0,12,0,0),Children={cancel,allow} };
        DockPanel.SetDock(actions,Dock.Bottom);
        body.Children.Add(actions);
        var content=new TextBlock {Text=details,TextWrapping=TextWrapping.Wrap,Foreground=dialog.Foreground,LineHeight=21};
        var panel=new StackPanel { Children={content} };
        var selected=prefs.AiDefault;
        if(authorize)
        {
            string[] hints=["不能修改内容","写入前逐次核对","直接写入，可删除单次任务或重复任务的某一次"];
            for(int i=0;i<AiModes.Length;i++)
            {
                var mode=(AiPermission)i;
                var row=new RadioButton {Content=AiModes[i]+"  ·  "+hints[i],Foreground=dialog.Foreground,
                    VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(6,5,0,5),
                    Margin=new Thickness(0,5,0,0),IsChecked=mode==selected};
                row.Checked+=(_,_)=>selected=mode;
                panel.Children.Add(row);
                if(prefs.AiDefault==AiPermission.ReadOnly) break;
            }
        }
        body.Children.Add(new ScrollViewer {Content=panel,Background=System.Windows.Media.Brushes.White,
            Padding=new Thickness(12,8,12,8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.Loaded+=(_,_)=>cancel.Focus();
        var started=System.Diagnostics.Stopwatch.StartNew();
        var expiry=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(500) };
        expiry.Tick+=(_,_)=>{ if(!session.Connected || started.Elapsed.TotalSeconds>=45) dialog.Close(); };
        aiPrompt=true;
        expiry.Start();
        try
        {
            if(dialog.ShowDialog()!=true) return false;
            if(authorize) session.Permission=selected;
            return true;
        }
        finally { expiry.Stop(); aiPrompt=false; }
    }

    private static string McpConfig()=>JsonSerializer.Serialize(new {
        mcpServers=new { mycalender=new { type="stdio",command=McpPipe.Program,args=new[]{"--mcp"} } }
    },new JsonSerializerOptions { WriteIndented=true });

    private static string CodexCommand()
    {
        // PowerShell treats typographic quotation marks as quotes, too.
        var path=System.Text.RegularExpressions.Regex.Replace(McpPipe.Program,"['‘’‚‛]","$0$0");
        return "$cli = Get-Command codex -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source\r\n"+
            "if (!$cli) { $cli = "+LocalClients.FindApp+" }\r\n"+
            "if (!$cli -or !(Test-Path -LiteralPath $cli)) { throw 'Codex not found' }\r\n"+
            "& $cli mcp add mycalender -- '"+path+"' --mcp";
    }

    private static void McpOptions(Window owner)
    {
        var menu=new ContextMenu();
        MenuItem(menu,"桌面端 · 复制程序路径",()=>CopyProgram(owner));
        MenuItem(menu,"Codex · PowerShell",()=>CopyMcpConfig(owner,true));
        MenuItem(menu,"通用 MCP · JSON",()=>CopyMcpConfig(owner,false));
        menu.IsOpen=true;
    }

    private static void CopyProgram(Window owner)
    {
        try
        {
            Clipboard.SetText(McpPipe.Program);
            MessageBox.Show(owner,"已复制程序路径。在桌面端的 MCP 服务器设置中添加 STDIO 服务，名称填 mycalender，命令粘贴程序路径，参数单独填 --mcp。保存后重启客户端。","桌面端接入");
        }
        catch(System.Runtime.InteropServices.ExternalException) { MessageBox.Show(owner,"剪贴板正忙，请重试。"); }
    }

    private static void CopyMcpConfig(Window owner,bool codex)
    {
        try
        {
            Clipboard.SetText(codex ? CodexCommand() : McpConfig());
            MessageBox.Show(owner,codex ? "已复制 Codex CLI 命令。在 PowerShell 中核对后运行一次，再重新打开 Codex。" :
                "已复制本机 MCP 配置。请将 mycalender 项添加到客户端的 mcpServers 中，保留其他已有配置。","AI 接入");
        }
        catch(System.Runtime.InteropServices.ExternalException) { MessageBox.Show(owner,"剪贴板正忙，请重试。"); }
    }

    private static void WritePlugin(Stream stream)
    {
        using var zip=new ZipArchive(stream,ZipArchiveMode.Create,true);
        using(var manifest=typeof(MainWindow).Assembly.GetManifestResourceStream("plugin.json"))
        using(var file=zip.CreateEntry("plugin.json").Open()) manifest!.CopyTo(file);
        using var writer=new StreamWriter(zip.CreateEntry("mcp.json").Open(),new UTF8Encoding(false));
        writer.Write(McpConfig());
    }

    private static void ExportPlugin(Window owner)
    {
        var picker=new SaveFileDialog {FileName="mycalender-local.zip",Filter="本机 AI 插件 (*.zip)|*.zip",DefaultExt=".zip"};
        if(picker.ShowDialog(owner)!=true) return;
        try
        {
            if(!string.Equals(Path.GetExtension(picker.FileName),".zip",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择 ZIP 文件。");
            using var buffer=new MemoryStream();
            WritePlugin(buffer);
            File.WriteAllBytes(picker.FileName,buffer.ToArray());
            MessageBox.Show(owner,"已导出本机插件。文件包含程序安装路径，不含日历内容。请在支持本地 MCP 的客户端中加载。","AI 接入");
        }
        catch(Exception e) { MessageBox.Show(owner,e.Message,"插件导出失败"); }
    }
}
