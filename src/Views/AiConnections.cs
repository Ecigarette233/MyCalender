using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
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
    private Process? trustedLauncher;
    private void RevokeTunnelTrust()
    {
        permissionEpoch++;
        trustedLauncher=null;
        prefs.TunnelTrust=Guid.Empty;
        dirty=true;
    }
    private TunnelMonitor? monitor;
    private int tunnelGeneration;
    private bool reconnecting;
    private string? tunnelNotice;

    private void AiConnections(Window owner,TextBlock status,TextBlock activity,Button configure,Button test,Button chat)
    {
        var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(3)};
        void Refresh()
        {
            int count=aiPipe?.Connections??0;
            string message=aiPipe==null ? "本机接入已暂停" :
                count==0 ? "本机就绪" : $"本机连接 {count}";
            if(monitor!=null) message+="  ·  "+monitor.State;
            else if(tunnelNotice!=null) message+="  ·  "+tunnelNotice;
            if(status.Text!=message) status.Text=message;
            activity.Text=monitor==null ? "隧道未运行" : monitor.LastCall is DateTime time
                ? $"上次收到请求  {time:MM-dd HH:mm:ss}" : "本次连接尚未收到工具调用";
            timer.Interval=TimeSpan.FromSeconds(tunnel==null || monitor?.State.Contains("连接中")==true ? 1 : 5);
            chat.Content=tunnel==null && !reconnecting ? "连接 ChatGPT" : "停止隧道";
            chat.IsEnabled=aiPipe!=null || tunnel!=null;
        }
        Refresh();
        timer.Tick+=async (_,_)=>{
            if(monitor!=null) await monitor.Refresh();
            Refresh();
        };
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
            if(tunnel==null && !reconnecting) ChatSetup(owner);
            else PauseTunnel();
            Refresh();
        };
    }

    private void PauseTunnel()
    {
        StopTunnel();
        SaveResume(false);
    }

    private void SaveResume(bool enabled)
    {
        prefs.ResumeTunnel=enabled;
        dirty=true;
        SaveSettings();
    }

    private async Task ResumeTunnel(int attempt=0)
    {
        if(closing || privateMode || !prefs.AiAccess || !prefs.ResumeTunnel || aiPipe==null || tunnel!=null || reconnecting) return;
        int generation=tunnelGeneration;
        reconnecting=true;
        tunnelNotice=attempt==0 ? "正在恢复隧道" : "等待重连";
        try
        {
            if(attempt>0) await Task.Delay(TimeSpan.FromSeconds(TunnelMonitor.RetrySeconds(attempt)));
            if(generation!=tunnelGeneration) return;
            string root=AppContext.BaseDirectory;
            var saved=await Task.Run(()=>TunnelProfile.Load(root));
            if(generation!=tunnelGeneration || closing) return;
            if(saved==null) { tunnelNotice="请重新连接"; return; }
            await LaunchTunnel(null,TunnelFiles.Client(root),saved.Id,saved.Key,attempt);
            if(generation==tunnelGeneration && saved.Approved(prefs)) trustedLauncher=tunnel;
        }
        catch(Exception) { if(generation==tunnelGeneration) tunnelNotice="恢复失败，请检查配置"; }
        finally { if(generation==tunnelGeneration) reconnecting=false; }
    }

    private void StopTunnel()
    {
        tunnelGeneration++;
        trustedLauncher=null;
        reconnecting=false;
        tunnelNotice=null;
        var process=tunnel;
        tunnel=null;
        monitor?.Dispose();
        monitor=null;
        if(process==null) return;
        try { if(!process.HasExited) process.Kill(); }
        catch(InvalidOperationException) { }
        catch(System.ComponentModel.Win32Exception) { MessageBox.Show("请手动关闭 tunnel-client 并确认已断开连接。","MyCalender"); }
        finally { process.Dispose(); }
    }

    // Pin the Windows x64 executable from the official v0.0.23 release before passing it a runtime key.
    private static ProcessStartInfo TunnelStart(string file,string id)
    {
        if(!Regex.IsMatch(id,@"\Atunnel_(?:[a-z0-9]{4}_)?[a-z0-9]{32}\z")) throw new ArgumentException("隧道 ID 格式不完整，请从管理页复制完整 ID。");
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

    private async Task LaunchTunnel(Window? dialog,string file,string id,string key,int attempt=0)
    {
        var info=TunnelStart(file,id);
        if(key.Length==0) throw new ArgumentException("请填写隧道运行密钥。");
        int generation=tunnelGeneration;
        var session=aiPipe;
        var diagnostics=new TunnelMonitor();
        try
        {
            await Task.Run(()=>diagnostics.Configure(info));
            if(dialog?.IsVisible==false || closing || generation!=tunnelGeneration || session==null || session!=aiPipe || tunnel!=null) return;
            StartClient(file,info,key,diagnostics,attempt);
            monitor=diagnostics;
            tunnelNotice=null;
            _=WatchTunnelRoute(diagnostics);
        }
        finally { if(monitor!=diagnostics) diagnostics.Dispose(); }
    }

    // The client captures the proxy at launch. Windows may start it before the user's proxy.
    private async Task WatchTunnelRoute(TunnelMonitor current)
    {
        while(current==monitor)
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            if(current!=monitor || !prefs.ResumeTunnel) return;
            await current.Refresh();
            if(current!=monitor || !current.MayRestart || aiPrompt) continue;
            bool restart;
            try
            {
                var address=await Task.Run(()=>TunnelMonitor.ProxyAddress(System.Net.WebRequest.GetSystemWebProxy()));
                restart=current.NeedsRestart(address);
            }
            catch(Exception)
            {
                // Leave the current client running if the new system proxy cannot be resolved.
                continue;
            }
            if(!restart || current!=monitor || !current.MayRestart || aiPrompt ||
                !prefs.ResumeTunnel || privateMode || closing || !prefs.AiAccess) continue;
            StopTunnel();
            await ResumeTunnel();
        }
    }

    private void StartClient(string file,ProcessStartInfo info,string key,TunnelMonitor diagnostics,int attempt)
    {
        using var input=File.OpenRead(file);
        if(!TunnelFiles.Valid(input))
            throw new IOException("文件校验未通过。请选择官方 v0.0.23 Windows x64 压缩包中的 tunnel-client.exe。");
        info.EnvironmentVariables["CONTROL_PLANE_API_KEY"]=key;
        var uptime=Stopwatch.StartNew();
        try { tunnel=Process.Start(info) ?? throw new IOException("无法启动隧道。"); }
        finally { info.EnvironmentVariables.Remove("CONTROL_PLANE_API_KEY"); }
        tunnel.OutputDataReceived+=(_,e)=>diagnostics.Observe(e.Data);
        tunnel.ErrorDataReceived+=(_,e)=>diagnostics.Observe(e.Data);
        tunnel.BeginOutputReadLine();
        tunnel.BeginErrorReadLine();
        tunnel.Exited+=(sender,eventArgs)=>Dispatcher.InvokeAsync(()=>{
            if(closing || tunnel!=sender) return;
            StopTunnel();
            int next=uptime.Elapsed.TotalMinutes>=5 ? 1 : Math.Min(4,attempt+1);
            if(prefs.ResumeTunnel && diagnostics.CanRetry) _=ResumeTunnel(next);
            else tunnelNotice="已退出 · "+diagnostics.ExitReason;
        });
        tunnel.EnableRaisingEvents=true;
    }

    private void ChatSetup(Window owner)
    {
        var window=Sheet(owner,"ChatGPT 连接",496,456);
        window.Background=owner.Background;
        window.Foreground=owner.Foreground;
        window.BorderBrush=owner.BorderBrush;
        foreach(string resource in new[]{"ButtonInk","ButtonHover","ButtonDown","FieldInk","FieldFill","FieldBorder","TextInputFill","ScrollThumb"})
            window.Resources[resource]=owner.FindResource(resource);
        window.Resources[SystemParameters.VerticalScrollBarWidthKey]=8.0;
        var panel=new StackPanel {Margin=new Thickness(18,14,18,12)};
        var scroll=new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Frame(window,window.Title).Children.Add(new Border {Child=scroll,Background=System.Windows.Media.Brushes.White});
        var muted=Paint("#54646B");
        var accent=Paint("#00776F");
        TextBlock Text(string text,bool title=false) => new() {
            Text=text,Foreground=title ? window.Foreground : muted,FontSize=title ? 14 : 13,
            FontWeight=title ? FontWeights.SemiBold : FontWeights.Normal,
            Margin=new Thickness(0,5,0,5),TextWrapping=TextWrapping.Wrap,LineHeight=20};
        Button Primary(string text)=>new() {Content=text,Background=accent,Foreground=System.Windows.Media.Brushes.White};
        Button Link(string title,string url)=>Button(title,()=>{
            try { Process.Start(new ProcessStartInfo(url) {UseShellExecute=true}); }
            catch(Exception) { MessageBox.Show(window,url,title); }
        });
        var root=AppContext.BaseDirectory;
        var state=Text("连接组件",true);
        var help=new Button {Content="接入教程",Foreground=accent};
        DockPanel.SetDock(help,Dock.Right);
        panel.Children.Add(new DockPanel {Children={help,state}});
        var detail=Text("");
        panel.Children.Add(detail);
        var download=Primary("下载组件");
        var import=new Button {Content="从本地导入"};
        var remove=new Button {Content="移除组件"};
        var cancel=new Button {Content="取消下载"};
        panel.Children.Add(new WrapPanel {Children={download,import,remove,cancel}});
        var form=new StackPanel {Margin=new Thickness(0,10,0,0)};
        panel.Children.Add(form);
        var id=new TextBox {Height=30,Padding=new Thickness(6,3,6,3)};
        var key=new PasswordBox { Margin=id.Margin,Height=id.Height,Padding=id.Padding,Foreground=window.Foreground,
            BorderBrush=window.BorderBrush,Background=System.Windows.Media.Brushes.White };
        var start=Primary("连接 ChatGPT");
        form.Children.Add(Text("隧道 ID"));
        form.Children.Add(id);
        form.Children.Add(Text("运行密钥"));
        form.Children.Add(key);
        var remember=new CheckBox {Content="记住 ID 和密钥，启动时自动连接",Foreground=window.Foreground,
            Background=accent,Margin=new Thickness(0,12,0,2)};
        var forget=new Button {Content="忘记配置",Foreground=accent,Visibility=Visibility.Collapsed};
        DockPanel.SetDock(forget,Dock.Right);
        form.Children.Add(new DockPanel {Children={forget,remember}});
        var trust=new CheckBox {Content="信任此私人隧道，免重复授权（"+AiModes[(int)prefs.AiDefault]+"）",
            Foreground=window.Foreground,Background=accent,Margin=new Thickness(0,5,0,3),IsEnabled=false};
        form.Children.Add(trust);
        bool priorApproval=false;
        remember.Checked+=(_,_)=>trust.IsEnabled=true;
        remember.Unchecked+=(_,_)=>{trust.IsChecked=false;trust.IsEnabled=false;};
        id.TextChanged+=(_,_)=>trust.IsChecked=priorApproval=false;
        key.PasswordChanged+=(_,_)=>trust.IsChecked=priorApproval=false;
        var hint=Text("用当前 Windows 账户加密。手动停止后不会自动连接。");
        form.Children.Add(hint);
        try
        {
            if(TunnelProfile.Load(root) is { } saved)
            {
                id.Text=saved.Id;
                key.Password=saved.Key;
                remember.IsChecked=true;
                trust.IsChecked=priorApproval=saved.Approved(prefs);
                forget.Visibility=Visibility.Visible;
                bool filled=true;
                key.PasswordChanged+=(_,_)=>filled=false;
                id.TextChanged+=(_,_)=>{if(filled) key.Clear();};
            }
        }
        catch(Exception)
        {
            hint.Text="无法读取本机配置。请忘记配置后重新输入。";
            forget.Visibility=Visibility.Visible;
        }
        forget.Click+=(_,_)=>{
            try
            {
                File.Delete(TunnelFiles.Profile(root));
                RevokeTunnelTrust();
                SaveResume(false);
                forget.Visibility=Visibility.Collapsed;
                key.Clear();
                id.Clear();
                remember.IsChecked=false;
                hint.Text="已清除本机连接配置。";
            }
            catch(Exception ex) { MessageBox.Show(window,ex.Message,"清除失败"); }
        };
        remember.Unchecked+=(_,_)=>{
            if(forget.Visibility==Visibility.Visible) hint.Text="下次连接时清除已保存的配置，或点击「忘记配置」立即清除。";
        };
        form.Children.Add(new WrapPanel {Margin=new Thickness(0,6,0,0),Children={start,
            Link("创建隧道","https://platform.openai.com/settings/organization/tunnels"),
            Link("获取密钥","https://platform.openai.com/settings/organization/api-keys")}});

        var guide=new StackPanel {Visibility=Visibility.Collapsed};
        panel.Children.Add(guide);
        void Step(string heading,string description,Button link)
        {
            guide.Children.Add(Text(heading,true));
            guide.Children.Add(Text(description));
            link.HorizontalAlignment=HorizontalAlignment.Left;
            link.Foreground=accent;
            guide.Children.Add(link);
        }
        Step("1   确认权限","在 ChatGPT 插件页点「添加 → 添加自定义 MCP 服务器」，确认可以选择「隧道」。没有此选项，请先检查工作区权限。",
            Link("打开 ChatGPT 插件","https://chatgpt.com/plugins"));
        Step("2   准备组件","点击上方「下载组件」。如果下载失败，可手动下载官方压缩包，解压后导入 tunnel-client.exe。使用 Codex 可跳过整个教程。",
            Link("手动下载官方压缩包",TunnelPackage.Source));
        Step("3   创建私人隧道","将隧道关联到自己的 ChatGPT 工作区，复制以 tunnel_ 开头的 ID。已有私人隧道可复用。请勿共享隧道或密钥。",
            Link("管理隧道","https://platform.openai.com/settings/organization/tunnels"));
        Step("4   连接日历","在同一组织创建受限密钥，使用 Tunnels 的 Read 和 Use 权限。返回连接页，填入 ID 和密钥并点击连接。等设置显示「隧道已连接」。",
            Link("管理密钥","https://platform.openai.com/settings/organization/api-keys"));
        Step("5   验证普通聊天","回到 ChatGPT 添加自定义 MCP 服务器，名称填 MyCalender，选择同一私人隧道。仅在独享时选择无身份验证。安装后在新对话中输入 @ 选择插件，询问「今天有什么任务？」。在日历中先选「仅查看」。",
            Link("查看官方接入说明","https://developers.openai.com/plugins/deploy/connect-chatgpt"));
        var intro=Text("仅用于 ChatGPT 普通聊天。日历和 Codex 无需此组件。\n下载前请确认账号支持自定义 MCP 服务器和私人隧道。");
        intro.Margin=new Thickness(0,16,0,0);
        panel.Children.Add(intro);
        bool installed=false;
        CancellationTokenSource? transfer=null;
        void Layout()
        {
            bool show=guide.Visibility==Visibility.Visible;
            help.Content=show ? "返回连接" : "接入教程";
            form.Visibility=installed && !show ? Visibility.Visible : Visibility.Collapsed;
            intro.Visibility=!installed && !show ? Visibility.Visible : Visibility.Collapsed;
            var area=WorkArea(window.IsVisible ? window : owner);
            window.Height=Math.Min(area.Height,show ? 540 : installed ? 506 : 258);
            if(window.IsVisible && window.Top+window.Height>area.Bottom) window.Top=area.Bottom-window.Height;
            scroll.ScrollToTop();
        }
        void Display()
        {
            bool busy=transfer!=null;
            state.Text=busy ? "正在安装组件" : installed ? "连接组件已安装" : "连接组件未安装";
            detail.Text=installed ? "OpenAI tunnel-client   ·   v0.0.23   ·   25.7 MiB" :
                "从 OpenAI 官方仓库下载约 9.44 MiB，安装后占用 25.7 MiB。";
            download.Visibility=import.Visibility=installed || busy ? Visibility.Collapsed : Visibility.Visible;
            cancel.Visibility=busy ? Visibility.Visible : Visibility.Collapsed;
            remove.Visibility=installed && !busy ? Visibility.Visible : Visibility.Collapsed;
            Layout();
        }
        help.Click+=(_,_)=>{
            guide.Visibility=guide.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Layout();
        };
        void Detect()
        {
            try { installed=File.Exists(TunnelFiles.Client(root)); Display(); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                Display();
                download.IsEnabled=import.IsEnabled=false;
                detail.Text=ex.Message;
            }
        }
        Detect();
        async Task Install(string? source)
        {
            if(transfer!=null) return;
            using var job=transfer=new CancellationTokenSource();
            var progress=new Progress<int>(value=>{
                if(transfer==job) detail.Text=value==100 ? "正在校验组件…" : $"正在下载   {value}%";
            });
            Display();
            detail.Text=source==null ? "正在连接 GitHub…" : "正在校验组件…";
            cancel.Content=source==null ? "取消下载" : "取消导入";
            string? error=null;
            try
            {
                if(source==null) await Task.Run(()=>TunnelPackage.Download(root,progress,job.Token));
                else await Task.Run(()=>TunnelPackage.Import(root,source,job.Token));
                guide.Visibility=Visibility.Collapsed;
            }
            catch(Exception ex)
            {
                if(!job.IsCancellationRequested) error=ex switch {
                    UnauthorizedAccessException=>"无法写入安装目录，请确认该文件夹可写。",
                    InvalidDataException=>ex.Message,
                    IOException=>ex.Message,
                    _=>"下载失败，请检查网络后重试，或在教程中选择手动下载。"
                };
            }
            finally
            {
                transfer=null;
                if(window.IsVisible)
                {
                    Detect();
                    if(error!=null) detail.Text=error;
                }
            }
        }
        download.Click+=async (_,_)=>await Install(null);
        import.Click+=async (_,_)=>{
            var picker=new OpenFileDialog {Filter="官方客户端|tunnel-client.exe",Title="导入官方 v0.0.23 Windows x64 客户端"};
            if(picker.ShowDialog(window)==true) await Install(picker.FileName);
        };
        cancel.Click+=(_,_)=>transfer?.Cancel();
        remove.Click+=async (_,_)=>{
            if(MessageBox.Show(window,"移除本机 ChatGPT 连接组件？日历数据和 Codex 不受影响。","移除组件",
                MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
            panel.IsEnabled=false;
            try
            {
                if(!await Task.Run(()=>TunnelFiles.Remove(root))) throw new IOException("文件已变更，未删除。请检查安装目录下的 Plugins\\ChatGPT。");
                RevokeTunnelTrust();
                SaveResume(false);
                key.Clear();
                id.Clear();
                forget.Visibility=Visibility.Collapsed;
                remember.IsChecked=false;
                Detect();
            }
            catch(Exception ex) { if(window.IsVisible) MessageBox.Show(window,ex.Message,"未能移除组件"); }
            finally { panel.IsEnabled=true; }
        };
        start.Click+=async (_,_)=>{
            if(aiPipe==null || !prefs.AiAccess || privateMode || closing) return;
            try
            {
                panel.IsEnabled=false;
                string secret=key.Password;
                bool approve=remember.IsChecked==true && trust.IsChecked==true;
                if(approve && !priorApproval &&
                    MessageBox.Show(window,"能使用此隧道的人都将获得「"+AiModes[(int)prefs.AiDefault]+"」权限，可能读取隐藏条目。自动执行允许直接修改、删除任务。仅在你独享的隧道上启用。继续吗？",
                        "信任私人隧道",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                await LaunchTunnel(window,TunnelFiles.Client(root),id.Text.Trim(),secret);
                if(!window.IsVisible || tunnel==null) return;
                key.Clear();
                bool resume=false;
                prefs.TunnelTrust=Guid.Empty;
                try
                {
                    if(remember.IsChecked==true)
                    {
                        prefs.TunnelTrust=TunnelProfile.Save(root,id.Text.Trim(),secret,approve ? prefs.AiDefault : null);
                        if(approve) trustedLauncher=tunnel;
                        resume=true;
                    }
                    else if(forget.Visibility==Visibility.Visible) File.Delete(TunnelFiles.Profile(root));
                }
                catch(Exception) { MessageBox.Show(window,"隧道已启动，但本机配置未能更新。请检查安装目录权限。","ChatGPT"); }
                SaveResume(resume);
                window.Close();
            }
            catch(Exception ex) { if(window.IsVisible) MessageBox.Show(window,ex.Message,"隧道未启动"); }
            finally { panel.IsEnabled=true; }
        };
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape) window.Close();};
        window.Closed+=(_,_)=>{transfer?.Cancel();key.Clear();};
        window.ShowDialog();
    }
}
