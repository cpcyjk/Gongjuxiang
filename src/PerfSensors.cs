using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Only the isolated worker calls driver APIs. Never search for a DLL in a game directory.
internal sealed class DriverGpu : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Memory {public ulong total,free,used;}
    [StructLayout(LayoutKind.Sequential)] struct Extended {public uint version; public ulong total,reserved,free,used;}
    [DllImport("nvml.dll",EntryPoint="nvmlDeviceGetMemoryInfo_v2")] static extern int ExtendedMem(IntPtr device,ref Extended data);
    [StructLayout(LayoutKind.Sequential)] struct Util {public uint gpu,mem;}
    [DllImport("nvml.dll",EntryPoint="nvmlInit_v2")] static extern int Init();
    [DllImport("nvml.dll",EntryPoint="nvmlShutdown")] static extern int Shutdown();
    [DllImport("nvml.dll",EntryPoint="nvmlDeviceGetHandleByIndex_v2")] static extern int Handle(uint index,out IntPtr device);
    [DllImport("nvml.dll",EntryPoint="nvmlDeviceGetName")] static extern int Name(IntPtr device,StringBuilder name,uint n);
    [DllImport("nvml.dll",EntryPoint="nvmlDeviceGetUtilizationRates")] static extern int Usage(IntPtr device,out Util data);
    [DllImport("nvml.dll",EntryPoint="nvmlDeviceGetMemoryInfo")] static extern int Mem(IntPtr device,out Memory data);
    [DllImport("nvml.dll",EntryPoint="nvmlDeviceGetTemperature")] static extern int Temperature(IntPtr device,int sensor,out uint value);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryExW(string path,IntPtr reserved,uint flags);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    IntPtr module,device;
    bool init;
    string label="NVIDIA 0";
    public DriverGpu()
    {
        try
        {
            module=LoadLibraryExW(System.IO.Path.Combine(Environment.SystemDirectory,"nvml.dll"),IntPtr.Zero,0x800);
            if(module==IntPtr.Zero || Init()!=0)return;
            init=true;
            IntPtr d;
            if(Handle(0,out d)!=0)return;
            device=d;
            var n=new StringBuilder(128); if(Name(device,n,128)==0)label=n.ToString();
        }catch(Exception){device=IntPtr.Zero;}
    }
    public bool Read(Sample s)
    {
        if(device==IntPtr.Zero)return false;
        Util u;Memory m;uint temp;
        s.Gpu=label+" · NVML";
        try{if(Usage(device,out u)==0 && u.gpu<=100)s.Load=u.gpu;}catch(Exception){}
        try
        {
            var info=new Extended{version=0x02000028};
            if(ExtendedMem(device,ref info)==0 && info.total>0 && info.reserved+info.free<=info.total)
            {
                s.Video=info.total-info.reserved-info.free;s.Capacity=info.total;
                s.Gpu+=" v2";
            }
        }catch(EntryPointNotFoundException){}
        if(double.IsNaN(s.Video))
        {
            try{if(Mem(device,out m)==0 && m.total>0 && m.used<=m.total){s.Video=m.used;s.Capacity=m.total;s.Gpu+=" v1（含保留量）";}}catch(Exception){}
        }
        try{if(Temperature(device,0,out temp)==0 && temp>0 && temp<140)s.GpuC=temp;}catch(Exception){}
        return true;
    }
    public void Dispose(){try{if(init)Shutdown();}catch(Exception){} if(module!=IntPtr.Zero)FreeLibrary(module);}
}

internal sealed class GpuCounters : IDisposable
{
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhOpenQueryW(string source,IntPtr context,out IntPtr q);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhAddEnglishCounterW(IntPtr q,string path,IntPtr ctx,out IntPtr c);
    [DllImport("pdh.dll")]static extern uint PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll")]static extern uint PdhCloseQuery(IntPtr q);
    [DllImport("pdh.dll")]static extern uint PdhGetFormattedCounterArrayW(IntPtr c,uint flags,ref uint size,out uint count,IntPtr buffer);
    IntPtr q,engine,dedicated,buffer;
    uint capacity;
    readonly Dictionary<string,double> loads=new Dictionary<string,double>();
    internal GpuCounters()
    {
        if(PdhOpenQueryW(null,IntPtr.Zero,out q)!=0)return;
        PdhAddEnglishCounterW(q,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out engine);
        PdhAddEnglishCounterW(q,@"\GPU Adapter Memory(*)\Dedicated Usage",IntPtr.Zero,out dedicated);
        PdhCollectQueryData(q);
    }
    bool Each(IntPtr c,Action<string,double> visit)
    {
        if(c==IntPtr.Zero)return false;
        uint size=capacity,n;
        uint rc=PdhGetFormattedCounterArrayW(c,0x8200,ref size,out n,buffer);
        if(rc==0x800007d2 && size>0 && size<16777216)
        {
            capacity=size+4096;
            if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);
            buffer=Marshal.AllocHGlobal((int)capacity);
            size=capacity; rc=PdhGetFormattedCounterArrayW(c,0x8200,ref size,out n,buffer);
        }
        if(rc!=0 || n>capacity/24)return false;
        for(int i=0;i<n;i++)
        {
            var p=IntPtr.Add(buffer,i*24);
            int state=Marshal.ReadInt32(p,8);
            if(state!=0 && state!=1)continue;
            var key=Marshal.PtrToStringUni(Marshal.ReadIntPtr(p));
            var v=BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p,16));
            if(key!=null && v>=0 && !double.IsInfinity(v))visit(key,v);
        }
        return true;
    }
    internal void Read(Sample s,int pid,bool fallback)
    {
        if(q==IntPtr.Zero||PdhCollectQueryData(q)!=0)return;
        string prefix="pid_"+pid+"_";
        loads.Clear();
        bool valid=Each(engine,(name,value)=>{
            if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
            {
                if(name.IndexOf("engtype_3D",StringComparison.OrdinalIgnoreCase)>=0)s.ThreeD=Math.Max(s.ThreeD,value);
                if(name.IndexOf("VideoDecode",StringComparison.OrdinalIgnoreCase)>=0)s.VideoDecode+=value;
            }
            if(fallback)
            {
                int ix=name.IndexOf("luid_",StringComparison.Ordinal);
                if(ix<0)return;
                string id=name.Substring(ix);
                double load;loads.TryGetValue(id,out load);loads[id]=load+value;
            }
        });
        s.Counters=valid;
        if(!fallback)return;
        s.Gpu="Windows · 最忙引擎";
        if(loads.Count>0)s.Load=Math.Min(100,loads.Values.Max());
        if(!string.IsNullOrEmpty(adapter))
        {
            double used=-1,max=-1;
            Each(dedicated,(name,val)=>{if(name.IndexOf(adapter,StringComparison.OrdinalIgnoreCase)>=0)used=val;});
            foreach(var pair in loads)if(pair.Key.IndexOf(adapter,StringComparison.OrdinalIgnoreCase)>=0)max=Math.Max(max,pair.Value);
            if(used>=0&&total>0){s.Video=used;s.Capacity=total;}
            s.Load=max<0?double.NaN:Math.Min(100,max); s.Gpu=adapterName+" · Windows PDH";
        }
    }
    string adapter,adapterName; long total;
    [DllImport("dxgi.dll")]static extern int CreateDXGIFactory1(ref Guid id,out IntPtr factory);
    delegate int Enumerate(IntPtr f,uint i,out IntPtr a);
    delegate int Describe(IntPtr a,IntPtr desc);
    static Delegate Method(IntPtr obj,int index,Type t){return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),8*index),t);}
    // IDXGIFactory1::EnumAdapters1 and IDXGIAdapter1::GetDesc1, DXGI_ADAPTER_DESC1 (x64)
    internal void GetAdapter()
    {
        var id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        IntPtr factory;
        if(CreateDXGIFactory1(ref id,out factory)!=0)return;
        IntPtr desc=Marshal.AllocHGlobal(320);
        try
        {
            var enumerate=(Enumerate)Method(factory,12,typeof(Enumerate));
            for(uint i=0;i<32;i++)
            {
                IntPtr a;if(enumerate(factory,i,out a)!=0)break;
                try
                {
                    if(((Describe)Method(a,10,typeof(Describe)))(a,desc)!=0 || (Marshal.ReadInt32(desc,304)&2)!=0)continue;
                    long bytes=Marshal.ReadInt64(desc,272);
                    if(bytes<=total)continue;
                    total=bytes;adapterName=Marshal.PtrToStringUni(desc);
                    adapter=string.Format("0x{0:x8}_0x{1:x8}",Marshal.ReadInt32(desc,300),Marshal.ReadInt32(desc,296));
                }finally{Marshal.Release(a);}
            }
        }finally{Marshal.FreeHGlobal(desc);Marshal.Release(factory);}
    }
    public void Dispose(){if(q!=IntPtr.Zero)PdhCloseQuery(q);if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);}
}

internal sealed class Sample
{
    internal long Time;
    internal int Pid;
    internal string Gpu="无 GPU 接口",Error="";
    internal bool Counters;
    internal double ThreeD,VideoDecode,Load=double.NaN,GpuC=double.NaN,Video=double.NaN,Capacity=double.NaN;
    internal double Used=double.NaN,Total=double.NaN,Cpu=double.NaN;
}

internal sealed class Sensors
{
    [StructLayout(LayoutKind.Sequential)]struct Ram {public uint size,load;public ulong total,avail,page,freePage,virt,freeVirt,extended;}
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Ram r);
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    internal volatile Sample Last=new Sample();
    internal volatile int Pid;
    internal volatile bool Stop;
    internal sealed class Temp {public double Value=double.NaN;public string Reason="正在查找 CPU 传感器";public long Stamp;}
    internal volatile Temp CpuTemp=new Temp();
    long lastTotal,lastIdle;
    internal void Run()
    {
        new Thread(Heat){IsBackground=true}.Start();
        using(var driver=new DriverGpu())
        using(var counters=new GpuCounters())
        {
            bool first=true;
            while(!Stop)
            {
                var s=new Sample{Pid=Pid};
                try
                {
                    long idle,k,u;
                    if(GetSystemTimes(out idle,out k,out u))
                    {
                        long t=k+u;
                        if(lastTotal>0 && t>lastTotal)s.Cpu=Math.Max(0,Math.Min(100,100-100.0*(idle-lastIdle)/(t-lastTotal)));
                        lastTotal=t;lastIdle=idle;
                    }
                    var ram=new Ram{size=64};
                    if(GlobalMemoryStatusEx(ref ram)){s.Used=ram.total-ram.avail;s.Total=ram.total;}
                    bool fallback=!driver.Read(s);
                    if(fallback && first)counters.GetAdapter();
                    first=false;
                    counters.Read(s,s.Pid,fallback);
                }
                catch(Exception e){s.Error=e.GetType().Name;}
                s.Time=Stopwatch.GetTimestamp();
                Last=s;
                for(int i=0;i<5&&!Stop;i++)Thread.Sleep(100);
            }
        }
    }
    // Accept explicitly named CPU sensors only. ACPI zones with ambiguous labels are not CPU temperatures.
    static Temp Query(int index)
    {
        string[] spaces={@"root\LibreHardwareMonitor",@"root\OpenHardwareMonitor",@"root\Hardware",@"root\CIMV2",@"root\WMI"};
        string[] sql={"SELECT * FROM Sensor WHERE SensorType='Temperature'","SELECT * FROM Sensor WHERE SensorType='Temperature'",
          "SELECT * FROM NumericSensor WHERE SensorType=2","SELECT * FROM Win32_TemperatureProbe","SELECT * FROM MSAcpi_ThermalZoneTemperature"};
        using(var search=new ManagementObjectSearcher(spaces[index],sql[index]))
        {
            search.Options.Timeout=TimeSpan.FromSeconds(2);
            using(var rows=search.Get())
            foreach(ManagementObject obj in rows)
            using(obj)
            {
                string name=Convert.ToString(obj[index==2?"ElementName":index==4?"InstanceName":"Name"]).ToLowerInvariant();
                if(index<2)name+=" "+Convert.ToString(obj["Identifier"]).ToLowerInvariant();
                if(!name.Contains("cpu") && !name.Contains("processor"))continue;
                if(index<2 && !name.Contains("package") && !name.Contains("tctl") && !name.Contains("tdie") && !name.Contains("core max"))continue;
                object raw=obj[index<2?"Value":index==4?"CurrentTemperature":"CurrentReading"];
                if(raw==null)continue;
                double v=Convert.ToDouble(raw);
                if(index==2){if(Convert.ToInt32(obj["BaseUnits"])!=2)continue;v*=Math.Pow(10,Convert.ToInt32(obj["UnitModifier"]));}
                if(index==3)v/=10;
                if(index==4)v=v/10-273.15;
                if(v>0&&v<130)return new Temp{Value=v,Stamp=Stopwatch.GetTimestamp(),Reason=spaces[index]+" · "+name.Split('/')[0].Trim()};
            }
        }
        return null;
    }
    void Heat()
    {
        int found=-1;
        while(!Stop)
        {
            Temp t=null;bool denied=false;
            for(int i=0;i<5 && !Stop && t==null;i++)
            {
                if(found>=0 && i!=found)continue;
                try{t=Query(i);if(t!=null)found=i;}
                catch(UnauthorizedAccessException){denied=true;}
                catch(ManagementException ex){if(ex.ErrorCode==ManagementStatus.AccessDenied)denied=true;}
                catch(Exception){}
            }
            if(t==null)found=-1;
            CpuTemp=t??new Temp{Reason="未发现明确标记的 CPU 温度"+(denied?"，部分接口拒绝访问":"")};
            for(int i=0;i<(t==null?300:10)&&!Stop;i++)Thread.Sleep(100);
        }
    }
}
