using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

internal sealed class SignedMetrics
{
    internal const int Limit=1200000;
    internal Package Manifest;
    internal byte[] Module;
    static byte[] Part(ZipArchive zip,string name,int limit)
    {
        var entry=zip.GetEntry(name);
        if(entry==null||entry.Length<1||entry.Length>limit)throw new InvalidDataException("签名扩展内容异常。");
        var bytes=new byte[(int)entry.Length];
        using(var stream=entry.Open()){
            int i=0,n;
            while(i<bytes.Length && (n=stream.Read(bytes,i,bytes.Length-i))>0)i+=n;
            if(i!=bytes.Length||stream.ReadByte()!=-1)throw new InvalidDataException("扩展长度异常。");
        }
        return bytes;
    }
    // Ordinary extensions continue through Package.Load and never reach Assembly.Load.
    internal static SignedMetrics Read(byte[] raw){
        if(raw.Length>Limit)throw new InvalidDataException("扩展包过大。");
        using(var z=new ZipArchive(new MemoryStream(raw,false),ZipArchiveMode.Read)){
            if(z.Entries.Count==1)return null;
            if(z.Entries.Count!=3)throw new InvalidDataException("无法识别的扩展结构。");
            var manifest=Part(z,"manifest.json",32768);
            var dll=Part(z,"Gx.Metrics.dll",1048576);
            var sig=Part(z,"signature.bin",384);
            using(var rsa=new RSACryptoServiceProvider(new CspParameters(24)))
            using(var key=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("publisher.xml")))
            using(var sha=SHA256.Create()){
                rsa.PersistKeyInCsp=false;
                rsa.FromXmlString(key.ReadToEnd());
                var msg=Encoding.UTF8.GetBytes("Gx.Metrics/1:").Concat(sha.ComputeHash(manifest)).Concat(sha.ComputeHash(dll)).ToArray();
                if(sig.Length!=384||!rsa.VerifyData(msg,"SHA256",sig))throw new InvalidDataException("性能监测签名不匹配。请使用同一发布者的原始 ZIP。");
            }
            var p=Data.Json.Deserialize<Package>(new UTF8Encoding(false,true).GetString(manifest).TrimStart('\ufeff'));
            if(p==null||p.version<4||(p.description??"").Length>180)throw new InvalidDataException("扩展版本无效。");
            OptionalTool.Validate(p,true);
            return new SignedMetrics{Manifest=p,Module=dll};
        }
    }
    internal static SignedMetrics Installed(){
        var path=OptionalTool.ManifestPath;
        SafeStore.LocalPath(path);
        if(!File.Exists(path))return null;
        if(new FileInfo(path).Length>Limit)throw new InvalidDataException("性能监测包过大。");
        return Read(File.ReadAllBytes(path));
    }
}
