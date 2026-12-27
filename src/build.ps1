$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$release=Join-Path (Split-Path $PSScriptRoot) 'release'
New-Item -ItemType Directory -Force "$release/packages","$release/examples" | Out-Null
Copy-Item (Join-Path $PSScriptRoot "使用说明.txt") $release -Force
Copy-Item (Join-Path $PSScriptRoot "组件与许可.txt") $release -Force
Copy-Item (Join-Path $PSScriptRoot "app.config") (Join-Path $release "工具箱.exe.config") -Force
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
$libs='/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll','/r:System.Management.dll'
& $csc /nologo /target:winexe /optimize+ /win32manifest:admin.manifest /win32icon:toolbox.ico "/out:$release/配置断网.exe" $libs Setup.cs
if($LASTEXITCODE){throw '配置程序编译失败'}
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
foreach($item in Get-ChildItem "$PSScriptRoot/manifests/*.json"){
 $folder=if($item.BaseName -in 'vault','settings','audio'){'packages'}else{'examples'}
 $path=Join-Path "$release/$folder" ($item.BaseName+'.zip')
 if($item.BaseName -eq 'filesafe'){$path=Join-Path $release '文件保险箱.zip'}
 if($item.BaseName -eq 'performance'){
    $extensions=Join-Path (Split-Path $PSScriptRoot) 'outputs'
    New-Item -ItemType Directory -Force $extensions | Out-Null
    $path=Join-Path $extensions '性能监测.zip'
 }
 $stream=[IO.File]::Open($path,'Create')
 try{$archive=[IO.Compression.ZipArchive]::new($stream,'Create');try{[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$item.FullName,'manifest.json') | Out-Null}finally{$archive.Dispose()}}finally{$stream.Dispose()}
}
$build=Join-Path (Split-Path $PSScriptRoot) 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
# Build an interface reference with the same assembly identity, then pin the module
# digest into the final host. The distributed host has no static module reference.
$hostFiles='Core.cs','LoginStartup.cs','Home.cs','Profiles.cs','Vault.cs','Audio.cs','Converter.cs','DisplayProfile.cs','PowerProfile.cs','Theme.cs','ToolCard.cs','Controls.cs','ProfilePreview.cs','SafeShell.cs','SafeStore.cs','SafeKeys.cs','AccessUI.cs','PasswordBook.cs','SafeFiles.cs','SafeArchive.cs','SafePanel.cs','RestoreBatch.cs','Uninstall.cs','UninstallUI.cs','OptionalTool.cs','SignedMetrics.cs'
& $csc /nologo /platform:x64 /target:winexe /optimize+ "/out:$build/工具箱.exe" $libs $hostFiles
if($LASTEXITCODE){throw '宿主引用编译失败'}
& $csc /nologo /platform:x64 /target:library /optimize+ "/out:$release/Gx.Metrics.dll" "/r:$build/工具箱.exe" $libs MetricsModule.cs PerfConfig.cs PerfSensors.cs PerfFrames.cs PerfHost.cs PerfBridge.cs PerfPanel.cs PerfWorker.cs DisplayMode.cs
if($LASTEXITCODE){throw '采样组件编译失败'}
& "$PSScriptRoot/SignMetrics.ps1"
$sha=[Security.Cryptography.SHA256]::Create()
try{[IO.File]::WriteAllBytes("$build/metrics.sha256",$sha.ComputeHash([IO.File]::ReadAllBytes("$release/Gx.Metrics.dll")))}finally{$sha.Dispose()}
$parts=@('Gx.Metrics.dll','组件与许可.txt','工具箱.exe.config','使用说明.txt','文件保险箱.zip','配置断网.exe','examples\departure.zip','examples\temperature.zip','packages\audio.zip','packages\settings.zip','packages\vault.zip')
$catalog=foreach($part in $parts) {
 (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $release $part)).Hash + [char]9 + $part
}
# Also recognize the original offline setup utility from the first release.
$catalog+='185B241C1B5F7450D32FE84618B9BA761D8AE612C1412958F3C49B35103ECD2A'+[char]9+'配置断网.exe'
$catalog | Set-Content -LiteralPath "$build/installed-files.tsv" -Encoding UTF8
& $csc /nologo /platform:x64 /target:winexe /optimize+ /win32manifest:app.manifest /win32icon:toolbox.ico "/out:$build/Finish.exe" "/resource:$build/installed-files.tsv,installed-files.tsv" /r:System.Windows.Forms.dll "uninstall\Finish.cs"
if($LASTEXITCODE){throw '卸载收尾程序编译失败'}
& $csc /nologo /platform:x64 /resource:safe.ico,safe.ico "/resource:$build/Finish.exe,finish.exe" /win32manifest:app.manifest /target:winexe /optimize+ /win32icon:toolbox.ico "/out:$release/工具箱.exe" "/resource:$build/metrics.sha256,metrics.sha256" "/resource:$build/publisher.xml,publisher.xml" $libs $hostFiles
if($LASTEXITCODE){throw '主程序编译失败'}
$checks=foreach($file in ($parts+@("工具箱.exe")|Sort-Object)){
  (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $release $file)).Hash.ToLowerInvariant()+"  "+$file.Replace('\','/')
}
[IO.File]::WriteAllLines("$release/SHA256SUMS.txt",[string[]]$checks,[Text.UTF8Encoding]::new($false))
