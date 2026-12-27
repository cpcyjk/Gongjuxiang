param([switch]$BuildOnly,[string]$PackagePath='.\outputs\性能监测.zip')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force -Path tests|Out-Null
$root=Join-Path (Get-Location) ('tests\测试 '+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $root | Out-Null
Copy-Item -LiteralPath '.\release\packages','.\release\examples','.\release\工具箱.exe.config','.\release\文件保险箱.zip','.\release\配置断网.exe' -Destination $root -Recurse
Expand-Archive -LiteralPath '.\outputs\工具箱-扩展兼容补丁-1.1.4.zip' -DestinationPath $root
foreach($name in '工具箱.exe','Gx.Metrics.dll','组件与许可.txt','使用说明.txt'){
 if((Get-FileHash -LiteralPath "$root\$name").Hash -ne (Get-FileHash -LiteralPath ".\release\$name").Hash){throw "补丁校验失败 $name"}
}
Copy-Item -LiteralPath $PackagePath -Destination "$root\性能监测.zip"
$old=Join-Path $PSScriptRoot 'tests\fixtures\v4.zip'
if(Test-Path -LiteralPath $old){Copy-Item -LiteralPath $old -Destination "$root\v4.zip"}
Copy-Item -LiteralPath '.\src\app.config' -Destination "$root\DropTest.exe.config"
$csc="$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $csc /nologo /platform:x64 /optimize+ /target:exe /win32manifest:src\app.manifest /win32icon:src\toolbox.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/out:$root\DropTest.exe" DropTest.cs
if($LASTEXITCODE){throw "build test"}
Write-Output $root
if(!$BuildOnly){
 & "$root\DropTest.exe"|Tee-Object -FilePath "$root\test.log"
 if($LASTEXITCODE){throw '拖入验证失败'}
}
