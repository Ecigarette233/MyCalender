using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyCalender;

internal static class LocalClients
{
    // Resolve the Store installation at runtime. Its versioned directory changes on update.
    internal const string FindApp = "Get-AppxPackage OpenAI.Codex | ForEach-Object { Join-Path $_.InstallLocation 'app\\resources\\codex.exe' } | Select-Object -First 1";

    private static ProcessStartInfo Hidden(string file,string args) => new(file,args) {
        UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
        RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,
        WorkingDirectory=Path.GetDirectoryName(file)!
    };

    internal static string? FindCodex()
    {
        var shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        if(File.Exists(shell))
        {
            var command=Hidden(shell,"-NoLogo -NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); "+FindApp+"\"");
            using var lookup=Process.Start(command)!;
            var data=lookup.StandardOutput.ReadToEndAsync();
            lookup.BeginErrorReadLine();
            if(!lookup.WaitForExit(6000)) lookup.Kill();
            else
            {
                var installed=data.GetAwaiter().GetResult().Trim();
                if(File.Exists(installed)) return installed;
            }
        }
        foreach(var folder in (Environment.GetEnvironmentVariable("PATH")??"").Split(';'))
        {
            var dir=folder.Trim().Trim('"');
            if(dir.Length<3 || dir[1]!=':' || dir[2]!='\\') continue;
            var candidate=Path.Combine(dir,"codex.exe");
            if(File.Exists(candidate)) return candidate;
        }
        return null;
    }

    internal static void Register(string executable)
    {
        using var cli=Process.Start(Hidden(executable,"mcp add mycalender -- \""+McpPipe.Program+"\" --mcp"))!;
        cli.BeginOutputReadLine();
        cli.BeginErrorReadLine();
        if(!cli.WaitForExit(12000)) { cli.Kill(); throw new TimeoutException("配置超时，请检查 Codex。"); }
        if(cli.ExitCode!=0) throw new IOException("Codex 未能保存配置。请使用「复制配置」手动添加。");
    }

    // Exercise the real relay, not a synthetic session. No calendar tool is called.
    internal static async Task<int> Probe()
    {
        var start=Hidden(McpPipe.Program,"--mcp");
        start.RedirectStandardInput=true;
        using var client=Process.Start(start)!;
        try
        {
            client.BeginErrorReadLine();
            using var input=new StreamWriter(client.StandardInput.BaseStream,new UTF8Encoding(false)) {AutoFlush=true};
            async Task<JsonElement> Read(int id)
            {
                var response=client.StandardOutput.ReadLineAsync();
                if(await Task.WhenAny(response,Task.Delay(5000))!=response) throw new TimeoutException();
                using var doc=JsonDocument.Parse(await response ?? throw new EndOfStreamException());
                var root=doc.RootElement;
                if(root.GetProperty("id").GetInt32()!=id) throw new InvalidDataException();
                return root.GetProperty("result").Clone();
            }
            input.WriteLine("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","clientInfo":{"name":"MyCalender","version":"1"},"capabilities":{}}}""");
            var init=await Read(1);
            if(init.GetProperty("serverInfo").Text("name")!="mycalender") throw new InvalidDataException();
            input.WriteLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            input.WriteLine("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            var tools=(await Read(2)).GetProperty("tools");
            if(tools.GetArrayLength()!=McpTools.All.Count || tools.EnumerateArray().Any(t=>!McpTools.All.ContainsKey(t.Text("name")!)))
                throw new InvalidDataException();
            return tools.GetArrayLength();
        }
        finally
        {
            if(!client.HasExited) client.Kill();
        }
    }
}
