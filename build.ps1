param([switch]$TestUI)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    & '.\扩展打包.ps1'
    & '.\验证拖放.ps1' -BuildOnly:(-not $TestUI)
    Set-Location -LiteralPath $PSScriptRoot
    $dist = Join-Path $PSScriptRoot 'dist'
    New-Item -ItemType Directory -Path $dist -Force | Out-Null
    $names = @('Gongjuxiang-win-x64.zip','文件保险箱.zip','性能监测.zip','departure.zip','temperature.zip')
    $files = foreach ($line in Get-Content -LiteralPath '.\release\SHA256SUMS.txt' -Encoding UTF8) {
        $hash,$relative = $line -split '  ',2
        $path = Join-Path '.\release' $relative
        if ((Get-FileHash -LiteralPath $path).Hash -ne $hash) { throw "校验失败 $relative" }
        $relative
    }
    if ($files.Count -ne 12) { throw '运行文件数不符' }
    $archive = Join-Path $dist $names[0]
    $tmp = $archive+'.tmp-'+[Guid]::NewGuid().ToString('N')
    $zip = [IO.Compression.ZipFile]::Open($tmp,'Create')
    try {
        foreach ($rel in ($files + 'SHA256SUMS.txt')) {
            $path = (Resolve-Path -LiteralPath (Join-Path '.\release' $rel)).Path
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$path,$rel)
        }
    } finally { $zip.Dispose() }
    Move-Item -LiteralPath $tmp -Destination $archive -Force
    foreach($path in '.\release\文件保险箱.zip','.\outputs\性能监测.zip','.\release\examples\departure.zip','.\release\examples\temperature.zip') {
        Copy-Item -LiteralPath $path -Destination $dist -Force
    }
    foreach($path in (@(Get-ChildItem '.\release\packages\*.zip') + @(Get-ChildItem "$dist\*.zip" | Where-Object { $_.Name -in $names[1..4] }))) {
        $z = [IO.Compression.ZipFile]::OpenRead($path.FullName)
        try {
            $expected = if ($path.Name -eq '性能监测.zip') { @('manifest.json','Gx.Metrics.dll','signature.bin') } else { @('manifest.json') }
            if ($z.Entries.Count -ne $expected.Count -or (Compare-Object -CaseSensitive $expected @($z.Entries.FullName))) { throw "清单结构错误 $path" }
            $reader = [IO.StreamReader]::new($z.GetEntry("manifest.json").Open())
            try { $m = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
            if (!$m.id -or !$m.kind) { throw "无效清单 $path" }
            Write-Output "OK $($m.id)"
        } finally { $z.Dispose() }
    }
    $sums = foreach($name in $names) {
        (Get-FileHash -LiteralPath (Join-Path $dist $name)).Hash.ToLowerInvariant() + '  ' + $name
    }
    [IO.File]::WriteAllLines("$dist\SHA256SUMS.txt",[string[]]$sums,[Text.UTF8Encoding]::new($false))
    Write-Output "Ready: $dist"
} finally { Pop-Location }
