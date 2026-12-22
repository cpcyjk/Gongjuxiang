using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Gx.Metrics")]

internal interface IOptionalTool : IDisposable
{
    void Load(Package manifest, bool deploying);
    void Show(Form owner);
    void Pulse();
    void Suspend();
    int Worker(string[] args);
}

// Never derive executable code, paths or type names from a ZIP or a user setting.
// The module is a separate, trusted build artifact and is bound to this build by SHA-256.
internal static class OptionalTool
{
    internal const string Kind="performance", Id="gx-performance";
    internal static string ManifestPath {get{return Path.Combine(Data.Dir("features"),"performance.zip");}}
    static readonly string[] metrics={"fps","frame-ms","low-1","cpu","cpu-temp","gpu","gpu-temp","ram","vram"};
    internal static int IndexOf(string name){return Array.IndexOf(metrics,name.TrimStart('-'));}
    internal static void Validate(Package p)
    {
        if(p.kind!=Kind || p.id!=Id || p.name!="性能监测" || p.version!=1 || p.items==null ||
           p.items.Length!=metrics.Length || p.items.Any(x=>string.IsNullOrEmpty(x)||x.StartsWith("--")||IndexOf(x)<0) ||
           p.items.Select(IndexOf).Distinct().Count()!=metrics.Length || p.items.All(x=>x.StartsWith("-")) ||
           !string.IsNullOrEmpty(p.from)||!string.IsNullOrEmpty(p.to)||p.factor!=0||p.offset!=0)
            throw new InvalidDataException("性能监测扩展的标识、版本或指标清单不受支持。");
    }

    internal static Package Read()
    {
        string path=ManifestPath;
        if(!File.Exists(path))return null;
        SafeStore.LocalPath(path);
        Package p=Package.Load(path); Validate(p);
        return p;
    }
    static Type verified;
    internal static IOptionalTool Create()
    {
        if(verified==null)
        {
            string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Gx.Metrics.dll");
            SafeStore.LocalPath(file);
            if(!File.Exists(file)||new FileInfo(file).Length>1024*1024)
                throw new IOException("缺少配套的性能采样组件。请从兼容补丁恢复 Gx.Metrics.dll。");
            byte[] bytes=File.ReadAllBytes(file);
            using(var hash=SHA256.Create())
            using(var digest=Assembly.GetExecutingAssembly().GetManifestResourceStream("metrics.sha256"))
            {
                byte[] expected=new byte[32];
                if(digest==null||digest.Read(expected,0,32)!=32||!hash.ComputeHash(bytes).SequenceEqual(expected))
                    throw new InvalidDataException("性能采样组件与工具箱不匹配，未加载。请恢复同一套兼容补丁。");
            }
            var t=Assembly.Load(bytes).GetType("MetricsModule",true);
            if(!typeof(IOptionalTool).IsAssignableFrom(t))throw new InvalidDataException("性能组件接口不匹配。");
            verified=t;
        }
        return (IOptionalTool)Activator.CreateInstance(verified,true);
    }
    internal static bool Handle(string[] args)
    {
        if(args.Length==0 || (args[0]!="--performance-worker" && args[0]!="--read-present"))return false;
        Environment.ExitCode=2;
        try
        {
            if(Read()==null)return true;
            using(var module=Create()) Environment.ExitCode=module.Worker(args);
        }
        catch(Exception){Environment.ExitCode=3;}
        return true;
    }
}
