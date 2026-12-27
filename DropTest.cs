using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Collections.Generic;

class DropTest
{
    static string dir,root,package;
    static Assembly app;
    const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    static T Get<T>(object o,string name){return (T)o.GetType().GetField(name,hidden).GetValue(o);}
    static void Check(bool flag,string label)
    {
        if(!flag)throw new Exception("FAIL "+label);
        Console.WriteLine("PASS "+label);
    }
    static IEnumerable<Control> Tree(Control c)
    {
        foreach(Control child in c.Controls){yield return child;foreach(var x in Tree(child))yield return x;}
    }
    static Button[] Cards(Form f){return Tree(f).OfType<Button>().Where(c=>c.GetType().Name=="ToolCard" && c.Text=="性能监测").ToArray();}
    static int Pid(Form f)
    {
        var m=Get<object>(f,"performance");
        if(m==null)return 0;
        var host=Get<object>(m,"host");return (int)host.GetType().GetProperty("WorkerId",hidden).GetValue(host,null);
    }
    static bool Dead(int id)
    {
        try{using(var child=Process.GetProcessById(id))return child.HasExited;}catch(ArgumentException){return true;}
    }
    static void Pump(int ms)
    {
        var clk=Stopwatch.StartNew();while(clk.ElapsedMilliseconds<ms){Application.DoEvents();System.Threading.Thread.Sleep(15);}
    }
    static void Shot(Form f,string name)
    {
        using(var b=new Bitmap(f.Width,f.Height)){
            f.DrawToBitmap(b,new Rectangle(0,0,f.Width,f.Height));
            b.Save(Path.Combine(dir,name+".png"));
        }
    }
    static void Drop(Form f,string path)
    {
        var data=new DataObject(DataFormats.FileDrop,new[]{path});
        var args=new DragEventArgs(data,0,0,0,DragDropEffects.Copy,DragDropEffects.None);
        typeof(Control).GetMethod("OnDragEnter",hidden).Invoke(f,new object[]{args});
        Check(args.Effect==DragDropEffects.Copy,"drag accepted");
        typeof(Control).GetMethod("OnDragDrop",hidden).Invoke(f,new object[]{args});
        Pump(240);
    }
    static Form Open()
    {
        var launcher=Activator.CreateInstance(app.GetType("LoginStartup"),hidden,null,new object[]{root},null);
        var f=(Form)Activator.CreateInstance(app.GetType("Home"),new object[]{false,null,launcher,null});
        f.Show();Pump(250);return f;
    }
    static void Close(Form f)
    {
        f.GetType().GetField("quitting",hidden).SetValue(f,true);f.Close();f.Dispose();
    }
    static void Dialog(string name,Action start,Action<Form> act)
    {
        bool called=false;Exception fail=null;
        using(var timer=new Timer{Interval=280})
        {
            timer.Tick+=(s,e)=>{
                var f=Application.OpenForms.Cast<Form>().Last();
                timer.Stop();
                try{Check(f.Text==name,"dialog "+f.Text);act(f);called=true;}
                catch(Exception ex){fail=ex;f.Close();}
            };
            timer.Start();start();
        }
        if(fail!=null)throw fail;
        Check(called,"handled "+name);
    }
    static void Invalid(string title,string json,bool extra)
    {
        string file=Path.Combine(dir,title+".zip");
        using(var z=ZipFile.Open(file,ZipArchiveMode.Create))
        {
            using(var w=new StreamWriter(z.CreateEntry("manifest.json").Open()))w.Write(json);
            if(extra)z.CreateEntry("arbitrary.dll");
        }
        bool rejected=false;
        try{app.GetType("Package").GetMethod("Load").Invoke(null,new object[]{file});}
        catch(TargetInvocationException ex){rejected=ex.InnerException is InvalidDataException;}
        Check(rejected,title+" rejected");
    }
    static void Run()
    {
        string installed=Path.Combine(root,@"features\performance.zip");
        string options=Path.Combine(root,@"performance\options.json");
        var f=Open();
        Check(Cards(f).Length==0 && Get<object>(f,"performance")==null && !Get<ToolStripMenuItem>(f,"monitorMenu").Available,"before: no optional card, menu, worker");
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name=="Gx.Metrics"),"module not loaded");
        Check(!Directory.Exists(Path.Combine(root,"performance")),"no settings created");
        Shot(f,"before");
        string json;
        using(var z=ZipFile.OpenRead(package)){
            Check(z.Entries.Count==3 && z.GetEntry("signature.bin")!=null && z.GetEntry("Gx.Metrics.dll")!=null,"signed bundle");
            using(var r=new StreamReader(z.Entries[0].Open()))json=r.ReadToEnd();
        }
        Invalid("payload",json,true);Invalid("unknown-version",json.Replace("\"version\": 5","\"version\": 99"),false);
        Invalid("bad-metric",json.Replace("\"fps\"","\"arbitrary.exe\""),false);
        string dll=Path.Combine(dir,"Gx.Metrics.dll");
        byte[] trusted=File.ReadAllBytes(dll);var corrupt=(byte[])trusted.Clone();corrupt[123]^=1;
        File.WriteAllBytes(dll,corrupt);
        bool refused=false;
        try{app.GetType("OptionalTool").GetMethod("Create",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);}
        catch(TargetInvocationException e){refused=e.InnerException is InvalidDataException;}
        finally{File.WriteAllBytes(dll,trusted);}
        Check(refused,"tampered fixture engine refused before load");
        foreach(var part in new[]{"manifest.json","Gx.Metrics.dll","signature.bin","extra"}){
            var bad=Path.Combine(dir,"test-"+part+".zip");
            File.Copy(package,bad);
            using(var z=ZipFile.Open(bad,ZipArchiveMode.Update)){
                if(part=="extra")z.CreateEntry("extra.txt");
                else using(var s=z.GetEntry(part).Open()){int b=s.ReadByte();s.Position=0;s.WriteByte((byte)(b^1));}
            }
            bool denied=false;
            try{app.GetType("SignedMetrics").GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{File.ReadAllBytes(bad)});}
            catch(TargetInvocationException ex){denied=ex.InnerException is InvalidDataException;}
            Check(denied,"reject changes to "+part);
        }
        string prior=Path.Combine(dir,"v3.zip");
        using(var z=ZipFile.Open(prior,ZipArchiveMode.Create))
        using(var stream=new StreamWriter(z.CreateEntry("manifest.json").Open()))
            stream.Write(json.Replace("\"version\": 5","\"version\": 3"));
        Drop(f,prior);
        Check(File.ReadAllBytes(installed).SequenceEqual(File.ReadAllBytes(prior)),"v3 compatible");
        string v4=Path.Combine(dir,"v4.zip");
        if(File.Exists(v4)){
            Drop(f,v4);
            Check(File.ReadAllBytes(installed).SequenceEqual(File.ReadAllBytes(v4)),"real v4 deployed");
        }
        File.WriteAllBytes(dll,corrupt);
        string v3Settings="{\"Enabled\":false,\"Alpha\":91}";
        Directory.CreateDirectory(Path.GetDirectoryName(options));File.WriteAllText(options,v3Settings);
        Drop(f,package);
        Check(File.ReadAllText(options)==v3Settings,"upgrade preserved saved preferences");
        Check(File.ReadAllBytes(installed).SequenceEqual(File.ReadAllBytes(package)),"upgrade to v5 in place");
        Check(Cards(f).Length==1 && Get<ToolStripMenuItem>(f,"monitorMenu").Available,"deployed card and tray menu");
        Check(File.ReadAllBytes(installed).SequenceEqual(File.ReadAllBytes(package)) && Pid(f)==0 && File.Exists(options),"installed signed package, still off");
        Shot(f,"after");
        Dialog("性能监测",()=>Cards(f).Single().PerformClick(),panel=>{
            var box=Tree(panel).OfType<CheckBox>().Single(q=>q.Text=="启用性能监测");
            Check(!box.Checked,"default off");Check(Tree(panel).OfType<NumericUpDown>().Any(n=>n.Value==91),"old opacity loaded");
            var clear=Tree(panel).OfType<CheckBox>().Single(q=>q.Text=="透明背景");
            var paper=Tree(panel).OfType<Button>().Single(q=>q.Text=="背景色");
            Check(!clear.Checked&&paper.Enabled,"solid by default");
            clear.Checked=true;
            Check(!paper.Enabled,"background picker disabled");
            clear.Checked=false;Check(paper.Enabled,"picker restored");
            var outline=Tree(panel).OfType<CheckBox>().Single(q=>q.Text=="文字描边");
            Check(outline.Checked&&!outline.Enabled,"old settings default to outline for transparent background only");
            clear.Checked=true;Check(outline.Enabled,"outline available");
            panel.Refresh();Shot(panel,"outline");
            outline.Checked=false;clear.Checked=false;clear.Checked=true;
            Check(!outline.Checked,"outline preference retained");
            panel.Refresh();Shot(panel,"transparent");
            Check(Tree(panel).OfType<CheckedListBox>().Single().CheckedIndices.Count==7,"manifest configured seven metrics");
            Tree(panel).OfType<Button>().Single(b=>b.Text=="显示模式").PerformClick();
            Check(Tree(panel).OfType<Button>().Any(b=>b.Text=="测试显示 5 秒"&&b.Visible),"display tab");
            Shot(panel,"modes");
            Tree(panel).OfType<Button>().Single(b=>b.Text=="游戏识别").PerformClick();
            Shot(panel,"rules");
            Check(Tree(panel).OfType<Button>().Any(b=>b.Text=="切换自动无边框"&&b.Visible),"rule toggle");
            DisplayChecks(Get<object>(f,"performance").GetType().Assembly);
            box.Checked=true;
            Tree(panel).OfType<Button>().Single(b=>b.Text=="保存设置" && b.Visible).PerformClick();
            panel.Close();
        });
        Pump(3100);
        int id=Pid(f);
        Check(id!=0 && !Dead(id),"sampler started");
        var host=Get<object>(Get<object>(f,"performance"),"host");
        var values=Get<string[]>(Get<object>(host,"Last"),"Values");
        Check(values[7]!="—","live sensor memory "+values[7]);
        Drop(f,package);Check(Cards(f).Length==1 && Pid(f)==id,"repeat drop preserves active sampler");
        Close(f);Check(Dead(id),"sampler stopped with host");
        f=Open();Pump(1900);id=Pid(f);
        Check(Cards(f).Length==1&&id>0&&!Dead(id),"restored after reopening");
        Dialog("性能监测",()=>Cards(f).Single().PerformClick(),panel=>{
            Check(Tree(panel).OfType<CheckBox>().Single(q=>q.Text=="透明背景").Checked,"transparency persisted");
            Check(!Tree(panel).OfType<CheckBox>().Single(q=>q.Text=="文字描边").Checked,"outline off persisted");
            panel.Close();
        });
        Dialog("移除扩展",()=>Cards(f).Single().ContextMenuStrip.Items[0].PerformClick(),p=>Tree(p).OfType<Button>().Single(b=>b.Text=="是").PerformClick());
        Check(Cards(f).Length==0&&Dead(id)&&!File.Exists(installed)&&File.Exists(options)&&!Get<ToolStripMenuItem>(f,"monitorMenu").Available,"remove stops sampler, keeps settings, no card or tray menu");
        Close(f);f=Open();Check(Cards(f).Length==0&&Pid(f)==0,"absent on next start");
        Drop(f,package);Check(Pid(f)==0&&Cards(f).Length==1&&File.ReadAllText(options).Contains("\"Enabled\":false"),"reinstall starts off");
        Close(f);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetLayeredWindowAttributes(IntPtr h,out uint color,out byte alpha,out uint flags);
    static void DisplayChecks(Assembly a){
        Check(a==((Type)app.GetType("OptionalTool").GetField("active",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)).Assembly,"using signed engine");
        var c=a.GetType("PerfConfig");
        var cfg=Activator.CreateInstance(c,true);
        var path=Application.ExecutablePath;
        var inc=c.GetField("Include");var fit=c.GetField("Borderless");
        Check(((string[])fit.GetValue(cfg)).Length==0,"legacy defaults preserve normal window");
        inc.SetValue(cfg,new[]{path});fit.SetValue(cfg,new[]{path});
        c.GetMethod("Validate",hidden).Invoke(cfg,null);
        var t=a.GetType("GameFit");
        using(var w=new Form{StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(100,110,480,320)})
        using(var x=(IDisposable)Activator.CreateInstance(t,true)){
            var hwnd=w.Handle;var old=w.Bounds;Console.WriteLine("before="+old);int pid=Process.GetCurrentProcess().Id;
            var apply=t.GetMethod("FitWindow",hidden);var update=t.GetMethod("Update",hidden);
            update.Invoke(x,new object[]{cfg,hwnd,pid,path,true});
            Check(w.Bounds==old&&Get<string>(x,"Note").Contains("独占"),"exclusive state reported without changing game");
            apply.Invoke(x,new object[]{hwnd,pid+1,path});
            Check(w.Bounds==old,"foreign pid refused");
            var screen=Screen.FromHandle(hwnd).Bounds;
            apply.Invoke(x,new object[]{hwnd,pid,path});
            Check(w.Bounds==screen && w.ClientSize==screen.Size,"borderless fills monitor");
            fit.SetValue(cfg,new string[0]);
            update.Invoke(x,new object[]{cfg,IntPtr.Zero,0,"",false});
            Console.WriteLine("first="+w.Bounds);Check(w.Bounds==old&&w.ClientSize.Width<w.Width,"rule removal restores geometry and frame");
            apply.Invoke(x,new object[]{hwnd,pid,path});x.Dispose();
            Console.WriteLine("old="+old+" after="+w.Bounds+" note="+Get<string>(x,"Note"));Check(w.Bounds==old,"dispose restores geometry");
            for(int i=0;i<12;i++){
                apply.Invoke(x,new object[]{hwnd,pid,path});
                if(w.Bounds!=screen)throw new Exception("fit loop");
                x.Dispose();
                if(w.Bounds!=old)throw new Exception("restore loop");
            }
            Check(true,"12 repeated restore cycles");
        }
        var overlay=a.GetType("PerfOverlay");
        foreach(int val in new[]{100,99,83,25}){
            c.GetField("Alpha").SetValue(cfg,val);
            using(var w=(Form)Activator.CreateInstance(overlay,hidden,null,new object[]{cfg},null)){
                byte alpha;uint flags,color;
                Check(GetLayeredWindowAttributes(w.Handle,out color,out alpha,out flags)&&Math.Abs(alpha-255*val/100.0)<1,"opacity "+val);
                c.GetField("Alpha").SetValue(cfg,100);
                overlay.GetMethod("Style",hidden).Invoke(w,new object[]{cfg});
                Check(GetLayeredWindowAttributes(w.Handle,out color,out alpha,out flags)&&alpha==255,"live switch to 100 from "+val);
                var clear=Activator.CreateInstance(c,true);
                c.GetField("Alpha").SetValue(clear,val);
                c.GetField("TransparentBackground").SetValue(clear,true);
                overlay.GetMethod("Style",hidden).Invoke(w,new[]{clear});
                var rect=new Rectangle(-5000,-5000,220,195);
                using(var b=(Bitmap)overlay.GetMethod("RenderLayer",hidden).Invoke(w,new object[]{rect.Size})){
                    int empty=0,solid=0,partial=0;
                    for(int y=0;y<b.Height;y++)for(int i=0;i<b.Width;i++){
                        byte a1=b.GetPixel(i,y).A;
                        if(a1==0)empty++;else if(a1==255)solid++;else partial++;
                    }
                    Check(empty>b.Width*b.Height*.75 && solid>10 && partial>20 && b.GetPixel(0,0).A==0,"clear pixels and antialiased text "+val);
                    c.GetField("TextOutline").SetValue(clear,false);
                    using(var plain=(Bitmap)overlay.GetMethod("RenderLayer",hidden).Invoke(w,new object[]{rect.Size})){
                        int removed=0,text=0,dark=0;
                        for(int y=0;y<plain.Height;y++)for(int i=0;i<plain.Width;i++){
                            var px=plain.GetPixel(i,y);
                            if(px.A==0&&b.GetPixel(i,y).A>0)removed++;
                            if(px.A>128){text++;if(px.R<240||px.G<240||px.B<240)dark++;}
                        }
                        Check(removed>30&&text>30&&dark==0,"plain white text without dark edge "+val);
                    }
                }
                Check((bool)overlay.GetMethod("PresentLayer",hidden).Invoke(w,new object[]{rect}),"Windows per-pixel surface "+val);
                overlay.GetMethod("Style",hidden).Invoke(w,new[]{cfg});
                Check(GetLayeredWindowAttributes(w.Handle,out color,out alpha,out flags)&&alpha==255,"solid restored "+val);
            }
        }
    }
    [STAThread]static int Main(string[] args)
    {
        try
        {
            dir=Application.StartupPath;
            if(!Path.GetFileName(dir).StartsWith("测试 "))return 9;
            root=Path.Combine(dir,"profile");
            package=Path.Combine(dir,"性能监测.zip");
            app=Assembly.LoadFrom(Path.Combine(dir,"工具箱.exe"));
            app.GetType("Data").GetField("Root").SetValue(null,root);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length>0)
            {
                if(args[0]!="--performance-worker")return 3;
                app.GetType("OptionalTool").GetMethod("Handle",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{args});
                return Environment.ExitCode;
            }
            Run();return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
