using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// An optional, one-session DXGI reader. The normal sampler and UI remain unelevated.
// The wire format is fixed: foreground PID -> status, PID, and three doubles. No paths or commands.
internal sealed class FrameBridge : IDisposable
{
    internal const string Arg="--read-present";
    [DllImport("kernel32.dll")]static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int id);
    [DllImport("kernel32.dll")]static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int id);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern int GetWindowThreadProcessId(IntPtr window,out int id);
    [DllImport("kernel32.dll")]static extern bool SetDefaultDllDirectories(uint flags);
    static string Name(Guid id){return "GX.Frame."+id.ToString("N");}
    internal static int Collect(Guid key)
    {
        if(key==Guid.Empty)return 2;
        SetDefaultDllDirectories(0x800);
        try
        {
            using(var stream=new NamedPipeClientStream(".",Name(key),PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification))
            {
                stream.Connect(4000);
                int sender;
                if(!GetNamedPipeServerProcessId(stream.SafePipeHandle,out sender))return 3;
                using(var parent=Process.GetProcessById(sender))
                {
                    if(parent.SessionId!=Process.GetCurrentProcess().SessionId ||
                        !string.Equals(parent.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return 4;
                    using(var reader=new BinaryReader(stream))
                    using(var writer=new BinaryWriter(stream))
                    using(var et=new PresentTrace(Guid.NewGuid()))
                    {
                        while(!parent.HasExited)
                        {
                            int requested=reader.ReadInt32(),actual;
                            if(requested<0)break;
                            int pid=GetWindowThreadProcessId(GetForegroundWindow(),out actual)!=0 && actual==requested && actual>4 && actual!=sender ? actual:0;
                            et.Target(pid);
                            double[] d=pid>0?et.ReadFrames():null;
                            writer.Write(et.Ready?pid:-1);
                            for(int i=0;i<3;i++)writer.Write(d==null?double.NaN:d[i]);
                            writer.Flush();
                            if(!et.Ready)return 5;
                        }
                    }
                }
            }
            return 0;
        }
        catch(IOException){return 0;}
        catch(Exception){return 6;}
    }
    internal volatile int Target;
    internal volatile string Status;
    internal volatile bool Ready;
    volatile bool quit;
    volatile Answer latest;
    int running;
    class Answer {internal int pid; internal long at; internal double[] data;}
    internal double[] Read(int id)
    {
        var a=latest;
        return Ready && a!=null && a.pid==id && PerfWorker.Age(a.at)<750?a.data:null;
    }
    internal void Request()
    {
        if(Interlocked.CompareExchange(ref running,1,0)!=0 || quit)return;
        Status="等待 Windows 授权";
        new Thread(Connect){IsBackground=true}.Start();
    }
    Thread activeThread;
    void Connect()
    {
        activeThread=Thread.CurrentThread;
        try
        {
            Guid key=Guid.NewGuid();
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            using(var me=WindowsIdentity.GetCurrent())
                acl.AddAccessRule(new PipeAccessRule(me.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            using(var stream=new NamedPipeServerStream(Name(key),PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,512,512,acl))
            {
                var wait=stream.BeginWaitForConnection(null,null);
                if(quit)return;
                var info=new ProcessStartInfo(Application.ExecutablePath,Arg+" "+key.ToString("N")){
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory,WindowStyle=ProcessWindowStyle.Hidden};
                using(var child=Process.Start(info))
                {
                    if(child==null || !wait.AsyncWaitHandle.WaitOne(8000))throw new IOException("无法连接本次帧采样");
                    stream.EndWaitForConnection(wait);
                    int peer;
                    if(!GetNamedPipeClientProcessId(stream.SafePipeHandle,out peer)||peer!=child.Id)throw new IOException("帧采样身份无效");
                    using(var send=new BinaryWriter(stream))
                    using(var recv=new BinaryReader(stream))
                    {
                        while(!quit)
                        {
                            int request=Target;
                            send.Write(request);send.Flush();
                            int pid=recv.ReadInt32();var d=new[]{recv.ReadDouble(),recv.ReadDouble(),recv.ReadDouble()};
                            if(pid<0)throw new IOException("Windows 未允许本次帧采样");
                            if(pid!=0 && pid!=request)throw new IOException("帧采样目标已变化");
                            if(!(d[0]>0 && d[0]<100000 && d[1]>0 && d[1]<10000))d=null;
                            latest=new Answer{pid=pid,data=d,at=Stopwatch.GetTimestamp()};
                            Ready=true;Status="DXGI · 已获本次授权";
                            Thread.Sleep(120);
                        }
                        send.Write(-1);send.Flush();
                    }
                    child.WaitForExit(2000);
                }
            }
        }
        catch(System.ComponentModel.Win32Exception e){Status=e.NativeErrorCode==1223?"授权已取消":"授权失败 "+e.NativeErrorCode;}
        catch(Exception e){Status="帧采样连接中断 · "+e.GetType().Name;}
        finally{Ready=false;latest=null;Interlocked.Exchange(ref running,0);}
    }
    public void Dispose()
    {
        quit=true;var t=activeThread;if(t!=null)t.Join(1200);
    }
}
