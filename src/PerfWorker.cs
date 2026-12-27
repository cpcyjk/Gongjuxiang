using System;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.IO;

internal static class GameWindow
{
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int L,T,R,B;}
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w,out int id);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w,out Rect r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w,ref Point p);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr w,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr w,int attr,out int value,int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint flags,bool inherit,int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h,uint flags,StringBuilder name,ref int len);
    static readonly string[] excluded={"explorer","shellexperiencehost","startmenuexperiencehost","searchhost","searchapp","applicationframehost","dwm","taskmgr","textinputhost","systemsettings","lockapp","widgets","gamebar","gamebarftserver","msedge","msedgewebview2","chrome","firefox","opera","brave","vivaldi","iexplore","browser","arc","qqbrowser","360se","360chrome","potplayermini64","potplayermini","vlc","wmplayer","mpv","mpc-hc64","mpc-be64","moviesandtv","microsoft.media.player","mediaplayer","video.ui","bilibili","photos","steamwebhelper","discord","code","teams","ms-teams","wechat","weixin","qq","windowsTerminal","powerpnt","winword","excel","devenv","obs64","codex"};
    static int cached=-1;
    static string path="";
    internal static bool Blocked;
    internal static string CurrentPath {get{return path;}}
    internal static float Scale(IntPtr window)
    {
        try
        {
            uint x,y;
            if(GetDpiForMonitor(MonitorFromWindow(window,2),0,out x,out y)==0&&x>=72)return x/96f;
            return Math.Max(1,GetDpiForWindow(window)/96f);
        }catch(Exception){return 1;}
    }
    internal static int Find(int owner,int self,PerfConfig cfg,out IntPtr window,out Rectangle area,out bool included)
    {
        area=Rectangle.Empty;included=false;Blocked=false;
        window=GetForegroundWindow();int pid,cloaked;
        if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid<=4||pid==owner||pid==self||
           IsIconic(window)||!IsWindowVisible(window)||(DwmGetWindowAttribute(window,14,out cloaked,4)==0&&cloaked!=0))
        {cached=-1;return 0;}
        if(pid!=cached)
        {
            path=""; var h=OpenProcess(0x1000,false,pid);
            if(h==IntPtr.Zero)return 0;
            try
            {
                int n=2048;var b=new StringBuilder(n);
                if(!QueryFullProcessImageNameW(h,0,b,ref n))return 0;
                path=b.ToString();cached=pid;
            }finally{CloseHandle(h);}
        }
        if(!PerfConfig.LocalExe(path)||string.Equals(path,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase)||
            (Blocked=cfg.Exclude.Contains(path,StringComparer.OrdinalIgnoreCase)))return 0;
        included=cfg.Include.Contains(path,StringComparer.OrdinalIgnoreCase);
        if(!included && excluded.Contains(Path.GetFileNameWithoutExtension(path),StringComparer.OrdinalIgnoreCase))return 0;
        Rect r;Point p=new Point();
        if(!GetClientRect(window,out r)||!ClientToScreen(window,ref p)||r.R< (included?200:480)||r.B<(included?100:270))return 0;
        area=new Rectangle(p.X,p.Y,r.R,r.B);
        return pid;
    }
}
internal static class Hud
{
    internal static Size Measure(PerfConfig c,float scale)
    {
        var unit=c.Size*scale;
        return new Size((int)Math.Ceiling(unit*17.8),(int)Math.Ceiling(unit*(.95+1.86*c.Show.Count(b=>b))));
    }
    internal static void Draw(Graphics g,Rectangle r,PerfConfig c,PerfReport d,float scale)
    {
        float u=scale*c.Size;
        using(var bg=new SolidBrush(PerfConfig.ColorOf(c.Paper)))
        using(var fg=new SolidBrush(PerfConfig.ColorOf(c.Ink)))
        using(var dim=new SolidBrush(Color.FromArgb(205,fg.Color)))
        using(var font=new Font("Microsoft YaHei UI",u,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var numbers=new Font("Consolas",u*1.19f,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var near=new StringFormat{LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
        using(var far=new StringFormat{Alignment=StringAlignment.Far,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
        {
            if(!c.TransparentBackground)g.FillRectangle(bg,r);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            float y=r.Y+u*.45f;
            foreach(int i in c.Order)
            {
                if(!c.Show[i])continue;
                var line=new RectangleF(r.X+u*.72f,y,r.Width-u*1.44f,u*1.86f);
                if(c.TransparentBackground && c.TextOutline){
                    var ink=fg.Color;
                    var outline=ink.R*299+ink.G*587+ink.B*114>=140000?Color.Black:Color.White;
                    float radius=Math.Max(1f,scale*.8f);
                    using(var edge=new SolidBrush(Color.FromArgb(190,outline))){
                        for(int j=0;j<8;j++){
                            double angle=j*Math.PI/4;
                            var offset=line;offset.Offset(radius*(float)Math.Cos(angle),radius*(float)Math.Sin(angle));
                            g.DrawString(PerfConfig.Labels[i],font,edge,offset,near);
                            g.DrawString(d.Values[i],numbers,edge,offset,far);
                        }
                    }
                }
                g.DrawString(PerfConfig.Labels[i],font,c.TransparentBackground?fg:dim,line,near);
                g.DrawString(d.Values[i],numbers,fg,line,far);
                y+=u*1.86f;
            }
        }
    }
}
internal sealed class PerfOverlay : Form
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams
    {
        get{var c=base.CreateParams;c.ExStyle|=0x080800A0;return c;} // layered, transparent, tool, no activate
    }
    protected override void WndProc(ref Message msg)
    {
        if(msg.Msg==0x84){msg.Result=new IntPtr(-1);return;}
        if(msg.Msg==0x21){msg.Result=new IntPtr(3);return;}
        base.WndProc(ref msg);
    }
    PerfConfig cfg;
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint color,byte alpha,uint flags);
    void ApplyAlpha(){
        if(IsHandleCreated&&!cfg.TransparentBackground)SetLayeredWindowAttributes(Handle,0,(byte)Math.Round(cfg.Alpha*2.55),2);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(cfg!=null)ApplyAlpha();}
    internal void Style(PerfConfig next){
        bool reset=cfg.TransparentBackground!=next.TransparentBackground;
        if(reset)Hide();
        cfg=next;BackColor=PerfConfig.ColorOf(cfg.Paper);
        // A window that has used constant alpha needs a fresh layered handle.
        if(reset && IsHandleCreated)RecreateHandle();
        ApplyAlpha();Invalidate();
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Blend { public byte op,flags,alpha,format; }
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref Point where,ref Size size,IntPtr src,ref Point from,uint key,ref Blend blend,uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    internal Bitmap RenderLayer(Size size){
        var b=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        try{
            using(var g=Graphics.FromImage(b)){
                g.Clear(Color.Transparent);
                Hud.Draw(g,new Rectangle(Point.Empty,size),cfg,sample,scale);
            }
            return b;
        }catch{b.Dispose();throw;}
    }
    internal bool PresentLayer(Rectangle pos){
        Point where=pos.Location,from=Point.Empty;Size size=pos.Size;
        var blend=new Blend{alpha=(byte)Math.Round(cfg.Alpha*2.55),format=1};
        using(var b=RenderLayer(size)){
            IntPtr dc=CreateCompatibleDC(IntPtr.Zero),bmp=IntPtr.Zero,prior=IntPtr.Zero;
            try{
                if(dc==IntPtr.Zero)return false;
                bmp=b.GetHbitmap(Color.FromArgb(0));
                prior=SelectObject(dc,bmp);
                if(prior==IntPtr.Zero||prior==new IntPtr(-1))return false;
                return UpdateLayeredWindow(Handle,IntPtr.Zero,ref where,ref size,dc,ref from,0,ref blend,2);
            }finally{
                if(prior!=IntPtr.Zero&&prior!=new IntPtr(-1))SelectObject(dc,prior);
                if(bmp!=IntPtr.Zero)DeleteObject(bmp);
                if(dc!=IntPtr.Zero)DeleteDC(dc);
            }
        }
    }
    PerfReport sample=new PerfReport();
    float scale=1;
    internal PerfOverlay(PerfConfig c)
    {
        cfg=c;ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;StartPosition=FormStartPosition.Manual;BackColor=PerfConfig.ColorOf(c.Paper);
        TopMost=true;Text="工具箱 · 帧率监测";
    }
    protected override void OnPaintBackground(PaintEventArgs e){if(!cfg.TransparentBackground)base.OnPaintBackground(e);}
    protected override void OnPaint(PaintEventArgs e){if(!cfg.TransparentBackground)Hud.Draw(e.Graphics,ClientRectangle,cfg,sample,scale);}
    internal void Place(IntPtr target,Rectangle area,PerfReport snapshot)
    {
        float next=GameWindow.Scale(target);
        var size=Hud.Measure(cfg,next);
        if(size.Width>area.Width||size.Height>area.Height){Hide();return;}
        int x=Math.Min(area.Width-size.Width,(int)(cfg.X*next)),y=Math.Min(area.Height-size.Height,(int)(cfg.Y*next));
        var pos=new Rectangle(area.Left+((cfg.Corner&1)==0?x:area.Width-size.Width-x),area.Top+(cfg.Corner<2?y:area.Height-size.Height-y),size.Width,size.Height);
        bool dirty=sample!=snapshot||scale!=next;scale=next;sample=snapshot;
        if(target!=GameWindow.GetForegroundWindow()){Hide();return;}
        if(cfg.TransparentBackground){
            if(!Visible||dirty||Bounds!=pos){
                if(!Visible)Bounds=pos;
                if(!PresentLayer(pos)){Hide();return;}
                if(!Visible)Show();
                SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x0013);
            }
            return;
        }
        if(!Visible){Bounds=pos;Show();}
        if(Bounds!=pos||dirty)SetWindowPos(Handle,new IntPtr(-1),pos.X,pos.Y,size.Width,size.Height,0x0010);
        if(dirty)Invalidate();
    }
}
internal sealed class PerfWorker
{
    internal const string Arg="--performance-worker";
    [DllImport("kernel32.dll")]static extern IntPtr GetStdHandle(int n);
    [DllImport("kernel32.dll")]static extern bool GetNamedPipeServerProcessId(IntPtr h,out int pid);
    [DllImport("kernel32.dll")]static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll")]static extern uint SetErrorMode(uint flags);
    internal static int Start()
    {
        try
        {
            SetErrorMode(3);SetDefaultDllDirectories(0x800);
            int owner;
            if(!Console.IsInputRedirected||!Console.IsOutputRedirected||!GetNamedPipeServerProcessId(GetStdHandle(-10),out owner))return 2;
            using(var parent=Process.GetProcessById(owner))
            {
                if(!string.Equals(parent.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return 2;
                var line=Console.ReadLine();Guid token;
                if(line==null||line.Length<34||!Guid.TryParseExact(line.Substring(0,32),"N",out token)||token==Guid.Empty)return 2;
                var config=PerfConfig.Decode<PerfConfig>(line.Substring(32)).Validate();
                if(!config.Enabled)return 2;
                var worker=new PerfWorker();
                worker.Run(parent,config,token);
            }
            return 0;
        }
        catch(Exception){return 3;}
    }
    readonly Sensors sensors=new Sensors();
    volatile bool done;
    PerfConfig updated;
    readonly FrameBridge bridge=new FrameBridge();

    int pid,ownerId,selfId;
    long rendered,reported,active,checkedAt,started=Stopwatch.GetTimestamp();
    bool activity;
    PerfReport current;
    PerfConfig cfg;
    IntPtr target;
    PresentTrace trace;
    PerfOverlay overlay;
    readonly GameFit fit=new GameFit();
    long lastFit;
    internal static double Age(long stamp){return stamp==0?double.PositiveInfinity:(Stopwatch.GetTimestamp()-stamp)*1000d/Stopwatch.Frequency;}
    void Run(Process owner,PerfConfig options,Guid token)
    {
        ownerId=owner.Id;selfId=Process.GetCurrentProcess().Id;cfg=options;
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var hardware=new System.Threading.Thread(()=>{try{sensors.Run();}catch(Exception){done=true;}}){IsBackground=true};
        new System.Threading.Thread(()=>{
            try
            {
                string command;
                while((command=Console.ReadLine())!=null)
                {
                    if(command=="authorize"){if(trace!=null && !trace.Ready)bridge.Request();}
                    else if(command.StartsWith("options ",StringComparison.Ordinal))
                    {
                        var incoming=PerfConfig.Decode<PerfConfig>(command.Substring(8)).Validate();
                        if(!incoming.Enabled)break;
                        System.Threading.Interlocked.Exchange(ref updated,incoming);
                    }
                    else break;
                }
            }catch(Exception){}
            done=true;
        }){IsBackground=true}.Start();
        hardware.Start();
        using(bridge)
        using(trace=new PresentTrace(token))
        using(overlay=new PerfOverlay(options))
        using(var timer=new Timer{Interval=110})
        {
            timer.Tick+=(s,e)=>{
                if(done||owner.HasExited){timer.Stop();Application.ExitThread();return;}
                Tick();
            };
            timer.Start();
            try{Application.Run();}
            finally{fit.Dispose();overlay.Hide();sensors.Stop=true;hardware.Join(900);}
        }
    }
    static string Print(double n,string unit){return double.IsNaN(n)?"—":n.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+unit;}
    static string Ram(double used,double total)
    {
        return double.IsNaN(used)||double.IsNaN(total)?"—":string.Format(System.Globalization.CultureInfo.InvariantCulture,"{0:0.0}/{1:0.#} GiB",used/1073741824,total/1073741824);
    }
    PerfReport Snapshot(Sample s,bool fresh,double[] frames)
    {
        var d=new PerfReport{Trace=bridge.Status??trace.Status,Target=pid,Gpu=s.Gpu,Issue=s.Error};
        var v=d.Values;
        if(frames!=null){v[0]=Print(frames[0],"");v[1]=Print(frames[1]," ms");v[2]=Print(frames[2],"");}
        if(fresh)
        {
            v[3]=Print(s.Cpu,"%");v[5]=Print(s.Load,"%");v[6]=Print(s.GpuC," °C");
            v[7]=Ram(s.Used,s.Total);v[8]=Ram(s.Video,s.Capacity);
            if(!s.Counters)d.Issue+=" 3D 引擎计数器不可用";
        }
        else d.Issue=s.Time==0?"正在读取硬件":"硬件数据已过期";
        var t=sensors.CpuTemp;d.Heat=t.Reason;
        if(Age(t.Stamp)<=3000)v[4]=Print(t.Value," °C");
        else if(t.Stamp!=0)d.Heat="温度已过期";
        return d;
    }
    void Tick()
    {
        var change=System.Threading.Interlocked.Exchange(ref updated,null);
        if(change!=null){cfg=change;fit.Reset();overlay.Style(cfg);target=IntPtr.Zero;rendered=checkedAt=0;}
        IntPtr w;Rectangle r;bool include;
        int next=GameWindow.Find(ownerId,selfId,cfg,out w,out r,out include);
        bool changed=pid!=next||target!=w;
        if(changed||Age(lastFit)>=650){
            lastFit=Stopwatch.GetTimestamp();
            fit.Update(cfg,w,next,next>0?GameWindow.CurrentPath:"",next>0 && GameFit.Exclusive());
        }
        if(changed)
        {
            overlay.Hide();active=checkedAt=rendered=0;pid=next;target=w;
            sensors.Pid=pid;bridge.Target=pid;trace.Target(pid);
        }
        var s=sensors.Last;bool fresh=Age(s.Time)<=3000;
        if(changed||Age(checkedAt)>=250)
        {
            var frames=pid==0?null:bridge.Ready?bridge.Read(pid):trace.ReadFrames();
            if(changed||Age(rendered)>=cfg.Refresh||current==null||(!fresh && current.Values[7]!="—")||(Age(sensors.CpuTemp.Stamp)>3000 && current.Values[4]!="—")||(frames!=null&&current.Values[0]=="—")||(frames==null&&current.Values[0]!="—"))
            {current=Snapshot(s,fresh,frames);rendered=Stopwatch.GetTimestamp();}
            bool video=s.Pid==pid&&fresh&&s.VideoDecode>.2;
            bool gpu=s.Pid==pid&&fresh&&s.ThreeD>=.10;
            if(pid>0 && (include || (!video && ((frames!=null&&frames[0]>=10)||gpu))))
                active=Stopwatch.GetTimestamp();
            activity=pid>0 && (include||(cfg.DisplayMode==0&&!video&&Age(active)<1250));
            checkedAt=Stopwatch.GetTimestamp();
        }
        bool desktop=cfg.DisplayMode==2 && !activity && !GameWindow.Blocked;
        if(activity && pid>0)overlay.Place(target,r,current);
        else if(desktop && w!=IntPtr.Zero)overlay.Place(w,Screen.FromHandle(w).Bounds,current);
        else if(overlay.Visible)overlay.Hide();
        if(changed||current.Visible!=overlay.Visible||Age(reported)>=Math.Min(cfg.Refresh,1000))
        {
            current.Visible=overlay.Visible;
            current.DisplayInfo=fit.Note;
            current.State=desktop?"始终显示":overlay.Visible?(include?"包含规则生效":current.Values[0]!="—"?"检测到帧提交":"检测到前台 3D 活动"):"等待前台游戏";
            Console.WriteLine(PerfConfig.Encode(current));Console.Out.Flush();
            reported=Stopwatch.GetTimestamp();
        }
        if(Age(s.Time==0?started:s.Time)>15000)done=true;
    }
}
