param([string]$ModulePath="$PSScriptRoot\..\release\Gx.Metrics.dll",[string]$PackagePath="$PSScriptRoot\..\outputs\性能监测.zip")
# Offline publisher. Keep the protected key outside all source and release archives.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
$root=Split-Path $PSScriptRoot
$keys=Join-Path $root 'private'
$key=Join-Path $keys 'publisher.dpapi'
$public=Join-Path $root 'build\publisher.xml'
$pin=Join-Path $keys 'publisher.xml'
$utf=[Text.UTF8Encoding]::new($false)
$rsa=[Security.Cryptography.RSACryptoServiceProvider]::new(3072,[Security.Cryptography.CspParameters]::new(24))
$rsa.PersistKeyInCsp=$false
try{
 if(!(Test-Path -LiteralPath $key)){
    if((Test-Path $pin) -or (Test-Path $public)){throw '签名密钥缺失，请恢复原密钥。'}
    New-Item -ItemType Directory -Path $keys -Force|Out-Null
    $secret=[Security.Cryptography.ProtectedData]::Protect($rsa.ExportCspBlob($true),$null,'CurrentUser')
    $f=[IO.File]::Open($key,'CreateNew')
    try{$f.Write($secret,0,$secret.Length)}finally{$f.Dispose()}
    [IO.File]::WriteAllText($pin,$rsa.ToXmlString($false),$utf)
 }
 $rsa.ImportCspBlob([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($key),$null,'CurrentUser'))
 if([IO.File]::ReadAllText($pin) -cne $rsa.ToXmlString($false)){throw '签名身份不匹配'}
 [IO.File]::WriteAllText($public,$rsa.ToXmlString($false),$utf)
 $manifest=[IO.File]::ReadAllBytes("$PSScriptRoot\manifests\performance.json")
 $dll=[IO.File]::ReadAllBytes($ModulePath)
 $hash=[Security.Cryptography.SHA256]::Create()
 $msg=[byte[]]($utf.GetBytes('Gx.Metrics/1:')+$hash.ComputeHash($manifest)+$hash.ComputeHash($dll))
 $signature=$rsa.SignData($msg,'SHA256')
 $z=[IO.Compression.ZipArchive]::new([IO.File]::Open($PackagePath,'Create'),'Create')
 try{
    foreach($entry in @(@('manifest.json',$manifest),@('Gx.Metrics.dll',$dll),@('signature.bin',$signature))){
        $s=$z.CreateEntry($entry[0]).Open()
        try{$s.Write($entry[1],0,$entry[1].Length)}finally{$s.Dispose()}
    }
 }finally{$z.Dispose()}
}finally{$rsa.Dispose()}
