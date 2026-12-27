using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text;

internal sealed class PerfConfig
{
    internal static readonly string[] Names={"帧率","平均帧时间","1% Low","CPU 占用","CPU 温度","GPU 占用","GPU 温度","物理内存","专用显存"};
    internal static readonly string[] Labels={"FPS","帧时间","1% Low","CPU","CPU 温度","GPU","GPU 温度","内存","显存"};
    internal static readonly string[] Corners={"左上角","右上角","左下角","右下角"};
    public int Version=1,Refresh=1000,Corner=0,X=16,Y=16,Size=12,Alpha=84,Ink=0xffffff,Paper=0x121416;
    public bool Enabled=false;
    public bool TransparentBackground=false;
    public bool TextOutline=true;
    public int DisplayMode=0;
    public string[] Borderless=new string[0];
    internal bool Expand(string path){return Borderless.Contains(path,StringComparer.OrdinalIgnoreCase);}
    public int[] Order={0,1,2,3,4,5,6,7,8};
    public bool[] Show={true,true,false,true,true,true,true,true,false};
    public string[] Include=new string[0],Exclude=new string[0];
    internal static bool LocalExe(string s)
    {
        try{return !string.IsNullOrWhiteSpace(s)&&s.Length<1024&&s.Length>6&&char.IsLetter(s[0])&&s[1]==':'&&s[2]=='\\'&&s.IndexOf(':',2)<0&&s.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&Path.GetFullPath(s)==s&&s.IndexOfAny(Path.GetInvalidPathChars())<0;}
        catch(Exception){return false;}
    }
    internal PerfConfig Validate()
    {
        if(Version!=1||Refresh<500||Refresh>2000||Refresh%500!=0||X<0||X>500||Y<0||Y>500||Size<9||Size>26||Alpha<25||Alpha>100||
           Corner<0||Corner>3||Ink<0||Ink>0xffffff||Paper<0||Paper>0xffffff||(!TransparentBackground&&Ink==Paper)||
           Order==null||!Order.OrderBy(i=>i).SequenceEqual(Enumerable.Range(0,9))||Show==null||Show.Length!=9||!Show.Any(v=>v)||
           DisplayMode<0||DisplayMode>2||Include==null||Exclude==null||Borderless==null||
           Borderless.Length>Include.Length||Borderless.Any(x=>!Include.Contains(x,StringComparer.OrdinalIgnoreCase))||Include.Length+Exclude.Length>128||!Include.Concat(Exclude).All(LocalExe))
             throw new InvalidDataException("请至少选择一个指标，使用不同的文字色和底色，路径规则最多 128 条。");
        return this;
    }
    static string FileName {get{return Path.Combine(Data.Dir("performance"),"options.json");}}
    internal static PerfConfig Load(PerfConfig defaults)
    {
        string file=FileName; SafeStore.LocalPath(file);
        if(!File.Exists(file))return defaults;
        if(new FileInfo(file).Length>196608)throw new InvalidDataException("性能配置过大");
        return Data.Read<PerfConfig>(file).Validate();
    }
    internal void Save(){Validate();var path=FileName; SafeStore.LocalPath(path); Data.Save(path,this);}
    internal static string Encode(object obj)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(obj)));
    }
    internal static T Decode<T>(string line)
    {
        if(string.IsNullOrEmpty(line)||line.Length>262144)throw new InvalidDataException();
        return new JavaScriptSerializer{MaxJsonLength=196608,RecursionLimit=8}.Deserialize<T>(Encoding.UTF8.GetString(Convert.FromBase64String(line)));
    }
    internal static Color ColorOf(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
}
internal sealed class PerfReport
{
    public string[] Values=Enumerable.Repeat("—",9).ToArray();
    public string Trace="未采样",Heat="未采样",Gpu="未采样",State="等待前台游戏",Issue="";
    public string DisplayInfo="";
    public bool Visible=false;
    public int Target=0;
    internal bool Valid()
    {
        return Values!=null&&Values.Length==9&&Values.All(x=>x!=null&&x.Length<64)&&
           new[]{Trace,Heat,Gpu,State,Issue,DisplayInfo}.All(x=>x!=null&&x.Length<512)&&Target>=0;
    }
}
