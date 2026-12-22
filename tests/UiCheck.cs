using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using System.Diagnostics;
using System.Collections.Generic;
class UiCheck
{
    static string root;
    static IEnumerable<Control> Tree(Control c)
    {
        foreach(Control n in c.Controls)
        {
            yield return n;
            foreach(var q in Tree(n))yield return q;
        }
    }
    static void Shot(Form f,string name)
    {
        using(var b=new Bitmap(f.Width,f.Height)){
            f.DrawToBitmap(b,new Rectangle(0,0,f.Width,f.Height));
            b.Save(Path.Combine(root,name+".png"));
        }
    }
    static Button Btn(Form f,string name){return Tree(f).OfType<Button>().First(x=>x.Text==name&&x.Visible);}
    static void Check(bool yes,string title){if(!yes)throw new Exception(title);Console.WriteLine("PASS "+title);}
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==1&&args[0]==PerfWorker.Arg)return PerfWorker.Start();
        try
        {
            root=Path.GetFullPath(Path.Combine(Application.StartupPath,"..","UI-"+Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(root);Console.WriteLine(root);
            typeof(Data).GetField("Root").SetValue(null,Path.Combine(root,"profile"));
            Check(Data.Root.StartsWith(root),"isolated");
            Check(!PerfConfig.Load().Enabled,"default off");
            var login=new LoginStartup(Path.Combine(root,"startup"));
            using(var home=new Home(false,null,login,null)){
                home.Show(); Application.DoEvents();
                var cards=Tree(home).OfType<ToolCard>().ToList();
                var card=cards.Single(x=>x.Text=="性能监测");
                Check(cards.Count==5 && cards.All(x=>x.Visible),"five available tools");
                Check(!File.Exists(Path.Combine(Data.Root,"performance","options.json")),"no implicit enable");
                Shot(home,"home");
                var host=(PerfHost)typeof(Home).GetField("performance",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(home);
                Exception failure=null; int stage=0;
                using(var timer=new Timer{Interval=420})
                {
                    timer.Tick+=(s,e)=>{
                        Form f=Application.OpenForms.Cast<Form>().LastOrDefault();
                        if(f==null||f==home)return;
                        try{
                            if(f.Name!="MonitorPanel")throw new Exception("unexpected "+f.Text);
                            switch(stage++){
                              case 0:Shot(f,"light");Btn(f,"下移").PerformClick();Tree(f).OfType<MonoCheckBox>().Single().Checked=true; Btn(f,"保存设置").PerformClick();break;
                              case 1:Check(PerfConfig.Load().Order[0]==1&&PerfConfig.Load().Enabled,"persist order and on/off");
                                    int id=host.WorkerId;Btn(f,"上移").PerformClick();Btn(f,"保存设置").PerformClick();
                                    Check(id>0&&id==host.WorkerId&&PerfConfig.Load().Order[0]==0,"live update same worker");
                                    Theme.Select(true);Btn(f,"游戏识别").PerformClick();break;
                              case 2:Shot(f,"rules");Btn(f,"传感器诊断").PerformClick();break;
                              case 3:case 4:case 5:case 6:break;
                              case 7:Shot(f,"diagnostics");Check(host.LastAt>0 && host.Last.Values[7]!="—","real hardware "+host.Status+" "+host.Last.Gpu);Btn(f,"悬浮窗").PerformClick();break;
                              case 8:Shot(f,"dark");Tree(f).OfType<MonoCheckBox>().Single().Checked=false;Btn(f,"保存设置").PerformClick();break;
                              case 9:Check(!PerfConfig.Load().Enabled&&host.WorkerId==0,"monitor off");Btn(f,"关闭").PerformClick();break;
                            }
                        }catch(Exception ex){failure=ex;f.Close();}
                    };
                    timer.Start();card.PerformClick();timer.Stop();
                }
                if(failure!=null)throw failure;
                Check(stage==10,"navigation and save");
                Theme.Select(false);
                string source=Path.Combine(Application.StartupPath,"examples","temperature.zip");
                var data=new DataObject(DataFormats.FileDrop,new[]{source});
                var da=new DragEventArgs(data,0,0,0,DragDropEffects.Copy,DragDropEffects.None);
                typeof(Control).GetMethod("OnDragEnter",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(home,new object[]{da});
                Check(da.Effect==DragDropEffects.Copy,"accept example zip");
                typeof(Control).GetMethod("OnDragDrop",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(home,new object[]{da});
                Application.DoEvents();
                Check(Tree(home).OfType<ToolCard>().Count()==6,"installed example");Shot(home,"six");
                typeof(Home).GetField("quitting",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(home,true);home.Close();
            }
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
