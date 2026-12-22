using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

class TestFolderIni
{
    const FileAttributes flags=FileAttributes.System|FileAttributes.Hidden|FileAttributes.Archive;
    const string password="fixture-test-only-0801";
    static void Ok(bool result,string reason){
        if(!result)throw new Exception("FAIL "+reason);
        Console.WriteLine("PASS "+reason);
    }
    static void Reject(Action f,string reason){
        try{f();}catch(IOException){Console.WriteLine("PASS "+reason);return;}
        throw new Exception("Not rejected: "+reason);
    }
    static void Fill(string path,bool nested){
        Directory.CreateDirectory(path);
        for(int i=0;i<7;i++) File.WriteAllBytes(Path.Combine(path,"sample "+i+".bin"),Vault.RandomBytes(5861+i));
        string ini=Path.Combine(path,"desktop.ini");
        File.WriteAllBytes(ini,Vault.RandomBytes(114));
        File.SetAttributes(ini,flags);
        if(nested){
            string sub=Directory.CreateDirectory(Path.Combine(path,"子目录")).FullName;
            string ini2=Path.Combine(sub,"DESKTOP.INI");
            File.WriteAllText(ini2,"[.ShellClassInfo]\r\nInfoTip=示例",Encoding.Unicode);
            File.SetAttributes(ini2,flags|FileAttributes.ReadOnly);
            File.SetAttributes(sub,FileAttributes.ReadOnly);
        }
        File.SetAttributes(path,FileAttributes.ReadOnly);
    }
    static void VerifyRoundTrip(string path,bool nested)
    {
        Fill(path,nested);
        var index=SafeFiles.Inspect(path);
        Ok(index.Items.Count==(nested?11:9),"scanned folder incl. all metadata");
        var saved=index.Items.Where(e=>!e.Directory).ToDictionary(e=>e.Relative,e=>File.ReadAllBytes(Path.Combine(path,e.Relative)));
        Reject(()=>SafeFiles.Inspect(Path.Combine(path,"desktop.ini")),"standalone protected file still blocked");
        Guid id;
        using(var keys=SafeKeys.Unlock(password))
            id=SafeFiles.Seal(index,keys);
        Ok(!Directory.Exists(path)&&File.Exists(SafeStore.PathFor(id))&&File.Exists(SafeFiles.Marker(path)),"locked folder; no leftover source");
        Ok(!Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path),".gx-pending-*").Any(),"no plaintext left at temporary path");
        using(var keys=SafeKeys.Unlock(password)){
            using(var archive=new SafeArchive(id,keys)){
                archive.Export(path,null);
                Reject(()=>archive.Export(path,null),"restore refuses overwrite");
            }
            foreach(var entry in index.Items){
                var filename=Path.Combine(path,entry.Relative);
                if(entry.Directory){
                    Ok((File.GetAttributes(filename)&FileAttributes.ReadOnly)!=0,"folder read-only attribute restored");
                }else{
                    if(!saved[entry.Relative].SequenceEqual(File.ReadAllBytes(filename)))throw new Exception("byte mismatch");
                    if(File.GetAttributes(filename)!=entry.Attributes)throw new Exception("attribute mismatch "+entry.Relative);
                    if(File.GetLastWriteTimeUtc(filename).Ticks!=entry.Ticks)throw new Exception("mtime mismatch "+entry.Relative);
                }
            }
            Ok(true,"byte, attribute and timestamp equality for "+saved.Count+" files");
            SafeFiles.Delete(id,keys);
        }
    }
    static void Test()
    {
        string root=Path.GetFullPath(@"work\verification\folder-ini-"+Guid.NewGuid().ToString("N"));
        Console.WriteLine(root);
        Directory.CreateDirectory(root);
        typeof(Data).GetField("Root").SetValue(null,Path.Combine(root,"fixture-settings"));
        string others=Directory.CreateDirectory(Path.Combine(root,"other")).FullName;
        var file=Path.Combine(others,"protected-other.ini");
        File.WriteAllText(file,"untouched");
        File.SetAttributes(file,flags);
        Reject(()=>SafeFiles.Inspect(others),"unrelated system file rejected");
        File.SetAttributes(file,FileAttributes.Normal);
        File.SetAttributes(others,FileAttributes.ReadOnly);
        Reject(()=>SafeFiles.RemoveStagedItem(others,true),"nonempty folder not deleted");
        Ok(File.ReadAllText(file)=="untouched" && (File.GetAttributes(others)&FileAttributes.ReadOnly)!=0,"failed cleanup preserves original attributes");
        using(var init=SafeKeys.Create(password,"仅测试",null,false,false)){}
        VerifyRoundTrip(Path.Combine(root,"TEST-FOLDER"),false);
        VerifyRoundTrip(Path.Combine(root,"Nested"),true);
        SafeStore.RemoveOwned(SafeKeys.KeyPath);
    }
    [STAThread] static int Main()
    {
        try{Test();return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
