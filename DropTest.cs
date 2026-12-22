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
            Check(z.Entries.Count==1 && z.Entries[0].FullName=="manifest.json","manifest-only package");
            using(var r=new StreamReader(z.Entries[0].Open()))json=r.ReadToEnd();
        }
        Invalid("payload",json,true);Invalid("unknown-version",json.Replace("\"version\": 1","\"version\": 99"),false);
        Invalid("bad-metric",json.Replace("\"fps\"","\"arbitrary.exe\""),false);
        string dll=Path.Combine(dir,"Gx.Metrics.dll");
        byte[] trusted=File.ReadAllBytes(dll);var corrupt=(byte[])trusted.Clone();corrupt[123]^=1;
        File.WriteAllBytes(dll,corrupt);
        bool refused=false;
        try{app.GetType("OptionalTool").GetMethod("Create",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);}
        catch(TargetInvocationException e){refused=e.InnerException is InvalidDataException;}
        finally{File.WriteAllBytes(dll,trusted);}
        Check(refused,"tampered fixture engine refused before load");
        Drop(f,package);
        Check(Cards(f).Length==1 && Get<ToolStripMenuItem>(f,"monitorMenu").Available,"deployed card and tray menu");
        Check(File.ReadAllBytes(installed).SequenceEqual(File.ReadAllBytes(package)) && Pid(f)==0 && !File.Exists(options),"installed manifest, still off");
        Shot(f,"after");
        Dialog("性能监测",()=>Cards(f).Single().PerformClick(),panel=>{
            var box=Tree(panel).OfType<CheckBox>().Single(q=>q.Text=="启用性能监测");
            Check(!box.Checked,"default off");
            Check(Tree(panel).OfType<CheckedListBox>().Single().CheckedIndices.Count==7,"manifest configured seven metrics");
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
        Dialog("移除扩展",()=>Cards(f).Single().ContextMenuStrip.Items[0].PerformClick(),p=>Tree(p).OfType<Button>().Single(b=>b.Text=="是").PerformClick());
        Check(Cards(f).Length==0&&Dead(id)&&!File.Exists(installed)&&File.Exists(options)&&!Get<ToolStripMenuItem>(f,"monitorMenu").Available,"remove stops sampler, keeps settings, no card or tray menu");
        Close(f);f=Open();Check(Cards(f).Length==0&&Pid(f)==0,"absent on next start");
        Drop(f,package);Check(Pid(f)==0&&Cards(f).Length==1&&File.ReadAllText(options).Contains("\"Enabled\":false"),"reinstall starts off");
        Close(f);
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
