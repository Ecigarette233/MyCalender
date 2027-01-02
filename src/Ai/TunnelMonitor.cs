using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MyCalender;

// The client's /readyz can be 200 while every control-plane poll is failing.
internal sealed class TunnelMonitor : IDisposable
{
    private readonly string urlFile=Path.Combine(Path.GetTempPath(),"mycalender-"+Guid.NewGuid().ToString("N")+".url");
    private readonly Stopwatch age=Stopwatch.StartNew();
    private readonly HttpClient http=new(new HttpClientHandler { UseProxy=false,AllowAutoRedirect=false,UseCookies=false }) {
        Timeout=TimeSpan.FromSeconds(2),MaxResponseContentBufferSize=1024*1024
    };
    private Uri? endpoint;
    private bool disposed;
    private Task? refreshing;
    private double previousSuccess,previousErrors;
    private string? proxyAddress;
    private bool routeFailed;
    private double? failedSince;
    private bool handlingCommand;
    internal DateTime? LastCall { get; set; }
    private string route="直连";
    private volatile string? reason;
    internal string State { get; private set; }="隧道连接中";
    internal string ExitReason => reason ?? "请检查网络、隧道 ID 和密钥权限";
    internal bool CanRetry => reason==null || reason==route+"连接失败" || reason==route+"连接超时";
    internal static int RetrySeconds(int attempt) => attempt switch { <=0=>0,1=>5,2=>15,3=>45,_=>120 };

    internal static string? ProxyAddress(IWebProxy proxy)
    {
        var target=new Uri("https://api.openai.com/v1/tunnels");
        var uri=proxy.GetProxy(target);
        if(uri==null || uri==target || proxy.IsBypassed(target)) return null;
        if(uri.Scheme is not ("http" or "https") || uri.UserInfo.Length!=0)
            throw new InvalidOperationException("不支持此代理。请使用无需内嵌凭据的 HTTP 或 HTTPS 系统代理。");
        return uri.GetLeftPart(UriPartial.Authority);
    }

    internal static void ApplyProxy(ProcessStartInfo info,IWebProxy proxy)
    {
        if(ProxyAddress(proxy) is not string address) return;
        info.EnvironmentVariables["MYCALENDER_PROXY"]=address;
        info.Arguments+=" --control-plane.http-proxy env:MYCALENDER_PROXY";
    }

    internal void Configure(ProcessStartInfo info)
    {
        ApplyProxy(info,WebRequest.GetSystemWebProxy());
        proxyAddress=info.EnvironmentVariables["MYCALENDER_PROXY"];
        if(proxyAddress!=null) route="系统代理";
        info.Arguments+=" --health.url-file \""+urlFile+"\" --log.format json";
        info.RedirectStandardError=true;
        info.RedirectStandardOutput=true;
    }

    // Keep only a diagnosis, never raw log lines, identifiers or credentials.
    internal void Observe(string? line)
    {
        if(string.IsNullOrEmpty(line)) return;
        string s=line!.ToLowerInvariant();
        if(s.Contains("unauthorized") || s.Contains("invalid_api_key") || Code(s,401)) reason="密钥无效或已过期";
        else if(s.Contains("forbidden") || Code(s,403)) reason="请检查组织和隧道权限";
        else if(Code(s,407)) reason="代理需要身份验证";
        else if(Code(s,429)) reason="请求受限，请稍后重试";
        else if(Code(s,404)) reason="请检查隧道 ID 和所属组织";
        else if(s.Contains("certificate") || s.Contains("x509")) reason="证书校验失败";
        else if(CanRetry && (s.Contains("connection refused") || s.Contains("connectex"))) reason=route+"连接失败";
        else if(CanRetry && (s.Contains("timeout") || s.Contains("deadline exceeded"))) reason=route+"连接超时";
    }

    private static bool Code(string s,int status) =>
        Regex.IsMatch(s,@"\b(?:http|status|status_code|code|returned)[^a-z0-9]{1,8}"+status+@"\b");

    internal static Uri MetricsUrl(string url)
    {
        if(!Uri.TryCreate(url.Trim(),UriKind.Absolute,out var uri) || uri.Scheme!="http" ||
            uri.Host!="127.0.0.1" || uri.UserInfo.Length>0 || uri.Port<=0)
            throw new InvalidDataException();
        return new Uri("http://127.0.0.1:"+uri.Port+"/metrics");
    }

    // The same counter can be emitted with or without OpenTelemetry scope labels.
    private static readonly Regex Samples=new(
        @"^(?:commands_poll_(?<key>last_successful_timestamp_seconds|errors_total)|(?<key>commands_queue_length|dispatcher_worker_pool_occupancy))(?:\{[^\r\n]*\})?[ \t]+(?<value>[^ \t\r\n]+)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    internal string Evaluate(string metrics,double now,double? uptime=null)
    {
        double success=-1,errors=0;
        handlingCommand=false;
        foreach(Match sample in Samples.Matches(metrics))
        {
            if(!double.TryParse(sample.Groups["value"].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out var value)
                || !(value>=0 && value<=double.MaxValue)) continue;
            switch(sample.Groups["key"].Value)
            {
                case "errors_total": errors+=value; break;
                case "last_successful_timestamp_seconds": if(value<=now+5) success=Math.Max(success,value); break;
                default: handlingCommand|=value>0; break;
            }
        }
        if(success>previousSuccess) { previousSuccess=success; previousErrors=errors; reason=null; }
        double elapsed=uptime??age.Elapsed.TotalSeconds;
        routeFailed=errors>previousErrors || (success>0 && now-success>=90) || (success<=0 && elapsed>=50);
        if(!routeFailed || handlingCommand) failedSince=null;
        else failedSince??=elapsed;
        if(errors>previousErrors) return "隧道失败 · "+(reason??"请检查"+route+"和权限");
        if(success<0) return "隧道状态不可用";
        if(success==0) return elapsed<50 ? "隧道连接中 · "+route : "隧道超时 · "+route;
        return now-success<90 ? "隧道已连接 · "+route : "隧道通信中断 · "+route;
    }

    internal bool MayRestart => routeFailed && CanRetry && !handlingCommand;
    internal bool NeedsRestart(string? address,double? uptime=null) =>
        MayRestart && (proxyAddress!=address || (uptime??age.Elapsed.TotalSeconds)-failedSince>=120);

    internal Task Refresh()
    {
        if(disposed) return Task.CompletedTask;
        if(refreshing==null || refreshing.IsCompleted) refreshing=ReadMetrics();
        return refreshing;
    }

    private async Task ReadMetrics()
    {
        try
        {
            endpoint??=MetricsUrl(File.ReadAllText(urlFile));
            var metrics=await http.GetStringAsync(endpoint);
            if(!disposed) State=Evaluate(metrics,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        catch(Exception ex) when(ex is IOException or HttpRequestException or OperationCanceledException or
            UnauthorizedAccessException or ObjectDisposedException or InvalidDataException)
        {
            routeFailed=age.Elapsed.TotalSeconds>=50;
            if(routeFailed) failedSince??=age.Elapsed.TotalSeconds;
            if(age.Elapsed.TotalSeconds>6) State="隧道状态不可用";
        }
    }

    public void Dispose()
    {
        disposed=true;
        http.Dispose();
        try { File.Delete(urlFile); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }
}
