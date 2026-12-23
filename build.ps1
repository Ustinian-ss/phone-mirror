# build.ps1 - 编译单文件 PhoneMirror.exe（内嵌 scrcpy 运行时）
# 用法: pwsh -File build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src\PhoneMirror.cs'
$vendor = Join-Path $root 'vendor\scrcpy'
$buildDir = Join-Path $root 'build'
$distDir = Join-Path $root 'dist'
$zip = Join-Path $buildDir 'payload.zip'
$out = Join-Path $distDir 'PhoneMirror.exe'

if (-not (Test-Path $vendor)) { throw "缺少 vendor\scrcpy，请把 scrcpy 运行时放进 vendor\scrcpy" }
New-Item -ItemType Directory -Force $buildDir, $distDir | Out-Null

Write-Host "[1/3] 打包运行环境 -> payload.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $vendor '*') -DestinationPath $zip -CompressionLevel Optimal
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 2)
Write-Host "      payload.zip = $mb MB"

Write-Host "[2/3] 编译 C#"
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $csc /nologo /target:winexe /codepage:65001 /optimize+ /platform:anycpu `
    /out:"$out" `
    /resource:"$zip",payload.zip `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    "$src"
if ($LASTEXITCODE -ne 0) { throw "csc 编译失败 ($LASTEXITCODE)" }

Write-Host "[3/3] 完成"
$exeMB = [math]::Round((Get-Item $out).Length / 1MB, 2)
Write-Host "      $out  ($exeMB MB)"
