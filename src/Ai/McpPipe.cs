using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MyCalender;

// The stdio process never opens a calendar file. Each pipe connection owns its grants.
internal sealed class McpPipe : IDisposable
{
    private readonly CancellationTokenSource stop=new();
    private int connections;
    internal int Connections => Volatile.Read(ref connections);
    private static readonly SecurityIdentifier User;
    private static readonly string Name;
    internal static readonly string Program=typeof(McpPipe).Assembly.Location;

    static McpPipe()
    {
        using var user=WindowsIdentity.GetCurrent();
        using var process=Process.GetCurrentProcess();
        User=user.User;
        Name=$"{AppDomain.CurrentDomain.FriendlyName}.{User.Value}.{process.SessionId}.mcp";
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int pid);
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int pid);

    // PROCESS_BASIC_INFORMATION ends with the inherited process ID on Windows x64.
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process,int informationClass,
        [Out] IntPtr[] info,int length,out int returned);

    internal static bool LaunchedBy(Process peer,Process? launcher)
    {
        if(launcher==null) return false;
        try
        {
            var info=new IntPtr[6];
            int bytes=info.Length*IntPtr.Size;
            return !peer.HasExited && !launcher.HasExited &&
                NtQueryInformationProcess(peer.Handle,0,info,bytes,out int size)==0 && size==bytes &&
                info[5].ToInt64()==launcher.Id && peer.StartTime>=launcher.StartTime;
        }
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or EntryPointNotFoundException)
        { return false; }
    }

    private static bool SameProgram(int pid)
    {
        using var peer=Process.GetProcessById(pid);
        return string.Equals(peer.MainModule.FileName,Program,StringComparison.OrdinalIgnoreCase);
    }

    public static int Relay()
    {
        try
        {
            using var pipe=new NamedPipeClientStream(".",Name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            pipe.Connect(2500);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out int pid) || !SameProgram(pid)) return 1;
            // Closing either end releases the executable before the next in-place upgrade.
            var input=Console.OpenStandardInput();
            var output=Console.OpenStandardOutput();
            var send=Task.Run(()=>input.CopyToAsync(pipe,4096));
            var receive=pipe.CopyToAsync(output,4096);
            Task.WaitAny(send,receive);
            return 0;
        }
        catch(Exception)
        {
            Console.Error.WriteLine("Start MyCalender, enable AI access and show calendar content before connecting.");
            return 1;
        }
    }

    public McpPipe(Func<McpSession,string,Task<string?>> dispatch,Action unavailable)
    {
        var token=stop.Token;
        _=Task.Run(async ()=>{
            try
            {
                var acl=new PipeSecurity();
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Deny));
                acl.AddAccessRule(new PipeAccessRule(User,PipeAccessRights.FullControl,AccessControlType.Allow));
                var slots=new SemaphoreSlim(4);
                while(!token.IsCancellationRequested)
                {
                    await slots.WaitAsync(token);
                    var pipe=new NamedPipeServerStream(Name,PipeDirection.InOut,5,PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous,4096,4096,acl);
                    var registration=token.Register(pipe.Dispose);
                    try { await pipe.WaitForConnectionAsync(token); }
                    catch { registration.Dispose(); pipe.Dispose(); throw; }
                    _=Serve(pipe,registration,slots);
                }
            }
            catch(Exception) { if(!token.IsCancellationRequested) unavailable(); }
        });

        async Task Serve(NamedPipeServerStream pipe,CancellationTokenRegistration registration,SemaphoreSlim slots)
        {
            bool counted=false;
            try
            {
                if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out int pid) || !SameProgram(pid)) return;
                using var peer=Process.GetProcessById(pid);
                var session=new McpSession(()=>!token.IsCancellationRequested && !peer.HasExited,peer);
                using var reader=new StreamReader(pipe,new UTF8Encoding(false,true),false,4096,true);
                using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,true) { AutoFlush=true,NewLine="\n" };
                var buffer=new char[4096];
                var line=new StringBuilder();
                while(!token.IsCancellationRequested)
                {
                    int count=await reader.ReadAsync(buffer,0,buffer.Length);
                    if(count==0) break;
                    for(int i=0;i<count;i++)
                    {
                        if(buffer[i]!='\n')
                        {
                            if(line.Length>=65536) return;
                            line.Append(buffer[i]);
                            continue;
                        }
                        var reply=await dispatch(session,line.ToString());
                        if(!counted && session.Ready)
                        {
                            counted=true;
                            Interlocked.Increment(ref connections);
                        }
                        line.Clear();
                        if(reply!=null) await writer.WriteLineAsync(reply);
                    }
                }
            }
            // A disconnected or malformed client must never take down the desktop.
            catch(Exception) { }
            finally
            {
                if(counted) Interlocked.Decrement(ref connections);
                registration.Dispose(); pipe.Dispose(); slots.Release();
            }
        }
    }

    public void Dispose() { stop.Cancel(); stop.Dispose(); }
}
