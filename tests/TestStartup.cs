using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
class TestStartup
{
    static string root;
    static LoginStartup startup;
    static void Assert(bool ok, string name){if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+name);}
    static void Shot(Form f,string name){
        using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,new Rectangle(Point.Empty,f.Size));b.Save(Path.Combine(root,name+".png"));}
    }
    static T Field<T>(Home h,string key){return (T)typeof(Home).GetField(key, BindingFlags.NonPublic|BindingFlags.Instance).GetValue(h);}
    static void Click(MonoCheckBox box){
        typeof(MonoCheckBox).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(box,new object[]{EventArgs.Empty});
    }
    static void TestLink(string folder)
    {
        string path=Path.Combine(folder,"工具箱.lnk");
        Assert(!startup.Enabled()&&!Directory.Exists(folder),"no startup folder or shortcut created by read");
        startup.Set(true);
        Assert(File.Exists(path)&&new LoginStartup(folder).Enabled(),"enabled state survives new instance");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic link=shell.CreateShortcut(path);
        Assert((string)link.TargetPath==Application.ExecutablePath&&(string)link.Arguments=="--startup"
           &&(string)link.WorkingDirectory==Application.StartupPath,"shortcut target, argument and directory");
        startup.Set(true);
        Assert(Directory.GetFiles(folder).Length==1,"no duplicate registrations");
        startup.Set(false);startup.Set(false);
        Assert(!File.Exists(path)&&!startup.Enabled(),"disable removes owned shortcut");
        link=shell.CreateShortcut(path);link.TargetPath=Application.ExecutablePath;link.Description="其他快捷方式";link.Save();
        var original=File.ReadAllBytes(path);
        foreach(bool mode in new[]{true,false}){
            bool refused=false;
            try{startup.Set(mode);}catch(IOException){refused=true;}
            Assert(refused&&original.SequenceEqual(File.ReadAllBytes(path)),"unrelated shortcut remains intact "+mode);
        }
        File.Delete(path);
        Marshal.FinalReleaseComObject((object)link);Marshal.FinalReleaseComObject((object)shell);
        Assert(LoginStartup.Requested(new[]{"--startup"})&&!LoginStartup.Requested(new string[0])&&!LoginStartup.Requested(new[]{"--safe-open","file.gx-safe"}),"entry dispatch");
    }
    static void Run(bool hidden, bool stayHidden)
    {
        using(var wake=new System.Threading.AutoResetEvent(false))
        using(var f=new Home(hidden,wake,startup))
        using(var timer=new Timer{Interval=200})
        {
            Exception error=null;
            int count=0;
            bool everVisible=false;
            f.VisibleChanged+=(s,e)=>everVisible|=f.Visible;
            var tray=Field<NotifyIcon>(f,"tray");
            var menu=Field<ToolStripMenuItem>(f,"startupMenu");
            var box=Field<MonoCheckBox>(f,"startupBox");
            Action leave=()=>tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(x=>x.Text=="退出工具箱").PerformClick();
            timer.Tick+=(s,e)=>{
                try{
                    count++;
                    if(count==1){
                        Assert(tray.Visible&&Field<bool>(f,"audio"),"notification icon and audio monitoring loaded");
                        Assert(f.Visible==!hidden && everVisible==!hidden,"initial visibility "+(!hidden));
                        if(stayHidden){timer.Stop();leave();return;}
                        if(hidden){wake.Set();return;}
                    }
                    if(count>12)throw new Exception("failed to reveal window");
                    if(!f.Visible)return;
                    timer.Stop();
                    Assert(f.Visible&&f.IsHandleCreated&&Field<Panel>(f,"shelf").Controls.Count==5,"home ready");
                    if(hidden){
                        Assert(box.Checked&&menu.Text=="关闭开机自启动","manual relaunch displays existing window with correct state");
                        Shot(f,"after-login");
                        menu.PerformClick();
                        Assert(!box.Checked&&!startup.Enabled()&&menu.Text=="开启开机自启动","tray synchronizes checkbox");
                        f.ClientSize=new Size(750,660);f.PerformLayout();Shot(f,"narrow");
                        Assert(box.Right<=box.Parent.Controls.OfType<Button>().Single().Left,"narrow footer spacing");
                    }else{
                        Assert(!box.Checked,"default off");
                        Shot(f,"default");
                        Click(box);
                        Assert(box.Checked&&startup.Enabled()&&menu.Text=="关闭开机自启动","checkbox synchronizes tray");
                        Shot(f,"enabled");
                        Click(box);
                        Assert(!box.Checked&&!startup.Enabled(),"checkbox removes shortcut");
                        menu.PerformClick();
                        Assert(box.Checked&&startup.Enabled(),"tray adds shortcut");
                    }
                    leave();
                }catch(Exception ex){error=ex;timer.Stop();leave();}
            };
            timer.Start();
            Application.Run(f);
            if(error!=null)throw error;
            Assert(f.IsDisposed,"exit completes");
        }
    }
    [STAThread] static int Main()
    {
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            root=Path.GetFullPath(@"work\verification\startup-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            Console.WriteLine(root);
            typeof(Data).GetField("Root").SetValue(null,Path.Combine(root,"prefs"));
            string folder=Path.Combine(root,"测试启动 文件夹");
            startup=new LoginStartup(folder);
            TestLink(folder);
            Run(false,false);
            Theme.Select(true);
            Run(true,true);
            Run(true,false);
            Assert(!Directory.EnumerateFiles(folder).Any(),"no startup shortcut left in fixture");
            return 0;
        }catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
