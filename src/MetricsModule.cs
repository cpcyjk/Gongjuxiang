using System;
using System.Windows.Forms;
internal sealed class MetricsModule : IOptionalTool
{
    readonly PerfHost host=new PerfHost();
    public void Load(Package manifest,bool deploying)
    {
        OptionalTool.Validate(manifest,manifest.version>=4);
        var defaults=new PerfConfig();
        for(int i=0;i<manifest.items.Length;i++)
        {
            int id=OptionalTool.IndexOf(manifest.items[i]);
            defaults.Order[i]=id;
            defaults.Show[id]=!manifest.items[i].StartsWith("-");
        }
        host.Load(defaults.Validate(),deploying);
    }
    public string DisplayNotice {get{return host.Last.DisplayInfo;}}
    public void Pulse(){host.Pulse();}
    public void Suspend(){host.Suspend();}
    public void Show(Form owner){PerfPanel.Show(owner,host);}
    public void Dispose(){host.Dispose();}
    public int Worker(string[] args)
    {
        if(args.Length==1&&args[0]==PerfWorker.Arg)return PerfWorker.Start();
        Guid key;
        return args.Length==2 && args[0]==FrameBridge.Arg && Guid.TryParseExact(args[1],"N",out key)?FrameBridge.Collect(key):2;
    }
}
