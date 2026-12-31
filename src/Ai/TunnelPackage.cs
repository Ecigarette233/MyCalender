using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace MyCalender;

internal static class TunnelPackage
{
    internal const string Source="https://github.com/openai/tunnel-client/releases/download/v0.0.23/tunnel-client-v0.0.23-windows-amd64.zip";
    // Pinned raw DEFLATE member of this exact ZIP. Never unpack other executables.
    private const int Offset=75, Length=9894678;
    private const string CompressedHash="9E629A4886B04358F1166C59CD98FB0F8F1B27E2BB9179594AF08EC40363CC68";

    internal static async Task Download(string root,IProgress<int> progress,CancellationToken cancel)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var token=timeout.Token;
        using var client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false});
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MyCalender/"+Updates.Current);
        client.DefaultRequestHeaders.Range=new RangeHeaderValue(Offset,Offset+Length-1);
        using var first=await client.GetAsync(Source,HttpCompletionOption.ResponseHeadersRead,token);
        var location=first.Headers.Location;
        if((int)first.StatusCode is <300 or >=400 || location is not { IsAbsoluteUri:true, Scheme:"https",
            Host:"release-assets.githubusercontent.com" or "objects.githubusercontent.com" })
            throw new IOException("无法获取官方组件地址，请稍后重试或导入本地文件。");
        using var response=await client.GetAsync(location,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        var range=response.Content.Headers.ContentRange;
        if(response.StatusCode!=HttpStatusCode.PartialContent || range?.From!=Offset || range.To!=Offset+Length-1)
            throw new IOException("当前网络不支持分段下载，请使用教程中的手动导入。");
        using var body=await response.Content.ReadAsStreamAsync();
        using var stop=token.Register(body.Dispose);
        byte[] bytes=new byte[Length];
        int last=-1;
        for(int pos=0;pos<Length;)
        {
            int read=await body.ReadAsync(bytes,pos,Math.Min(65536,Length-pos),token);
            if(read==0) throw new EndOfStreamException("下载中断，请重试。");
            pos+=read;
            int percent=pos*100/Length;
            if(percent!=last) progress.Report(last=percent);
        }
        using var compressed=new MemoryStream(bytes,false);
        if(TunnelFiles.Digest(compressed)!=CompressedHash) throw new InvalidDataException("下载校验失败，请重试。");
        compressed.Position=0;
        using var payload=new DeflateStream(compressed,CompressionMode.Decompress);
        Install(root,payload,cancel);
    }

    internal static void Import(string root,string source,CancellationToken cancel)
    {
        using var input=File.OpenRead(source);
        if(input.Length!=TunnelFiles.Size) throw new InvalidDataException("请选择官方 v0.0.23 Windows x64 版 tunnel-client.exe。");
        Install(root,input,cancel);
    }

    private static void Install(string root,Stream input,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        string file=TunnelFiles.Client(root);
        if(File.Exists(file)) throw new IOException("目标文件已存在，未覆盖。");
        string temp=Path.Combine(root,".chatgpt-"+Guid.NewGuid().ToString("N")+".tmp");
        var output=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        try
        {
            using(output)
            {
                byte[] buffer=new byte[81920];
                int read;
                while((read=input.Read(buffer,0,buffer.Length))!=0)
                {
                    cancel.ThrowIfCancellationRequested();
                    output.Write(buffer,0,read);
                }
                output.Position=0;
                if(!TunnelFiles.Valid(output)) throw new InvalidDataException("组件校验失败。请使用官方 v0.0.23 Windows x64 版。");
            }
            cancel.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Move(temp,TunnelFiles.Client(root));
        }
        finally
        {
            if(File.Exists(temp)) File.Delete(temp);
        }
    }
}
