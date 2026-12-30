using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using static MyCalender.UI;

namespace MyCalender;

public partial class MainWindow
{
    private Process? tunnel;

    private void AiConnections(Window owner,TextBlock status,Button configure,Button test,Button chat)
    {
        var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
        void Refresh()
        {
            int count=aiPipe?.Connections??0;
            status.Text=aiPipe==null ? "本机接入已暂停" :
                count==0 ? "等待客户端连接" : $"已连接 {count} 个客户端";
            if(tunnel!=null) status.Text+="  ·  隧道进程运行中";
            chat.Content=tunnel==null ? "连接 ChatGPT" : "停止隧道";
            chat.IsEnabled=aiPipe!=null || tunnel!=null;
        }
        Refresh();
        timer.Tick+=(_,_)=>Refresh();
        status.Loaded+=(_,_)=>{ Refresh(); timer.Start(); };
        status.Unloaded+=(_,_)=>timer.Stop();
        configure.Click+=async (_,_)=>{
            configure.IsEnabled=false;
            try
            {
                var path=await Task.Run(LocalClients.FindCodex);
                if(!owner.IsVisible || !prefs.AiAccess) return;
                if(path==null)
                {
                    MessageBox.Show(owner,"找不到 Codex 桌面程序。请在「复制配置」中选择桌面端程序路径，或使用已安装的 Codex CLI。","配置 Codex");
                    return;
                }
                if(MessageBox.Show(owner,"将添加或替换 Codex 中名为 mycalender 的配置，其他服务不变。首次读取日历仍需授权。\n\n将运行\n"+path,
                    "配置 Codex",MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                await Task.Run(()=>LocalClients.Register(path));
                if(owner.IsVisible) MessageBox.Show(owner,"已保存配置。请重启 Codex 并新建对话，试试「用 MyCalender 查看今天的任务」。","配置 Codex");
            }
            catch(Exception ex) { if(owner.IsVisible) MessageBox.Show(owner,ex.Message,"未能配置 Codex"); }
            finally { configure.IsEnabled=true; }
        };
        test.Click+=async (_,_)=>{
            test.IsEnabled=false;
            try
            {
                var count=await LocalClients.Probe();
                if(owner.IsVisible) MessageBox.Show(owner,$"本机接口正常，已发现 {count} 个工具。测试未读取日历，也未验证远端账号。","测试本机连接");
            }
            catch(Exception) { if(owner.IsVisible) MessageBox.Show(owner,"请显示日历内容，确认已开启 AI 接入并断开闲置连接，再重试。","本机连接失败"); }
            finally { test.IsEnabled=true; }
        };
        chat.Click+=(_,_)=>{
            if(tunnel==null) ChatSetup(owner);
            else StopTunnel();
            Refresh();
        };
    }

    private void StopTunnel()
    {
        var process=tunnel;
        tunnel=null;
        if(process==null) return;
        try { if(!process.HasExited) process.Kill(); }
        catch(InvalidOperationException) { }
        catch(System.ComponentModel.Win32Exception) { MessageBox.Show("请手动关闭 tunnel-client 并确认已断开连接。","MyCalender"); }
        finally { process.Dispose(); }
    }

    // Pin the Windows x64 executable from the official v0.0.23 release before passing it a runtime key.
    private static ProcessStartInfo TunnelStart(string file,string id)
    {
        if(!Regex.IsMatch(id,@"\Atunnel_[a-zA-Z0-9_-]{1,120}\z")) throw new ArgumentException("请填写以 tunnel_ 开头的隧道 ID。");
        string command=McpPipe.Program.Replace('\\','/');
        var info=new ProcessStartInfo(file,"run --control-plane.tunnel-id "+id+
            " --health.listen-addr 127.0.0.1:0 --mcp.stdio-send-initialized-notification"+
            " --mcp.command \"\\\""+command+"\\\" --mcp\"") {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory
        };
        // Do not inherit control-plane overrides, proxy commands or other client credentials.
        info.EnvironmentVariables.Clear();
        foreach(string name in new[]{"SystemRoot","TEMP","TMP","USERPROFILE","LOCALAPPDATA","APPDATA"})
            if(Environment.GetEnvironmentVariable(name) is string value) info.EnvironmentVariables[name]=value;
        return info;
    }

    private void LaunchTunnel(string file,string id,PasswordBox key)
    {
        var info=TunnelStart(file,id);
        using var input=File.OpenRead(file);
        using var sha=SHA256.Create();
        if(BitConverter.ToString(sha.ComputeHash(input)).Replace("-","")!="C1A06B0EE0F6F5C50EEF66069D97A1936188420717F20F9461E39D5F127932A4")
            throw new IOException("文件校验未通过。请选择官方 v0.0.23 Windows x64 压缩包中的 tunnel-client.exe。");
        if(key.SecurePassword.Length==0) throw new ArgumentException("请填写隧道运行密钥。");
        info.EnvironmentVariables["CONTROL_PLANE_API_KEY"]=key.Password;
        key.Clear();
        try { tunnel=Process.Start(info) ?? throw new IOException("无法启动隧道。"); }
        finally { info.EnvironmentVariables.Remove("CONTROL_PLANE_API_KEY"); }
        tunnel.Exited+=(sender,_)=>Dispatcher.InvokeAsync(()=>{
            if(closing || tunnel!=sender) return;
            StopTunnel();
            MessageBox.Show(settingsWindow ?? this,"隧道已退出。请检查网络、隧道 ID 和密钥权限后重试。","ChatGPT");
        });
        tunnel.EnableRaisingEvents=true;
    }

    private void ChatSetup(Window owner)
    {
        var window=Sheet(owner,"ChatGPT · 普通聊天",492,422);
        window.Background=owner.Background;
        window.Foreground=owner.Foreground;
        window.BorderBrush=owner.BorderBrush;
        foreach(string resource in new[]{"ButtonInk","ButtonHover","ButtonDown","FieldInk","FieldFill","FieldBorder","TextInputFill"})
            window.Resources[resource]=owner.FindResource(resource);
        var panel=new StackPanel { Background=System.Windows.Media.Brushes.White };
        Frame(window,window.Title).Children.Add(new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Text(string text) => panel.Children.Add(new TextBlock {Text=text,Foreground=window.Foreground,
            Margin=new Thickness(12,8,12,4),TextWrapping=TextWrapping.Wrap,LineHeight=20});
        Button Link(string title,string url)=>Button(title,()=>{
            try { Process.Start(new ProcessStartInfo(url) {UseShellExecute=true}); }
            catch(Exception) { MessageBox.Show(window,url,title); }
        });
        Text("1. 仅使用你独享的隧道。需有 ChatGPT 自定义 MCP 权限。下载官方 Windows x64 客户端并解压。");
        panel.Children.Add(new WrapPanel {Children={
            Link("下载客户端","https://github.com/openai/tunnel-client/releases/download/v0.0.23/tunnel-client-v0.0.23-windows-amd64.zip"),
            Link("创建隧道","https://platform.openai.com/settings/organization/tunnels"),
            Link("运行密钥","https://platform.openai.com/settings/organization/api-keys")}});
        Text("2. 隧道 ID");
        var id=new TextBox { Margin=new Thickness(12,0,12,0),Height=29,Padding=new Thickness(5,3,5,3) };
        panel.Children.Add(id);
        Text("运行密钥仅供本次连接使用，请勿粘贴到聊天中。");
        var key=new PasswordBox { Margin=id.Margin,Height=id.Height,Padding=id.Padding,Foreground=window.Foreground,
            BorderBrush=window.BorderBrush,Background=System.Windows.Media.Brushes.White };
        panel.Children.Add(key);
        var start=Button("选择 tunnel-client.exe 并启动",()=>{
            if(aiPipe==null || !prefs.AiAccess || privateMode || closing) return;
            var picker=new OpenFileDialog {Filter="官方客户端|tunnel-client.exe",Title="选择解压后的 tunnel-client.exe"};
            if(picker.ShowDialog(window)!=true) return;
            try
            {
                LaunchTunnel(picker.FileName,id.Text.Trim(),key);
                window.Close();
                MessageBox.Show(owner,"已启动隧道进程。请在 ChatGPT 插件中添加自定义 MCP 服务，选择 Tunnel 并核对工具。只有看到 MyCalender 的授权窗口，才表示请求已到达日历。","ChatGPT");
            }
            catch(Exception ex) { MessageBox.Show(window,ex.Message,"隧道未启动"); }
        });
        start.Background=Paint("#00776F");
        start.Foreground=System.Windows.Media.Brushes.White;
        start.Margin=new Thickness(12,12,12,4);
        panel.Children.Add(start);
        Text("3. 启动后，在 ChatGPT 插件中添加自定义 MCP 服务，选择同一隧道。新对话中输入 @ 选择该插件。");
        panel.Children.Add(Link("打开 ChatGPT 插件","https://chatgpt.com/plugins"));
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape) window.Close();};
        window.Closed+=(_,_)=>key.Clear();
        window.ShowDialog();
    }
}
