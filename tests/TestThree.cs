using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Security.Cryptography;
using System.Collections.Generic;
class TestThree
{
    static string test;
    static string a="测试-密码-첫1234",b="口令二!2-abcdef",c="3!第三组-abcdefgh",d="第四项-abcdef123";
    static void Ok(bool v,string msg) { if (!v) throw new Exception("FAIL "+msg); Console.WriteLine("PASS "+msg); }
    static void Reject<T>(Action run,string msg) where T:Exception
    {
        try{run();}catch(T){Console.WriteLine("PASS "+msg);return;}
        throw new Exception("FAIL expected rejection "+msg);
    }
    static void SetFolder(string folder)
    {
        typeof(Data).GetField("Root").SetValue(null,Path.Combine(test,folder));
    }
    static byte[] OldWrap(string password,byte[] root)
    {
        var salt=Vault.RandomBytes(16);
        return Vault.Encrypt("GXSAFE1:"+Convert.ToBase64String(root),Vault.Derive(password,salt),salt);
    }
    static void OldData(bool safe)
    {
        var salt=Vault.RandomBytes(16);
        Data.Write(SafeKeys.VaultPath,Vault.Encrypt("原始账户！\r\nabcd",Vault.Derive(a,salt),salt));
        if (!safe)return;
        byte[] root=Vault.RandomBytes(64);
        string k=Path.Combine(SafeStore.Folder,"primary.key");
        string k2=Path.Combine(SafeStore.Folder,"recovery.key");
        SafeStore.Initialize();
        Data.Write(k,OldWrap(a,root));
        Data.Save(k2,new{Hint="另一条提示",Wrapped=Convert.ToBase64String(OldWrap(b,root))});
        SafeStore.Guard(k,true);
        SafeStore.Guard(k2,true);
    }
    static void Clean()
    {
        SafeStore.RemoveOwned(SafeKeys.KeyPath);
    }
    static void Run()
    {
        test=Path.GetFullPath(@"work\verification\three-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(test);Console.WriteLine(test);
        SetFolder("profile");
        OldData(true);
        byte[] old=File.ReadAllBytes(SafeKeys.VaultPath);
        string source=Path.Combine(test,"旧版文件夹");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source,"中文.txt"),"保留资料");
        Guid id=Guid.NewGuid();string box=SafeStore.PathFor(id);
        using(var k=SafeKeys.OldSafe(b))
        {
            SafeArchive.Write(box,id,k,SafeFiles.Inspect(source),source);
            SafeStore.Guard(box,true);
            Reject<IOException>(()=>k.LoadDocument(),"old safe password cannot read account before upgrade");
        }
        byte[] oldBox=File.ReadAllBytes(box);
        Reject<CryptographicException>(()=>SafeKeys.Create(b,"错误",b,true,false),"no upgrade with legacy limited password alone");
        Reject<ArgumentException>(()=>SafeKeys.Create(a,"",b,true,false),"required hint for original password");
        Reject<IOException>(()=>SafeKeys.Create(a,"提示一",null,true,false),"no silent loss of second slot");
        Reject<CryptographicException>(()=>SafeKeys.Create(a,"提示一",c,true,false),"reject invalid old safe password");
        Ok(!SafeKeys.Ready&&old.SequenceEqual(File.ReadAllBytes(SafeKeys.VaultPath)),"failed upgrades leave original untouched");
        using(var k=SafeKeys.Create(a,"提示一",b,true,false))
        {
            Ok(k.LoadDocument()=="原始账户！\r\nabcd"&&!SafeKeys.HasOldSafe,"document migrated and v1 slots retired");
            Ok(SafeKeys.PublicHints().SequenceEqual(new[]{"提示一","另一条提示"}),"both public hints");
            Reject<UnauthorizedAccessException>(()=>File.Delete(SafeKeys.KeyPath),"delete protection");
            k.SaveBook(new List<PasswordBook.Record>{new PasswordBook.Record{Name="私密示例网站",Login="ExampleID",Secret="记录内的样本密码",Notes="换行\r\n隐私"}});
            Reject<ArgumentException>(()=>k.SetPassword(2,b,"重复"),"duplicate rejected");
            Reject<ArgumentException>(()=>k.SetPassword(2,c," "),"empty hint rejected");
            Reject<ArgumentException>(()=>k.SetPassword(2,c,"提示"+c),"password in hint rejected");
            k.SetPassword(2,c,"第三条提示");
            Reject<InvalidOperationException>(()=>k.SetPassword(3,d,"第四"),"no fourth slot");
            Ok(SafeKeys.PublicHints().Length==3,"three hints");
        }
        Reject<CryptographicException>(()=>SafeKeys.Unlock(d),"unregistered password blocked");
        foreach(var pass in new[]{a,b,c})
        using(var k=SafeKeys.Unlock(pass))
        using(var stored=new SafeArchive(id,k))
        {
            var record=k.LoadBook().Single();
            Ok(record.Matches("exampleid")&&record.Matches("示例")&&record.Secret=="记录内的样本密码"&&record.Notes=="换行\r\n隐私"&&
                k.LoadDocument()=="原始账户！\r\nabcd"&&stored.Info.Items.Count==2,"one password opens book + document + old safe");
        }
        Ok(oldBox.SequenceEqual(File.ReadAllBytes(box)),"old safe ciphertext unchanged");
        var disk=File.ReadAllText(SafeKeys.KeyPath)+File.ReadAllText(SafeKeys.BookPath)+File.ReadAllText(SafeKeys.VaultPath);
        Ok(!new[]{a,b,c,"原始账户","私密示例网站","记录内的样本密码","ExampleID"}.Any(x=>disk.Contains(x)),"no plaintext secrets in stored data");
        using(var stale=SafeKeys.Unlock(a))
        using(var k=SafeKeys.Unlock(c))
        {
            k.SetPassword(0,d,"更新后的提示");
            Reject<IOException>(()=>stale.RemovePassword(0),"stale editor blocked");
            Reject<CryptographicException>(()=>SafeKeys.Unlock(a),"replaced password rejected");
            k.RemovePassword(1);
            Reject<CryptographicException>(()=>SafeKeys.Unlock(b),"removed password rejected");
            k.SaveDocument("新的内容");
        }
        using(var k=SafeKeys.Unlock(d))
        {
            Ok(k.LoadDocument()=="新的内容"&&k.LoadBook().Count==1,"shared updated document and independent book");
            k.RemovePassword(1);
            Reject<InvalidOperationException>(()=>k.RemovePassword(0),"last password cannot be removed");
            SafeFiles.Delete(id,k);
            var newId=SafeFiles.Seal(SafeFiles.Inspect(source),k);
            using(var box2=new SafeArchive(newId,k))box2.Export(source,null);
            Ok(File.ReadAllText(Path.Combine(source,"中文.txt"))=="保留资料","new safe roundtrip");
            SafeFiles.Delete(newId,k);
        }
        var json=File.ReadAllText(SafeKeys.KeyPath);
        SafeStore.Guard(SafeKeys.KeyPath,false);
        Data.Write(SafeKeys.KeyPath,Encoding.UTF8.GetBytes(json.Replace("更新后的提示","修改了提示")));
        Reject<CryptographicException>(()=>SafeKeys.Unlock(d),"tampering detected");
        Clean();
        SetFolder("fresh");
        Reject<ArgumentException>(()=>SafeKeys.Create(a,"",null,false,false),"cannot create without a hint");
        using(var k=SafeKeys.Create(a,"全新",null,false,false))
        {
            Ok(k.LoadBook().Count==0&&k.LoadDocument()=="","first run");
            k.SetPassword(1,b,"另一个");
            k.RemovePassword(0);
        }
        using(var k=SafeKeys.Unlock(b))Ok(k.Hints.Single()=="另一个","first password removable");
        Clean();
        SetFolder("doc-only");OldData(false);
        using(var k=SafeKeys.Create(a,"新提示",null,true,false))Ok(k.LoadDocument().Contains("原始"),"upgrade without file safe");
        Clean();
        SetFolder("drop");OldData(true);
        using(var k=SafeKeys.Create(a,"新提示",null,true,true))Ok(k.Hints.Length==1,"explicit opt-out");
        Reject<CryptographicException>(()=>SafeKeys.Unlock(b),"opted out password not active");
        Clean();
    }
    [STAThread]static int Main()
    {
        try{Run();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
