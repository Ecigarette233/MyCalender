using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MyCalender;

internal static class Updates
{
    private const string Endpoint="https://api.github.com/repos/Ecigarette233/MyCalender/releases/latest";
    public const string Releases="https://github.com/Ecigarette233/MyCalender/releases/latest";
    private const string Package="MyCalender-Setup-x64.exe";
    internal static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory,"data.path")) &&
        File.Exists(Path.Combine(AppContext.BaseDirectory,"Uninstall.exe"));
    public static readonly Version Current=typeof(App).Assembly.GetName().Version!;
    public static string Tag(Version version) => "v"+version.ToString(version.Revision>0 ? 4 : version.Build>0 ? 3 : 2);

    internal static Version? StableVersion(string json)
    {
        using var document=JsonDocument.Parse(json);
        var root=document.RootElement;
        if (root.ValueKind!=JsonValueKind.Object ||
            !root.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
            !root.TryGetProperty("prerelease",out var preview) || preview.ValueKind!=JsonValueKind.False ||
            !root.TryGetProperty("tag_name",out var tag) || tag.ValueKind!=JsonValueKind.String) return null;
        string name=tag.GetString()!;
        if (!name.StartsWith("v",StringComparison.Ordinal) ||
            !Version.TryParse(name.Substring(1),out var v)) return null;
        if (v.Revision>=0) return Tag(v)==name ? v : null;
        return new Version(v.Major,v.Minor,Math.Max(0,v.Build));
    }

    public static async Task<Version?> Latest()
    {
        try
        {
            using var client=new HttpClient { Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=512000 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MyCalender/"+Current);
            return StableVersion(await client.GetStringAsync(Endpoint).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    internal static void Verify(byte[] bytes,string checksum)
    {
        using var sha=SHA256.Create();
        string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        if(!string.Equals(checksum.Trim(),hash+"  "+Package,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包校验失败，已停止更新。");
    }

    // Pin both files to the same tag, even if a new release arrives during download.
    internal static async Task<byte[]> Download(Version version,CancellationToken cancel=default,IProgress<string>? progress=null)
    {
        cancel.ThrowIfCancellationRequested();
        string url="https://github.com/Ecigarette233/MyCalender/releases/download/"+Tag(version)+"/"+Package;
        using var client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }) {
            Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=16*1024*1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MyCalender/"+Current);
        async Task<byte[]> Fetch(string address)
        {
            using var response=await client.GetAsync(address,cancel).ConfigureAwait(false);
            if(response.IsSuccessStatusCode) return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            var next=response.Headers.Location;
            if ((int)response.StatusCode is <300 or >=400 || next is not { IsAbsoluteUri:true, Scheme:"https" }
                || next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new IOException("未能从 GitHub 获取更新文件。");
            using var redirected=await client.GetAsync(next,cancel).ConfigureAwait(false);
            redirected.EnsureSuccessStatusCode();
            return await redirected.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        }
        var files=await Task.WhenAll(Fetch(url+".sha256"),Fetch(url)).ConfigureAwait(false);
        string checksum=Encoding.ASCII.GetString(files[0]);
        byte[] bytes=files[1];
        cancel.ThrowIfCancellationRequested();
        progress?.Report("正在校验安装包…");
        Verify(bytes,checksum);
        return bytes;
    }

    private static string UpdatePath(Guid id) => Path.Combine(AppContext.BaseDirectory,".update-"+id.ToString("N")+".exe");

    internal static void Start(byte[] bytes,Version expected)
    {
        var token=Guid.NewGuid();
        string path=UpdatePath(token);
        try
        {
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) output.Write(bytes,0,bytes.Length);
            using var locked=File.OpenRead(path);
            if(locked.Length!=bytes.Length || !File.ReadAllBytes(path).SequenceEqual(bytes))
                throw new InvalidDataException("安装包写入后发生变化，已停止更新。");
            var name=AssemblyName.GetAssemblyName(path);
            if(name.Name!="MyCalender-Setup-x64" || name.Version==null || Tag(name.Version)!=Tag(expected) || name.Version<=Current)
                throw new InvalidDataException("安装包版本不匹配，已停止更新。");
            using var process=Process.Start(new ProcessStartInfo(path,"--update "+Process.GetCurrentProcess().Id) {
                UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory });
        }
        catch { _=Cleanup(token); throw; }
    }

    internal static async Task Cleanup(Guid token)
    {
        string path=UpdatePath(token);
        for(int i=0;i<20;i++)
        {
            try { File.Delete(path); return; }
            catch(IOException) { await Task.Delay(250).ConfigureAwait(false); }
            catch(UnauthorizedAccessException) { return; }
        }
    }
}
