using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;
using System.Drawing;
class TestRestore
{
 static string test;
 const string pw="Test-only-123-软件";
 static void Check(bool ok,string message){if(!ok)throw new Exception("FAIL "+message); Console.WriteLine("PASS "+message);}
 static void Reject<T>(Action a,string label) where T:Exception {try {a();}catch(T){Console.WriteLine("PASS "+label);return;} throw new Exception("not rejected "+label);}
 static void Shot(Form f,string name){using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,new Rectangle(Point.Empty,f.Size));b.Save(Path.Combine(test,name+".png"));}}
 static void TestUI(bool abort){
   bool done=false;
   int prompts=0, reviews=0;
   Exception failure=null;
   using(var tim=new Timer{Interval=150}){
     tim.Tick+=(s,e)=>{
       var f=Application.OpenForms.Cast<Form>().LastOrDefault(); if(f==null || !f.Visible || !f.Enabled)return;
       try {
         string action;
         if(f.Text=="安全卸载工具箱"){Shot(f,"prompt");action=abort?"取消":"验证并检查";prompts++;}
         else if(f.Text=="卸载前验证保险箱密码"){f.Controls.OfType<TextBox>().Single().Text=pw;action="验证";}
         else if(f.Text=="核对还原位置"){Shot(f,"review");action="还原并卸载";reviews++;}
         else if(f.Text.StartsWith("正在")) return;
         else throw new Exception(f.Text+" "+string.Join(" ",f.Controls.OfType<Label>().Select(x=>x.Text)));
         var btn=f.Controls.OfType<Button>().Single(x=>x.Text==action);
         if(!btn.Enabled)throw new Exception("disabled "+action+string.Join(" ",f.Controls.OfType<Label>().Select(x=>x.Text)));
         btn.PerformClick();
       }catch(Exception ex){failure=ex; f.Close();}
     };
     tim.Start();
     using(Uninstall.ShellLease(true)){
       Reject<IOException>(()=>Uninstall.ShellLease(false).Dispose(),"concurrent shell operation rejected");
       SafeStore.Exclusive(()=>{
          bool result=UninstallUI.Run(batch=>{batch.RequireComplete(); Uninstall.RemoveMarkers(batch); done=true;});
          if(failure!=null)throw failure;
          Check(prompts==1 && reviews==(abort?0:1) && result==!abort && done==!abort,abort?"popup cancellation":"prompt -> password -> review -> restore -> verification -> simulated commit");
       });
     }
   }
 }
 [STAThread] static int Main(){
  try{
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   test=Path.GetFullPath(@"work\verification\uninstall-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(test); Console.WriteLine(test);
   typeof(Data).GetField("Root").SetValue(null,Path.Combine(test,"data"));
   Check(SafeStore.Folder.StartsWith(test+"\\"),"isolated path");
   Theme.Select(true);
   Action<string> status=s=>{};
   using(var b=new RestoreBatch()){Reject<InvalidOperationException>(b.RequireComplete,"no premature commit");b.Restore(status);b.RequireComplete();Check(b.Count==0,"zero items");}
   var folder=Path.Combine(test,"原位置");Directory.CreateDirectory(folder);
   string src=Path.Combine(folder,"音乐文件夹"), file=Path.Combine(folder,"单个文档.txt");
   string alternate=Path.Combine(test,"统一还原");Directory.CreateDirectory(alternate);
   string nested=Path.Combine(src,"子目录");Directory.CreateDirectory(Path.Combine(nested,"空目录"));
   byte[] bytes=Vault.RandomBytes(524289); File.WriteAllBytes(Path.Combine(nested,"音频.bin"),bytes);
   string ini=Path.Combine(src,"desktop.ini");File.WriteAllText(ini,"[.ShellClassInfo]");
   File.SetAttributes(ini,FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReadOnly);
   File.WriteAllText(file,"原文件");
   Guid d,t;
   using(var k=SafeKeys.Create(pw,"sample",null,false,false)){
     k.SaveDocument("账户文档测试");
     d=SafeFiles.Seal(SafeFiles.Inspect(src),k);t=SafeFiles.Seal(SafeFiles.Inspect(file),k);
   }
   byte[] vault=File.ReadAllBytes(SafeKeys.VaultPath);
   Check(!Directory.Exists(src)&&!File.Exists(file),"sample locked");
   Reject<CryptographicException>(()=>SafeKeys.Unlock("wrong_password_201"),"incorrect password");
   using(var k=SafeKeys.Unlock(pw)){
    string invalid=SafeStore.PathFor(Guid.NewGuid());
    File.WriteAllText(invalid+".tmp","TEST");
    Reject<IOException>(()=>new RestoreBatch().Dispose(),"unfinished encryption");
    File.Delete(invalid+".tmp");
    byte[] bad=File.ReadAllBytes(SafeStore.PathFor(t));bad[12]^=5;File.WriteAllBytes(invalid,bad);
    using(var b=new RestoreBatch()){Reject<Exception>(()=>b.Inspect(k,status),"tampered archive");}
    File.Delete(invalid);
    using(var b=new RestoreBatch()){
      b.Inspect(k,status);b.Plan(null);b.Checkpoint=()=>{throw new OperationCanceledException();};
      Reject<OperationCanceledException>(()=>b.Restore(status),"cancel before output");
      Reject<InvalidOperationException>(b.RequireComplete,"no cleanup after cancellation");
    }
    Check(!Directory.Exists(src)&&!File.Exists(file),"no premature plaintext");
    string moved=folder+"_moved";Directory.Move(folder,moved);
    using(var b=new RestoreBatch()){
      b.Inspect(k,status);Reject<IOException>(()=>b.Plan(null),"missing parent");
      b.Plan(alternate);b.Restore(status);b.RequireComplete();
      Check(File.ReadAllText(Path.Combine(alternate,Path.GetFileName(file)))=="原文件","alternate destination");
      File.AppendAllText(Path.Combine(alternate,Path.GetFileName(file)),"modified");
      Reject<IOException>(b.RequireComplete,"modification after restore blocks uninstall");
    }
    Directory.Move(moved,folder);
    using(var b=new RestoreBatch()){
      b.Inspect(k,status);b.Plan(null); File.WriteAllText(file,"新文件");
      Reject<IOException>(()=>b.Restore(status),"destination changed after confirmation");
    }
   }
   TestUI(true);Check(!Directory.Exists(src),"cancel popup preserves lock");
   Theme.Select(false);
   TestUI(false);
   Check(File.ReadAllBytes(Path.Combine(nested,"音频.bin")).SequenceEqual(bytes)&&Directory.Exists(Path.Combine(nested,"空目录")),"binary content and empty folders");
   Check((File.GetAttributes(ini)&FileAttributes.System)!=0,"desktop.ini preserved");
   Check(File.ReadAllText(file)=="新文件" && File.ReadAllText(Path.Combine(folder,"单个文档（工具箱还原 1）.txt"))=="原文件","no overwrite");
   Check(!File.Exists(SafeFiles.Marker(src))&&!File.Exists(SafeFiles.Marker(file)),"clean only verified markers");
   Check(vault.SequenceEqual(File.ReadAllBytes(SafeKeys.VaultPath))&&File.Exists(SafeStore.PathFor(t))&&File.Exists(SafeStore.PathFor(d))&&File.Exists(SafeKeys.KeyPath),"all backups and account document retained");
   SafeStore.RemoveOwned(SafeStore.PathFor(t));SafeStore.RemoveOwned(SafeStore.PathFor(d));SafeStore.RemoveOwned(SafeKeys.KeyPath);
   return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
