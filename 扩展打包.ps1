$ErrorActionPreference='Stop'
$base=$PSScriptRoot
Push-Location $base
try {
 & "$base\src\build.ps1"
 Set-Location -LiteralPath $base
 $out=Join-Path $base 'outputs'
 $patch=Join-Path $out '工具箱-扩展兼容补丁-1.1.1.zip'
 $source=Join-Path $out '性能监测-扩展与兼容补丁-源码.zip'
 $folder=Join-Path $base 'release'
 $parts=@('工具箱.exe','Gx.Metrics.dll','组件与许可.txt','使用说明.txt')
 $files=foreach($name in $parts){Join-Path $folder $name}
 Compress-Archive -LiteralPath $files -DestinationPath $patch -Force
 $paths=@("$base\src","$base\扩展打包.ps1","$base\构建说明.md","$base\验证拖放.ps1","$base\DropTest.cs")
 Compress-Archive -LiteralPath $paths -DestinationPath $source -Force
 $hashes=foreach($name in '性能监测.zip','工具箱-扩展兼容补丁-1.1.1.zip','性能监测-扩展与兼容补丁-源码.zip'){
  (Get-FileHash -LiteralPath (Join-Path $out $name)).Hash+'  '+$name
 }
 $hashes|Set-Content -LiteralPath "$out\SHA256SUMS.txt" -Encoding UTF8
 $hashes
}finally{Pop-Location}
