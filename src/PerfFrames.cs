using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class FrameWindow
{
    internal readonly Queue<long> Ticks = new Queue<long>();
    internal static double[] Measure(long[] stamps, long frequency)
    {
        if (stamps.Length < 3) return null;
        var times = new double[stamps.Length-1];
        for(int i=0;i<times.Length;i++)
        {
            times[i] = (stamps[i+1]-stamps[i])*1000.0/frequency;
            if(times[i]<=0) return null;
        }
        double mean = (stamps[stamps.Length-1]-stamps[0])*1000.0/frequency/times.Length;
        Array.Sort(times);
        return new[]{1000/mean, mean, times.Length < 100 ? double.NaN : 1000/times[(int)Math.Ceiling(.99*times.Length)-1]};
    }
}

// The offsets below refer to the native x64 Windows SDK structures only.
// QPC timestamps are preserved by PROCESS_TRACE_MODE_RAW_TIMESTAMP.
internal sealed class PresentTrace : IDisposable
{
    static Guid provider = new Guid("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] static extern uint StartTraceW(out ulong handle,string name,IntPtr props);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode)] static extern uint ControlTraceW(ulong session,string name,IntPtr props,uint control);
    [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong session,ref Guid id,uint code,byte level,ulong any,ulong all,uint timeout,IntPtr parameters);
    [DllImport("advapi32.dll",SetLastError=true)] static extern ulong OpenTraceW(IntPtr log);
    [DllImport("advapi32.dll")] static extern uint ProcessTrace(ref ulong handle,uint n,IntPtr start,IntPtr end);
    [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);
    delegate void Record(IntPtr record);
    readonly Record callback;
    readonly object gate=new object();
    struct Pending { public long chain,time; public int end; }
    readonly Dictionary<int,Pending> pending = new Dictionary<int,Pending>();
    readonly Dictionary<long,FrameWindow> streams = new Dictionary<long,FrameWindow>();
    volatile int pid;
    internal volatile string Status="未启动";
    internal volatile bool Ready;
    long since,lastFlush;
    ulong session, consumer=ulong.MaxValue;
    IntPtr props,log,name;
    Thread reader;
    static readonly IntPtr zero=IntPtr.Zero;
    static IntPtr Block(int n)
    {
        IntPtr p=Marshal.AllocHGlobal(n);
        Marshal.Copy(new byte[n],0,p,n);
        return p;
    }
    static string Session(Guid token) { return "Gongjuxiang.Present."+token.ToString("N"); }
    static IntPtr Properties()
    {
        var p=Block(2048);
        Marshal.WriteInt32(p,0,2048); Marshal.WriteInt32(p,40,1); // QPC
        Marshal.WriteInt32(p,44,0x20000); // WNODE_FLAG_TRACED_GUID
        Marshal.WriteInt32(p,48,32); Marshal.WriteInt32(p,52,4); Marshal.WriteInt32(p,56,64);
        Marshal.WriteInt32(p,64,0x10000100); Marshal.WriteInt32(p,68,1);
        Marshal.WriteInt32(p,116,120);
        return p;
    }
    internal static void Reap(Guid token)
    {
        if(token==Guid.Empty)return;
        var p=Properties();
        try { ControlTraceW(0,Session(token),p,1); } finally { Marshal.FreeHGlobal(p); }
    }
    internal PresentTrace(Guid token)
    {
        callback=OnEvent;
        try
        {
            if(IntPtr.Size!=8)throw new PlatformNotSupportedException();
            var title=Session(token);
            props=Properties();
            ulong h;
            uint rc=StartTraceW(out h,title,props);
            if(rc!=0){Status=rc==5?"DXGI 权限不足 (5)，需要性能日志用户权限":"ETW 启动失败 "+rc;return;}
            session=h;
            name=Marshal.StringToHGlobalUni(title);
            log=Block(448); Marshal.WriteIntPtr(log,8,name);
            Marshal.WriteInt32(log,28,0x10001100);  // REAL_TIME | EVENT_RECORD | RAW_TIMESTAMP
            Marshal.WriteIntPtr(log,424,Marshal.GetFunctionPointerForDelegate(callback));
            consumer=OpenTraceW(log);
            if(consumer==ulong.MaxValue){Status="OpenTrace 失败 "+Marshal.GetLastWin32Error();return;}
            Ready=true; Status="DXGI 就绪，等待前台窗口";
            reader=new Thread(Read){IsBackground=true};reader.Start();
        }
        catch(Exception e){ Status="ETW 不可用 "+e.GetType().Name; Ready=false; }
    }
    void Read()
    {
        ulong c=consumer;
        try { uint rc=ProcessTrace(ref c,1,zero,zero); Status="ETW 已停止 "+rc; }
        catch(Exception ex){Status="ETW 读取失败 "+ex.GetType().Name;}
        finally{Ready=false;}
    }
    // EVENT_FILTER_TYPE_PID limits the provider to the selected foreground process.
    internal void Target(int next)
    {
        if(pid==next)return;
        lock(gate){pid=next; since=Stopwatch.GetTimestamp(); streams.Clear(); pending.Clear();}
        if(!Ready)return;
        if(next==0){EnableTraceEx2(session,ref provider,0,0,0,0,0,zero);Status="DXGI 就绪，等待前台窗口";return;}
        IntPtr p=Block(80);
        try
        {
            Marshal.WriteInt32(p,0,2);
            Marshal.WriteIntPtr(p,32,IntPtr.Add(p,48)); Marshal.WriteInt32(p,40,1);
            Marshal.WriteIntPtr(p,48,IntPtr.Add(p,64)); Marshal.WriteInt32(p,56,4);
            Marshal.WriteInt32(p,60,unchecked((int)0x80000004)); Marshal.WriteInt32(p,64,next);
            uint rc=EnableTraceEx2(session,ref provider,1,4,2,0,0,p);
            if(rc!=0){Status="DXGI 提供程序不可用 "+rc; Ready=false;}
            else Status="DXGI · 已筛选前台进程";
        }
        finally{Marshal.FreeHGlobal(p);}
    }
    void OnEvent(IntPtr ev)
    {
        try
        {
            int process=Marshal.ReadInt32(ev,12);
            if(process!=pid||process==0)return;
            int id=(ushort)Marshal.ReadInt16(ev,40);
            if(id!=42 && id!=43 && id!=55 && id!=56)return;
            int tid=Marshal.ReadInt32(ev,8);
            long ts=Marshal.ReadInt64(ev,16);
            IntPtr data=Marshal.ReadIntPtr(ev,96);
            int length=(ushort)Marshal.ReadInt16(ev,86);
            if(data==zero)return;
            lock(gate)
            {
                if(process!=pid || ts<since)return;
                if(id==42 || id==55)
                {
                    pending.Remove(tid);
                    int w=(Marshal.ReadInt16(ev,4)&32)!=0?4:8;
                    if(length<w+4 || (Marshal.ReadInt32(data,w)&1)!=0 || pending.Count>=256)return;
                    pending[tid]=new Pending{chain=w==4?(long)(uint)Marshal.ReadInt32(data):Marshal.ReadInt64(data),time=ts,end=id+1};
                    return;
                }
                Pending b;
                if(!pending.TryGetValue(tid,out b))return;
                pending.Remove(tid);
                if(b.end!=id||length<4||Marshal.ReadInt32(data)!=0)return;
                FrameWindow f;
                if(!streams.TryGetValue(b.chain,out f))
                {
                    if(streams.Count>=64)streams.Clear();
                    streams[b.chain]=f=new FrameWindow();
                }
                f.Ticks.Enqueue(b.time);
                Trim(f,b.time);
            }
        }catch(Exception){Status="DXGI 事件格式异常";}
    }
    static void Trim(FrameWindow f,long now)
    {
        while(f.Ticks.Count>0 && (f.Ticks.Peek()<now-5*Stopwatch.Frequency || f.Ticks.Count>50000)) f.Ticks.Dequeue();
    }
    // A one-second ETW flush timer can take two buffer periods to reach a
    // real-time consumer. Flush only our own filtered session during foreground activity.
    void Drain()
    {
        long now=Stopwatch.GetTimestamp();
        if(pid==0 || session==0 || now-lastFlush<Stopwatch.Frequency/5)return;
        lastFlush=now;
        var p=Properties();
        try
        {
            if(ControlTraceW(session,null,p,3)!=0)Status="DXGI · 系统缓冲模式";
        }finally{Marshal.FreeHGlobal(p);}
    }
    internal double[] ReadFrames()
    {
        if(!Ready)return null;
        Drain();
        long[] best=null; long now=Stopwatch.GetTimestamp();
        lock(gate)
        {
            foreach(var f in streams.Values)
            {
                Trim(f,now);
                if(f.Ticks.Count<3 || (best!=null && f.Ticks.Count<=best.Length))continue;
                var a=f.Ticks.ToArray(); Array.Sort(a);
                if(now-a[a.Length-1]<Stopwatch.Frequency*25/10)best=a;
            }
        }
        return best==null||best.Length<6||best[best.Length-1]-best[0]<Stopwatch.Frequency/5?null:FrameWindow.Measure(best,Stopwatch.Frequency);
    }
    public void Dispose()
    {
        if(session!=0){ControlTraceW(session,null,props,1);session=0;}
        if(consumer!=ulong.MaxValue){CloseTrace(consumer);consumer=ulong.MaxValue;}
        if(reader!=null&&!reader.Join(1500))return;
        if(log!=zero)Marshal.FreeHGlobal(log);
        if(name!=zero)Marshal.FreeHGlobal(name);
        if(props!=zero)Marshal.FreeHGlobal(props);
        log=name=props=zero;
        GC.KeepAlive(callback);
    }
}

