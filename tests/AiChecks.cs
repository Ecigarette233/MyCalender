using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MyCalender;

public partial class MainWindow
{
    private void CheckAi()
    {
        using var buffer=new MemoryStream();
        WritePlugin(buffer);
        buffer.Position=0;
        using var zip=new ZipArchive(buffer,ZipArchiveMode.Read);
        using var manifest=JsonDocument.Parse(zip.GetEntry("plugin.json")!.Open());
        using var config=JsonDocument.Parse(zip.GetEntry("mcp.json")!.Open());
        var server=config.RootElement.GetProperty("mcpServers").GetProperty("mycalender");
        Check(zip.Entries.Count==2 && manifest.RootElement.Text("name")=="mycalender" &&
            server.Text("command")==McpPipe.Program && server.GetProperty("args")[0].GetString()=="--mcp",
            "local plugin contains only metadata and installed executable configuration");
        Check(CodexCommand().Contains("Get-AppxPackage OpenAI.Codex") &&
            CodexCommand().Contains("& $cli mcp add mycalender -- '") && CodexCommand().EndsWith("' --mcp"),
            "Codex command resolves Store install outside PATH");
        var tunnelInfo=TunnelStart("tunnel-client.exe","tunnel_test_"+new string('a',32));
        Check(!tunnelInfo.UseShellExecute && tunnelInfo.Arguments.Contains("--mcp.stdio-send-initialized-notification")
            && !tunnelInfo.EnvironmentVariables.ContainsKey("CONTROL_PLANE_API_KEY") &&
            tunnelInfo.Arguments.Contains("127.0.0.1:0"),"private tunnel uses loopback health and no embedded key");
        bool rejected=false;
        try { TunnelStart("tunnel-client.exe","tunnel_test --other"); }
        catch(ArgumentException) { rejected=true; }
        Check(rejected,"invalid tunnel ID rejected");
        rejected=false;
        try { TunnelStart("client.exe","tunnel_short"); }
        catch(ArgumentException) { rejected=true; }
        Check(rejected,"reject incomplete ID before storing it or starting a retry loop");
        CheckTunnel();
        var session=new McpSession(()=>true);
        string Handle(string method)=>session.Handle(JsonSerializer.Serialize(new { jsonrpc="2.0",id=1,method }),
            (_,_)=>throw new Exception("Unexpected execution"))!;
        Handle("initialize");
        session.Handle("""{"jsonrpc":"2.0","method":"notifications/initialized"}""",(_,_)=>new {});
        session.Permission=AiPermission.Automatic;
        Check(Handle("initialize").Contains("protocolVersion") && !session.Ready && session.Permission==null &&
            Handle("tools/call").Contains("-32600"),"reinitialization revokes automatic permission before new handshake");
        Check(Handle("unsupported").Contains("-32601"),"unknown MCP operations still fail closed");
        StartAi();
        var diagnostic=LocalClients.Probe();
        var frame=new DispatcherFrame();
        diagnostic.ContinueWith(_=>Dispatcher.InvokeAsync(()=>frame.Continue=false));
        Dispatcher.PushFrame(frame);
        Check(diagnostic.GetAwaiter().GetResult()==13,"real local test without granting calendar access");
        SaveResume(true);
        Check(Storage.Parse<Settings>(Storage.Options).ResumeTunnel,"remember automatic reconnect across restart");
        privateMode=true;
        Check(ResumeTunnel().IsCompleted && !reconnecting,"privacy blocks automatic reconnect");
        privateMode=false;
        var delayed=ResumeTunnel(1);
        Check(reconnecting && !delayed.IsCompleted,"temporary failure schedules a delayed reconnect");
        int generation=tunnelGeneration;
        PauseTunnel();
        Check(!Storage.Parse<Settings>(Storage.Options).ResumeTunnel && generation!=tunnelGeneration &&
            !reconnecting && ResumeTunnel().IsCompleted && tunnel==null,"manual stop cancels pending retries and persists across restarts");
        var probe=new McpSession(()=>true);
        object Reject(string name,JsonElement args)=>throw new Exception("No calls during negotiation");
        Check(probe.Handle("{",Reject)!.Contains("-32700") &&
            probe.Handle("""{"jsonrpc":"2.0","method":"tools/list","id":"test"}""",Reject)!.Contains("-32600") &&
            probe.Handle("""{"jsonrpc":"2.0","method":"server/discover","id":123}""",Reject)!.Contains("-32601"),
            "MCP rejects invalid frames and requires initialization");

        CheckAiSession(AiPermission.Automatic);
        CheckAiSession(AiPermission.ReadOnly);
        CheckAiSession(AiPermission.Confirm);
    }

    private void CheckTunnel()
    {
        string home=Path.Combine(Storage.Folder,"optional");
        Directory.CreateDirectory(home);
        string sample=Path.Combine(home,"invalid.exe");
        using(var f=File.Create(sample)) f.SetLength(TunnelFiles.Size);
        bool invalid=false;
        try { TunnelPackage.Import(home,sample,default); }
        catch(InvalidDataException) { invalid=true; }
        Check(invalid && !File.Exists(TunnelFiles.Client(home)) && Directory.GetFiles(home).Length==1,
            "untrusted client rejected without partial installation");
        bool cancelled=false;
        try { TunnelPackage.Import(home,sample,new System.Threading.CancellationToken(true)); }
        catch(OperationCanceledException) { cancelled=true; }
        File.Delete(sample);
        Check(cancelled && Directory.GetFileSystemEntries(home).Length==0,"cancelled import leaves no files");
        Directory.CreateDirectory(Path.GetDirectoryName(TunnelFiles.Client(home))!);
        Check(TunnelProfile.Load(home)==null,"no tunnel credentials by default");
        TunnelProfile.Save(home,"tunnel_mock","test-only-key");
        Check(TunnelProfile.Load(home) is {Id:"tunnel_mock",Key:"test-only-key",Permission:null} &&
            !File.ReadAllText(TunnelFiles.Profile(home)).Contains("test-only-key"),"encrypted tunnel profile round trip");
        var grant=TunnelProfile.Save(home,"tunnel_next","next-key",AiPermission.ReadOnly);
        var saved=TunnelProfile.Load(home)!;
        var options=new Settings {TunnelTrust=grant,AiDefault=AiPermission.ReadOnly};
        Check(saved.Approved(options) && !saved.Approved(options with {AiDefault=AiPermission.Automatic}) &&
            !saved.Approved(options with {TunnelTrust=Guid.NewGuid()}),"encrypted grant bound to exact profile and permission");
        Check(saved is {Id:"tunnel_next",Key:"next-key"} && TunnelFiles.Remove(home) &&
            TunnelProfile.Load(home)==null,"replace and forget tunnel profile");
        var start=TunnelStart("client.exe","tunnel_"+new string('b',32));
        TunnelMonitor.ApplyProxy(start,new System.Net.WebProxy());
        Check(!start.Arguments.Contains("http-proxy"),"direct connections preserved");
        TunnelMonitor.ApplyProxy(start,new System.Net.WebProxy("http://127.0.0.1:8888"));
        Check(start.Arguments.Contains("--control-plane.http-proxy env:MYCALENDER_PROXY") &&
            !start.Arguments.Contains("8888") && start.EnvironmentVariables["MYCALENDER_PROXY"]=="http://127.0.0.1:8888",
            "proxy for control plane only");
        var bypass=TunnelStart("client.exe","tunnel_"+new string('b',32));
        TunnelMonitor.ApplyProxy(bypass,new System.Net.WebProxy("http://127.0.0.1:8888",false,new[]{@"api\.openai\.com"}));
        Check(!bypass.Arguments.Contains("http-proxy"),"proxy bypass respected");
        Check(TunnelMonitor.MetricsUrl("http://127.0.0.1:54321\n").AbsolutePath=="/metrics","health file uses loopback metrics");
        bool refused=false;
        try { TunnelMonitor.MetricsUrl("http://example.org/"); }
        catch(InvalidDataException) { refused=true; }
        Check(refused,"refuse remote diagnostics");
        using var monitor=new TunnelMonitor();
        string Poll(int errors,string time) =>
            monitor.Evaluate($"commands_poll_errors_total {errors}\ncommands_poll_last_successful_timestamp_seconds {time}\n",1760000000);
        Check(Poll(0,"0").Contains("连接中"),"startup is not a successful poll");
        monitor.Observe("status_code\":401");
        Check(Poll(1,"0").Contains("密钥"),"failed authentication shown");
        Check(!monitor.CanRetry,"no automatic credential retry");
        var newProxy=TunnelMonitor.ProxyAddress(new System.Net.WebProxy("http://127.0.0.1:8888"));
        monitor.Observe("connection refused");
        Check(!monitor.NeedsRestart(newProxy,600),"proxy changes do not retry a rejected key");
        Check(Poll(1,"1.75999999e+09").Contains("已连接"),"successful poll after failure");
        monitor.Observe("i/o timeout");
        Check(monitor.CanRetry,"temporary network outage can recover");
        Check(Poll(2,"1759999990").Contains("超时"),"recent success cannot mask new network error");
        Check(monitor.NeedsRestart(newProxy) && !monitor.NeedsRestart(null),
            "recover a failed direct tunnel only when the proxy changed");
        Check(Poll(2,"1759999999").Contains("已连接") && !monitor.NeedsRestart(newProxy),
            "a recovered tunnel stays connected");
        Check(Poll(2,"1760000000").Contains("已连接") &&
            monitor.Evaluate("commands_poll_last_successful_timestamp_seconds 1760000000",1760000100).Contains("中断"),
            "reconnect and stale data");
        using var labeled=new TunnelMonitor();
        const string stamp="commands_poll_last_successful_timestamp_seconds";
        using var stalled=new TunnelMonitor();
        var direct=TunnelMonitor.ProxyAddress(new System.Net.WebProxy());
        stalled.Evaluate(stamp+" 0",1000,49);
        Check(!stalled.NeedsRestart(newProxy),"cold start allows initial long poll");
        stalled.Evaluate(stamp+" 0",1001,50);
        Check(stalled.NeedsRestart(newProxy) && !stalled.NeedsRestart(direct,169) && stalled.NeedsRestart(direct,170),
            "changed proxy recovers promptly, same route gets time to recover");
        stalled.Evaluate(stamp+" 0\ndispatcher_worker_pool_occupancy{scope=\"test\"} 1",1122,171);
        Check(!stalled.NeedsRestart(newProxy,500),"never interrupt active command");
        stalled.Evaluate(stamp+" 0\ncommands_queue_length 1",1123,172);
        Check(!stalled.NeedsRestart(newProxy,500),"never interrupt queued command");
        stalled.Evaluate(stamp+" 1124",1124,173);
        Check(!stalled.NeedsRestart(direct,500),"successful poll clears outage timer");
        Check(new[]{0,1,2,3,4,100}.Select(TunnelMonitor.RetrySeconds).SequenceEqual(new[]{0,5,15,45,120,120}),
            "restart backoff is bounded even after repeated exits");
        const string labels="{otel_scope_name=\"sample name\",otel_scope_schema_url=\"\",otel_scope_version=\"\"}";
        string State(string body)=>labeled.Evaluate(body,1798689332);
        string latest=stamp+labels+" 1.798689322e+09\r\n";
        Check(State("# TYPE "+stamp+" gauge\r\n"+latest+stamp+" 0\n").Contains("已连接"),
            "labeled scientific timestamp takes precedence over older samples");
        string errors="commands_poll_errors_total{reason=\"network\"} 1\n";
        Check(State(latest+errors).Contains("失败") &&
            State(errors+stamp+labels+"\t1798689331 1798689332000\n").Contains("已连接"),
            "labeled error and recovery with optional sample timestamp");
        Check(State("readiness 1\n"+stamp+"_other 0\n"+stamp+" NaN\n").Contains("不可用") &&
            State(stamp+" 9999999999").Contains("不可用"),"missing or invalid poll data is not a timeout");
    }

    private void CheckAiSession(AiPermission mode)
    {
        var saved=agenda;
        StartAi();
        using var bridge=Process.Start(new ProcessStartInfo(McpPipe.Program,"--mcp") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardOutputEncoding=Encoding.UTF8,RedirectStandardError=true
        })!;
        using var input=new StreamWriter(bridge.StandardInput.BaseStream,new UTF8Encoding(false)) {AutoFlush=true};
        // Some Windows hosts prefix redirected standard input with a UTF-8 BOM.
        if(mode==AiPermission.ReadOnly) input.Write('\uFEFF');
        int serial=0;
        JsonElement Request(string method,object parameters,string? click=null)
        {
            input.WriteLine(JsonSerializer.Serialize(new {jsonrpc="2.0",id=++serial,method,@params=parameters}));
            var response=bridge.StandardOutput.ReadLineAsync();
            var loop=new DispatcherFrame();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(20) };
            var timeout=Stopwatch.StartNew();
            bool clicked=false,unexpected=false;
            timer.Tick+=(_,_)=>{
                var prompt=OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.Title=="MyCalender · AI 请求" && w.IsVisible);
                if(prompt!=null)
                {
                    if(click=="确认修改" && serial==6) Snapshot(prompt,"ai-confirm");
                    if(click==null || clicked || timeout.Elapsed.TotalSeconds>8) { unexpected=true; prompt.Close(); }
                    else
                    {
                        if(click=="允许本次连接")
                        {
                            var options=Controls<RadioButton>(prompt).ToArray();
                            if(options.Length!=3 || options[1].IsChecked!=true) unexpected=true;
                            else options[(int)mode].IsChecked=true;
                            if(mode==AiPermission.Automatic) Snapshot(prompt,"ai-permission");
                        }
                        Click(prompt,click);
                        clicked=true;
                    }
                }
                if(response.IsCompleted || timeout.Elapsed.TotalSeconds>10) loop.Continue=false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(loop); }
            finally { timer.Stop(); }
            if(unexpected) throw new Exception("Unexpected permission prompt in "+mode);
            if(!response.IsCompleted || response.Result==null)
                throw new Exception("MCP failed at "+method+(bridge.HasExited ? bridge.StandardError.ReadToEnd() : " timeout"));
            if(click!=null && !clicked) throw new Exception("Missing prompt for "+method+" "+response.Result);
            using var doc=JsonDocument.Parse(response.Result);
            if(doc.RootElement.GetProperty("id").ToString()!=serial.ToString() || doc.RootElement.TryGetProperty("error",out _))
                throw new Exception("Unexpected response to "+method+": "+response.Result);
            return doc.RootElement.GetProperty("result").Clone();
        }
        string Call(string name,object args,string? click=null,bool error=false)
        {
            var result=Request("tools/call",new {name,arguments=args},click);
            var text=result.GetProperty("content")[0].Text("text")!;
            if(result.GetProperty("isError").GetBoolean()!=error) throw new Exception(name+" "+text);
            return text;
        }
        try
        {
            var init=Request("initialize",new {protocolVersion="2025-11-25",capabilities=new {},clientInfo=new {name="test",version="1"}});
            input.WriteLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            Check(init.Text("protocolVersion")=="2025-11-25" && Request("tools/list",new {}).GetProperty("tools").GetArrayLength()==13 && aiPipe!.Connections==1,
                "real stdio relay initializes and lists tools without reading calendar");
            string date=today.ToString("yyyy-MM-dd");
            var query=new {start=date,end=date};
            if(mode==AiPermission.Automatic)
            {
                using var parent=Process.GetCurrentProcess();
                Check(McpPipe.LaunchedBy(bridge,parent) && !McpPipe.LaunchedBy(bridge,bridge),"match actual relay launcher, not reported client name");
                trustedLauncher=parent;
                prefs.TunnelTrust=Guid.NewGuid();
                using(var activity=new TunnelMonitor())
                {
                    monitor=activity;
                    try
                    {
                        Check(Call("get_tasks",query)=="[]" && activity.LastCall==null,"local calls do not count as tunnel activity");
                        tunnel=parent;
                        Check(Call("get_tasks",query)=="[]" && activity.LastCall!=null,"trusted parent call updates the tunnel activity timestamp");
                    }
                    finally { tunnel=null; monitor=null; }
                }
                Request("initialize",new {protocolVersion="2025-11-25",clientInfo=new {name="test",version="1"}});
                input.WriteLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
                Check(Call("get_tasks",query)=="[]","trusted parent survives repeated initialization");
                var previousMode=prefs.AiDefault;
                prefs.AiDefault=AiPermission.Automatic;
                Call("add_task",new {date,title="可信隧道测试"});
                var trustedId=agenda.Tasks.Single().Id;
                Call("delete_task",new {id=trustedId,date});
                Check(agenda.Tasks.Count==0 && Storage.Parse<Agenda>(Storage.Items).Tasks.Count==0,
                    "trusted automatic add and delete need no prompt");
                Undo();
                Undo();
                prefs.AiDefault=AiPermission.ReadOnly;
                RevokeTunnelTrust();
                trustedLauncher=parent;
                prefs.TunnelTrust=Guid.NewGuid();
                Call("add_task",new {date,title="拒绝写入"},error:true);
                Check(agenda==saved && Call("get_tasks",query)=="[]","trusted read-only cannot write");
                prefs.AiDefault=previousMode;
                trustedLauncher=bridge;
                Call("get_tasks",query,"拒绝",true);
                trustedLauncher=parent;
                RevokeTunnelTrust();
                Check(prefs.TunnelTrust==Guid.Empty && trustedLauncher==null,"revocation clears stored and live trust");
                var task=new {date,title="自动执行测试"};
                Call("add_task",task,"拒绝",true);
                Check(agenda==saved,"first write denial does not grant access");
                Call("add_task",task,"允许本次连接");
                var autoId=agenda.Tasks.Single().Id;
                Call("update_task",new {id=autoId,date,title="自动修改"});
                Check(agenda.Tasks.Single().Title=="自动修改" && Call("get_tasks",query).Contains(autoId.ToString()),
                    "automatic approval covers add, edit and query without extra prompts");
                Call("complete_task",new {id=autoId,date});
                Call("delete_task",new {id=autoId,date});
                Check(agenda.Tasks.Count==0 && Storage.Parse<Agenda>(Storage.Items).Tasks.Count==0,
                    "automatic completion and deletion without prompts");
                Undo();
                Check(agenda.Tasks.Single().Done && Storage.Parse<Agenda>(Storage.Items).Tasks.Single().Id==autoId,
                    "undo automatic deletion restores completed task");
                StartAi();
                Check(bridge.WaitForExit(4000),"revoking automatic permission disconnects client");
                return;
            }
            if(mode==AiPermission.ReadOnly)
            {
                Call("get_tasks",query,"允许本次连接");
                permissionEpoch++;
                Check(Call("get_tasks",query,"允许本次连接")=="[]" && aiPipe!.Connections==1,
                    "permission changes invalidate approvals without disconnecting");
                var renewed=Request("initialize",new {protocolVersion="2025-06-18",capabilities=new {},clientInfo=new {name="second",version="1"}});
                input.WriteLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
                Check(renewed.Text("protocolVersion")=="2025-06-18" &&
                    Request("resources/list",new {}).GetProperty("resources").GetArrayLength()==0 &&
                    Request("resources/templates/list",new {}).GetProperty("resourceTemplates").GetArrayLength()==0 &&
                    Request("prompts/list",new {}).GetProperty("prompts").GetArrayLength()==0 &&
                    Request("tools/list",new {}).GetProperty("tools").GetArrayLength()==13 && aiPipe!.Connections==1,
                    "reused stdio bridge supports optional discovery without duplicating connections");
                Check(Call("get_tasks",new {start="2026-12-30",end="2027-01-04"},"允许本次连接")=="[]",
                    "cross-year query requests fresh approval after repeated initialize");
                Call("add_task",new {date,title="禁止写入"},error:true);
                Check(agenda==saved && Call("get_tasks",query)=="[]","reconnected read-only client cannot inherit automatic writes");
                return;
            }
            Call("get_tasks",query,"拒绝",true);
            Check(Call("get_tasks",query,"允许本次连接")=="[]" && Call("get_tasks",query)=="[]","explicit per-session read approval");
            var items=new {tasks=new object[]{new {date,title="同步测试",time="10:00",reminder=15,bold=true,color="#11AA00"},
                new {date,title="复习",repeat="Daily",until=today.AddDays(2).ToString("yyyy-MM-dd")}}};
            Call("add_tasks",items,"确认修改");
            Check(agenda.Tasks.Count==2 && agenda.Tasks[0] is { Lead:15,Ink:"#11AA00",Bold:true } &&
                Storage.Parse<Agenda>(Storage.Items).Tasks.Count==2 && OnDay(today.AddDays(1)).Count()==1,"atomic AI batch persisted with metadata");
            Undo();
            Check(agenda.Tasks.Count==0,"undo AI batch in one step");
            Redo();
            var id=agenda.Tasks[1].Id;
            Call("complete_task",new {id,date},"确认修改");
            Check(agenda.Tasks[1].Finished(today) && !agenda.Tasks[1].Finished(today.AddDays(1)),"complete only one occurrence");
            Call("delete_task",new {id,date},"确认修改");
            Check(OnDay(today).Count()==1 && OnDay(today.AddDays(1)).Count()==1,"delete only one occurrence");
            var past=today.AddDays(-1).ToString("yyyy-MM-dd");
            Call("update_task",new {id=agenda.Tasks[0].Id,date,newDate=past},"确认修改");
            Call("postpone_tasks",new {},"确认修改");
            Check(agenda.Tasks[0].Date==today && agenda.Tasks[0].Lead==15,"MCP rollover");
            var before=agenda;
            Call("add_task",new {date,title="不应写入"},"拒绝",true);
            Call("add_tasks",new {tasks=new object[]{new {date,title="A"},new {date,title="B",time="25:75"}}},error:true);
            Call("add_task",new {date,title="无效",reminder=5},error:true);
            Call("get_tasks",new {start=date,end="2199-01-01"},error:true);
            Call("postpone_tasks",new {id},error:true);
            prefs.AiDefault=AiPermission.ReadOnly;
            Call("delete_task",new {id,date},error:true);
            prefs.AiDefault=AiPermission.Confirm;
            privateMode=true;
            Call("get_tasks",query,error:true);
            privateMode=false;
            Check(agenda==before,"invalid requests, cancellation, privacy and read-only mode preserve data");
            Call("add_task",new {date,title="学习",repeat="Weekdays"},"确认修改");
            Check(agenda.Tasks.Last().Repeat==Repeat.Weekdays,"create recurring task from one request");
            Undo();
            Call("add_note",new {text="学习\n阅读"},"确认修改");
            Call("update_note",new {id=agenda.Notes.Single().Id,text="学习\n复习"},"确认修改");
            Check(Call("get_notes",new {}).Contains(agenda.Notes.Single().Id.ToString()) &&
                agenda.Notes.Single().Text=="学习\r\n复习","note tools respect session grant");
            Call("add_countdown",new {title="考试",date},"确认修改");
            Call("update_countdown",new {id=agenda.Goals.Single().Id,title="期末"},"确认修改");
            Check(Call("get_countdowns",new {}).Contains(agenda.Goals.Single().Id.ToString()) &&
                agenda.Goals.Single().Title=="期末","countdown tools respect session grant");
            prefs.AiAccess=false;
            StartAi();
            Check(bridge.WaitForExit(4000),"disable AI disconnects stdio and releases app file");
        }
        finally
        {
            aiPipe?.Dispose();
            aiPipe=null;
            prefs.AiAccess=true;
            prefs.Notes=false;
            Commit(saved,false);
            history.Clear();
            future.Clear();
        }
    }
}
