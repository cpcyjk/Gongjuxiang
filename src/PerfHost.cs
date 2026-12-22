using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class PerfHost : IDisposable
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateJobObjectW(IntPtr attrs,string name);
    [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(IntPtr job,int type,IntPtr info,uint length);
    [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    static IntPtr Job()
    {
        var h=CreateJobObjectW(IntPtr.Zero,null);
        if(h==IntPtr.Zero)throw new IOException("无法创建监测进程组");
        IntPtr p=Marshal.AllocHGlobal(144);
        try
        {
            Marshal.Copy(new byte[144],0,p,144);Marshal.WriteInt32(p,16,0x2000);
            if(!SetInformationJobObject(h,9,p,144)){CloseHandle(h);throw new IOException("无法绑定监测进程生命周期");}
            return h;
        }finally{Marshal.FreeHGlobal(p);}
    }
    internal PerfConfig Config=new PerfConfig();
    internal volatile PerfReport Last=new PerfReport();
    internal volatile string Fault="";
    internal long LastAt;
    internal int WorkerId {get{return child==null?0:child.Id;}}
    volatile Process child;
    IntPtr job;
    Guid token;
    int failures;
    long launched,failed;
    bool closed;
    internal void Load(PerfConfig defaults,bool deploying)
    {
        try{Config=PerfConfig.Load(defaults);}catch(Exception){Config=defaults;Fault="配置无效，监测已关闭。请检查并重新保存。";}
        if(deploying && Config.Enabled){Config.Enabled=false;Config.Save();}
        Pulse();
    }
    internal void Apply(PerfConfig cfg)
    {
        cfg.Save();
        if(cfg.Enabled && child!=null && !child.HasExited && Fault=="")
        {
            try
            {
                child.StandardInput.WriteLine("options "+PerfConfig.Encode(cfg));
                child.StandardInput.Flush();
                Config=cfg;return;
            }
            catch(IOException){}
        }
        Shut(false); Config=cfg;failures=0;failed=0;Fault="";Pulse();
    }
    internal string Status
    {
        get
        {
            if(!Config.Enabled)return "已关闭";
            if(failures>=4&&child==null)return "多次异常，重新保存以重试";
            if(child==null)return "等待重启";
            if(LastAt==0)return "正在启动";
            return PerfWorker.Age(Interlocked.Read(ref LastAt))>3200?"数据已过期":Last.State;
        }
    }
    internal void Pulse()
    {
        if(closed||!Config.Enabled)return;
        try
        {
            if(child==null)
            {
                if(failures>=4||PerfWorker.Age(failed)<1000*(1<<failures))return;
                Start();return;
            }
            if(child.HasExited)throw new IOException("监测进程退出，代码 "+child.ExitCode);
            if(PerfWorker.Age(launched)>15000&&PerfWorker.Age(Interlocked.Read(ref LastAt))>12000)
                throw new IOException("采样长时间无响应");
        }
        catch(Exception e)
        {
            Fault=e.Message;failures++;failed=Stopwatch.GetTimestamp();Shut(false);
        }
    }
    internal void Authorize()
    {
        if(child==null||child.HasExited||LastAt==0)throw new IOException("请先启用并保存监测设置，等待采样启动。");
        child.StandardInput.WriteLine("authorize");child.StandardInput.Flush();
    }
    void Start()
    {
        job=Job();
        var p=new Process{StartInfo=new ProcessStartInfo(Application.ExecutablePath,PerfWorker.Arg)
          {WorkingDirectory=Application.StartupPath,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true}};
        p.OutputDataReceived+=(s,e)=>{
            if(e.Data==null || p!=child)return;
            try
            {
                if(e.Data.Length>8192)return;
                var item=PerfConfig.Decode<PerfReport>(e.Data);
                if(item!=null&&item.Valid()&&p==child){Last=item;Interlocked.Exchange(ref LastAt,Stopwatch.GetTimestamp());}
            }catch(Exception){Fault="收到无效的监测状态";}
        };
        child=p;
        if(!p.Start()||!AssignProcessToJobObject(job,p.Handle))throw new IOException("无法启动隔离的采样器");
        launched=Stopwatch.GetTimestamp();token=Guid.NewGuid();p.BeginOutputReadLine();
        p.StandardInput.WriteLine(token.ToString("N")+PerfConfig.Encode(Config));p.StandardInput.Flush();
    }
    void Shut(bool wait)
    {
        var p=child;child=null;
        var j=job;job=IntPtr.Zero;
        var t=token;token=Guid.Empty;
        Last=new PerfReport();Interlocked.Exchange(ref LastAt,0);
        if(p==null){if(j!=IntPtr.Zero)CloseHandle(j);return;}
        try{p.StandardInput.Close();}catch(Exception){}
        Action release=()=>{
            try{p.WaitForExit(2600);}catch(Exception){}
            if(j!=IntPtr.Zero)CloseHandle(j);
            try{if(!p.HasExited)p.WaitForExit(800);}catch(Exception){}
            try{PresentTrace.Reap(t);}catch(Exception){}
            p.Dispose();
        };
        if(wait)release();else new Thread(()=>release()){IsBackground=false}.Start();
    }
    internal void Suspend(){Shut(true);}
    public void Dispose(){closed=true;Shut(true);}
}
